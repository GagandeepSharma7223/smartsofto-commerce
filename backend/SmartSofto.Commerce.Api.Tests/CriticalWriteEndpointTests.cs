using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using SmartSofto.Commerce.Api.Controllers;
using SmartSofto.Commerce.Api.Services;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Application.Settings;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Identity;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Api.Tests;

public sealed class CriticalWriteEndpointTests
{
    private const string DatabaseVariable = "SMARTSOFTO_CRITICAL_WRITES_TEST_POSTGRES";

    public sealed class DisposablePostgresFactAttribute : FactAttribute
    {
        public DisposablePostgresFactAttribute(bool requiresBrowser = false)
        {
            if (requiresBrowser && !File.Exists(Environment.GetEnvironmentVariable("FIELDBOOK_BROWSER")))
                Skip = "Requires the isolated fieldbook browser runner.";
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(DatabaseVariable)))
                Skip = "Requires a fresh disposable loopback PostgreSQL database.";
        }
    }

    private static async Task<ApplicationDbContext> FieldbookDatabase(string suffix)
    {
        var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(DatabaseVariable));
        Assert.Equal("127.0.0.1", connection.Host);
        Assert.NotEqual(5432, connection.Port);
        Assert.Equal("smartsofto_critical_writes_test", connection.Database);
        connection.Database += "_fieldbook_" + suffix;
        var ring = new DeliveryPhoneKeyRing("fixture", new Dictionary<string, byte[]> { ["fixture"] = RandomNumberGenerator.GetBytes(32) });
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(connection.ConnectionString).Options, () => ring);
        try
        {
            Assert.True(await db.Database.EnsureCreatedAsync(), "Fresh disposable cluster required.");
            await SeedAsync(db);
            return db;
        }
        catch { await db.DisposeAsync(); throw; }
    }

    private sealed class FieldbookTenant : ICurrentTenantService
    {
        public int? TenantId => 1;
        public bool HasTenant => true;
        public int GetTenantIdOrDefault(int defaultTenantId) => 1;
    }

    [DisposablePostgresFact]
    public async Task CampaignLifecyclePreservesPendingAndHistoricalPurchases()
    {
        await using var db = await FieldbookDatabase("campaignarchive");
        var clock = TimeProvider.System;
        var promotions = new StorefrontPromotions(db, new PromotionSettings(), clock, false);
        var http = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        http.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
            new[] { new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, "staff") }, "fixture"));
        var actor = new CurrentUserService(new Microsoft.AspNetCore.Http.HttpContextAccessor { HttpContext = http });
        var controller = new PromotionsController(db, new FieldbookTenant(), actor, promotions, clock);
        var used = new StorefrontCoupon { TenantId = 1, Code = "USED", Kind = CouponKind.FixedAmount, Value = 10, IsActive = true };
        var unused = new StorefrontCoupon { TenantId = 1, Code = "UNUSED", Kind = CouponKind.FixedAmount, Value = 10 };
        var other = new StorefrontCoupon { TenantId = 2, Code = "OTHER", Kind = CouponKind.FixedAmount, Value = 10 };
        db.StorefrontCoupons.AddRange(used, unused, other);
        await db.SaveChangesAsync();
        var purchase = new StorefrontPurchase { TenantId = 1, ClientId = 1, UserId = "buyer", CouponId = used.Id,
            CouponCode = used.Code, State = PurchaseState.Reserved, Discount = 10, CreatedUtc = clock.GetUtcNow().UtcDateTime };
        db.StorefrontPurchases.Add(purchase);
        await db.SaveChangesAsync();
        Assert.IsType<Microsoft.AspNetCore.Mvc.NotFoundResult>(await controller.Delete(other.Id, default));
        Assert.IsType<Microsoft.AspNetCore.Mvc.ConflictObjectResult>(await controller.ChangeStatus(used.Id, "archive", default));
        Assert.IsType<Microsoft.AspNetCore.Mvc.ConflictObjectResult>(await controller.Delete(used.Id, default));
        Assert.IsType<Microsoft.AspNetCore.Mvc.NoContentResult>(await controller.ChangeStatus(used.Id, "deactivate", default));
        Assert.Equal(PurchaseState.Reserved, purchase.State);
        purchase.State = PurchaseState.Completed;
        await db.SaveChangesAsync();
        Assert.IsType<Microsoft.AspNetCore.Mvc.NoContentResult>(await controller.ChangeStatus(used.Id, "archive", default));
        Assert.NotNull(used.ArchivedUtc);
        Assert.IsType<Microsoft.AspNetCore.Mvc.ConflictObjectResult>(await controller.ChangeStatus(used.Id, "activate", default));
        Assert.IsType<Microsoft.AspNetCore.Mvc.NoContentResult>(await controller.ChangeStatus(used.Id, "restore", default));
        Assert.False(used.IsActive);
        Assert.Null(used.ArchivedUtc);
        Assert.IsType<Microsoft.AspNetCore.Mvc.ConflictObjectResult>(await controller.Delete(used.Id, default));
        Assert.IsType<Microsoft.AspNetCore.Mvc.NoContentResult>(await controller.Delete(unused.Id, default));
        Assert.Equal(10m, (await db.StorefrontPurchases.SingleAsync()).Discount);
        Assert.True(await db.StorefrontCoupons.AnyAsync(coupon => coupon.Id == other.Id));
    }

    [DisposablePostgresFact]
    public async Task FieldbookStockRequests()
    {
        await using var db = await FieldbookDatabase("stock");
        var product = await db.Products.SingleAsync(p => p.Id == 1);
        product.Quantity = 10;
        await db.SaveChangesAsync();
        var http = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        http.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
            new[] { new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, "staff") }, "fixture"));
        var api = new AdminInventoryController(new InventoryService(db), new FieldbookTenant());
        api.ControllerContext.HttpContext = http;
        http.Request.Headers["Idempotency-Key"] = Guid.NewGuid().ToString();
        foreach (var reason in new[] { "StockIn", " " })
            Assert.IsType<Microsoft.AspNetCore.Mvc.BadRequestObjectResult>(
                await api.AdjustInventory(new() { ProductId = 1, QtyDelta = -2, Reason = reason }, db));
        Assert.Equal(10m, await db.Products.Where(p => p.Id == 1).Select(p => p.Quantity).SingleAsync());
        Assert.Empty(db.InventoryTransactions);
        var request = new AdminInventoryController.InventoryAdjustRequest { ProductId = 1, QtyDelta = 5, Reason = "StockIn" };
        Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(await api.AdjustInventory(request, db));
        Assert.IsType<Microsoft.AspNetCore.Mvc.ConflictObjectResult>(await api.AdjustInventory(request, db));
        Assert.IsType<Microsoft.AspNetCore.Mvc.ConflictObjectResult>(
            await api.AdjustInventory(new() { ProductId = 1, QtyDelta = 3, Reason = "StockIn" }, db));
        Assert.Equal(15m, await db.Products.Where(p => p.Id == 1).Select(p => p.Quantity).SingleAsync());
        Assert.Equal(5m, (await db.InventoryTransactions.SingleAsync()).QuantityDelta);
    }

    [DisposablePostgresFact]
    public async Task FieldbookReplacementDecision()
    {
        await using var db = await FieldbookDatabase("decision");
        (await db.Orders.SingleAsync(x => x.Id == 11)).Status = OrderStatus.Delivered;
        await db.SaveChangesAsync();
        var before = await db.Products.Where(p => p.Id == 1).Select(p => p.Quantity).SingleAsync();
        var service = new SupportService(db, Options.Create(new SupportSettings()), TimeProvider.System);
        var id = (await service.CreateAsync(1, "buyer", new(Guid.NewGuid(), SupportCategory.Quality, "Replacement request", 11), default))!.Value;
        var view = (await service.GetAsync(1, id, "staff", true, default))!;
        const string reason = "Replacement declined after review of fictional issue";
        Assert.True(await service.ChangeAsync(1, id, "staff", true,
            new(Guid.NewGuid(), view.Version, SupportAction.Resolve, reason), default));
        db.ChangeTracker.Clear();
        foreach (var staff in new[] { true, false })
        {
            var result = (await service.GetAsync(1, id, staff ? "staff" : "buyer", staff, default))!;
            Assert.Equal(SupportStatus.Resolved, result.Ticket.Status);
            Assert.Equal(reason, Assert.Single(result.Conversation, x => x.Action == SupportAction.Resolve).Body);
            Assert.DoesNotContain(result.Conversation, x => x.Action is SupportAction.AuthorizeReplacement or SupportAction.IssueReplacement);
        }
        Assert.Empty(db.InventoryTransactions);
        Assert.Equal(before, (await db.Products.SingleAsync(x => x.Id == 1)).Quantity);
    }

    [DisposablePostgresFact]
    public async Task FieldbookReplacementTrace()
    {
        await using var db = await FieldbookDatabase("trace");
        (await db.Orders.SingleAsync(x => x.Id == 11)).Status = OrderStatus.Delivered;
        var line = new OrderItem { TenantId = 1, OrderId = 11, ProductId = 1, ProductName = "Paneer", Quantity = 2, UnitPrice = 50 };
        db.OrderItems.Add(line);
        (await db.Products.SingleAsync(x => x.Id == 1)).Quantity = 0;
        await db.SaveChangesAsync();
        var service = new SupportService(db, Options.Create(new SupportSettings()), TimeProvider.System);
        var id = (await service.CreateAsync(1, "buyer", new(Guid.NewGuid(), SupportCategory.Damaged, "Broken seal", 11), default))!.Value;
        async Task Record(SupportAction action, decimal quantity = 1)
        {
            var view = (await service.GetAsync(1, id, "staff", true, default))!;
            Assert.True(await service.ChangeAsync(1, id, "staff", true,
                new(Guid.NewGuid(), view.Version, action, "Broken seal", OrderItemId: line.Id, Quantity: quantity), default));
            db.ChangeTracker.Clear();
        }
        await Record(SupportAction.AffectedItem, 2);
        await Record(SupportAction.AuthorizeReplacement);
        await Assert.ThrowsAsync<ArgumentException>(() => Record(SupportAction.IssueReplacement));
        db.ChangeTracker.Clear();
        Assert.Empty(db.InventoryTransactions);
        var stock = await db.Products.SingleAsync(x => x.Id == 1);
        Assert.Equal(0m, stock.Quantity);
        stock.Quantity = 2;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => Record(SupportAction.IssueReplacement, 2));
        db.ChangeTracker.Clear();
        Assert.Empty(db.InventoryTransactions);
        await Record(SupportAction.IssueReplacement);
        Assert.Equal(11, (await db.SupportTickets.SingleAsync(x => x.Id == id)).OrderId);
        var entry = await db.SupportEntries.SingleAsync(x => x.TicketId == id && x.Action == SupportAction.IssueReplacement);
        Assert.Equal(line.Id, entry.OrderItemId);
        var movement = await db.InventoryTransactions.SingleAsync();
        Assert.Equal("Replacement", movement.Reason);
        Assert.Equal("Support", movement.ReferenceType);
        Assert.Equal(id.ToString(), movement.ReferenceId);
        Assert.Contains($"order 11, item {line.Id}", movement.Note);
        Assert.Equal(line.ProductId, movement.ProductId);
        Assert.Equal(-1m, movement.QuantityDelta);
        Assert.Equal(1m, (await db.Products.SingleAsync(x => x.Id == 1)).Quantity);
        Assert.Equal(1m, (await db.SupportEntries.SingleAsync(x => x.TicketId == id && x.Action == SupportAction.AuthorizeReplacement)).Quantity);
        await Assert.ThrowsAsync<ArgumentException>(() => Record(SupportAction.IssueReplacement));
        db.ChangeTracker.Clear();
        var detail = (await service.GetAsync(1, id, "staff", true, default))!;
        Assert.True(await service.ChangeAsync(1, id, "staff", true,
            new(Guid.NewGuid(), detail.Version, SupportAction.InternalNote, "Private quantity check"), default));
        detail = (await service.GetAsync(1, id, "staff", true, default))!;
        Assert.True(await service.ChangeAsync(1, id, "staff", true,
            new(Guid.NewGuid(), detail.Version, SupportAction.Reply, "One replacement provided"), default));
        var buyer = JsonSerializer.Serialize(await service.GetAsync(1, id, "buyer", false, default));
        Assert.Contains("One replacement provided", buyer);
        Assert.DoesNotContain("Private quantity check", buyer);
        Assert.Contains("Private quantity check", JsonSerializer.Serialize(await service.GetAsync(1, id, "staff", true, default)));
        Assert.Single(db.InventoryTransactions);
    }

    [DisposablePostgresFact]
    public async Task FieldbookDamagedLineReview()
    {
        await using var db = await FieldbookDatabase("line");
        db.Products.Add(new Product { Id = 2, TenantId = 1, Name = "Other pack", SKU = "SECOND", Price = 50, Quantity = 5 });
        var issue = new OrderItem { TenantId = 1, OrderId = 11, ProductId = 2, ProductName = "Other pack", Quantity = 1, UnitPrice = 50 };
        db.OrderItems.AddRange(issue, new OrderItem { TenantId = 1, OrderId = 11, ProductId = 1, ProductName = "Paneer", Quantity = 1, UnitPrice = 50 });
        await db.SaveChangesAsync();
        var service = new SupportService(db, Options.Create(new SupportSettings()), TimeProvider.System);
        var id = (await service.CreateAsync(1, "buyer", new(Guid.NewGuid(), SupportCategory.Damaged, "Second pack opened", 11), default))!.Value;
        var ticket = (await service.GetAsync(1, id, "staff", true, default))!;
        Assert.Equal(2, ticket.Items.Count);
        foreach (var action in new[] { SupportAction.AffectedItem, SupportAction.RefundReview })
        {
            Assert.True(await service.ChangeAsync(1, id, "staff", true,
                new(Guid.NewGuid(), ticket.Version, action, "Damaged seal", OrderItemId: issue.Id, Quantity: 1), default));
            db.ChangeTracker.Clear();
            ticket = (await service.GetAsync(1, id, "staff", true, default))!;
            var recorded = Assert.Single(ticket.Conversation, p => p.Action == action);
            Assert.Equal(issue.Id, recorded.OrderItemId);
            Assert.Equal("Damaged seal", recorded.Body);
            Assert.Equal(1m, recorded.Quantity);
        }
        Assert.Empty(db.RazorpayRefundIntents);
        Assert.Empty(db.RazorpayRefunds);
        Assert.Empty(db.InventoryTransactions);
        Assert.Equal(5m, (await db.Products.AsNoTracking().SingleAsync(p => p.Id == 2)).Quantity);
    }

    [DisposablePostgresFact]
    public async Task FieldbookSupportTransitions()
    {
        await using var db = await FieldbookDatabase("support");
        var service = new SupportService(db, Options.Create(new SupportSettings()), TimeProvider.System);
        var enquiry = new CreateSupport(Guid.NewGuid(), SupportCategory.General, "   ", null, "guest@fixture.invalid");
        var validation = await Assert.ThrowsAsync<ArgumentException>(() => service.CreateAsync(1, null, enquiry, default));
        Assert.False(string.IsNullOrWhiteSpace(validation.Message));
        var lead = enquiry with { Category = SupportCategory.Bulk, Description = "Fictional requirement",
            Bulk = new("Fixture buyer", "Demo", "9876543210", "20 packs", "Gurugram") };
        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateAsync(1, null,
            lead with { Bulk = lead.Bulk! with { Quantities = "" } }, default));
        Assert.Empty(db.SupportTickets);
        var id = (await service.CreateAsync(1, null, lead, default))!.Value;
        Assert.Equal(id, await service.CreateAsync(1, null, lead, default));
        var other = await service.CreateAsync(1, null, lead with { RequestId = Guid.NewGuid(),
            Bulk = lead.Bulk! with { Quantities = "50 packs" } }, default);
        Assert.NotNull(other);
        Assert.NotEqual(id, other);
        async Task<SupportDetail> Change(long ticket, ChangeSupport action)
        {
            Assert.True(await service.ChangeAsync(1, ticket, "staff", true, action, default));
            db.ChangeTracker.Clear();
            return (await service.GetAsync(1, ticket, "staff", true, default))!;
        }
        var initial = (await service.GetAsync(1, id, "staff", true, default))!;
        var assigned = await Change(id, new(Guid.NewGuid(), initial.Version, SupportAction.Assign, null, "staff"));
        Assert.Equal("staff", assigned.AssignedToId);
        var active = await Change(id, new(Guid.NewGuid(), assigned.Version, SupportAction.Reply, "Reviewing this enquiry"));
        Assert.Equal(SupportStatus.InProgress, active.Ticket.Status);
        Assert.Equal(2, await db.SupportTickets.CountAsync());
        var resolved = await Change(id, new(Guid.NewGuid(), active.Version, SupportAction.Resolve, "Request fulfilled"));
        Assert.Equal(SupportStatus.Closed, (await Change(id, new(Guid.NewGuid(), resolved.Version, SupportAction.Close, "Completed"))).Ticket.Status);

        var question = new CreateSupport(Guid.NewGuid(), SupportCategory.Payment, "Fictional payment question", 10);
        var payment = (await service.CreateAsync(1, "buyer", question, default))!.Value;
        Assert.Null(await service.GetAsync(1, payment, "neighbor", false, default));
        var complaint = question with { RequestId = Guid.NewGuid(), Category = SupportCategory.Quality, OrderId = 11, Description = "Spoilage concern" };
        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateAsync(1, "buyer", complaint with { Description = "" }, default));
        var quality = (await service.CreateAsync(1, "buyer", complaint, default))!.Value;
        var review = (await service.GetAsync(1, quality, "staff", true, default))!;
        Assert.Equal(SupportCategory.Quality, review.Ticket.Category);
        Assert.Equal(11, review.Ticket.OrderId);
        Assert.Equal("Spoilage concern", Assert.Single(review.Conversation).Body);
        var previous = (await service.GetAsync(1, payment, "buyer", false, default))!;
        Assert.Equal(10, previous.Ticket.OrderId);
        Assert.Equal(question.Description, Assert.Single(previous.Conversation).Body);
        var reviewed = await Change(quality, new(Guid.NewGuid(), review.Version, SupportAction.Resolve, "Quality review complete"));
        await Change(quality, new(Guid.NewGuid(), reviewed.Version, SupportAction.Close, "Completed"));
        var closed = (await service.GetAsync(1, quality, "buyer", false, default))!;
        Assert.Equal(SupportStatus.Closed, closed.Ticket.Status);
        Assert.Contains(closed.Conversation, item => item.Body == "Quality review complete");
    }

    [DisposablePostgresFact]
    public Task CriticalWritesAreAuthorizedAndPaymentsReconcile() => ExerciseHost(Scenario.CriticalWrites);

    [DisposablePostgresFact(requiresBrowser: true)]
    public Task FieldbookBrowserFulfillment() => ExerciseHost(Scenario.Fulfillment);

    [DisposablePostgresFact]
    public Task FieldbookDocumentAccess() => ExerciseHost(Scenario.Documents);

    [DisposablePostgresFact]
    public Task FieldbookSupportPrivacy() => ExerciseHost(Scenario.Support);

    [DisposablePostgresFact(requiresBrowser: true)]
    public Task FieldbookRegistrationToDelivery() => ExerciseHost(Scenario.Journey);

    private sealed class VerificationSink : IEmailSender
    {
        internal TaskCompletionSource<string> Code { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task SendAsync(string email, string subject, string html) => throw new NotSupportedException();
        public Task SendAsync(string email, TransactionalMessage message, CancellationToken ct)
        {
            Assert.Equal("journey@example.invalid", email);
            var code = System.Text.RegularExpressions.Regex.Match(message.Text, @"\b\d{6}\b").Value;
            Assert.NotEmpty(code);
            Code.SetResult(code);
            return Task.CompletedTask;
        }
    }

    private sealed class CapturedCheckout : HttpMessageHandler
    {
        private long amount;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("fixture.invalid", request.RequestUri!.Host);
            var path = request.RequestUri.AbsolutePath;
            const string order = "order_fixture9";
            var payment = new { id = "pay_fixture9", order_id = order, amount, currency = "INR", status = "captured", captured = true };
            static HttpResponseMessage Ok(object data) => new(HttpStatusCode.OK) { Content = JsonContent.Create(data) };
            if (request.Method == HttpMethod.Post && path == "/v1/orders")
            {
                Assert.Equal(0L, amount);
                var payload = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
                amount = payload.GetProperty("amount").GetInt64();
                Assert.Equal(9000L, amount);
                return Ok(new { id = order, amount, currency = "INR", receipt = payload.GetProperty("receipt").GetString() });
            }
            Assert.Equal(HttpMethod.Get, request.Method);
            return path switch
            {
                "/v1/orders/order_fixture9" => Ok(new { id = order, amount, amount_paid = amount, currency = "INR", status = "paid", attempts = 1 }),
                "/v1/orders/order_fixture9/payments" => Ok(new { count = 1, items = new[] { payment } }),
                "/v1/payments/pay_fixture9" => Ok(payment),
                "/v1/orders" or "/v1/disputes" or "/v1/payments/pay_fixture9/refunds" => Ok(new { count = 0, items = Array.Empty<object>() }),
                _ => throw new InvalidOperationException("Unexpected fixture gateway request")
            };
        }
    }

    private enum Scenario { Journey, CriticalWrites, Fulfillment, Documents, Support }

    private static async Task ExerciseHost(Scenario scenario)
    {
        var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(DatabaseVariable));
        Assert.Equal("127.0.0.1", connection.Host);
        Assert.NotEqual(5432, connection.Port);
        Assert.Equal("smartsofto_critical_writes_test", connection.Database);
        var journey = scenario == Scenario.Journey;
        var password = "Test!" + Guid.NewGuid().ToString("N") + "9";
        var sink = new VerificationSink();
        if (scenario != Scenario.CriticalWrites) connection.Database += "_fieldbook_" + scenario.ToString().ToLowerInvariant();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(connection.ConnectionString).Options;
        await using (var db = new ApplicationDbContext(options))
        {
            Assert.True(await db.Database.EnsureCreatedAsync(), "Use a fresh disposable database.");
            await SeedAsync(db);
            if (journey)
            {
                var staffUser = await db.Users.SingleAsync(x => x.Id == "staff");
                staffUser.NormalizedUserName = "STAFF";
                staffUser.SecurityStamp = Guid.NewGuid().ToString();
                staffUser.PasswordHash = new PasswordHasher<ApplicationUser>().HashPassword(staffUser, password);
                db.Products.Add(new Product { Id = 2, TenantId = 1, Name = "Paneer", SKU = "OTHER", Quantity = 5,
                    Price = 50, PackLabel = "125 g", StorefrontProductGroupId = 1, IsOnlineApproved = true, CreatedAt = DateTime.UtcNow });
                db.StorefrontCoupons.Add(new StorefrontCoupon { TenantId = 1, Code = "SAVE", Kind = CouponKind.FixedAmount, Value = 10, IsActive = true });
                await db.Database.ExecuteSqlRawAsync("""SELECT setval(pg_get_serial_sequence('"Clients"', 'Id'), 2)""");
            }
            if (journey || scenario == Scenario.Fulfillment)
            {
                (await db.Products.SingleAsync(x => x.Id == 1)).PackLabel = "250 g";
                (await db.Orders.SingleAsync(o => o.Id == 10)).OrderDate = DateTime.UtcNow.Date.AddDays(-3);
                await db.SaveChangesAsync();
            }
        }

        var settings = new JwtSettings
        {
            SecretKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
            Issuer = "critical-write-tests", Audience = "critical-write-tests", ExpirationInHours = 1
        };
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllers().AddApplicationPart(typeof(OrdersController).Assembly);
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(jwt =>
        {
            jwt.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = settings.Issuer,
                ValidAudience = settings.Audience,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(settings.SecretKey)),
                ValidateIssuerSigningKey = true
            };
        });
        builder.Services.AddAuthorization();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddDbContext<ApplicationDbContext>(db => db.UseNpgsql(connection.ConnectionString));
        var phoneKeys = new DeliveryPhoneKeyRing("test", new Dictionary<string, byte[]> { ["test"] = RandomNumberGenerator.GetBytes(32) });
        builder.Services.AddSingleton<Func<DeliveryPhoneKeyRing>>(() => phoneKeys);
        builder.Services.AddScoped<ICurrentTenantService, CurrentTenantService>();
        builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
        builder.Services.AddScoped<IInventoryService, InventoryService>();
        builder.Services.AddScoped<IProductService, ProductService>();
        builder.Services.AddScoped<ProductImageGallery>();
        builder.Services.AddSingleton<ProductMediaStorage>();
        builder.Services.AddScoped<IOrderPricingService, OrderPricingService>();
        builder.Services.AddScoped<IClientAccountService, ClientAccountService>();
        builder.Services.AddScoped<IClientService, ClientService>();
        builder.Services.AddScoped<IOrderService, OrderService>();
        builder.Services.AddScoped<OrderService>();
        builder.Services.AddScoped<RazorpayCheckoutService>();
        if (journey)
        {
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            builder.Services.AddIdentityCore<ApplicationUser>().AddRoles<IdentityRole>().AddSignInManager()
                .AddEntityFrameworkStores<ApplicationDbContext>().AddDefaultTokenProviders();
            builder.Services.AddSingleton(Options.Create(settings));
            builder.Services.AddScoped<JwtService>();
            builder.Services.AddSingleton<PasswordRecovery>();
            builder.Services.AddScoped<CustomerContactVerification>();
            builder.Services.AddSingleton<IEmailSender>(sink);
            builder.Services.AddScoped<ISmsSender, UnavailableSmsSender>();
            builder.Services.Configure<ContactVerificationSettings>(o =>
            {
                o.RequireEmail = true;
                o.HashKeyBase64 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            });
            builder.Services.AddRateLimiter(PasswordRecovery.ConfigureRateLimits);
            builder.Services.AddRateLimiter(options => options.AddPolicy<string, LegacyLoginRateLimitPolicy>(LegacyLoginRateLimitPolicy.Name));
            builder.Services.AddRateLimiter(DeliveryPinRateLimitPolicy.Configure);
            builder.Services.AddRateLimiter(ContactVerificationRateLimits.Configure);
            builder.Services.AddScoped(s => new StorefrontPromotions(s.GetRequiredService<ApplicationDbContext>(), new PromotionSettings(), TimeProvider.System, false));
            builder.Services.AddSingleton(new HttpClient(new CapturedCheckout()) { BaseAddress = new Uri("https://fixture.invalid/v1/") });
        }
        else builder.Services.AddSingleton(new HttpClient());
        builder.Services.Configure<RazorpaySettings>(o =>
        {
            o.KeyId = "rzp_test_fixture";
            o.KeySecret = o.WebhookSecret = "fixture";
        });
        builder.Services.AddScoped<ISaleService, SaleService>();
        builder.Services.AddScoped<IAdminService, AdminService>();
        builder.Services.AddScoped<IInvoicePdfService, InvoicePdfService>();
        builder.Services.AddScoped<IInvoiceService, InvoiceService>();
        builder.Services.Configure<ContactVerificationSettings>(_ => { });
        builder.Services.AddScoped<ContactVerificationPolicy>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddScoped<SupportService>();
        builder.Services.AddSingleton(Options.Create(new SupportSettings { BulkInbox = "bulk@fixture.invalid" }));
        builder.Services.AddRateLimiter(o => o.AddPolicy<string, SupportRateLimit>(SupportRateLimit.Name));
        await using var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseRateLimiter();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();

        var jwtService = new JwtService(Options.Create(settings));
        using var buyer = SignedIn(User("buyer", 1), "User");
        using var neighbor = SignedIn(User("neighbor", 1), "User");
        using var staff = SignedIn(User("staff", 1), "Admin");
        using var foreignStaff = SignedIn(User("other-staff", 2), "Admin");
        using var guest = new HttpClient { BaseAddress = new Uri(Assert.Single(app.Urls)) };

        if (scenario == Scenario.Support)
        {
            const string minePath = "/api/support/tickets";
            const string adminPath = "/api/support/admin/tickets";
            var report = new CreateSupport(Guid.NewGuid(), SupportCategory.Quality, "Fixture seal damaged", 11);
            using var response = await buyer.PostAsJsonAsync(minePath, report);
            response.EnsureSuccessStatusCode();
            var number = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
            await Send(buyer, HttpMethod.Post, minePath, report, HttpStatusCode.OK);
            var own = Assert.Single((await buyer.GetFromJsonAsync<SupportQueue>(minePath))!.Rows);
            Assert.Equal(number, own.Id);
            Assert.Empty((await neighbor.GetFromJsonAsync<SupportQueue>(minePath))!.Rows);
            Assert.Equal(HttpStatusCode.NotFound, (await neighbor.GetAsync($"{minePath}/{number}")).StatusCode);
            var admin = $"{adminPath}/{number}";
            var detail = (await staff.GetFromJsonAsync<SupportDetail>(admin))!;
            Assert.Equal(11, detail.Ticket.OrderId);
            Assert.Equal(1, detail.ClientId);
            Assert.Equal(number, Assert.Single((await staff.GetFromJsonAsync<SupportQueue>(adminPath))!.Rows).Id);
            var marker = Guid.NewGuid().ToString("N");
            var version = detail.Version;
            Task Post(HttpClient user, SupportAction action, string? body, string? assignee = null) =>
                Send(user, HttpMethod.Post, (user == staff ? admin : $"{minePath}/{number}") + "/actions",
                    new ChangeSupport(Guid.NewGuid(), version++, action, body, assignee), HttpStatusCode.NoContent);
            await Post(staff, SupportAction.InternalNote, marker);
            await Post(staff, SupportAction.Assign, null, "staff");
            await Post(staff, SupportAction.Reply, "Please describe");
            await Post(buyer, SupportAction.Reply, "Outer seal");
            await Post(staff, SupportAction.Resolve, "Review finished");
            Assert.Contains(marker, await staff.GetStringAsync(admin));
            var publicThread = await buyer.GetStringAsync($"{minePath}/{number}");
            Assert.DoesNotContain(marker, publicThread);
            var visible = JsonSerializer.Deserialize<SupportDetail>(publicThread, JsonSerializerOptions.Web)!;
            Assert.Equal(SupportStatus.Resolved, visible.Ticket.Status);
            Assert.Equal(new[] { report.Description, "Please describe", "Outer seal", "Review finished" },
                visible.Conversation.Select(p => p.Body));
            return;
        }
        if (scenario is Scenario.Journey or Scenario.Fulfillment or Scenario.Documents)
        {
            var id = journey ? 0 : await Send(staff, HttpMethod.Post, "/api/Orders", new MultiOrderRequest
            {
                ClientId = 1, Items = [new() { ProductId = 1, Quantity = 1 }],
                PaymentAmount = 100, PaymentMethod = PaymentMethod.Cash,
                ShippingAddress = new AddressRequest { Line1 = "Test street", City = "Test city", State = "Haryana", Pincode = "122001" }
            }, HttpStatusCode.Created);
            if (scenario == Scenario.Documents)
            {
                var path = $"/api/Orders/{id}";
                var view = (await buyer.GetFromJsonAsync<OrderViewModel>(path))!;
                var payment = Assert.Single(view.Payments);
                Assert.True(payment.IsReceipt);
                Assert.NotEqual(view.DownloadableInvoiceId, payment.InvoiceId);
                var invoiceRoute = path + "/invoice/pdf";
                var paymentRoute = invoiceRoute + $"?receiptId={payment.InvoiceId}";
                await using var check = new ApplicationDbContext(options);
                var before = await check.Invoices.AsNoTracking().SingleAsync(i => i.Id == view.DownloadableInvoiceId);
                Assert.False(string.IsNullOrWhiteSpace(before.InvoiceNumber));
                Assert.Equal(100m, before.Amount);
                Assert.Equal(before.Amount, (await check.Invoices.SingleAsync(i => i.Id == payment.InvoiceId)).Amount);
                foreach (var route in new[] { invoiceRoute, paymentRoute, invoiceRoute })
                {
                    using var file = await buyer.GetAsync(route);
                    Assert.Equal(HttpStatusCode.OK, file.StatusCode);
                    Assert.Contains(route == paymentRoute ? "Receipt" : "Invoice", file.Content.Headers.ContentDisposition!.FileName);
                    Assert.True((await file.Content.ReadAsByteArrayAsync()).AsSpan().StartsWith("%PDF"u8));
                    Assert.Equal(HttpStatusCode.NotFound, (await neighbor.GetAsync(route)).StatusCode);
                    Assert.Equal(HttpStatusCode.NotFound, (await foreignStaff.GetAsync(route)).StatusCode);
                    Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync(route)).StatusCode);
                }
                var after = await check.Invoices.AsNoTracking().SingleAsync(i => i.IsBillingDocument && i.OrderId == id);
                Assert.Equal((before.Id, before.InvoiceNumber, before.Amount), (after.Id, after.InvoiceNumber, after.Amount));
                var link = await check.InvoicePaymentAllocations.SingleAsync();
                Assert.Equal(payment.InvoiceId, link.SourcePaymentInvoiceId);
                Assert.Equal(after.Id, link.TargetInvoiceId);
                return;
            }
            var script = Environment.GetEnvironmentVariable("FIELDBOOK_BROWSER");
            Assert.True(File.Exists(script), "Use the local fieldbook runner");
            var start = new System.Diagnostics.ProcessStartInfo("node")
            {
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
                RedirectStandardError = true, CreateNoWindow = true
            };
            start.ArgumentList.Add(script!);
            start.Environment.Clear();
            foreach (var name in new[] { "SystemRoot", "WINDIR", "PATH", "TEMP", "TMP", "USERPROFILE", "LOCALAPPDATA", "ProgramFiles", "ProgramFiles(x86)" })
                start.Environment[name] = Environment.GetEnvironmentVariable(name);
            using var child = System.Diagnostics.Process.Start(start)!;
            var output = child.StandardOutput.ReadToEndAsync();
            var errors = child.StandardError.ReadToEndAsync();
            await child.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new
            {
                id, api = Assert.Single(app.Urls), journey, password = journey ? password : null,
                buyer = journey ? null : buyer.DefaultRequestHeaders.Authorization!.Parameter,
                staff = journey ? null : staff.DefaultRequestHeaders.Authorization!.Parameter
            }));
            try
            {
                if (journey && await Task.WhenAny(sink.Code.Task, child.WaitForExitAsync(), Task.Delay(TimeSpan.FromMinutes(3))) == sink.Code.Task)
                    await child.StandardInput.WriteLineAsync(await sink.Code.Task);
                child.StandardInput.Close();
                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(5));
            }
            finally { if (!child.HasExited) child.Kill(true); }
            await errors;
            Assert.True(child.ExitCode == 0, $"Browser exit {child.ExitCode}: {await output}");
            await using var read = new ApplicationDbContext(options);
            if (journey)
            {
                Assert.True((await read.Users.SingleAsync(x => x.Email == "journey@example.invalid")).EmailConfirmed);
                id = await read.Orders.Where(x => x.Id != 10 && x.Id != 11).Select(x => x.Id).SingleAsync();
            }
            var order = await read.Orders.SingleAsync(x => x.Id == id);
            Assert.Equal(OrderStatus.Delivered, order.Status);
            Assert.Equal("LOCAL-HANDOFF", order.DeliveryBookingReference);
            Assert.NotNull(order.DeliveryBookedAtUtc);
            var events = await read.OrderStatusChanges.Where(x => x.OrderId == id).OrderBy(x => x.Id).ToListAsync();
            Assert.Equal(new[] { OrderStatus.Preparing, OrderStatus.OutForDelivery, OrderStatus.Delivered }, events.Select(x => x.NewStatus));
            var refreshed = (await staff.GetFromJsonAsync<OrderViewModel>($"/api/Orders/{id}"))!;
            Assert.Equal(events.Last().ChangedAtUtc, Assert.Single(refreshed.StatusHistory!, x => x.NewStatus == OrderStatus.Delivered).ChangedAtUtc);
            Assert.Equal(19m, (await read.Products.SingleAsync(x => x.Id == 1)).Quantity);
            Assert.Single(read.InventoryTransactions);
            Assert.Equal(journey ? 90m : 100m, order.AmountPaid);
            Assert.Equal(2, await read.Invoices.CountAsync(x => x.OrderId == id));
            Assert.Single(read.InvoicePaymentAllocations);
            return;
        }

        const string mine = "/api/checkout/razorpay/recovery";
        const string exceptions = "/api/admin/payment-exceptions";
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync(mine)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await buyer.GetAsync(exceptions)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await buyer.GetAsync(mine)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync(exceptions)).StatusCode);
        await Reject(buyer, HttpMethod.Post, $"{exceptions}/{Guid.NewGuid()}/retry", new { }, HttpStatusCode.Forbidden);
        await Reject(buyer, HttpMethod.Post, $"{mine}/{Guid.NewGuid()}/financialReview", new { }, HttpStatusCode.BadRequest);
        await Reject(buyer, HttpMethod.Post, $"{mine}/{Guid.NewGuid()}/check", new { }, HttpStatusCode.NotFound);
        using var forged = new HttpRequestMessage(HttpMethod.Post, "/api/checkout/razorpay/orders")
        {
            Content = JsonContent.Create(new { items = new[] { new { productId = 1, quantity = 1 } },
                shippingAddressId = 1, discount = 100, paidAmount = 1 })
        };
        forged.Headers.Add("Idempotency-Key", "forged");
        var invalid = await buyer.SendAsync(forged);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Contains("discount", await invalid.Content.ReadAsStringAsync());

        const string addresses = "/api/Clients/addresses";
        var address = new ClientAddressDto { Phone = "+91 98765-43210", AddressLine1 = "Test", City = "Test", State = "Haryana", PostalCode = "122001" };
        await Reject(guest, HttpMethod.Post, addresses, address, HttpStatusCode.Unauthorized);
        await Reject(buyer, HttpMethod.Post, addresses, new ClientAddressDto { Phone = "1234567890" }, HttpStatusCode.BadRequest);
        using var savedAddress = await buyer.PostAsJsonAsync(addresses, address);
        Assert.Equal(HttpStatusCode.OK, savedAddress.StatusCode);
        var saved = (await savedAddress.Content.ReadFromJsonAsync<ClientAddressDto>())!;
        Assert.Equal("9876543210", saved.Phone);
        await using (var state = new ApplicationDbContext(options))
        {
            var persisted = await state.ClientAddresses.AsNoTracking().SingleAsync(a => a.Id == saved.Id);
            Assert.Empty(persisted.Phone);
            Assert.NotNull(persisted.PhoneCiphertext);
        }
        var addressRoute = $"{addresses}/{saved.Id}";
        await Reject(neighbor, HttpMethod.Put, addressRoute, address, HttpStatusCode.NotFound);
        await Reject(foreignStaff, HttpMethod.Put, addressRoute, address, HttpStatusCode.NotFound);

        await Reject(guest, HttpMethod.Put, "/api/Orders/10/status", OrderStatus.Delivered, HttpStatusCode.Unauthorized);
        await Reject(buyer, HttpMethod.Put, "/api/Orders/10", new { notes = "test" }, HttpStatusCode.Forbidden);
        await Reject(neighbor, HttpMethod.Put, "/api/Orders/10/status", OrderStatus.Cancelled, HttpStatusCode.Forbidden);
        await Reject(foreignStaff, HttpMethod.Put, "/api/Orders/10", new { notes = "test" }, HttpStatusCode.NotFound);
        await Reject(foreignStaff, HttpMethod.Put, "/api/Orders/10/status", OrderStatus.Cancelled, HttpStatusCode.NotFound);
        await Reject(staff, HttpMethod.Put, "/api/Orders/10", new { notes = "test", amountPaid = 5 }, HttpStatusCode.BadRequest);
        await Reject(staff, HttpMethod.Put, "/api/Orders/10", new { notes = "test", shippingCity = "test" }, HttpStatusCode.BadRequest);
        await Reject(staff, HttpMethod.Put, "/api/Orders/10/status", 99, HttpStatusCode.BadRequest);
        await Reject(staff, HttpMethod.Put, "/api/admin/orders/11/status", OrderStatus.Pending, HttpStatusCode.BadRequest);

        const string refunds = "/api/admin/orders/10/refunds";
        var refundRequest = new RequestOrderRefund(Guid.NewGuid(), 5m, "Test refund");
        var refundRecheck = $"{refunds}/{refundRequest.RequestId}/recheck";
        await Reject(guest, HttpMethod.Post, refunds, refundRequest, HttpStatusCode.Unauthorized);
        using var unauthorizedRefundList = await buyer.GetAsync(refunds);
        Assert.Equal(HttpStatusCode.Forbidden, unauthorizedRefundList.StatusCode);
        await Reject(buyer, HttpMethod.Post, refunds, refundRequest, HttpStatusCode.Forbidden);
        await Reject(buyer, HttpMethod.Put, refundRecheck, new { }, HttpStatusCode.Forbidden);
        using var foreignRefundList = await foreignStaff.GetAsync(refunds);
        Assert.Equal(HttpStatusCode.NotFound, foreignRefundList.StatusCode);
        await Reject(foreignStaff, HttpMethod.Post, refunds, refundRequest, HttpStatusCode.NotFound);
        await Reject(foreignStaff, HttpMethod.Put, refundRecheck, new { }, HttpStatusCode.NotFound);
        await Reject(staff, HttpMethod.Post, refunds, refundRequest with { Reason = "" }, HttpStatusCode.BadRequest);
        var refundView = await staff.GetFromJsonAsync<OrderRefundView>(refunds);
        Assert.False(refundView!.SubmissionEnabled);
        Assert.False(refundView.CanRequest);

        await Reject(buyer, HttpMethod.Put, "/api/Sales/10", new { notes = "test" }, HttpStatusCode.Forbidden);
        await Reject(foreignStaff, HttpMethod.Put, "/api/Sales/10", new { notes = "test" }, HttpStatusCode.NotFound);
        await Reject(staff, HttpMethod.Put, "/api/Sales/10", new { notes = "test", tenantId = 2 }, HttpStatusCode.BadRequest);
        await Reject(staff, HttpMethod.Put, "/api/Sales/10", new { notes = "test", totalAmount = 20 }, HttpStatusCode.BadRequest);
        await Send(staff, HttpMethod.Put, "/api/Sales/10", new { notes = "Reviewed" }, HttpStatusCode.NoContent);
        await Send(staff, HttpMethod.Put, "/api/Orders/10", new { notes = "Reviewed" }, HttpStatusCode.NoContent);

        var checkout = new MultiOrderRequest
        {
            ClientId = 1, ProductId = 1, Quantity = 1,
            ShippingAddress = new AddressRequest { Line1 = "Test street", City = "Test city", State = "Haryana", Pincode = "122001" }
        };
        checkout.ShippingAddress.Phone = "1234567890";
        await Reject(buyer, HttpMethod.Post, "/api/Orders", checkout, HttpStatusCode.Forbidden);
        checkout.ShippingAddress.Phone = null;
        checkout.PaymentAmount = 25;
        await Reject(buyer, HttpMethod.Post, "/api/Orders", checkout, HttpStatusCode.Forbidden);
        checkout.ProductId = null;
        checkout.Items = [new() { ProductId = 1, Quantity = 1 }];
        await Reject(buyer, HttpMethod.Post, "/api/Orders", checkout, HttpStatusCode.Forbidden);
        checkout.PaymentAmount = null;
        checkout.ApplyCreditAmount = 10;
        await Reject(buyer, HttpMethod.Post, "/api/Orders", checkout, HttpStatusCode.Forbidden);
        checkout.ApplyCreditAmount = null;
        checkout.PaymentMethod = PaymentMethod.UPI;
        await Reject(buyer, HttpMethod.Post, "/api/Orders", checkout, HttpStatusCode.Forbidden);
        checkout.PaymentMethod = PaymentMethod.Cash;
        await Reject(neighbor, HttpMethod.Post, "/api/Orders", checkout, HttpStatusCode.Forbidden);
        await Reject(buyer, HttpMethod.Post, "/api/Orders", checkout, HttpStatusCode.Forbidden);
        await Reject(guest, HttpMethod.Post, "/api/Orders", checkout, HttpStatusCode.Unauthorized);
        var unpaidId = await Send(staff, HttpMethod.Post, "/api/Orders", checkout, HttpStatusCode.Created);

        checkout.PaymentAmount = 25;
        var paidId = await Send(staff, HttpMethod.Post, "/api/Orders", checkout, HttpStatusCode.Created);
        var balancePayment = new { orderId = paidId, amount = 75, paymentMethod = PaymentMethod.UPI };
        await Reject(buyer, HttpMethod.Post, "/api/admin/invoices", balancePayment, HttpStatusCode.Forbidden);
        var beforePayment = await SnapshotAsync(options);
        await Send(staff, HttpMethod.Post, "/api/admin/invoices", balancePayment, HttpStatusCode.BadRequest, operationKey: "");
        Assert.Equal(beforePayment, await SnapshotAsync(options));
        var paymentKey = Guid.NewGuid().ToString();
        await Send(staff, HttpMethod.Post, "/api/admin/invoices", balancePayment, HttpStatusCode.Created, paymentKey);
        var afterPayment = await SnapshotAsync(options);
        await Send(staff, HttpMethod.Post, "/api/admin/invoices", balancePayment, HttpStatusCode.Conflict, paymentKey);
        await Send(staff, HttpMethod.Post, "/api/admin/invoices",
            new { orderId = paidId, amount = 1, paymentMethod = PaymentMethod.Cash }, HttpStatusCode.Conflict, paymentKey);
        Assert.Equal(afterPayment, await SnapshotAsync(options));
        await Send(staff, HttpMethod.Post, "/api/admin/clients/2/advance-payments",
            new { amount = 30, paymentMethod = PaymentMethod.UPI }, HttpStatusCode.OK);

        await using (var db = new ApplicationDbContext(options))
        {
            var unpaid = await db.Orders.SingleAsync(x => x.Id == unpaidId);
            Assert.Equal(0m, unpaid.AmountPaid);
            Assert.Equal(InvoiceStatus.Unpaid, unpaid.InvoiceStatus);
            Assert.Single(await db.Invoices.Where(x => x.OrderId == unpaidId).ToListAsync());
            var paid = await db.Orders.SingleAsync(x => x.Id == paidId);
            Assert.Equal(100m, paid.AmountPaid);
            Assert.Equal(InvoiceStatus.Paid, paid.InvoiceStatus);
            Assert.Equal(new[] { PaymentMethod.Cash, PaymentMethod.UPI }, await db.Invoices
                .Where(x => x.OrderId == paidId && x.Status == InvoiceStatus.Paid)
                .OrderBy(x => x.Id).Select(x => x.PaymentMethod).ToArrayAsync());
            Assert.Equal(100m, await db.InvoicePaymentAllocations.Where(x => x.TargetInvoice!.OrderId == paidId).SumAsync(x => x.Amount));
            Assert.Equal(30m, await db.ClientAccountTransactions.Where(x => x.ClientId == 2).SumAsync(x => x.Amount));
            Assert.Equal("Reviewed", (await db.Sales.FindAsync(10))!.Notes);
            Assert.Equal("Reviewed", (await db.Orders.FindAsync(10))!.Notes);
        }

        var fulfillment = $"/api/admin/orders/{paidId}/status";
        var booking = $"/api/admin/orders/{paidId}/delivery-booking";
        var bookingRequest = new { reference = "PORTER-TEST-1" };
        await Reject(buyer, HttpMethod.Put, fulfillment, OrderStatus.Preparing, HttpStatusCode.Forbidden);
        await Reject(foreignStaff, HttpMethod.Put, fulfillment, OrderStatus.Preparing, HttpStatusCode.NotFound);
        await Reject(staff, HttpMethod.Put, fulfillment, OrderStatus.Delivered, HttpStatusCode.BadRequest);
        await Reject(buyer, HttpMethod.Put, booking, bookingRequest, HttpStatusCode.Forbidden);
        await Reject(foreignStaff, HttpMethod.Put, booking, bookingRequest, HttpStatusCode.NotFound);
        using var accepted = await staff.PutAsJsonAsync(booking, bookingRequest);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        using var duplicate = await staff.PutAsJsonAsync(booking, bookingRequest);
        Assert.Equal(await accepted.Content.ReadAsStringAsync(), await duplicate.Content.ReadAsStringAsync());
        await Reject(staff, HttpMethod.Put, booking, new { reference = "PORTER-OTHER" }, HttpStatusCode.BadRequest);
        await Send(staff, HttpMethod.Put, fulfillment, OrderStatus.Preparing, HttpStatusCode.OK);
        await Send(staff, HttpMethod.Put, fulfillment, OrderStatus.Preparing, HttpStatusCode.OK);
        const string packing = "/api/admin/orders/packing";
        Assert.Equal(HttpStatusCode.Forbidden, (await buyer.GetAsync(packing)).StatusCode);
        var sheet = await staff.GetFromJsonAsync<JsonElement>(packing);
        Assert.Contains(sheet.GetProperty("lines").EnumerateArray(), l => l.GetProperty("id").GetInt32() == paidId);
        Assert.DoesNotContain("phone", sheet.ToString(), StringComparison.OrdinalIgnoreCase);
        await Reject(staff, HttpMethod.Put, fulfillment, OrderStatus.OutForDelivery, HttpStatusCode.BadRequest);
        var handoverPath = $"/api/admin/orders/{paidId}/handover";
        var dispatch = new HandoverRequest(Guid.NewGuid(), "Self");
        await Reject(buyer, HttpMethod.Put, handoverPath, dispatch, HttpStatusCode.Forbidden);
        await Send(staff, HttpMethod.Put, handoverPath, dispatch, HttpStatusCode.OK);
        await Send(staff, HttpMethod.Put, handoverPath, dispatch, HttpStatusCode.OK);
        var eventsPath = $"/api/admin/orders/{paidId}/operations";
        var issue = new RecordOperation(Guid.NewGuid(), 0, OperationType.DeliveryIssue, "Retry arranged",
            DeliveryIssue.Unavailable, DeliveryNext.Reschedule, "Reached customer", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddHours(2));
        await Send(buyer, HttpMethod.Post, eventsPath, issue, HttpStatusCode.Forbidden);
        await Send(foreignStaff, HttpMethod.Post, eventsPath, issue, HttpStatusCode.NotFound);
        await Send(staff, HttpMethod.Post, eventsPath, issue with { RescheduledFor = null }, HttpStatusCode.BadRequest);
        await Send(staff, HttpMethod.Post, eventsPath, issue, HttpStatusCode.NoContent);
        await Send(staff, HttpMethod.Post, eventsPath, issue, HttpStatusCode.BadRequest);
        await Reject(staff, HttpMethod.Put, fulfillment, OrderStatus.Delivered, HttpStatusCode.BadRequest);
        var log = await staff.GetFromJsonAsync<JsonElement>(eventsPath);
        var entry = Assert.Single(log.GetProperty("history").EnumerateArray());
        var resume = new RecordOperation(Guid.NewGuid(), entry.GetProperty("id").GetInt64(), OperationType.ResumeDelivery, "Contact confirmed");
        await Send(staff, HttpMethod.Post, eventsPath, resume, HttpStatusCode.NoContent);
        await Send(staff, HttpMethod.Put, fulfillment, OrderStatus.Delivered, HttpStatusCode.OK);
        using var staffOrder = await staff.GetFromJsonAsync<JsonDocument>($"/api/Orders/{paidId}");
        Assert.NotNull(staffOrder);
        Assert.Equal(3, staffOrder.RootElement.GetProperty("statusHistory").GetArrayLength());
        Assert.Equal("PORTER-TEST-1", staffOrder.RootElement.GetProperty("deliveryBooking").GetProperty("reference").GetString());
        var cancellation = $"/api/Orders/{unpaidId}/cancellation";
        var customerRequest = new RequestCancellation(Guid.NewGuid(), CancellationReason.ChangedMind);
        await Reject(guest, HttpMethod.Post, cancellation, customerRequest, HttpStatusCode.Unauthorized);
        await Reject(neighbor, HttpMethod.Post, cancellation, customerRequest, HttpStatusCode.NotFound);
        await Reject(foreignStaff, HttpMethod.Post, $"/api/admin/orders/{unpaidId}/cancellation", customerRequest, HttpStatusCode.NotFound);
        await Task.WhenAll(
            Send(buyer, HttpMethod.Post, cancellation, customerRequest, HttpStatusCode.OK),
            Send(buyer, HttpMethod.Post, cancellation, customerRequest, HttpStatusCode.OK));
        var customerView = await buyer.GetFromJsonAsync<OrderCancellationView>(cancellation);
        // Staff-created unpaid orders retain their existing manual review requirement.
        Assert.Equal(CancellationState.Requested, Assert.Single(customerView!.History).State);
        await Send(staff, HttpMethod.Put, $"/api/admin/orders/{unpaidId}/cancellation/{customerRequest.RequestId}",
            new DecideCancellation(CancellationDecision.Approve), HttpStatusCode.OK);
        customerView = await buyer.GetFromJsonAsync<OrderCancellationView>(cancellation);
        Assert.Equal(CancellationState.Completed, Assert.Single(customerView!.History).State);
        Assert.Null(Assert.Single(customerView.History).RequestedBy);

        var historicalRequest = new RequestCancellation(Guid.NewGuid(), CancellationReason.DeliveryDelay);
        await Send(buyer, HttpMethod.Post, "/api/Orders/10/cancellation", historicalRequest, HttpStatusCode.OK);
        var queue = await staff.GetFromJsonAsync<List<AdminOrderSummaryDto>>("/api/admin/orders?cancellationsOnly=true");
        Assert.Equal(10, Assert.Single(queue!).Id);
        var decisionRoute = $"/api/admin/orders/10/cancellation/{historicalRequest.RequestId}";
        await Reject(neighbor, HttpMethod.Put, decisionRoute, new DecideCancellation(CancellationDecision.Approve), HttpStatusCode.Forbidden);
        await Reject(staff, HttpMethod.Put, decisionRoute, new DecideCancellation(CancellationDecision.Reject), HttpStatusCode.BadRequest);
        await Send(staff, HttpMethod.Put, decisionRoute, new DecideCancellation(CancellationDecision.Reject, "Reviewed with customer."), HttpStatusCode.OK);
        await using (var db = new ApplicationDbContext(options))
        {
            Assert.Equal(19m, (await db.Products.FindAsync(1))!.Quantity);
            Assert.Single(await db.InventoryTransactions.Where(x => x.ReferenceId == unpaidId.ToString() && x.Reason == "OrderCancelled").ToListAsync());
            Assert.Single(await db.OrderCancellations.Where(x => x.OrderId == unpaidId).ToListAsync());
        }

        await Send(staff, HttpMethod.Post, "/api/Invoices",
            new { orderId = 10, amount = 10, paymentMethod = PaymentMethod.Cash }, HttpStatusCode.Created);
        await Reject(staff, HttpMethod.Post, "/api/Sales",
            new { clientId = 2, subTotal = 100, totalAmount = 100, saleItems = new[] { new { productId = 999, quantity = 1, unitPrice = 100, totalPrice = 100 } } },
            HttpStatusCode.BadRequest);
        await Send(staff, HttpMethod.Post, "/api/Sales",
            new { clientId = 2, subTotal = 100, totalAmount = 100, saleItems = new[] { new { productId = 1, quantity = 1, unitPrice = 100, totalPrice = 100 } } },
            HttpStatusCode.Created);

        // Manual receipts are reversed separately from the invoice and never issue account credit.
        var manualId = await Send(staff, HttpMethod.Post, "/api/Orders", checkout, HttpStatusCode.Created);
        var manualPath = $"/api/admin/orders/{manualId}/manual-refunds";
        var manualCancel = $"/api/admin/orders/{manualId}/cancellation";
        var cancel = new RequestCancellation(Guid.NewGuid(), CancellationReason.ChangedMind);
        var manualView = await buyer.GetFromJsonAsync<OrderViewModel>($"/api/Orders/{manualId}");
        var receipt = Assert.Single(manualView!.Payments);
        Assert.True(receipt.IsReceipt);
        Assert.NotEqual(receipt.InvoiceId, manualView.DownloadableInvoiceId);
        var original = await buyer.GetAsync($"/api/Orders/{manualId}/invoice/pdf");
        Assert.Equal(HttpStatusCode.OK, original.StatusCode);
        Assert.Contains("Invoice", original.Content.Headers.ContentDisposition!.FileName);
        var pdfRoute = $"/api/Orders/{manualId}/invoice/pdf?receiptId={receipt.InvoiceId}";
        using var receiptFile = await buyer.GetAsync(pdfRoute);
        Assert.Equal(HttpStatusCode.OK, receiptFile.StatusCode);
        Assert.Contains("Receipt", receiptFile.Content.Headers.ContentDisposition!.FileName);
        Assert.Equal(HttpStatusCode.NotFound, (await neighbor.GetAsync(pdfRoute)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await buyer.GetAsync($"/api/Orders/{paidId}/invoice/pdf?receiptId={receipt.InvoiceId}")).StatusCode);
        var returned = new RecordManualRefund(Guid.NewGuid(), receipt.InvoiceId, 10, PaymentMethod.Cash,
            DateOnly.FromDateTime(receipt.InvoiceDate), "voucher-test", "Returned in store", true);
        await Reject(buyer, HttpMethod.Post, manualPath, returned, HttpStatusCode.Forbidden);
        await Reject(foreignStaff, HttpMethod.Post, manualPath, returned, HttpStatusCode.NotFound);
        await Reject(staff, HttpMethod.Post, manualPath, returned, HttpStatusCode.BadRequest);
        await Send(staff, HttpMethod.Post, manualCancel, cancel, HttpStatusCode.OK);
        await Reject(staff, HttpMethod.Post, manualPath, returned with { Confirmed = false }, HttpStatusCode.BadRequest);
        await Reject(staff, HttpMethod.Post, manualPath, returned with { Amount = 26 }, HttpStatusCode.BadRequest);
        await Reject(staff, HttpMethod.Post, manualPath, returned with { Method = PaymentMethod.Razorpay }, HttpStatusCode.BadRequest);
        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Send(staff, HttpMethod.Post, manualPath, returned, HttpStatusCode.OK)));
        await Reject(staff, HttpMethod.Post, manualPath, returned with { RequestId = Guid.NewGuid() }, HttpStatusCode.BadRequest);
        var complete = new DecideCancellation(CancellationDecision.Complete);
        await Reject(staff, HttpMethod.Put, $"{manualCancel}/{cancel.RequestId}", complete, HttpStatusCode.BadRequest);
        await Reject(staff, HttpMethod.Post, "/api/admin/invoices", new { orderId = manualId, amount = 1, paymentMethod = PaymentMethod.Cash }, HttpStatusCode.BadRequest);
        await Send(staff, HttpMethod.Post, manualPath, returned with { RequestId = Guid.NewGuid(), Amount = 15, Reference = "voucher-test-2" }, HttpStatusCode.OK);
        await Send(staff, HttpMethod.Put, $"{manualCancel}/{cancel.RequestId}", complete, HttpStatusCode.OK);
        await Send(staff, HttpMethod.Put, $"{manualCancel}/{cancel.RequestId}", complete, HttpStatusCode.OK);
        var resolved = await buyer.GetFromJsonAsync<OrderCancellationView>($"/api/Orders/{manualId}/cancellation");
        Assert.Equal(25, resolved!.ProcessedRefund);
        Assert.Null(resolved.ManualHistory);
        var afterRefund = await staff.GetFromJsonAsync<OrderViewModel>($"/api/Orders/{manualId}");
        Assert.Equal(25, afterRefund!.ManualRefunded);
        Assert.Equal(0, afterRefund.BalanceDue);
        Assert.Equal(manualView.DownloadableInvoiceId, afterRefund.DownloadableInvoiceId);
        var staffHistory = await staff.GetFromJsonAsync<OrderCancellationView>($"/api/Orders/{manualId}/cancellation");
        Assert.Equal(2, staffHistory!.ManualHistory!.Count);
        await using (var db = new ApplicationDbContext(options))
        {
            Assert.Equal(2, await db.ManualRefunds.CountAsync(r => r.OrderId == manualId));
            Assert.Equal(2, await db.CustomerEmails.CountAsync(e => e.OrderId == manualId && e.Kind == CustomerEmailKind.Refund));
            Assert.Empty(await db.ClientAccountTransactions.Where(x => x.ClientId == 1).ToListAsync());
            Assert.Single(await db.InventoryTransactions.Where(x => x.ReferenceId == manualId.ToString() && x.Reason == "OrderCancelled").ToListAsync());
            Assert.Equal(100, (await db.Invoices.FindAsync(manualView.InvoiceId))!.Amount);
        }

        var beforeSupport = await SnapshotAsync(options);
        await VerifySupportAsync(buyer, neighbor, staff, foreignStaff, guest, options);
        Assert.Equal(beforeSupport, await SnapshotAsync(options));
        await VerifyDairyAsync(paidId, buyer, neighbor, staff, foreignStaff, guest, options);

        HttpClient SignedIn(ApplicationUser user, string role) => new()
        {
            BaseAddress = new Uri(Assert.Single(app.Urls)),
            DefaultRequestHeaders = { Authorization = new AuthenticationHeaderValue("Bearer", jwtService.GenerateToken(user, role)) }
        };

        async Task Reject(HttpClient client, HttpMethod method, string route, object body, HttpStatusCode expected)
        {
            var before = await SnapshotAsync(options);
            await Send(client, method, route, body, expected);
            Assert.Equal(before, await SnapshotAsync(options));
        }
    }

    private static async Task VerifyDairyAsync(int orderId, HttpClient buyer, HttpClient neighbor, HttpClient staff,
        HttpClient foreign, HttpClient guest, DbContextOptions<ApplicationDbContext> options)
    {
        const string queue = "/api/support/admin/tickets/";
        const string mine = "/api/support/tickets/";
        await using var db = new ApplicationDbContext(options);
        var report = new CreateSupport(Guid.NewGuid(), SupportCategory.Damaged, "Sample damaged pack", orderId);
        await Send(neighbor, HttpMethod.Post, mine, report, HttpStatusCode.NotFound);
        await Send(buyer, HttpMethod.Post, mine, report, HttpStatusCode.OK);
        var ticket = await db.SupportTickets.SingleAsync(t => t.RequestId == report.RequestId);
        var details = (await staff.GetFromJsonAsync<SupportDetail>(queue + ticket.Id))!;
        var item = Assert.Single(details.Items);
        var actions = queue + ticket.Id + "/actions";
        var affected = new ChangeSupport(Guid.NewGuid(), details.Version, SupportAction.AffectedItem, "Private batch check", null, item.Id, 1);
        await Send(buyer, HttpMethod.Post, mine + ticket.Id + "/actions", affected, HttpStatusCode.BadRequest);
        await Send(foreign, HttpMethod.Post, actions, affected, HttpStatusCode.NotFound);
        await Send(staff, HttpMethod.Post, actions, affected with { Quantity = 2 }, HttpStatusCode.BadRequest);
        await Send(staff, HttpMethod.Post, actions, affected, HttpStatusCode.NoContent);
        var authorize = affected with { RequestId = Guid.NewGuid(), Version = affected.Version + 1, Action = SupportAction.AuthorizeReplacement };
        await Send(staff, HttpMethod.Post, actions, authorize with { Action = SupportAction.IssueReplacement }, HttpStatusCode.BadRequest);
        await Send(staff, HttpMethod.Post, actions, authorize, HttpStatusCode.NoContent);
        var issue = authorize with { RequestId = Guid.NewGuid(), Version = authorize.Version + 1, Action = SupportAction.IssueReplacement };
        await Send(staff, HttpMethod.Post, actions, issue with { Action = SupportAction.RefundReview }, HttpStatusCode.BadRequest);
        var invoiceCount = await db.Invoices.CountAsync();
        var stock = await db.Products.Where(p => p.Id == 1).Select(p => p.Quantity).SingleAsync();
        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Send(staff, HttpMethod.Post, actions, issue, HttpStatusCode.NoContent)));
        await Send(staff, HttpMethod.Post, actions, issue with { RequestId = Guid.NewGuid(), Version = issue.Version + 1 }, HttpStatusCode.BadRequest);
        Assert.Single((await buyer.GetFromJsonAsync<SupportDetail>(mine + ticket.Id))!.Conversation);
        Assert.Equal(invoiceCount, await db.Invoices.CountAsync());
        Assert.Equal(-1, (await db.InventoryTransactions.SingleAsync(t => t.Reason == "Replacement")).QuantityDelta);
        const string adjust = "/api/admin/inventory/adjust";
        foreach (var reason in new[] { "Expired", "Damage", "Wastage" })
        {
            var key = Guid.NewGuid().ToString();
            var loss = new { productId = 1, reason, qtyDelta = -1, note = "Test lot removed" };
            await Send(staff, HttpMethod.Post, adjust, loss with { qtyDelta = 1 }, HttpStatusCode.BadRequest, key);
            await Send(staff, HttpMethod.Post, adjust, loss, HttpStatusCode.OK, key);
            await Send(staff, HttpMethod.Post, adjust, loss, HttpStatusCode.Conflict, key);
        }
        // A refund referral for a different complaint records no transfer or account credit.
        var service = new SupportService(db, Options.Create(new SupportSettings()), TimeProvider.System);
        var other = await db.OrderItems.Where(i => i.OrderId != orderId && i.Order!.ClientId == 1 && i.Order.Status == OrderStatus.Cancelled)
            .OrderByDescending(i => i.OrderId).FirstAsync();
        var claim = await service.CreateAsync(1, ticket.OwnerId, report with {
            Category = SupportCategory.Incomplete, OrderId = other.OrderId, RequestId = Guid.NewGuid()
        }, default);
        var reviewPath = queue + claim + "/actions";
        var affectedOther = affected with { RequestId = Guid.NewGuid(), OrderItemId = other.Id };
        await Send(staff, HttpMethod.Post, reviewPath, affectedOther, HttpStatusCode.NoContent);
        var financialBefore = await SnapshotAsync(options);
        await Send(staff, HttpMethod.Post, reviewPath, affectedOther with {
            RequestId = Guid.NewGuid(), Version = affected.Version + 1, Action = SupportAction.RefundReview
        }, HttpStatusCode.NoContent);
        Assert.Equal(financialBefore, await SnapshotAsync(options));
        Assert.Equal(stock - 4, await db.Products.Where(p => p.Id == 1).Select(p => p.Quantity).SingleAsync());
    }

    private static async Task VerifySupportAsync(HttpClient buyer, HttpClient neighbor, HttpClient staff, HttpClient foreignStaff,
        HttpClient guest, DbContextOptions<ApplicationDbContext> options)
    {
        const string path = "/api/support/tickets";
        const string staffPath = "/api/support/admin/tickets";
        const string enquiry = "/api/support/enquiries";
        var orderIssue = new CreateSupport(Guid.NewGuid(), SupportCategory.MissingItem, "The fictional order had a missing item.", 10);
        await Send(neighbor, HttpMethod.Post, path, orderIssue, HttpStatusCode.NotFound);
        using var opened = await buyer.PostAsJsonAsync(path, orderIssue);
        opened.EnsureSuccessStatusCode();
        var confirmation = await opened.Content.ReadFromJsonAsync<JsonElement>();
        var id = confirmation.GetProperty("id").GetInt64();
        Assert.Equal($"FM-SUP-{id:D6}", confirmation.GetProperty("reference").GetString());
        await Send(buyer, HttpMethod.Post, path, orderIssue, HttpStatusCode.OK);
        await Send(buyer, HttpMethod.Post, path, orderIssue with { Description = "Different payload" }, HttpStatusCode.Conflict);
        Assert.Equal(HttpStatusCode.NotFound, (await neighbor.GetAsync($"{path}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync($"{path}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await buyer.GetAsync(staffPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await foreignStaff.GetAsync($"{staffPath}/{id}")).StatusCode);

        var queue = await staff.GetFromJsonAsync<SupportQueue>($"{staffPath}?status=0&category=2&search=FM-SUP-{id:D6}");
        Assert.Equal(1, queue!.Open);
        Assert.Equal(id, Assert.Single(queue.Rows).Id);
        Assert.Equal("staff", Assert.Single((await staff.GetFromJsonAsync<List<SupportAssignee>>("/api/support/admin/staff"))!).Id);
        var actions = $"{staffPath}/{id}/actions";
        var customerActions = $"{path}/{id}/actions";
        await Send(staff, HttpMethod.Post, actions, new ChangeSupport(Guid.NewGuid(), 0, SupportAction.Close, null), HttpStatusCode.BadRequest);
        var note = new ChangeSupport(Guid.NewGuid(), 0, SupportAction.InternalNote, "Private fictional note");
        await Send(staff, HttpMethod.Post, actions, note, HttpStatusCode.NoContent);
        await Send(staff, HttpMethod.Post, actions, note, HttpStatusCode.NoContent);
        var current = (await buyer.GetFromJsonAsync<SupportDetail>($"{path}/{id}"))!;
        Assert.Single(current.Conversation);
        Assert.Null(current.StaffRespondedUtc);
        await Send(buyer, HttpMethod.Post, customerActions, new ChangeSupport(Guid.NewGuid(), 1, SupportAction.InternalNote, "Rejected note"), HttpStatusCode.BadRequest);
        await Send(staff, HttpMethod.Post, actions, new ChangeSupport(Guid.NewGuid(), 1, SupportAction.Assign, null, "neighbor"), HttpStatusCode.BadRequest);
        await Send(staff, HttpMethod.Post, actions, new ChangeSupport(Guid.NewGuid(), 1, SupportAction.Assign, null, "staff"), HttpStatusCode.NoContent);

        var replyA = new ChangeSupport(Guid.NewGuid(), 2, SupportAction.Reply, "Checking the order");
        var replyB = replyA with { RequestId = Guid.NewGuid() };
        var concurrent = await Task.WhenAll(staff.PostAsJsonAsync(actions, replyA), staff.PostAsJsonAsync(actions, replyB));
        Assert.Contains(concurrent, response => response.StatusCode == HttpStatusCode.NoContent);
        Assert.Contains(concurrent, response => response.StatusCode == HttpStatusCode.Conflict);
        current = (await staff.GetFromJsonAsync<SupportDetail>($"{staffPath}/{id}"))!;
        Assert.Equal(SupportStatus.InProgress, current.Ticket.Status);
        Assert.Equal("staff", current.AssignedToId);
        Assert.Contains(current.Conversation, entry => entry.Body == note.Message);
        Assert.NotNull(current.StaffRespondedUtc);
        await Send(staff, HttpMethod.Post, actions, new ChangeSupport(Guid.NewGuid(), 3, SupportAction.RequestInformation, "Which item was missing?"), HttpStatusCode.NoContent);
        Assert.Equal(SupportStatus.AwaitingCustomer, (await buyer.GetFromJsonAsync<SupportDetail>($"{path}/{id}"))!.Ticket.Status);
        await Send(buyer, HttpMethod.Post, customerActions, new ChangeSupport(Guid.NewGuid(), 4, SupportAction.Reply, "The fictional item"), HttpStatusCode.NoContent);
        Assert.Equal(SupportStatus.InProgress, (await buyer.GetFromJsonAsync<SupportDetail>($"{path}/{id}"))!.Ticket.Status);
        var resolution = new ChangeSupport(Guid.NewGuid(), 5, SupportAction.Resolve, "We have resolved your report.");
        await Send(staff, HttpMethod.Post, actions, resolution, HttpStatusCode.NoContent);
        await Send(staff, HttpMethod.Post, actions, resolution, HttpStatusCode.NoContent);
        Assert.Equal(SupportStatus.Resolved, (await buyer.GetFromJsonAsync<SupportDetail>($"{path}/{id}"))!.Ticket.Status);
        await Send(buyer, HttpMethod.Post, customerActions, new ChangeSupport(Guid.NewGuid(), 6, SupportAction.Reopen, "Issue persists"), HttpStatusCode.NoContent);
        current = (await buyer.GetFromJsonAsync<SupportDetail>($"{path}/{id}"))!;
        Assert.Equal(SupportStatus.InProgress, current.Ticket.Status);
        Assert.Null(current.AssignedToId);

        var bulk = new CreateSupport(Guid.NewGuid(), SupportCategory.Bulk, "Fictional dairy requirement", null,
            "buyer@fixture.invalid", Bulk: new("Fixture buyer", "Demo", "9876543210", "25 packs", "Gurugram"));
        await Send(guest, HttpMethod.Post, enquiry, bulk with { Bulk = bulk.Bulk! with { Phone = "xx" } }, HttpStatusCode.BadRequest);
        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Send(guest, HttpMethod.Post, enquiry, bulk, HttpStatusCode.OK)));
        await using var bulkDb = new ApplicationDbContext(options);
        var bulkTicket = await bulkDb.SupportTickets.SingleAsync(t => t.Category == SupportCategory.Bulk);
        Assert.NotNull(bulkTicket.PhoneCiphertext);
        Assert.DoesNotContain("9876543210", (await bulkDb.SupportEntries.SingleAsync(e => e.TicketId == bulkTicket.Id)).Body);
        Assert.Equal("+919876543210", (await staff.GetFromJsonAsync<SupportDetail>(staffPath + "/" + bulkTicket.Id))!.ContactPhone);
        Assert.Equal(HttpStatusCode.NotFound, (await buyer.GetAsync(path + "/" + bulkTicket.Id)).StatusCode);
        Assert.Single(await bulkDb.CustomerEmails.Where(e => e.SupportTicketId == bulkTicket.Id && e.Kind == CustomerEmailKind.SupportStaff).ToListAsync());
        Assert.Equal("bulk@fixture.invalid", new SupportSettings { BulkInbox = "bulk@fixture.invalid", StaffInbox = "other@fixture.invalid" }.Inbox(SupportCategory.Bulk));

        var general = new CreateSupport(Guid.NewGuid(), SupportCategory.Account, "Cannot access fictional account.", null, "guest@fixture.invalid");
        await Send(guest, HttpMethod.Post, enquiry, general with { Website = "bot" }, HttpStatusCode.Accepted);
        await Send(guest, HttpMethod.Post, enquiry, general with { OrderId = 10 }, HttpStatusCode.BadRequest);
        for (var attempt = 0; attempt < 3; attempt++)
            await Send(guest, HttpMethod.Post, enquiry, general, HttpStatusCode.OK);
        await Send(guest, HttpMethod.Post, enquiry, general, HttpStatusCode.TooManyRequests);

        await using var db = new ApplicationDbContext(options);
        var guestTicket = await db.SupportTickets.SingleAsync(t => t.OwnerId == null && t.Category == SupportCategory.Account);
        Assert.Equal("guest@fixture.invalid", guestTicket.GuestEmail);
        Assert.Equal(4, await db.CustomerEmails.CountAsync(e => e.SupportTicketId == id));
        Assert.False(await db.CustomerEmails.AnyAsync(e => e.SupportTicketId == guestTicket.Id));
        var clock = new FixedClock(guestTicket.ResolveByUtc.AddMinutes(1));
        var service = new SupportService(db, Options.Create(new SupportSettings()), clock);
        var overdue = await service.ListAsync(1, "staff", true, SupportStatus.Open, SupportCategory.Account, null, null, null, 0, default);
        var aged = Assert.Single(overdue.Rows);
        Assert.True(aged.AcknowledgementOverdue);
        Assert.True(aged.ResolutionOverdue);
    }

    private sealed class FixedClock(DateTime utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utc);
    }

    private static async Task<int> Send(HttpClient client, HttpMethod method, string route, object body, HttpStatusCode expected,
        string? operationKey = null)
    {
        using var request = new HttpRequestMessage(method, route) { Content = JsonContent.Create(body) };
        if (method == HttpMethod.Post && operationKey != "")
            request.Headers.Add("Idempotency-Key", operationKey ?? Guid.NewGuid().ToString());
        using var response = await client.SendAsync(request);
        var payload = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{method} {route}: expected {expected}, got {response.StatusCode}. {payload}");
        if (expected != HttpStatusCode.Created) return 0;
        using var document = JsonDocument.Parse(payload);
        return document.RootElement.GetProperty("id").GetInt32();
    }

    private static async Task<string> SnapshotAsync(DbContextOptions<ApplicationDbContext> options)
    {
        await using var db = new ApplicationDbContext(options);
        return JsonSerializer.Serialize(new
        {
            Orders = await db.Orders.AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
            Items = await db.OrderItems.AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
            Sales = await db.Sales.AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
            Invoices = await db.Invoices.AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
            Products = await db.Products.AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
            Inventory = await db.InventoryTransactions.AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
            Ledger = await db.ClientAccountTransactions.AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
            Allocations = await db.InvoicePaymentAllocations.AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
            Cancellations = await db.OrderCancellations.AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
            Manual = await db.ManualRefunds.AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
            Refunds = await db.RazorpayRefundIntents.AsNoTracking().OrderBy(x => x.Id).ToListAsync()
        });
    }

    private static ApplicationUser User(string id, int tenantId) => new()
    {
        Id = id, TenantId = tenantId, UserName = id, Email = $"{id}@example.test", IsActive = true
    };

    private static async Task SeedAsync(ApplicationDbContext db)
    {
        var now = DateTime.UtcNow;
        db.Tenants.Add(new Tenant { Id = 2, Name = "Other tenant", Code = "other", IsActive = true });
        db.Users.AddRange(User("buyer", 1), User("neighbor", 1), User("staff", 1), User("other-staff", 2));
        var adminRole = await db.Roles.Where(r => r.NormalizedName == "ADMIN").Select(r => r.Id).SingleAsync();
        db.UserRoles.Add(new Microsoft.AspNetCore.Identity.IdentityUserRole<string> { RoleId = adminRole, UserId = "staff" });
        db.Clients.AddRange(new Client { Id = 1, TenantId = 1, UserId = "buyer", Name = "Buyer", CreatedAt = now },
            new Client { Id = 2, TenantId = 1, Name = "Wholesale client", CreatedAt = now });
        db.SellerProfiles.Add(new SellerProfile { AdminUserId = "staff", TenantId = 1, State = "Haryana", GstStateCode = "06" });
        db.DeliveryZones.Add(new DeliveryZone { TenantId = 1, Name = "Test zone", IsActive = true,
            Pins = [new DeliveryZonePin { TenantId = 1, PinCode = "122001" }] });
        db.StorefrontCategories.Add(new StorefrontCategory { Id = 1, TenantId = 1, Name = "Paneer", Slug = "paneer", IsActive = true });
        db.StorefrontProductGroups.Add(new StorefrontProductGroup { Id = 1, TenantId = 1, DisplayName = "Paneer", StorefrontCategoryId = 1 });
        db.Products.Add(new Product { Id = 1, TenantId = 1, Name = "Paneer", SKU = "TEST", Quantity = 20, Price = 100,
            IsOnlineApproved = true, StorefrontProductGroupId = 1, CreatedAt = now });
        db.Orders.AddRange(Order(10, OrderStatus.Pending), Order(11, OrderStatus.Delivered));
        db.Sales.Add(new Sale { Id = 10, TenantId = 1, ClientId = 1, TotalAmount = 100, RemainingAmount = 100, SaleDate = now });
        await db.SaveChangesAsync();

        Order Order(int id, OrderStatus status) => new()
        {
            Id = id, TenantId = 1, ClientId = 1, ProductId = 1, Status = status, OrderNumber = $"TEST-{id}",
            Quantity = 1, UnitPrice = 100, TotalAmount = 100, OrderDate = now, CreatedAt = now, PaymentMethod = PaymentMethod.Cash
        };
    }
}
