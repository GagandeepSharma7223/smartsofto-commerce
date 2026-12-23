using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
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
builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

var qa = builder.Environment.IsEnvironment("QA");
if (qa != (builder.Configuration["CommerceTarget"] == "qa"))
    throw new InvalidOperationException("The QA deployment target and environment must agree.");
if (qa)
{
    var config = builder.Configuration;
    var db = new Npgsql.NpgsqlConnectionStringBuilder(config.GetConnectionString("DefaultConnection"));
    if (db.Host != "127.0.0.1" || db.Port != 55432 || db.Database != "freshmooz_qa" || db.Username != "freshmooz_qa" ||
        string.IsNullOrWhiteSpace(db.Password) || config["JwtSettings:Issuer"] != "freshmooz-qa" ||
        config["JwtSettings:Audience"] != "freshmooz-qa" || config["JwtSettings:SecretKey"] is not { Length: >= 32 } ||
        config["Razorpay:KeyId"]?.StartsWith("rzp_test_", StringComparison.Ordinal) != true ||
        string.IsNullOrWhiteSpace(config["Razorpay:KeySecret"]) || string.IsNullOrWhiteSpace(config["Razorpay:WebhookSecret"]) ||
        config["Razorpay:RefundSubmissionEnabled"] is not ("false" or "true") || config["Smtp:Enabled"] != "false" ||
        config["CustomerEmails:Enabled"] != "false" || config["ContactVerification:RequireEmail"] != "false" || config["ContactVerification:RequireMobile"] != "false" ||
        config["Promotions:EnableIntroductoryCampaigns"] != "false" ||
        config["DeliveryPhones:KeyRingPath"] is not { Length: > 0 } path ||
        !DeliveryPhoneKeyRing.Load(path).ActiveKeyId.StartsWith("qa-", StringComparison.Ordinal))
        throw new InvalidOperationException("Invalid isolated QA settings.");
}

// Configuration
var smtpOptions = builder.Services.AddOptions<SmtpSettings>().BindConfiguration("Smtp");
if (!builder.Environment.IsDevelopment())
    smtpOptions.Validate(settings => !settings.Enabled || settings.EnableSsl, "Enabled SMTP requires TLS.").ValidateOnStart();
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
builder.Services.AddHealthChecks().AddCheck<DatabaseReadiness>("database", tags: ["ready"], timeout: TimeSpan.FromSeconds(3));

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
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// CORS
builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
    {
        var origins = new List<string> {
            "https://admin.smartsofto.com",
            "https://admin.freshmooz.com",
            "https://freshmooz.com",
            "https://www.freshmooz.com",
            "https://smartsofto.com",
            "https://www.smartsofto.com"
        };
        // CORS lists the browser origins for QA. The QA API is the request destination.
        if (qa)
            origins = ["https://qa-admin.freshmooz.com", "https://qa.freshmooz.com"];
        if (builder.Environment.IsDevelopment())
            origins.AddRange(["http://localhost:3000", "http://localhost:3001",
                "https://localhost:3000", "https://localhost:3001"]);
        policy.WithOrigins(origins.ToArray()).AllowAnyHeader().AllowAnyMethod();
    });
});


if (!builder.Environment.IsDevelopment())
    builder.Logging.AddFilter("Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware", LogLevel.None);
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

var enableSwagger = app.Environment.IsDevelopment();
app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
    {
        var feature = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>();
        app.Logger.LogError("Unhandled API failure ({FailureType}). Request {TraceId}.",
            feature?.Error.GetType().Name, context.TraceIdentifier);
        await Results.Problem(title: "The service could not complete this request.",
            statusCode: StatusCodes.Status500InternalServerError).ExecuteAsync(context);
    }));
}
app.Use(async (context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.XFrameOptions = "DENY";
    context.Response.OnStarting(() =>
    {
        if (context.User.Identity?.IsAuthenticated == true)
            context.Response.Headers.CacheControl = "no-store";
        return Task.CompletedTask;
    });
    await next();
});
if (enableSwagger)
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseRouting();
app.UseCors("Frontend");
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.MapControllers();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = registration => registration.Tags.Contains("ready") }).AllowAnonymous();
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = registration => registration.Tags.Contains("ready") }).AllowAnonymous();

await SeedIdentityAsync(app.Services, app.Configuration, qa);

app.MapGet("/", () => enableSwagger ? Results.Redirect("/swagger") : Results.NotFound());

app.Run();

static async Task SeedIdentityAsync(IServiceProvider services, IConfiguration configuration, bool isolatedQa)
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

    var adminEmail = isolatedQa ? "admin@example.invalid" : "admin@smartsofto.com";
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

    if (isolatedQa)
    {
        if (adminUser is { TenantId: 1 } && await userManager.IsInRoleAsync(adminUser, "Admin")
            && configuration["BootstrapQaCustomer:Password"] is { Length: > 0 } customerPassword)
            await SeedQaFixturesAsync(scope.ServiceProvider, context, userManager, adminUser, customerPassword);
        return;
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

static async Task SeedQaFixturesAsync(IServiceProvider services, ApplicationDbContext context,
    UserManager<ApplicationUser> users, ApplicationUser admin, string password)
{
    const int tenant = 1;
    const string email = "customer@example.invalid";
    const string sku = "QA-SAMPLE";
    await using var transaction = await context.Database.BeginTransactionAsync();
    var customer = await users.FindByEmailAsync(email);
    if (customer == null)
    {
        customer = new ApplicationUser
        {
            UserName = $"customer-{Guid.NewGuid():N}", Email = email,
            FirstName = "QA", LastName = "Customer", TenantId = tenant
        };
        if (!(await users.CreateAsync(customer, password)).Succeeded || !(await users.AddToRoleAsync(customer, "User")).Succeeded)
            throw new InvalidOperationException("Could not provision the fictional QA customer.");
    }
    if (customer.TenantId != tenant || !await users.IsInRoleAsync(customer, "User") || await users.IsInRoleAsync(customer, "Admin"))
        throw new InvalidOperationException("Unexpected QA fixture customer.");
    if (!await context.Clients.AnyAsync(c => c.TenantId == tenant && c.UserId == customer.Id))
        context.Clients.Add(new Client { TenantId = tenant, Name = "QA Customer", ReferenceName = "QA Customer", Email = email, UserId = customer.Id });

    if (!await context.SellerProfiles.AnyAsync(p => p.TenantId == tenant))
        context.SellerProfiles.Add(new SellerProfile
        {
            TenantId = tenant, AdminUserId = admin.Id, BusinessName = "Example QA Dairy",
            Address = "Fictional QA site", State = "Haryana", GstStateCode = "06", AuthorizedSignatory = "QA operator"
        });

    var product = await context.Products.SingleOrDefaultAsync(p => p.TenantId == tenant && p.SKU == sku);
    if (product == null)
    {
        product = new Product
        {
            TenantId = tenant, SKU = sku, Name = "Sample pack (QA only)", Price = 10m, PackLabel = "1 test pack",
            Description = "Fictional sample for payment sandbox tests.", IsActive = true, IsOnlineApproved = true,
            CreatedAt = DateTime.UtcNow,
            StorefrontProductGroup = new StorefrontProductGroup
            {
                TenantId = tenant, DisplayName = "QA Sample Pack",
                StorefrontCategory = new StorefrontCategory { TenantId = tenant, Name = "QA Fixtures", Slug = "qa-fixtures", IsActive = true }
            }
        };
        context.Products.Add(product);
        await context.SaveChangesAsync();
        await services.GetRequiredService<IInventoryService>()
            .AdjustStock(tenant, product.Id, 20, "OpeningStock", "QA fixture", admin.Id, "Product", product.Id.ToString());
    }
    if (!await context.DeliveryZonePins.AnyAsync(p => p.TenantId == tenant && p.PinCode == "122001"))
    {
        context.DeliveryZones.Add(new DeliveryZone
        {
            TenantId = tenant, Name = "QA Test Delivery", IsActive = true,
            Pins = [new DeliveryZonePin { TenantId = tenant, PinCode = "122001" }]
        });
    }
    await context.SaveChangesAsync();
    await transaction.CommitAsync();
}
