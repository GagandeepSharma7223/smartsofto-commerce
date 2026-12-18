using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Application.Settings;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Identity;
using SmartSofto.Commerce.Infrastructure.Services;
using SmartSofto.Commerce.Api.Services;
using SmartSofto.Commerce.Api.Settings;
using SmartSofto.Commerce.Domain.Models;

var phoneMaintenance = args.Length == 2 && args[0] == "--delivery-phone-maintenance";
var builder = WebApplication.CreateBuilder(phoneMaintenance ? Array.Empty<string>() : args);

// Configuration
builder.Services.Configure<SmtpSettings>(builder.Configuration.GetSection("Smtp"));
builder.Services.Configure<ContactVerificationSettings>(builder.Configuration.GetSection("ContactVerification"));
builder.Services.Configure<PromotionSettings>(builder.Configuration.GetSection("Promotions"));

// DbContext
builder.Services.AddSingleton<Func<DeliveryPhoneKeyRing>>(_ =>
{
    var ring = new Lazy<DeliveryPhoneKeyRing>(() => DeliveryPhoneKeyRing.Load(
        builder.Configuration["DeliveryPhones:KeyRingPath"] ?? "/etc/smartsofto/commerce-phone-keys.json"));
    return () => ring.Value;
});
builder.Services.AddDbContext<ApplicationDbContext>(options =>
{
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection"));
});

// Identity
builder.Services.AddIdentity<ApplicationUser, IdentityRole>()
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();

builder.Services.AddCommerceJwtAuthentication(builder.Configuration);

// DI
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ISaleService, SaleService>();
builder.Services.AddScoped<IInventoryService, InventoryService>();
builder.Services.AddScoped<IProductService, ProductService>();
builder.Services.AddScoped<ProductImageGallery>();
builder.Services.AddSingleton<ProductMediaStorage>();
builder.Services.AddScoped<IClientService, ClientService>();
builder.Services.AddScoped<OrderService>();
builder.Services.AddScoped<IOrderService>(services => services.GetRequiredService<OrderService>());
builder.Services.Configure<RazorpaySettings>(builder.Configuration.GetSection("Razorpay"));
builder.Services.AddHttpClient<RazorpayCheckoutService>(client =>
{
    client.BaseAddress = new Uri("https://api.razorpay.com/v1/");
    client.Timeout = TimeSpan.FromSeconds(10);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<IOrderPricingService, OrderPricingService>();
builder.Services.AddScoped<ContactVerificationPolicy>();
builder.Services.AddScoped<CustomerContactVerification>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<ISmsSender, UnavailableSmsSender>();
builder.Services.AddScoped(services => new StorefrontPromotions(
    services.GetRequiredService<ApplicationDbContext>(),
    services.GetRequiredService<Microsoft.Extensions.Options.IOptions<PromotionSettings>>().Value,
    services.GetRequiredService<TimeProvider>(),
    services.GetRequiredService<IEmailSender>() is SmtpEmailSender
        && services.GetRequiredService<ISmsSender>().IsConfigured
        && PromotionSettings.ReadKey(builder.Configuration["ContactVerification:HashKeyBase64"]) != null));
builder.Services.AddScoped<IInvoiceService, InvoiceService>();
builder.Services.AddScoped<IInvoicePdfService, InvoicePdfService>();
builder.Services.AddScoped<IClientAccountService, ClientAccountService>();
builder.Services.AddScoped<IPlantService, PlantService>();
builder.Services.AddScoped<IAdminService, AdminService>();
builder.Services.AddScoped<JwtService>();
builder.Services.AddScoped<ICurrentTenantService, CurrentTenantService>();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddScoped<NoOpEmailSender>();
builder.Services.AddScoped<SmtpEmailSender>();
builder.Services.AddScoped<IEmailSender>(serviceProvider =>
{
    var configuration = serviceProvider.GetRequiredService<IConfiguration>();
    var smtpSection = configuration.GetSection("Smtp");
    var enabled = smtpSection.GetValue<bool>("Enabled");
    var host = smtpSection["Host"];
    var fromEmail = smtpSection["FromEmail"];
    var username = smtpSection["Username"];
    var password = smtpSection["Password"];

    var isConfigured =
        enabled &&
        !string.IsNullOrWhiteSpace(host) &&
        !string.IsNullOrWhiteSpace(fromEmail) &&
        !string.IsNullOrWhiteSpace(username) &&
        !string.IsNullOrWhiteSpace(password);

    return isConfigured
        ? serviceProvider.GetRequiredService<SmtpEmailSender>()
        : serviceProvider.GetRequiredService<NoOpEmailSender>();
});

builder.Services.AddControllers();
builder.Services.AddSingleton<PasswordRecovery>();
builder.Services.AddHostedService(services => services.GetRequiredService<PasswordRecovery>());
builder.Services.AddHostedService<CustomerEmailWorker>();
builder.Services.AddScoped<SupportService>();
builder.Services.Configure<SupportSettings>(builder.Configuration.GetSection("Support"));
builder.Services.AddRateLimiter(options => options.AddPolicy<string, SmartSofto.Commerce.Api.Controllers.SupportRateLimit>(
    SmartSofto.Commerce.Api.Controllers.SupportRateLimit.Name));
builder.Services.AddHostedService<RazorpayRefundWorker>();
builder.Services.AddRateLimiter(PasswordRecovery.ConfigureRateLimits);
builder.Services.AddRateLimiter(options => options.AddPolicy<string, LegacyLoginRateLimitPolicy>(LegacyLoginRateLimitPolicy.Name));
builder.Services.AddRateLimiter(DeliveryPinRateLimitPolicy.Configure);
builder.Services.AddRateLimiter(ContactVerificationRateLimits.Configure);
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    // Only the default trusted loopback proxies may supply the client IP.
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// CORS
builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
    {
        policy.WithOrigins(
            "http://localhost:3000",
            "http://localhost:3001",
            "https://localhost:3000",
            "https://localhost:3001",
            "https://admin.smartsofto.com",
            "https://admin.freshmooz.com",
            "https://freshmooz.com",
            "https://www.freshmooz.com",
            "https://smartsofto.com",
            "https://www.smartsofto.com"
        )
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials();
    });
});


var app = builder.Build();

if (phoneMaintenance)
{
    var modes = new Dictionary<string, DeliveryPhoneOperation>(StringComparer.Ordinal)
    {
        ["copy"] = DeliveryPhoneOperation.Copy, ["verify"] = DeliveryPhoneOperation.Verify,
        ["scrub"] = DeliveryPhoneOperation.Scrub, ["verify-clean"] = DeliveryPhoneOperation.VerifyClean,
        ["rotate"] = DeliveryPhoneOperation.Rotate
    };
    if (!modes.TryGetValue(args[1], out var mode) || Console.IsInputRedirected || Console.IsOutputRedirected)
    {
        Console.Error.WriteLine("Use an operator terminal and choose copy, verify, scrub, verify-clean or rotate.");
        Environment.ExitCode = 1;
        return;
    }
    var approval = $"delivery phones {args[1]}";
    Console.WriteLine($"Type exactly: {approval}");
    if (Console.ReadLine() != approval)
    {
        Environment.ExitCode = 1;
        return;
    }
    try
    {
        await using var scope = app.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        if (!context.Database.IsNpgsql()) throw new InvalidOperationException("PostgreSQL is required.");
        var maintenance = new DeliveryPhoneMaintenance(context);
        await maintenance.RegisterKeysAsync();
        var changed = await maintenance.RunAsync(mode);
        Console.WriteLine($"Delivery phone maintenance completed. Records changed: {changed}.");
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Delivery phone maintenance stopped ({ex.GetType().Name}). Resolve the failure before rerunning.");
        Environment.ExitCode = 1;
    }
    return;
}

// Require the registered key material before accepting requests or starting checkout recovery workers.
await using (var phoneScope = app.Services.CreateAsyncScope())
    await new DeliveryPhoneMaintenance(phoneScope.ServiceProvider.GetRequiredService<ApplicationDbContext>()).RegisterKeysAsync();

var enableSwagger = app.Configuration.GetValue<bool>("Swagger:Enabled") || app.Environment.IsDevelopment();
if (enableSwagger)
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseForwardedHeaders();
app.UseRouting();
app.UseCors("Frontend");
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.MapControllers();

await SeedIdentityAsync(app.Services, app.Configuration);

// Redirect root to Swagger UI for convenience
app.MapGet("/", () => Results.Redirect("/swagger"));

app.Run();

static async Task SeedIdentityAsync(IServiceProvider services, IConfiguration configuration)
{
    using var scope = services.CreateScope();
    var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
    var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
    var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

    // Ensure roles exist (migrations seed, but keep idempotent)
    var roles = new[] { "Admin", "User" };
    foreach (var role in roles)
    {
        if (!await roleManager.RoleExistsAsync(role))
        {
            await roleManager.CreateAsync(new IdentityRole(role));
        }
    }

    var adminEmail = "admin@smartsofto.com";
    var adminUser = await userManager.FindByEmailAsync(adminEmail);
    if (adminUser == null && configuration["BootstrapAdmin:Password"] is { Length: > 0 } bootstrapPassword)
    {
        adminUser = new ApplicationUser
        {
            UserName = "admin",
            Email = adminEmail,
            FirstName = "Admin",
            LastName = "User",
            EmailConfirmed = true,
            TenantId = 1,
            Role = "Admin"
        };

        await using var transaction = await context.Database.BeginTransactionAsync();
        var result = await userManager.CreateAsync(adminUser, bootstrapPassword);
        if (!result.Succeeded || !(await userManager.AddToRoleAsync(adminUser, "Admin")).Succeeded)
            throw new InvalidOperationException("Could not provision the configured bootstrap administrator.");
        await transaction.CommitAsync();
    }

    if (adminUser is { TenantId: 1 } && await userManager.IsInRoleAsync(adminUser, "Admin")
        && !await context.SellerProfiles.AnyAsync(profile => profile.TenantId == 1))
    {
        context.SellerProfiles.Add(new SellerProfile
        {
            TenantId = 1,
            AdminUserId = adminUser.Id,
            BusinessName = "Standard Paneer Gurugram",
            Gstin = "06DBRPS5510N1ZZ",
            Address = "HOUSE NO 3, MOHYAL COLONY, DPS Gurgaon Infant Wing, Sector 40, Gurugram, Haryana, 122001",
            State = "Haryana",
            GstStateCode = "06",
            AccountName = "Standard Paneer Gurugram",
            BankName = "IndusInd",
            AccountNumber = "252010000009",
            IfscCode = "INDB0000518",
            AuthorizedSignatory = "Bhupinder Singh Bali",
            CreatedAt = DateTime.UtcNow
        });
        await context.SaveChangesAsync();
    }
}


