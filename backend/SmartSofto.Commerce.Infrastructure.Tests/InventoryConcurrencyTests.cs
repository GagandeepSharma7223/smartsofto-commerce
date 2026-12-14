using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Application.Exceptions;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure.Identity;
using SmartSofto.Commerce.Infrastructure.Services;
using Xunit;

namespace SmartSofto.Commerce.Infrastructure.Tests;

public sealed class InventoryConcurrencyTests : IAsyncLifetime
{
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

    private ApplicationDbContext Open() => new(options);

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
