using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Application.Exceptions;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure.Identity;
using SmartSofto.Commerce.Infrastructure.Services;
using Xunit;

namespace SmartSofto.Commerce.Infrastructure.Tests;

public sealed class InventoryConcurrencyTests : IAsyncLifetime
{
    private static readonly HandoverRequest SelfDelivery = new(Guid.NewGuid(), "Self");
    private const string DatabaseVariable = "SMARTSOFTO_INVENTORY_TEST_POSTGRES";
    private DbContextOptions<ApplicationDbContext> options = null!;

    public async Task InitializeAsync()
    {
        var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(DatabaseVariable));
        Assert.Equal("127.0.0.1", connection.Host);
        Assert.NotEqual(5432, connection.Port);
        Assert.Equal("postgres", connection.Database);
        connection.Database = $"smartsofto_inventory_test_{Guid.NewGuid():N}";
        options = new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(connection.ConnectionString).Options;
        await using var db = Open();
        Assert.True(await db.Database.EnsureCreatedAsync());
        db.Users.Add(new ApplicationUser { Id = "operator", TenantId = 1 });
        db.Clients.Add(new Client { Id = 1, TenantId = 1, Name = "Buyer", ReferenceName = "Buyer" });
        db.SellerProfiles.Add(new SellerProfile { TenantId = 1, AdminUserId = "operator", State = "Haryana", GstStateCode = "06" });
        db.DeliveryZones.Add(new DeliveryZone { TenantId = 1, Name = "Test zone", IsActive = true,
            Pins = [new DeliveryZonePin { TenantId = 1, PinCode = "111111" }] });
        var group = new StorefrontProductGroup { TenantId = 1, DisplayName = "Paneer",
            StorefrontCategory = new StorefrontCategory { TenantId = 1, Name = "Paneer", Slug = "paneer", IsActive = true } };
        db.StorefrontProductGroups.Add(group);
        await db.SaveChangesAsync();
        await new ProductService(db).CreateProductAsync(1, new Product
        {
            Name = "Paneer", SKU = "P1", Price = 100, Quantity = 5, IsLooseQuantity = true,
            IsOnlineApproved = true, StorefrontProductGroupId = group.Id
        }, "operator");
    }

    public async Task DisposeAsync()
    {
        if (options is null) return;
        await using var db = Open();
        await db.Database.EnsureDeletedAsync();
    }

    [DisposableInventoryFact]
    public async Task FulfillmentSerializesDuplicateActionsAndPreservesFinancialRecords()
    {
        await using var first = Open();
        await using var second = Open();
        (await first.Clients.SingleAsync()).UserId = "operator";
        await first.SaveChangesAsync();
        var created = await Orders(first).CreateOrderAsync(1, Request(2), true);
        await second.Orders.LoadAsync();
        await Task.WhenAll(
            Orders(first).UpdateOrderStatusAsync(1, created.Id, OrderStatus.Preparing, "operator"),
            Orders(second).UpdateOrderStatusAsync(1, created.Id, OrderStatus.Preparing, "operator"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Orders(second).UpdateOrderStatusAsync(1, created.Id, OrderStatus.Cancelled, "operator"));
        Assert.False(await first.CustomerEmails.AnyAsync(e => e.Kind == CustomerEmailKind.Dispatched));
        await Task.WhenAll(
            Orders(first).UpdateOrderStatusAsync(1, created.Id, OrderStatus.OutForDelivery, "operator", SelfDelivery),
            Orders(second).UpdateOrderStatusAsync(1, created.Id, OrderStatus.OutForDelivery, "operator", SelfDelivery));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Orders(first).RecordDeliveryBookingAsync(1, created.Id, new("too-late")));
        await Task.WhenAll(
            Orders(first).UpdateOrderStatusAsync(1, created.Id, OrderStatus.Delivered, "operator"),
            Orders(second).UpdateOrderStatusAsync(1, created.Id, OrderStatus.Delivered, "operator"));
        await using var db = Open();
        var history = await db.OrderStatusChanges.OrderBy(change => change.Id).ToListAsync();
        Assert.Equal(new[] { OrderStatus.Preparing, OrderStatus.OutForDelivery, OrderStatus.Delivered }, history.Select(change => change.NewStatus));
        Assert.All(history, change => Assert.Equal("operator", change.ChangedByUserId));
        var order = await db.Orders.SingleAsync();
        Assert.Equal(OrderStatus.Delivered, order.Status);
        Assert.Equal(CustomerEmailState.Suppressed, (await db.CustomerEmails.SingleAsync(e => e.Kind == CustomerEmailKind.Dispatched)).State);
        Assert.Equal(InvoiceStatus.Unpaid, order.InvoiceStatus);
        Assert.Equal(2, (int)OrderStatus.Delivered);
        Assert.Equal(3, (int)OrderStatus.Cancelled);
        Assert.Equal(1, (int)OrderStatus.Pending);
        Assert.Equal(200, (await db.Invoices.SingleAsync()).Amount);
        Assert.Empty(db.ClientAccountTransactions);
        await AssertReconciledAsync(db, 3, "OpeningStock", "OrderPlaced");
    }

    [DisposableInventoryFact]
    public async Task CancellationSerializesWithBookingAndDispatch()
    {
        await using var first = Open();
        await using var second = Open();
        var client = await first.Clients.SingleAsync();
        client.UserId = "operator";
        await first.SaveChangesAsync();
        var orders = Orders(first);
        var competing = Orders(second);
        var pending = await orders.CreateOrderAsync(1, Request(1), false, onlineOnly: true);
        var request = new RequestCancellation(Guid.NewGuid(), CancellationReason.ChangedMind);
        var requestTask = orders.RequestCancellationAsync(1, pending.Id, "operator", false, request);
        var bookingTask = Record.ExceptionAsync(() => competing.RecordDeliveryBookingAsync(1, pending.Id, new("PORTER-RACE")));
        await Task.WhenAll(requestTask, bookingTask);
        var bookedFirst = await bookingTask == null;
        Assert.Equal(bookedFirst ? CancellationState.Requested : CancellationState.Completed, Assert.Single((await requestTask)!.History).State);
        if (bookedFirst)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                orders.DecideCancellationAsync(1, pending.Id, "operator", request.RequestId, new(CancellationDecision.Approve)));
            await orders.DecideCancellationAsync(1, pending.Id, "operator", request.RequestId,
                new(CancellationDecision.Approve, FulfillmentStopped: true));
        }

        var preparing = await orders.CreateOrderAsync(1, Request(1), false, onlineOnly: true);
        await orders.UpdateOrderStatusAsync(1, preparing.Id, OrderStatus.Preparing, "operator");
        var preparingRequest = request with { RequestId = Guid.NewGuid() };
        var taskCancel = Record.ExceptionAsync(() => orders.RequestCancellationAsync(1, preparing.Id, "operator", false, preparingRequest));
        var taskDispatch = Record.ExceptionAsync(() => competing.UpdateOrderStatusAsync(1, preparing.Id, OrderStatus.OutForDelivery, "operator", SelfDelivery));
        var outcomes = await Task.WhenAll(taskCancel, taskDispatch);
        Assert.Single(outcomes, outcome => outcome == null);
        Assert.Single(outcomes, outcome => outcome is InvalidOperationException);
        await using var db = Open();
        Assert.Single(await db.InventoryTransactions.Where(t => t.Reason == "OrderCancelled").ToListAsync());
        Assert.Equal(OrderStatus.Cancelled, (await db.Orders.FindAsync(pending.Id))!.Status);
        Assert.False(await db.CustomerEmails.AnyAsync(e => e.OrderId == pending.Id
            && e.Kind == CustomerEmailKind.CancellationRequested && e.State == CustomerEmailState.Pending));
        var dispatched = taskDispatch.Result == null;
        Assert.Equal(dispatched ? 1 : 0, await db.CustomerEmails.CountAsync(e => e.OrderId == preparing.Id
            && e.Kind == CustomerEmailKind.Dispatched));
        Assert.Equal(dispatched ? 0 : 1, await db.CustomerEmails.CountAsync(e => e.OrderId == preparing.Id
            && e.Kind == CustomerEmailKind.CancellationRequested));
    }

    [DisposableInventoryFact]
    public async Task PreparedAndReturnedStockNeverReentersSaleableInventory()
    {
        await using var db = Open();
        var orders = Orders(db);
        foreach (var dispatch in new[] { false, true })
        {
            var order = await orders.CreateOrderAsync(1, Request(1), false, onlineOnly: true);
            await orders.UpdateOrderStatusAsync(1, order.Id, OrderStatus.Preparing, "staff");
            if (dispatch)
            {
                await orders.UpdateOrderStatusAsync(1, order.Id, OrderStatus.OutForDelivery, "staff", SelfDelivery);
                await orders.RecordOperationAsync(1, order.Id, "staff", new(Guid.NewGuid(), 0, OperationType.DeliveryIssue,
                    "Goods returned", DeliveryIssue.Returned, DeliveryNext.ReviewCancellation, "No reply", DateTimeOffset.UtcNow));
            }
            await orders.RequestCancellationAsync(1, order.Id, "staff", true, new(Guid.NewGuid(), CancellationReason.Other, FulfillmentStopped: true));
            var last = await db.OrderOperations.Where(e => e.OrderId == order.Id).MaxAsync(e => (long?)e.Id) ?? 0;
            var loss = new RecordOperation(Guid.NewGuid(), last, OperationType.Disposition, "Inspected and discarded",
                Disposition: Disposition.Discarded, ProductId: 1, Quantity: 1);
            await orders.RecordOperationAsync(1, order.Id, "staff", loss);
            await Assert.ThrowsAsync<InvalidOperationException>(() => orders.RecordOperationAsync(1, order.Id, "staff", loss));
            Assert.Equal(OrderStatus.Cancelled, (await db.Orders.FindAsync(order.Id))!.Status);
        }
        Assert.Equal(2, await db.OrderOperations.CountAsync(e => e.Kind == OperationType.Disposition));
        await AssertReconciledAsync(db, 3, "OpeningStock", "OrderPlaced", "OrderPlaced");
    }

    [DisposableInventoryFact]
    public async Task ConcurrentPurchasesCannotBothConsumeLastStock()
    {
        await using var first = Open();
        await using var second = Open();
        await first.Products.LoadAsync();
        await second.Products.LoadAsync();
        var results = await Task.WhenAll(TryPurchase(first, onlineOnly: true), TryPurchase(second, onlineOnly: false));
        Assert.Single(results, result => result is null);
        Assert.Single(results, result => result is InvalidOperationException error
            && error.Message.Contains("Insufficient stock", StringComparison.Ordinal));
        await using var db = Open();
        Assert.Equal(1, await db.Orders.CountAsync());
        Assert.Equal(1, await db.Invoices.CountAsync());
        await AssertReconciledAsync(db, 1, "OpeningStock", "OrderPlaced");
    }

    [DisposableInventoryFact]
    public async Task PurchaseAndManualAdjustmentKeepBothDeltasEvenWithStaleTrackedProducts()
    {
        await using var purchase = Open();
        await using var adjustment = Open();
        await purchase.Products.LoadAsync();
        await adjustment.Products.LoadAsync();
        await Task.WhenAll(Orders(purchase).CreateOrderAsync(1, Request(4), true),
            new InventoryService(adjustment).AdjustStock(1, 1, 3, "StockIn", null, "operator"));
        await using var db = Open();
        await AssertReconciledAsync(db, 4, "OpeningStock", "OrderPlaced", "StockIn");
    }

    [DisposableInventoryFact]
    public async Task ProductEditorRejectsStaleQuantityAndRecordsAcceptedChange()
    {
        await using var editor = Open();
        await editor.Products.LoadAsync();
        await using var adjustment = Open();
        await new InventoryService(adjustment).AdjustStock(1, 1, -2, "Manual", null, "operator");
        var edit = new Product { Id = 1, Name = "Renamed", SKU = "P1", Quantity = 7, Price = 100 };
        await Assert.ThrowsAsync<BusinessConflictException>(() => new ProductService(editor).UpdateProductAsync(1, edit, 5));
        Assert.True(await new ProductService(editor).UpdateProductAsync(1, edit, 3, "operator"));
        await using var db = Open();
        await AssertReconciledAsync(db, 7, "OpeningStock", "Manual", "ProductQuantityEdit");
        Assert.Equal("operator", (await db.InventoryTransactions.SingleAsync(x => x.Reason == "ProductQuantityEdit")).CreatedByUserId);
    }

    [DisposableInventoryFact]
    public async Task ConcurrentAndRetriedCancellationRestoresStockAndCreditOnce()
    {
        await using var first = Open();
        var accounts = new ClientAccountService(first);
        await accounts.RecordAdvancePaymentAsync(1, 1, new AdminCreateAdvancePaymentRequest { Amount = 50, PaymentMethod = PaymentMethod.Cash });
        var request = Request(2.5m);
        request.ApplyCreditAmount = 30;
        var order = await Orders(first).CreateOrderAsync(1, request, true);
        Assert.True(await new ProductService(first).UpdateProductAsync(1,
            new Product { Id = 1, Name = "Paneer", SKU = "P1", Price = 100, Quantity = 2, IsActive = true }, 2.5m));
        await using var second = Open();
        await second.Orders.LoadAsync();
        await Task.WhenAll(Orders(first).UpdateOrderStatusAsync(1, order.Id, OrderStatus.Cancelled, "operator"),
            Orders(second).UpdateOrderStatusAsync(1, order.Id, OrderStatus.Cancelled, "operator"));
        await Orders(second).UpdateOrderStatusAsync(1, order.Id, OrderStatus.Cancelled, "operator");
        await using var db = Open();
        Assert.Equal(OrderStatus.Cancelled, (await db.Orders.SingleAsync()).Status);
        Assert.Equal(30, (await db.ClientAccountTransactions.SingleAsync(t => t.Type == ClientAccountTransactionType.CreditRestored)).Amount);
        Assert.Equal(50, await new ClientAccountService(db).GetAvailableCreditAsync(1, 1));
        await AssertReconciledAsync(db, 4.5m, "OpeningStock", "OrderPlaced", "ProductQuantityEdit", "OrderCancelled");
    }

    [DisposableInventoryFact]
    public async Task ConcurrentInvoiceEndpointsCannotSettleTheSameOutstandingBalance()
    {
        await using var first = Open();
        await using var second = Open();
        var order = await Orders(first).CreateOrderAsync(1, Request(1), true);
        await second.Orders.LoadAsync();
        var results = await Task.WhenAll(
            Record.ExceptionAsync(() => Admin(first).CreateInvoiceAsync(1, Payment(order.Id, 80), "operator")),
            Record.ExceptionAsync(() => new InvoiceService(second).CreateInvoiceAsync(1,
                new Invoice { OrderId = order.Id, Amount = 80, PaymentMethod = PaymentMethod.UPI }, "operator")));
        Assert.Single(results, r => r is null);
        Assert.Single(results, r => r is InvalidOperationException);
        await using var db = Open();
        Assert.Equal(80, (await db.Orders.SingleAsync()).AmountPaid);
        Assert.Equal(80, (await db.InvoicePaymentAllocations.SingleAsync()).Amount);
        Assert.Equal(2, await db.Invoices.CountAsync());
    }

    [DisposableInventoryFact]
    public async Task InvoiceSeriesAllocatesDistinctNumbersAcrossIndependentTransactions()
    {
        await using var first = Open();
        await using var second = Open();
        await using var snapshot = await second.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        Assert.Empty(await second.Invoices.ToListAsync());
        var left = await Orders(first).CreateOrderAsync(1, Request(1), true);
        var rightNumber = await FinancialWrite.NextInvoiceNumberAsync(second);
        Assert.Equal("INV0001", left.InvoiceNumber);
        Assert.Equal("INV0002", rightNumber);
        await snapshot.RollbackAsync();
        var right = await Orders(second).CreateOrderAsync(1, Request(1), true);
        Assert.Equal("INV0003", right.InvoiceNumber);
        Assert.Equal(2, await first.Invoices.Select(i => i.InvoiceNumber).Distinct().CountAsync());
    }

    [DisposableInventoryFact]
    public async Task MonthlyAndRangeCollectionsExcludeInvoiceFaceValuesAndCountProcessedRefundsOnce()
    {
        await using var db = Open();
        var first = await Orders(db).CreateOrderAsync(1, Request(1), true);
        var second = await Orders(db).CreateOrderAsync(1, Request(1), true);
        var receipt = await Admin(db).CreateInvoiceAsync(1, Payment(first.Id, 80), "operator");
        var other = await Admin(db).CreateInvoiceAsync(1, Payment(second.Id, 45), "operator");
        var february = new DateTime(2026, 2, 3, 1, 0, 0, DateTimeKind.Utc);
        var march = february.AddMonths(1);
        var source = await db.Invoices.FindAsync(receipt.Id);
        var otherSource = await db.Invoices.FindAsync(other.Id);
        source!.CreatedUtc = february;
        source.ReferenceNumber = "payment_fixture";
        otherSource!.CreatedUtc = february;
        source.PaymentMethod = PaymentMethod.Razorpay;
        var order = await db.Orders.FindAsync(first.Id);
        order!.Status = OrderStatus.Delivered;
        var checkout = new RazorpayCheckout { Id = Guid.NewGuid(), TenantId = 1, ClientId = 1, OrderId = first.Id };
        db.RazorpayCheckouts.Add(checkout);
        db.RazorpayRefunds.AddRange(Refund("partial", 1250, RazorpayRefundStatus.Processed),
            Refund("remainder", 6750, RazorpayRefundStatus.Processed), Refund("failed", 500, RazorpayRefundStatus.Failed));
        await db.SaveChangesAsync();

        var service = Admin(db);
        await Assert.ThrowsAsync<BusinessConflictException>(() =>
            service.CreateOrderAdjustmentAsync(1, first.Id, new() { Amount = 10, Type = OrderAdjustmentType.Discount, Reason = "Fixture" }));
        Assert.Empty(await db.OrderAdjustments.ToListAsync());
        Assert.Empty(await db.ClientAccountTransactions.ToListAsync());
        order.Status = OrderStatus.Cancelled;
        await db.SaveChangesAsync();
        Assert.Equal(125m, (await service.GetTotalForRangeAsync(1, february, february.AddDays(1))).Total);
        Assert.Equal(-80m, (await service.GetTotalForRangeAsync(1, march, march.AddDays(1))).Total);
        Assert.Equal(45m, (await service.GetTotalForRangeAsync(1, february, march.AddDays(1))).Total);
        var monthly = await service.GetMonthlyRevenueAsync(1, 2026);
        Assert.Equal(125m, monthly[1].Total);
        Assert.Equal(-80m, monthly[2].Total);
        Assert.Equal(0m, (await service.GetTotalForRangeAsync(2, february, march.AddDays(1))).Total);
        Assert.Equal(0m, (await service.GetOrdersAsync(1, OrderStatus.Cancelled)).Single().RemainingAmount);

        RazorpayRefund Refund(string id, long paise, RazorpayRefundStatus status) => new()
        {
            Id = id, Checkout = checkout, PaymentId = source.ReferenceNumber!, PaymentInvoiceId = source.Id,
            AmountPaise = paise, Status = status, ObservedUtc = march
        };
    }

    [DisposableInventoryFact]
    public async Task ConcurrentWholesaleOrdersCannotConsumeTheSameCredit()
    {
        await using var first = Open();
        await using var second = Open();
        await new ClientAccountService(first).RecordAdvancePaymentAsync(1, 1, Advance(90));
        var left = Request(1);
        var right = Request(1);
        left.ApplyCreditAmount = right.ApplyCreditAmount = 60;
        var results = await Task.WhenAll(
            Record.ExceptionAsync(() => Orders(first).CreateOrderAsync(1, left, true)),
            Record.ExceptionAsync(() => Orders(second).CreateOrderAsync(1, right, true)));
        Assert.Single(results, r => r is null);
        Assert.Single(results, r => r is InvalidOperationException);
        await using var db = Open();
        Assert.Equal(30, await new ClientAccountService(db).GetAvailableCreditAsync(1, 1));
        Assert.Equal(60, (await db.InvoicePaymentAllocations.SingleAsync()).Amount);
        Assert.Equal(60, (await db.Orders.SingleAsync()).AppliedCreditAmount);
        await AssertReconciledAsync(db, 4, "OpeningStock", "OrderPlaced");
    }

    [DisposableInventoryFact]
    public async Task FailedFinancialWriteReleasesKeyAndConcurrentChangedPayloadCannotReplay()
    {
        await using var first = Open();
        await using var second = Open();
        var order = await Orders(first).CreateOrderAsync(1, Request(1), true);
        var key = Guid.NewGuid().ToString();
        await Assert.ThrowsAsync<InvalidOperationException>(() => FinancialWrite.ExecuteAsync(first, 1, key,
            () => Admin(first).CreateInvoiceAsync(1, Payment(order.Id, 10.001m), "operator")));
        var results = await Task.WhenAll(
            Record.ExceptionAsync(() => FinancialWrite.ExecuteAsync(first, 1, key,
                () => Admin(first).CreateInvoiceAsync(1, Payment(order.Id, 10), "operator"))),
            Record.ExceptionAsync(() => FinancialWrite.ExecuteAsync(second, 1, key,
                () => Admin(second).CreateInvoiceAsync(1, Payment(order.Id, 20), "operator"))));
        Assert.Single(results, r => r is null);
        Assert.Single(results, r => r is BusinessConflictException);
        await using var db = Open();
        var allocation = await db.InvoicePaymentAllocations.SingleAsync();
        Assert.Contains(allocation.Amount, new[] { 10m, 20m });
        Assert.Equal(allocation.Amount, (await db.Orders.SingleAsync()).AmountPaid);
        Assert.Single(await db.Set<FinancialOperation>().ToListAsync());
    }

    [DisposableInventoryFact]
    public async Task ConcurrentAdjustmentsCreditOnlyTheAcceptedOverpayment()
    {
        await using var first = Open();
        await using var second = Open();
        var order = await Orders(first).CreateOrderAsync(1, Request(1), true);
        await Orders(first).UpdateOrderStatusAsync(1, order.Id, OrderStatus.Preparing, "operator");
        await Orders(first).UpdateOrderStatusAsync(1, order.Id, OrderStatus.OutForDelivery, "operator", SelfDelivery);
        await Orders(first).UpdateOrderStatusAsync(1, order.Id, OrderStatus.Delivered, "operator");
        await Admin(first).CreateInvoiceAsync(1, Payment(order.Id, 100), "operator");
        var adjustment = new AdminCreateOrderAdjustmentRequest { Type = OrderAdjustmentType.Discount, Amount = 60, Reason = "Test" };
        var results = await Task.WhenAll(
            Record.ExceptionAsync(() => Admin(first).CreateOrderAdjustmentAsync(1, order.Id, adjustment)),
            Record.ExceptionAsync(() => Admin(second).CreateOrderAdjustmentAsync(1, order.Id, adjustment)));
        Assert.Single(results, r => r is null);
        Assert.Single(results, r => r is InvalidOperationException);
        await using var db = Open();
        Assert.Equal(60, (await db.OrderAdjustments.SingleAsync()).Amount);
        Assert.Equal(60, await new ClientAccountService(db).GetAvailableCreditAsync(1, 1));
    }

    [DisposableInventoryFact]
    public async Task AdvanceAndManualPaymentReconcileEarlierConsolidatedSettlement()
    {
        await using var first = Open();
        await using var second = Open();
        (await first.Clients.FindAsync(1))!.BillingMode = ClientBillingMode.Consolidated;
        await first.SaveChangesAsync();
        var order = await Orders(first).CreateOrderAsync(1, Request(1), true);
        await Orders(first).UpdateOrderStatusAsync(1, order.Id, OrderStatus.Preparing, "operator");
        await Orders(first).UpdateOrderStatusAsync(1, order.Id, OrderStatus.OutForDelivery, "operator", SelfDelivery);
        await Orders(first).UpdateOrderStatusAsync(1, order.Id, OrderStatus.Delivered, "operator");
        var admin = Admin(first);
        await admin.CreateInvoiceAsync(1, Payment(order.Id, 20), "operator");
        var consolidated = await admin.CreateConsolidatedInvoiceAsync(1, 1,
            new ConsolidatedInvoiceRequest { FromDate = DateTime.Today, ToDate = DateTime.Today }, "operator");
        Assert.Equal(20, consolidated.SettledAmount);
        await Task.WhenAll(admin.RecordAdvancePaymentAsync(1, 1, Advance(40)),
            Admin(second).CreateInvoiceAsync(1, Payment(order.Id, 40), "operator"));
        await using var db = Open();
        Assert.Equal(100, (await db.Orders.SingleAsync()).AmountPaid);
        Assert.Equal(InvoiceStatus.Paid, (await db.Invoices.SingleAsync(i => i.IsConsolidated)).Status);
        Assert.Equal(100, await db.InvoicePaymentAllocations.SumAsync(a => a.Amount));
        Assert.Equal(0, await new ClientAccountService(db).GetAvailableCreditAsync(1, 1));
    }

    [DisposableInventoryFact]
    public async Task LegacySalesRejectForeignReferencesAndFinancialBypasses()
    {
        await using var db = Open();
        db.Tenants.Add(new Tenant { Id = 2, Code = "other", Name = "Other" });
        db.Clients.Add(new Client { Id = 2, TenantId = 2, Name = "Other", ReferenceName = "Other" });
        db.Products.Add(new Product { Id = 2, TenantId = 2, Name = "Other", SKU = "Other", Quantity = 5 });
        await db.SaveChangesAsync();
        var sales = new SaleService(db, new TenantOne(), new InventoryService(db));
        await Assert.ThrowsAsync<InvalidOperationException>(() => sales.CreateSaleAsync(SaleRequest(2, 1)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => sales.CreateSaleAsync(SaleRequest(1, 2)));
        var sale = await sales.CreateSaleAsync(SaleRequest(1, 1));
        await Assert.ThrowsAsync<BusinessConflictException>(() => sales.DeleteSaleAsync(sale.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => sales.UpdatePaymentStatusAsync(sale.Id, "Paid"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => sales.ProcessPaymentAsync(sale.Id, -1, "Cash", null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => sales.ProcessPaymentAsync(sale.Id, 101, "Cash", null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => sales.ProcessPaymentAsync(sale.Id, 20, "Razorpay", null));
        Assert.Equal("PartiallyPaid", (await sales.ProcessPaymentAsync(sale.Id, 40, "BankTransfer", "BANK1")).PaymentStatus);
        Assert.Equal("Paid", (await sales.ProcessPaymentAsync(sale.Id, 60, "UPI", "UPI2")).PaymentStatus);
        Assert.Single(await db.Sales.ToListAsync());
        Assert.Equal(4, (await db.Products.FindAsync(1))!.Quantity);
        Assert.Equal(5, (await db.Products.FindAsync(2))!.Quantity);
        Assert.Equal(-1, (await db.InventoryTransactions.SingleAsync(i => i.ReferenceType == "Sale")).QuantityDelta);
        Assert.Equal(100, (await db.Clients.FindAsync(1))!.TotalPurchases);
    }

    private static Sale SaleRequest(int clientId, int productId) => new()
    {
        ClientId = clientId, SubTotal = 100, TotalAmount = 100,
        SaleItems = [new SaleItem { ProductId = productId, Quantity = 1, UnitPrice = 100, TotalPrice = 100 }]
    };

    private sealed class TenantOne : ICurrentTenantService
    {
        public int? TenantId => 1;
        public bool HasTenant => true;
        public int GetTenantIdOrDefault(int defaultTenantId) => 1;
    }

    private ApplicationDbContext Open() => new(options);

    private static AdminService Admin(ApplicationDbContext db) => new(db, Orders(db), new ClientAccountService(db));

    private static AdminCreateInvoiceRequest Payment(int orderId, decimal amount) =>
        new() { OrderId = orderId, Amount = amount, PaymentMethod = PaymentMethod.Cash };

    private static AdminCreateAdvancePaymentRequest Advance(decimal amount) =>
        new() { Amount = amount, PaymentMethod = PaymentMethod.UPI };

    private static OrderService Orders(ApplicationDbContext db) =>
        new(db, new InventoryService(db), new OrderPricingService(db), new ClientAccountService(db));

    private static MultiOrderRequest Request(decimal quantity) => new()
    {
        ClientId = 1, Items = [new OrderLineRequest { ProductId = 1, Quantity = quantity }],
        ShippingAddress = new AddressRequest { Name = "Buyer", Line1 = "House 1", City = "Test", State = "Haryana", Pincode = "111111" }
    };

    private static Task<Exception?> TryPurchase(ApplicationDbContext db, bool onlineOnly) =>
        Record.ExceptionAsync(() => Orders(db).CreateOrderAsync(1, Request(4), !onlineOnly, onlineOnly));

    private static async Task AssertReconciledAsync(ApplicationDbContext db, decimal quantity, params string[] reasons)
    {
        var ledger = await db.InventoryTransactions.ToListAsync();
        Assert.Equal(reasons.Order(), ledger.Select(t => t.Reason).Order());
        Assert.Equal(quantity, ledger.Sum(t => t.QuantityDelta));
        Assert.Equal(quantity, (await db.Products.SingleAsync()).Quantity);
    }

    private sealed class DisposableInventoryFactAttribute : FactAttribute
    {
        public DisposableInventoryFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DatabaseVariable)))
                Skip = $"Set {DatabaseVariable} to a disposable loopback PostgreSQL cluster.";
        }
    }
}
