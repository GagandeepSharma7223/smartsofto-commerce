using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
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
        public DisposablePostgresFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(DatabaseVariable)))
                Skip = "Requires a fresh disposable loopback PostgreSQL database.";
        }
    }

    [DisposablePostgresFact]
    public async Task CriticalWritesAreAuthorizedAndPaymentsReconcile()
    {
        var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(DatabaseVariable));
        Assert.Equal("127.0.0.1", connection.Host);
        Assert.NotEqual(5432, connection.Port);
        Assert.Equal("smartsofto_critical_writes_test", connection.Database);
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(connection.ConnectionString).Options;
        await using (var db = new ApplicationDbContext(options))
        {
            Assert.True(await db.Database.EnsureCreatedAsync(), "Use a fresh disposable database.");
            await SeedAsync(db);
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
        builder.Services.AddScoped<IOrderPricingService, OrderPricingService>();
        builder.Services.AddScoped<IClientAccountService, ClientAccountService>();
        builder.Services.AddScoped<IClientService, ClientService>();
        builder.Services.AddScoped<IOrderService, OrderService>();
        builder.Services.AddScoped<ISaleService, SaleService>();
        builder.Services.AddScoped<IAdminService, AdminService>();
        builder.Services.AddScoped<IInvoicePdfService, InvoicePdfService>();
        builder.Services.AddScoped<IInvoiceService, InvoiceService>();
        builder.Services.Configure<ContactVerificationSettings>(_ => { });
        builder.Services.AddScoped<ContactVerificationPolicy>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddScoped<SupportService>();
        builder.Services.Configure<SupportSettings>(o => { });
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
        await Reject(buyer, HttpMethod.Post, "/api/Orders", checkout, HttpStatusCode.BadRequest);
        checkout.ShippingAddress.Phone = null;
        checkout.PaymentAmount = 25;
        await Reject(buyer, HttpMethod.Post, "/api/Orders", checkout, HttpStatusCode.BadRequest);
        checkout.ProductId = null;
        checkout.Items = [new() { ProductId = 1, Quantity = 1 }];
        await Reject(buyer, HttpMethod.Post, "/api/Orders", checkout, HttpStatusCode.BadRequest);
        checkout.PaymentAmount = null;
        checkout.ApplyCreditAmount = 10;
        await Reject(buyer, HttpMethod.Post, "/api/Orders", checkout, HttpStatusCode.BadRequest);
        checkout.ApplyCreditAmount = null;
        checkout.PaymentMethod = PaymentMethod.UPI;
        await Reject(buyer, HttpMethod.Post, "/api/Orders", checkout, HttpStatusCode.BadRequest);
        checkout.PaymentMethod = PaymentMethod.Cash;
        await Reject(neighbor, HttpMethod.Post, "/api/Orders", checkout, HttpStatusCode.BadRequest);
        var unpaidId = await Send(buyer, HttpMethod.Post, "/api/Orders", checkout, HttpStatusCode.Created);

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
        await Send(staff, HttpMethod.Put, fulfillment, OrderStatus.OutForDelivery, HttpStatusCode.OK);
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

        var beforeSupport = await SnapshotAsync(options);
        await VerifySupportAsync(buyer, neighbor, staff, foreignStaff, guest, options);
        Assert.Equal(beforeSupport, await SnapshotAsync(options));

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

        var general = new CreateSupport(Guid.NewGuid(), SupportCategory.Account, "Cannot access fictional account.", null, "guest@fixture.invalid");
        await Send(guest, HttpMethod.Post, enquiry, general with { Website = "bot" }, HttpStatusCode.Accepted);
        await Send(guest, HttpMethod.Post, enquiry, general with { OrderId = 10 }, HttpStatusCode.BadRequest);
        for (var attempt = 0; attempt < 6; attempt++)
            await Send(guest, HttpMethod.Post, enquiry, general, HttpStatusCode.OK);
        await Send(guest, HttpMethod.Post, enquiry, general, HttpStatusCode.TooManyRequests);

        await using var db = new ApplicationDbContext(options);
        var guestTicket = await db.SupportTickets.SingleAsync(t => t.OwnerId == null);
        Assert.Equal("guest@fixture.invalid", guestTicket.GuestEmail);
        Assert.Equal(4, await db.CustomerEmails.CountAsync(e => e.SupportTicketId == id));
        Assert.False(await db.CustomerEmails.AnyAsync(e => e.SupportTicketId == guestTicket.Id));
        var clock = new FixedClock(guestTicket.ResolveByUtc.AddMinutes(1));
        var service = new SupportService(db, Options.Create(new SupportSettings()), clock);
        var overdue = await service.ListAsync(1, "staff", true, SupportStatus.Open, null, null, null, null, 0, default);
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
