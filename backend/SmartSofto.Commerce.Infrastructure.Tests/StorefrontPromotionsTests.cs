using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure.Identity;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Infrastructure.Tests;

public sealed class StorefrontPromotionsTests
{
    [Fact]
    public void PaiseAllocationIsExactAndDeterministicAcrossMixedGstLines()
    {
        var pricing = new OrderPricingResult
        {
            Lines = [Line(2, 10m, 5m), Line(1, 10m, 18m), Line(3, 10m, 0m)]
        };
        StorefrontPromotions.Allocate(pricing.Lines, 1m);
        Assert.Equal([0.33m, 0.34m, 0.33m], pricing.Lines.Select(x => x.DiscountAmount).ToArray());
        Assert.Equal(29m, pricing.Lines.Sum(x => x.LineNet));
        var snapshot = pricing.Lines.Select(x => OrderService.CreateOrderItemSnapshot(x, "Haryana", "Delhi", 1)).ToArray();
        Assert.Equal(29m, snapshot.Sum(x => x.TaxableAmount + x.IgstAmount + x.CgstAmount + x.SgstAmount));
    }

    [Fact]
    public void HouseholdMatchingKeepsUnitAndHouseNumbersAndRequiresReviewWhenAmbiguous()
    {
        var expected = StorefrontPromotions.NormalizeHousehold(Address("Flat 22, House 14-A"));
        Assert.NotNull(expected);
        Assert.Equal(expected, StorefrontPromotions.NormalizeHousehold(Address("Apartment No. 22 House 14-A")));
        Assert.Equal(expected, StorefrontPromotions.NormalizeHousehold(Address("House 14-A Unit 22")));
        Assert.NotEqual(expected, StorefrontPromotions.NormalizeHousehold(Address("Flat 23 House 14-A")));
        Assert.NotEqual(expected, StorefrontPromotions.NormalizeHousehold(Address("Flat 22 House 15-A")));
        Assert.Null(StorefrontPromotions.NormalizeHousehold(Address("Flat 22 Flat 23 House 14-A")));
        Assert.Null(StorefrontPromotions.NormalizeHousehold(Address("Main Road near Park")));
    }

    [Fact]
    public async Task FieldbookConsumedOffer()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        db.Users.AddRange(User(1, "one", "1"), User(1, "two", "2"));
        db.StorefrontCoupons.Add(Intro(1));
        await db.SaveChangesAsync();
        var address = Address("Flat 22 House 14-A");
        var purchase = await Evaluate(Service(db), 1, "one", 1, "INTRO", address);
        Assert.NotNull(purchase.CouponId);
        purchase.State = PurchaseState.Completed;
        db.StorefrontPurchases.Add(purchase);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        foreach (var (actor, client) in new[] { ("one", 1), ("two", 2) })
            Assert.Null((await Evaluate(Service(db), 1, actor, client, "INTRO", address)).CouponId);
        Assert.Equal("INTRO", (await db.StorefrontPurchases.SingleAsync()).CouponCode);
        Assert.Equal("INTRO", (await Evaluate(Service(db), 1, "two", 2, "INTRO", Address("Flat 23 House 14-A"))).CouponCode);
    }

    [Fact]
    public async Task PriorNonCouponPurchaseBlocksHouseholdAndAccountButIsolatedAcrossTenants()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        db.Users.AddRange(User(1, "one", "1"), User(1, "two", "2"), User(2, "three", "3"));
        db.StorefrontCoupons.AddRange(Intro(1), Intro(2));
        await db.SaveChangesAsync();
        var promotions = Service(db);
        var address = Address("Flat 22 House 14-A");
        var first = await Evaluate(promotions, 1, "one", 1, null, address);
        first.State = PurchaseState.Completed;
        db.StorefrontPurchases.Add(first);
        await db.SaveChangesAsync();
        Assert.Null(first.CouponId);
        Assert.Null((await Evaluate(promotions, 1, "one", 1, "INTRO", Address("House 17"))).CouponId);
        Assert.Null((await Evaluate(promotions, 1, "two", 2, "INTRO", address)).CouponId);
        var otherTenant = await Evaluate(promotions, 2, "three", 3, "INTRO", address);
        Assert.NotEqual(first.HouseholdFingerprint, otherTenant.HouseholdFingerprint);
        Assert.Equal("INTRO", otherTenant.CouponCode);
        var distinctUnit = await Evaluate(promotions, 1, "two", 2, "INTRO", Address("Flat 23 House 14-A"));
        Assert.Equal("INTRO", distinctUnit.CouponCode);

        var offline = new StorefrontPromotions(db, Settings(), TimeProvider.System, false);
        Assert.Null((await Evaluate(offline, 2, "three", 3, "INTRO", address)).CouponId);
    }

    [Fact]
    public async Task WelcomeRequiresVerificationAndRetainsIdentityAcrossSessionsAndPhoneChanges()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var user = User(1, "one", "1");
        user.PhoneNumberConfirmed = false;
        db.Users.Add(user);
        db.StorefrontCoupons.Add(Intro(1));
        db.DeliveryZones.Add(new DeliveryZone { TenantId = 1, Name = "Test", IsActive = true,
            Pins = [new DeliveryZonePin { TenantId = 1, PinCode = "111111" }] });
        await db.SaveChangesAsync();
        var address = Address("House 10");
        var pricing = new OrderPricingResult { Lines = [Line(1, 10, 5)] };
        Task<PromotionQuote?> Offer() => Service(db).WelcomeAsync(1, "one", 0, address, pricing, default);
        Assert.Null(await Offer());
        Assert.Null((await Evaluate(Service(db), 1, "one", 1, "INTRO", address)).CouponId);
        user.PhoneNumberConfirmed = true;
        await db.SaveChangesAsync();
        Assert.Equal("INTRO", (await Offer())!.Code);
        Assert.Equal(1m, (await Offer())!.Discount);
        Assert.Equal(10m, pricing.Lines.Single().LineNet);
        Assert.Empty(db.StorefrontPurchases);
        var purchase = await Evaluate(Service(db), 1, "one", 1, "INTRO", address);
        purchase.State = PurchaseState.Completed;
        db.StorefrontPurchases.Add(purchase);
        user.PhoneNumber = "+919876543219";
        await db.SaveChangesAsync();
        Assert.Null(await Offer());
        Assert.Null((await Evaluate(Service(db), 1, "one", 2, "INTRO", Address("House 19"))).CouponId);
    }

    public sealed class DisposablePostgresFactAttribute : FactAttribute
    {
        public DisposablePostgresFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FRESHMOOZ_PROMOTIONS_TEST_POSTGRES")))
                Skip = "Requires a disposable loopback PostgreSQL database.";
        }
    }

    [DisposablePostgresFact]
    public async Task ConcurrentCampaignAndHouseholdReservationsHaveOneWinner()
    {
        var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("FRESHMOOZ_PROMOTIONS_TEST_POSTGRES"));
        Assert.Equal("127.0.0.1", connection.Host);
        Assert.Equal("freshmooz_promotions_concurrency", connection.Database);
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(connection.ConnectionString).Options;
        await using var seed = new ApplicationDbContext(options);
        await seed.Database.EnsureCreatedAsync();
        seed.Users.AddRange(User(1, "pg-one", "4"), User(1, "pg-two", "5"));
        var first = Intro(1);
        var second = Intro(1);
        second.Code = "OTHERINTRO";
        var general = new StorefrontCoupon { TenantId = 1, Code = "GENERAL", IsActive = true,
            Kind = CouponKind.FixedAmount, Value = 1, CampaignLimit = 1 };
        var phoneCoupon = new StorefrontCoupon { TenantId = 1, Code = "PHONE", IsActive = true,
            Kind = CouponKind.FixedAmount, Value = 1, RestrictDeliveryPhone = true };
        seed.StorefrontCoupons.AddRange(first, second, general, phoneCoupon);
        await seed.SaveChangesAsync();
        var address = Address("Unit 22 House 14-A");

        async Task<bool> Reserve(string userId, int clientId, string code, AddressRequest shipping)
        {
            await using var db = new ApplicationDbContext(options);
            await using var tx = await db.Database.BeginTransactionAsync();
            var promotions = Service(db);
            await promotions.LockTenantAsync(1, default);
            var purchase = await Evaluate(promotions, 1, userId, clientId, code, shipping);
            if (!purchase.CouponId.HasValue) return false;
            db.StorefrontPurchases.Add(purchase);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return true;
        }

        Assert.Single((await Task.WhenAll(Reserve("pg-one", 1, "INTRO", address),
            Reserve("pg-two", 2, "OTHERINTRO", address))).Where(x => x));
        // Use independent customers and addresses to isolate the capacity invariant.
        Assert.Single((await Task.WhenAll(Reserve("pg-three", 3, "GENERAL", Address("House 33")),
            Reserve("pg-four", 4, "GENERAL", Address("House 44")))).Where(x => x));
        var firstPhone = Address("House 40");
        firstPhone.Phone = "+91 98765 43210";
        var secondPhone = Address("House 41");
        secondPhone.Phone = "09876543210";
        Assert.Single((await Task.WhenAll(Reserve("pg-five", 5, "PHONE", firstPhone),
            Reserve("pg-six", 6, "PHONE", secondPhone))).Where(x => x));
        var held = await seed.StorefrontPurchases.SingleAsync(x => x.CouponId == phoneCoupon.Id);
        Assert.Matches("^[A-F0-9]{64}$", held.DeliveryPhoneFingerprint);
        Service(seed).ReleaseReservation(held, held.UserId);
        await seed.SaveChangesAsync();
        Assert.Null(held.DeliveryPhoneFingerprint);
        Assert.True(await Reserve("pg-seven", 7, "PHONE", firstPhone));
        Assert.Equal(4, await seed.StorefrontPurchases.CountAsync());
    }

    [Fact]
    public async Task RestrictedCouponUsesHistoricalCheckoutPhoneAcrossAccountsWithoutRequiringVerifiedMobile()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var campaign = new StorefrontCoupon { TenantId = 1, Code = "WELCOME15", IsActive = true,
            Kind = CouponKind.Percentage, Value = 15, CustomerLimit = 1, RestrictDeliveryPhone = true };
        db.StorefrontCoupons.Add(campaign);
        await db.SaveChangesAsync();
        var accepted = Address("House 14");
        accepted.Phone = "+91 98765 43210";
        var checkout = new RazorpayCheckout { Id = Guid.NewGuid(), TenantId = 1, ClientId = 1, UserId = "one",
            RequestJson = System.Text.Json.JsonSerializer.Serialize(new MultiOrderRequest { ShippingAddress = accepted }) };
        db.RazorpayCheckouts.Add(checkout);
        db.StorefrontPurchases.Add(new StorefrontPurchase { TenantId = 1, CouponId = campaign.Id, UserId = "one", ClientId = 1,
            CheckoutId = checkout.Id, State = PurchaseState.Completed });
        await db.SaveChangesAsync();

        var promotions = new StorefrontPromotions(db, Settings(), TimeProvider.System, false);
        var other = Address("House 30");
        other.Phone = "09876543210";
        Assert.Null((await Evaluate(promotions, 1, "two", 2, campaign.Code, other)).CouponId);
        other.Phone = "9876543211";
        var purchase = await Evaluate(promotions, 1, "two", 2, campaign.Code, other);
        Assert.Equal(campaign.Id, purchase.CouponId);
        Assert.Null(purchase.MobileFingerprint);
        Assert.NotNull(purchase.DeliveryPhoneFingerprint);
        other.Phone = null;
        Assert.Null((await Evaluate(promotions, 1, "two", 2, campaign.Code, other)).CouponId);
    }

    private static StorefrontPromotions Service(ApplicationDbContext db) =>
        new(db, Settings(), TimeProvider.System, true);

    private static PromotionSettings Settings() => new()
    {
        IdentityKeyBase64 = Convert.ToBase64String(new byte[32]), EnableIntroductoryCampaigns = true
    };

    private static Task<StorefrontPurchase> Evaluate(StorefrontPromotions promotions, int tenant, string user, int client,
        string? code, AddressRequest address) => promotions.EvaluateAsync(tenant, user, client, code, address.Pincode, address,
            new OrderPricingResult { Lines = [Line(1, 10, 5)] }, true, default);

    private static PricingLineResult Line(int id, decimal amount, decimal gst) => new()
    {
        ProductId = id, UnitPrice = amount, Quantity = 1, LineGross = amount, LineNet = amount, GstRate = gst
    };

    private static StorefrontCoupon Intro(int tenant) => new()
    {
        TenantId = tenant, Code = "INTRO", IsActive = true, FirstOrderOnly = true, RestrictHousehold = true,
        Kind = CouponKind.FixedAmount, Value = 1
    };

    private static AddressRequest Address(string line1) => new()
    {
        Line1 = line1 + " Main Road", City = "Gurugram", State = "Haryana", Pincode = "111111"
    };

    private static ApplicationUser User(int tenant, string id, string suffix) => new()
    {
        Id = id, TenantId = tenant, EmailConfirmed = true, NormalizedEmail = $"{id.ToUpperInvariant()}@TEST.INVALID",
        PhoneNumber = $"+91987654321{suffix}", PhoneNumberConfirmed = true,
        EmailVerifiedAtUtc = DateTimeOffset.UtcNow, MobileVerifiedAtUtc = DateTimeOffset.UtcNow
    };
}
