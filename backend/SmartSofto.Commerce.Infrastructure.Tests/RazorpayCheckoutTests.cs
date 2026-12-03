using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure.Identity;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Infrastructure.Tests;

public sealed class RazorpayCheckoutTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task UnsupportedOrUnconfiguredDeliveryDoesNotCreateGatewayOrder(bool saved, bool emptySettings)
    {
        await using var f = await Fixture.CreateAsync();
        if (emptySettings)
        {
            (await f.Context.Tenants.SingleAsync()).SettingsJson = null;
            await f.Context.SaveChangesAsync();
        }
        var addressId = saved ? await f.AddAddressAsync("222222") : (int?)null;
        var rejected = await Assert.ThrowsAsync<InvalidOperationException>(() => f.Start("222222", addressId));
        Assert.Equal(DeliveryPinSettings.UnavailableMessage, rejected.Message);
        Assert.Equal(0, f.Gateway.OrdersCreated);
        Assert.Empty(f.Context.RazorpayCheckouts);
        Assert.Empty(f.Context.Orders);
    }

    [Fact]
    public async Task SavedDeliveryUsesAcceptedSnapshotAndPinRemovalBlocksUnpaidRetry()
    {
        await using var f = await Fixture.CreateAsync();
        var addressId = await f.AddAddressAsync("111111");
        var started = await f.Start(addressId: addressId);
        Assert.Equal(started, await f.Start(addressId: addressId));

        (await f.Context.Tenants.SingleAsync()).SettingsJson = DeliveryPinSettings.ReplacePinCodes(null, []);
        (await f.Context.ClientAddresses.SingleAsync()).PostalCode = "222222";
        await f.Context.SaveChangesAsync();

        var rejected = await Assert.ThrowsAsync<InvalidOperationException>(() => f.Start(addressId: addressId));
        Assert.Equal(DeliveryPinSettings.UnavailableMessage, rejected.Message);
        Assert.Equal(1, f.Gateway.OrdersCreated);
        Assert.Equal("completed", (await f.Verify(started.CheckoutId))!.Status);
        Assert.Equal("111111", (await f.Context.Orders.SingleAsync()).ShippingPostalCode);
        Assert.Single(f.Context.ClientAddresses);
    }

    [Fact]
    public async Task UnsupportedPinAlsoBlocksRegularStorefrontOrder()
    {
        await using var f = await Fixture.CreateAsync();
        var orders = new OrderService(f.Context, new InventoryService(f.Context),
            new OrderPricingService(f.Context), new ClientAccountService(f.Context));
        var rejected = await Assert.ThrowsAsync<InvalidOperationException>(() => orders.CreateOrderAsync(1,
            new MultiOrderRequest
            {
                ClientId = 1,
                ShippingAddress = new AddressRequest { State = "Haryana", Pincode = "222222" },
                Items = [new OrderLineRequest { ProductId = 1, Quantity = 1m }]
            }, false));
        Assert.Equal(DeliveryPinSettings.UnavailableMessage, rejected.Message);
        Assert.Empty(f.Context.Orders);
        Assert.Empty(f.Context.InventoryTransactions);
    }

    [Fact]
    public void DeliveryPinSettingsNormalizesCodesAndPreservesOtherSettings()
    {
        var settings = DeliveryPinSettings.ReplacePinCodes("""{"other":true}""", ["222222", "111-111", "111111"]);
        Assert.Equal(new[] { "111111", "222222" }, DeliveryPinSettings.ReadPinCodes(settings));
        using var document = JsonDocument.Parse(settings);
        Assert.True(document.RootElement.GetProperty("other").GetBoolean());
        Assert.Throws<InvalidOperationException>(() => DeliveryPinSettings.ReplacePinCodes(settings, ["11111"]));
    }

    [Fact]
    public async Task ValidCaptureUsesStoredQuoteAndUpdatesOrderStockInvoiceAndLedgerOnce()
    {
        await using var f = await Fixture.CreateAsync();
        var started = await f.Start();
        Assert.Equal(60000, started.AmountPaise);
        Assert.Equal(started, await f.Start());
        Assert.Equal(1, f.Gateway.OrdersCreated);
        Assert.Empty(f.Context.Orders);
        var product = await f.Context.Products.SingleAsync();
        product.Price = 999;
        await f.Context.SaveChangesAsync();

        var captured = await f.Verify(started.CheckoutId);
        Assert.Equal("completed", captured!.Status);
        await f.Webhook("payment.captured");
        Assert.Equal(captured, await f.Verify(started.CheckoutId));
        var order = await f.Context.Orders.Include(o => o.Items).SingleAsync();
        Assert.Equal(600m, order.AmountPaid);
        Assert.Equal(600m, order.TotalAmount);
        Assert.Equal(300m, Assert.Single(order.Items).UnitPrice);
        Assert.Equal(InvoiceStatus.Paid, order.InvoiceStatus);
        Assert.Equal(8m, product.Quantity);
        Assert.Single(f.Context.InventoryTransactions);
        var invoice = await f.Context.Invoices.SingleAsync(i => i.IsBillingDocument);
        Assert.Equal(InvoiceStatus.Paid, invoice.Status);
        var payment = await f.Context.Invoices.SingleAsync(i => !i.IsBillingDocument);
        Assert.Equal("pay_sample", payment.ReferenceNumber);
        Assert.Equal(PaymentMethod.Razorpay, payment.PaymentMethod);
        var allocation = await f.Context.InvoicePaymentAllocations.SingleAsync();
        Assert.Equal(invoice.Id, allocation.TargetInvoiceId);
        Assert.Equal(payment.Id, allocation.SourcePaymentInvoiceId);
        var ledger = await new AdminService(f.Context, null!, new ClientAccountService(f.Context))
            .GetClientLedgerAsync(1, 1, null, null);
        Assert.Equal(0m, ledger!.NetBalance);
        Assert.Single(ledger.Entries, row => row.Type == "Payment Received" && row.Credit == 600m);
    }

    [Fact]
    public async Task ConsolidationCarriesForwardTheSameVerifiedPaymentOnce()
    {
        await using var f = await Fixture.CreateAsync();
        var client = await f.Context.Clients.SingleAsync();
        client.BillingMode = ClientBillingMode.Consolidated;
        await f.Context.SaveChangesAsync();
        var started = await f.Start();
        var completed = (await f.Verify(started.CheckoutId))!;
        var originalAllocation = await f.Context.InvoicePaymentAllocations.AsNoTracking().SingleAsync();
        Assert.Equal(completed.InvoiceId, originalAllocation.TargetInvoiceId);

        var order = await f.Context.Orders.SingleAsync();
        var admin = new AdminService(f.Context, null!, new ClientAccountService(f.Context));
        var period = new ConsolidatedInvoiceRequest { FromDate = order.OrderDate, ToDate = order.OrderDate };
        var preview = await admin.PreviewConsolidatedInvoiceAsync(1, client.Id, period.FromDate, period.ToDate);
        var created = await admin.CreateConsolidatedInvoiceAsync(1, client.Id, period, null);
        await f.Webhook("payment.captured");
        Assert.Equal(completed, await f.Verify(started.CheckoutId));

        var allocation = await f.Context.InvoicePaymentAllocations.SingleAsync();
        Assert.Equal(originalAllocation.Id, allocation.Id);
        Assert.Equal(originalAllocation.SourcePaymentInvoiceId, allocation.SourcePaymentInvoiceId);
        Assert.Equal(created.InvoiceId, allocation.TargetInvoiceId);
        Assert.Equal(600m, allocation.Amount);
        Assert.Equal(preview.SettledAmount, created.SettledAmount);
        Assert.Equal(600m, created.SettledAmount);
        Assert.Equal(0m, created.BalanceDue);
        Assert.Equal(InvoiceStatus.Paid, created.Status);
        var summary = Assert.Single(await admin.GetInvoicesAsync(1, null));
        Assert.Equal(InvoiceStatus.Paid, summary.Status);
        Assert.Equal(600m, summary.PresentationPaymentReceived);
        Assert.Equal(0m, summary.PresentationCreditApplied);
        Assert.Equal(1, summary.ExplicitPaymentAllocationCount);

        var invoice = await f.Context.Invoices.SingleAsync(i => i.IsConsolidated);
        var pdfSettlement = await new InvoicePdfService(f.Context).GetConsolidatedPresentationSettlementAsync(1, invoice);
        Assert.Equal(600m, pdfSettlement.PaymentReceived);
        Assert.Equal(0m, pdfSettlement.BalanceDue);
        var ledger = (await admin.GetClientLedgerAsync(1, client.Id, null, null))!;
        var entry = Assert.Single(ledger.Entries, row => row.Type == "Payment Received");
        Assert.Equal(600m, entry.Credit);
        Assert.Equal("Payment received for invoice", entry.Description);
        Assert.Equal(0m, ledger.NetBalance);
        Assert.Single(f.Context.Orders);
        Assert.Single(f.Context.InventoryTransactions);
    }

    [Theory]
    [InlineData("INR", 59999, "order_sample", "pay_sample")]
    [InlineData("USD", 60000, "order_sample", "pay_sample")]
    [InlineData("INR", 60000, "order_different", "pay_sample")]
    [InlineData("INR", 60000, "order_sample", "pay_wrong")]
    public async Task RejectsGatewayMismatches(string currency, long amount, string orderId, string paymentId)
    {
        await using var f = await Fixture.CreateAsync();
        var started = await f.Start();
        f.Gateway.Currency = currency;
        f.Gateway.Amount = amount;
        f.Gateway.OrderId = orderId;
        f.Gateway.PaymentId = paymentId;
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Verify(started.CheckoutId));
        Assert.Empty(f.Context.Orders);
        Assert.Empty(f.Context.InventoryTransactions);
    }

    [Fact]
    public async Task RejectsForgedSignaturesAndCrossAccountAccessBeforeCallingGateway()
    {
        await using var f = await Fixture.CreateAsync();
        var started = await f.Start();
        Assert.Null(await f.Checkout.VerifyAsync(1, "other", started.CheckoutId, f.Payload(), default));
        Assert.Null(await f.Checkout.VerifyAsync(2, "buyer", started.CheckoutId, f.Payload(), default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => f.Checkout.VerifyAsync(
            1, "buyer", started.CheckoutId, f.Payload() with { RazorpaySignature = new string('0', 64) }, default));
        var body = Encoding.UTF8.GetBytes("{\"event\":\"payment.captured\"}");
        var signature = Sign(body, "webhook-secret");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => f.Checkout.HandleWebhookAsync(
            [.. body, 32], signature, default));
        Assert.Equal(0, f.Gateway.PaymentFetches);
        Assert.Empty(f.Context.Orders);
    }

    [Fact]
    public async Task AuthorizationFailureAndFailedPaymentCanRetryOnSameGatewayOrder()
    {
        await using var f = await Fixture.CreateAsync();
        var started = await f.Start();
        f.Gateway.Status = "authorized";
        f.Gateway.Captured = false;
        Assert.Equal("pending", (await f.Verify(started.CheckoutId))!.Status);
        f.Gateway.Status = "failed";
        await f.Webhook("payment.failed");
        Assert.Equal("failed", (await f.Start()).Status);
        Assert.Equal("pay_sample", (await f.Context.RazorpayCheckouts.SingleAsync()).LastFailedPaymentId);
        Assert.Empty(f.Context.Orders);
        f.Gateway.PaymentId = "pay_retry";
        f.Gateway.Status = "captured";
        f.Gateway.Captured = true;
        await f.Webhook("payment.captured", "pay_retry");
        Assert.Equal("completed", (await f.Start()).Status);
        Assert.Equal(1, f.Gateway.OrdersCreated);
        Assert.Single(f.Context.Orders);
    }

    [Fact]
    public async Task CapturedPaymentSurvivesFulfillmentErrorWithoutPartialLocalSideEffects()
    {
        await using var f = await Fixture.CreateAsync();
        var started = await f.Start();
        (await f.Context.Products.SingleAsync()).Quantity = 1m;
        await f.Context.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Verify(started.CheckoutId));
        f.Context.ChangeTracker.Clear();
        Assert.Equal("captured", (await f.Start()).Status);
        Assert.Empty(f.Context.Orders);
        Assert.Empty(f.Context.Invoices);
        Assert.Empty(f.Context.InventoryTransactions);
        Assert.Empty(f.Context.InvoicePaymentAllocations);
        var product = await f.Context.Products.SingleAsync();
        product.Quantity = 5m;
        product.IsOnlineApproved = false;
        await f.Context.SaveChangesAsync();
        Assert.Equal("captured", (await f.Start()).Status);
        await f.Webhook("payment.captured");
        Assert.Equal("completed", (await f.Verify(started.CheckoutId))!.Status);
        Assert.Equal(1, f.Gateway.OrdersCreated);
        Assert.Single(f.Context.Orders);
        Assert.Single(f.Context.InventoryTransactions);
        Assert.Single(f.Context.InvoicePaymentAllocations);
        Assert.Equal(3m, (await f.Context.Products.SingleAsync()).Quantity);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnpublishedProductBlocksNewCheckoutAndUnpaidRetry(bool existingAttempt)
    {
        await using var f = await Fixture.CreateAsync();
        if (existingAttempt) await f.Start();
        (await f.Context.Products.SingleAsync()).IsOnlineApproved = false;
        await f.Context.SaveChangesAsync();

        var rejected = await Assert.ThrowsAsync<InvalidOperationException>(() => f.Start());
        Assert.Equal(StorefrontEligibility.UnavailableMessage, rejected.Message);
        Assert.Equal(existingAttempt ? 1 : 0, f.Gateway.OrdersCreated);
        Assert.Empty(f.Context.Orders);
        Assert.Empty(f.Context.InventoryTransactions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InactiveCategoryBlocksCheckoutButDoesNotStrandCapturedPayment(bool existingAttempt)
    {
        await using var f = await Fixture.CreateAsync();
        var started = existingAttempt ? await f.Start() : null;
        (await f.Context.StorefrontCategories.SingleAsync()).IsActive = false;
        await f.Context.SaveChangesAsync();

        Assert.Equal(StorefrontEligibility.UnavailableMessage, (await Assert.ThrowsAsync<InvalidOperationException>(() => f.Start())).Message);
        Assert.Equal(existingAttempt ? 1 : 0, f.Gateway.OrdersCreated);
        if (started is not null) Assert.Equal("completed", (await f.Verify(started.CheckoutId))!.Status);
        Assert.Equal(existingAttempt ? 1 : 0, await f.Context.Orders.CountAsync());
    }

    private static string Sign(byte[] body, string secret) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));

    private sealed class Fixture(SqliteConnection connection, ApplicationDbContext context, HttpClient http, FakeGateway gateway) : IAsyncDisposable
    {
        internal ApplicationDbContext Context => context;
        internal FakeGateway Gateway => gateway;
        internal RazorpayCheckoutService Checkout { get; } = new(
            context, new OrderService(context, new InventoryService(context), new OrderPricingService(context),
                new ClientAccountService(context)), new OrderPricingService(context), http,
            Options.Create(new RazorpaySettings { KeyId = "rzp_test_example", KeySecret = "callback-secret", WebhookSecret = "webhook-secret" }));

        internal Task<RazorpayCheckoutService.CheckoutResult> Start(string pin = "111111", int? addressId = null) =>
            Checkout.StartAsync(1, "buyer", "checkout-1",
                new([new(1, 1m), new(1, 1m)], addressId,
                    addressId.HasValue ? null : new AddressRequest { State = "Haryana", Pincode = pin }), default);

        internal async Task<int> AddAddressAsync(string pin)
        {
            var address = new ClientAddress { ClientId = 1, TenantId = 1, State = "Haryana", PostalCode = pin };
            Context.ClientAddresses.Add(address);
            await Context.SaveChangesAsync();
            return address.Id;
        }

        internal RazorpayCheckoutService.VerifyRequest Payload() => new("order_sample", "pay_sample",
            Sign(Encoding.UTF8.GetBytes("order_sample|pay_sample"), "callback-secret"));

        internal Task<RazorpayCheckoutService.CheckoutResult?> Verify(Guid checkoutId) =>
            Checkout.VerifyAsync(1, "buyer", checkoutId, Payload(), default);

        internal Task Webhook(string name, string paymentId = "pay_sample")
        {
            var body = JsonSerializer.SerializeToUtf8Bytes(new
            {
                @event = name, payload = new { payment = new { entity = new { id = paymentId, order_id = "order_sample" } } }
            });
            return Checkout.HandleWebhookAsync(body, Sign(body, "webhook-secret"), default);
        }

        internal static async Task<Fixture> CreateAsync()
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options);
            await context.Database.EnsureCreatedAsync();
            (await context.Tenants.SingleAsync()).SettingsJson = DeliveryPinSettings.ReplacePinCodes(null, ["111111"]);
            context.Users.Add(new ApplicationUser { Id = "buyer", TenantId = 1, IsActive = true });
            context.Clients.Add(new Client { Id = 1, Name = "Buyer", ReferenceName = "Buyer", UserId = "buyer", TenantId = 1 });
            context.SellerProfiles.Add(new SellerProfile { AdminUserId = "buyer", State = "Haryana", GstStateCode = "06", TenantId = 1 });
            context.StorefrontCategories.Add(new StorefrontCategory { Id = 1, TenantId = 1, Name = "Paneer", Slug = "paneer", IsActive = true });
            context.StorefrontProductGroups.Add(new StorefrontProductGroup { Id = 1, TenantId = 1, DisplayName = "Paneer", StorefrontCategoryId = 1 });
            context.Products.Add(new Product { Id = 1, Name = "Paneer", SKU = "P1", Price = 300m, Quantity = 10m,
                TenantId = 1, StorefrontProductGroupId = 1, IsOnlineApproved = true });
            await context.SaveChangesAsync();
            var gateway = new FakeGateway();
            return new Fixture(connection, context, new HttpClient(gateway) { BaseAddress = new Uri("https://test.invalid/v1/") }, gateway);
        }

        public async ValueTask DisposeAsync()
        {
            http.Dispose();
            await context.DisposeAsync();
            await connection.DisposeAsync();
        }
    }

    private sealed class FakeGateway : HttpMessageHandler
    {
        internal int OrdersCreated { get; private set; }
        internal int PaymentFetches { get; private set; }
        internal string Currency { get; set; } = "INR";
        internal long Amount { get; set; } = 60000;
        internal string OrderId { get; set; } = "order_sample";
        internal string PaymentId { get; set; } = "pay_sample";
        internal string Status { get; set; } = "captured";
        internal bool Captured { get; set; } = true;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("Basic", request.Headers.Authorization?.Scheme);
            if (request.Method == HttpMethod.Post)
            {
                OrdersCreated++;
                var json = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
                Assert.Equal("INR", json.GetProperty("currency").GetString());
                Assert.False(json.GetProperty("partial_payment").GetBoolean());
                return new(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        id = OrderId, receipt = json.GetProperty("receipt").GetString(),
                        amount = json.GetProperty("amount").GetInt64(), currency = Currency
                    })
                };
            }

            PaymentFetches++;
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    id = PaymentId, order_id = OrderId, amount = Amount, currency = Currency, status = Status,
                    captured = Captured, amount_refunded = 0
                })
            };
        }
    }
}
