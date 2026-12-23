using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Options;
using Npgsql;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure.Identity;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Infrastructure.Tests;

public sealed class RazorpayCheckoutTests
{
    private static readonly HandoverRequest SelfDelivery = new(Guid.NewGuid(), "Self");
    [Theory]
    [InlineData(19899, 49, 199, 39)]
    [InlineData(19900, 39, 399, 19)]
    [InlineData(39899, 39, 399, 19)]
    [InlineData(39900, 19, 599, 0)]
    [InlineData(59899, 19, 599, 0)]
    [InlineData(59900, 0, null, null)]
    public void PriorityFeesUseDiscountedMerchandiseSubtotal(int netPaise, int fee, int? next, int? nextFee)
    {
        var zone = new DeliveryZone { Id = 1, GstTreatment = "Proportional", DeliveryCharge = 99,
            PriorityDeliveryJson = JsonSerializer.Serialize(new PriorityDeliverySettings("Test window")) };
        var quote = new OrderPricingResult { Lines = [new() { LineGross = 650m, LineNet = netPaise / 100m, GstRate = 5 }] };
        DeliveryPinSettings.ApplyZone(quote, "111111", zone, "Priority");
        Assert.Equal((decimal)fee, quote.Delivery!.DeliveryCharge);
        Assert.Equal(netPaise / 100m + fee, quote.Total);
        var priority = Assert.Single(quote.Delivery.Options!, option => option.Method == "Priority");
        Assert.Equal((decimal?)next, priority.NextThreshold);
        Assert.Equal((decimal?)nextFee, priority.NextCharge);
        DeliveryPinSettings.ApplyZone(quote, "111111", zone, "Flexible");
        Assert.Equal(0m, quote.Delivery!.DeliveryCharge);
        Assert.Equal("Within 24 hours", quote.Delivery.Window);
        Assert.Empty(quote.Delivery.TaxLines);
    }

    [Fact]
    public async Task PriorityCheckoutRejectsStaleFeeAndKeepsAcceptedWindowAfterCapture()
    {
        await using var f = await Fixture.CreateAsync();
        var zone = await f.Context.DeliveryZones.SingleAsync();
        zone.GstTreatment = "Proportional";
        zone.PriorityDeliveryJson = JsonSerializer.Serialize(new PriorityDeliverySettings("Test window"));
        await f.Context.SaveChangesAsync();
        var request = new RazorpayCheckoutService.StartRequest([new(1, 1)], null,
            new AddressRequest { State = "Haryana", City = "Gurugram", Line1 = "House 1", Phone = "9876543210", Pincode = "111111" },
            DeliveryMethod: "Priority", ExpectedAmountPaise: 30000);
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Checkout.StartAsync(1, "buyer", "priority", request, default));
        Assert.Equal(0, f.Gateway.OrdersCreated);
        request = request with { ExpectedAmountPaise = 33900 };
        var started = await f.Checkout.StartAsync(1, "buyer", "priority", request, default);
        zone.PriorityDeliveryJson = JsonSerializer.Serialize(new PriorityDeliverySettings("Changed window"));
        await f.Context.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Checkout.StartAsync(1, "buyer", "priority", request, default));
        f.Gateway.Amount = started.AmountPaise;
        Assert.Equal("completed", (await f.Verify(started.CheckoutId))!.Status);
        var order = await f.Context.Orders.SingleAsync();
        var delivery = DeliveryPinSettings.FromOrder(order)!;
        Assert.Equal("Priority", delivery.Method);
        Assert.Equal("Test window", delivery.Window);
        Assert.Equal(39m, delivery.DeliveryCharge);
        Assert.Equal(339m, order.AmountPaid);
    }

    [RefundPostgresFact]
    public async Task PriorityCancellationUsesAcceptedTierAndRetainsSellerWaiver()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var zone = await f.Context.DeliveryZones.SingleAsync();
        zone.PriorityDeliveryJson = JsonSerializer.Serialize(new PriorityDeliverySettings("Test window"));
        await f.Context.SaveChangesAsync();
        var id = await LineOrder(f, deliveryMethod: "Priority");
        zone.PriorityDeliveryJson = JsonSerializer.Serialize(new PriorityDeliverySettings("Changed", 80, 60, 40));
        await f.Context.SaveChangesAsync();
        var service = Fixture.Orders(f.Context);
        var input = new LineRequest(2, Guid.NewGuid(), "Unavailable item");
        var customer = JsonSerializer.SerializeToElement(await service.LineChangeAsync(1, id, "buyer", false, input));
        var seller = JsonSerializer.SerializeToElement(await service.LineChangeAsync(1, id, "operator", true, input));
        Assert.Equal(259m, customer.GetProperty("Remaining").GetDecimal());
        Assert.Equal(401m, customer.GetProperty("Refund").GetDecimal());
        Assert.Equal(220m, seller.GetProperty("Remaining").GetDecimal());
        Assert.Equal(440m, seller.GetProperty("Refund").GetDecimal());
    }

    [Theory]
    [InlineData("Separate", "Haryana")]
    [InlineData("Separate", "Delhi")]
    [InlineData("Proportional", "Haryana")]
    [InlineData("Proportional", "Delhi")]
    public async Task PaidDeliveryReconcilesFromCartThroughInvoiceAfterSettingsChange(string mode, string state)
    {
        await using var f = await Fixture.CreateAsync();
        var zone = await f.Context.DeliveryZones.SingleAsync();
        var origin = await f.Context.SellerProfiles.SingleAsync();
        origin.State = state == "Haryana" && mode == "Separate" ? "IN-HR" : state;
        origin.GstStateCode = state == "Delhi" ? "07" : "06";
        zone.PriorityDeliveryJson = JsonSerializer.Serialize(new PriorityDeliverySettings("Within 2 hours", Below599: 37.13m));
        zone.MinimumOrder = 500m;
        zone.GstTreatment = mode;
        if (mode == "Separate")
        {
            zone.ServiceGstRate = 18m;
            zone.SacCode = "996812";
        }
        var product = await f.Context.Products.SingleAsync();
        product.Price = 250m;
        product.GstRate = 5m;
        await f.Context.SaveChangesAsync();
        var quote = await Fixture.Orders(f.Context).PriceCartAsync(1, new PriceCartRequest
        {
            Items = [new() { ProductId = 1, Quantity = 2 }],
            DeliveryMethod = "Priority",
            ShippingAddress = new AddressRequest { Pincode = "111111", State = "06", City = "Gurgaon", Line1 = "House 1" }
        }, onlineOnly: true);
        Assert.True(quote.Delivery!.CanCheckout);
        Assert.Equal(537.13m, quote.Total);
        Assert.Equal(23.81m + (mode == "Separate" ? 5.66m : 1.77m), quote.Taxes);
        var started = await f.Checkout.StartAsync(1, "buyer", "paid-delivery",
            new([new(1, 2)], null, new AddressRequest { State = "Haryana", City = "Gurugram", Line1 = "House 1", Phone = "9876543210", Pincode = "111111" },
                ExpectedAmountPaise: 53713, DeliveryMethod: "Priority"), default);
        Assert.Equal(53713, started.AmountPaise);
        (await f.Context.SellerProfiles.SingleAsync()).State = "Changed after acceptance";
        zone.GstTreatment = null;
        zone.DeliveryCharge = 0;
        await f.Context.SaveChangesAsync();
        f.Gateway.Amount = started.AmountPaise;
        Assert.Equal("completed", (await f.Verify(started.CheckoutId))!.Status);
        var order = await f.Context.Orders.Include(o => o.Items).SingleAsync();
        var emails = await f.Context.CustomerEmails.OrderBy(e => e.Kind).ToListAsync();
        Assert.Equal(new[] { CustomerEmailKind.OrderConfirmed, CustomerEmailKind.Invoice }, emails.Select(e => e.Kind));
        Assert.All(emails, e => { Assert.Equal("buyer", e.UserId); Assert.Equal(order.Id, e.OrderId); });
        Assert.Single(order.Items);
        Assert.Equal(quote.Total, order.AmountPaid);
        Assert.Equal(quote.Total, (await f.Context.Invoices.SingleAsync(i => i.IsBillingDocument)).Amount);
        var rows = InvoicePdfService.BuildRows(order);
        Assert.Equal(quote.Total, rows.Sum(r => r.Total));
        Assert.Equal(quote.Taxes, rows.Sum(r => r.CgstAmount + r.SgstAmount + r.IgstAmount));
        var fee = rows.Last();
        Assert.Equal(mode == "Separate" ? "996812" : null, fee.HsnCode);
        Assert.Equal(37.13m, fee.Total);
        Assert.Equal(quote.Delivery.TaxLines.Single().IgstAmount, fee.IgstAmount);
        Assert.Equal(state == "Delhi", rows.First().IgstAmount > 0);
        Assert.Equal(fee.Total, fee.TaxableAmount + fee.CgstAmount + fee.SgstAmount + fee.IgstAmount);
        Assert.Equal(state == "Delhi", fee.IgstAmount > 0);
        Assert.Equal(state == "Haryana", fee.CgstAmount > 0 && fee.SgstAmount > 0);
        Assert.Equal(quote.Total, InvoicePdfService.BuildConsolidatedGroups([order]).Single().Rows.Sum(r => r.Total));
    }

    [Fact]
    public async Task UnpaidRetryRejectsDeliveryTaxChangeAtSamePriceAndCapturedPaymentUsesOriginalTax()
    {
        await using var f = await Fixture.CreateAsync();
        var zone = await f.Context.DeliveryZones.SingleAsync();
        zone.PriorityDeliveryJson = JsonSerializer.Serialize(new PriorityDeliverySettings("Within 2 hours", Below599: 31.25m));
        (await f.Context.Products.SingleAsync()).Price = 250m;
        zone.GstTreatment = "Separate";
        zone.ServiceGstRate = 12m;
        zone.SacCode = "996812";
        await f.Context.SaveChangesAsync();

        var started = await f.Start(expected: 53125, method: "Priority");
        Assert.Equal(started, await f.Start(expected: 53125, method: "Priority"));
        zone.ServiceGstRate = 18m;
        await f.Context.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => f.Start(expected: 53125, method: "Priority"));
        Assert.Equal("Delivery tax changed. Start a new checkout.", error.Message);
        Assert.Equal(1, f.Gateway.OrdersCreated);

        f.Gateway.Amount = started.AmountPaise;
        Assert.Equal("completed", (await f.Verify(started.CheckoutId))!.Status);
        var order = await f.Context.Orders.SingleAsync();
        Assert.Equal(531.25m, order.AmountPaid);
        Assert.Equal(12m, Assert.Single(DeliveryPinSettings.FromOrder(order)!.TaxLines).GstRate);
    }

    [Fact]
    public async Task FreeDeliveryCaptureUsesAcceptedSupplierJurisdictionAndMerchandiseTax()
    {
        await using var f = await Fixture.CreateAsync();
        var product = await f.Context.Products.SingleAsync();
        product.GstRate = 5m;
        product.HsnCode = "0406";
        await f.Context.SaveChangesAsync();

        var started = await f.Start();
        Assert.Equal(60000, started.AmountPaise);
        var seller = await f.Context.SellerProfiles.SingleAsync();
        seller.State = "Delhi";
        seller.GstStateCode = "07";
        product.GstRate = 18m;
        product.Price = 450m;
        product.HsnCode = "9999";
        await f.Context.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => f.Start());
        Assert.Contains("Supplier GST jurisdiction changed", error.Message);

        Assert.Equal("completed", (await f.Verify(started.CheckoutId))!.Status);
        var item = await f.Context.OrderItems.SingleAsync();
        Assert.Equal("0406", item.HsnCode);
        Assert.Equal(571.43m, item.TaxableAmount);
        Assert.Equal(14.29m, item.CgstAmount);
        Assert.Equal(14.28m, item.SgstAmount);
        Assert.Equal(0m, item.IgstAmount);
        Assert.Equal(600m, item.LineTotal);
    }

    [Fact]
    public async Task ProportionalDeliveryUsesDiscountedWeightsAndStablePaiseRoundingIncludingExemptLines()
    {
        await using var f = await Fixture.CreateAsync();
        var zone = await f.Context.DeliveryZones.SingleAsync();
        zone.GstTreatment = "Proportional";
        zone.MinimumOrder = 300;
        zone.FreeDeliveryThreshold = 301;
        zone.DeliveryCharge = 10.01m;
        await f.Context.SaveChangesAsync();
        var pricing = new OrderPricingResult { Lines = [
            new() { ProductId = 3, LineNet = 100, GstRate = 12 },
            new() { ProductId = 1, LineNet = 200, GstRate = 0 },
            new() { ProductId = 2, LineNet = 100, GstRate = 5 }
        ] };
        await DeliveryPinSettings.ApplyToQuoteAsync(f.Context, 1, "111111", pricing);
        Assert.Equal(0m, pricing.Delivery!.IncludedGst);
        Assert.Empty(pricing.Delivery.TaxLines);
        StorefrontPromotions.Allocate([pricing.Lines[1]], 100m);
        await DeliveryPinSettings.ApplyToQuoteAsync(f.Context, 1, "111111", pricing);
        Assert.True(pricing.Delivery.CanCheckout);
        Assert.Equal(310.01m, pricing.Total);
        var lines = pricing.Delivery.TaxLines;
        Assert.Equal(new decimal[] { 3.34m, 3.34m, 3.33m }, lines.Select(line => line.Amount));
        Assert.Equal(lines[0].Amount, lines[0].TaxableAmount);
        pricing.Lines.Reverse();
        pricing.Lines[0].LineNet = 50m;
        pricing.Lines.Add(new PricingLineResult { ProductId = 4, LineNet = 50m, GstRate = 5 });
        await DeliveryPinSettings.ApplyToQuoteAsync(f.Context, 1, "111111", pricing);
        Assert.Equal(lines, pricing.Delivery.TaxLines);
        pricing.Lines[0].LineNet -= 0.01m;
        await DeliveryPinSettings.ApplyToQuoteAsync(f.Context, 1, "111111", pricing);
        Assert.Equal(0.01m, pricing.Delivery.MinimumOrderShortfall);
        Assert.False(pricing.Delivery.CanCheckout);
    }

    [Fact]
    public async Task CouponAmountReconcilesWithGstAndSurvivesCapturedRecovery()
    {
        await using var f = await Fixture.CreateAsync();
        f.Context.StorefrontCoupons.Add(new StorefrontCoupon
        {
            TenantId = 1, Code = "TEST", Kind = CouponKind.FixedAmount, Value = 100.01m,
            MinimumOrder = 600m, CampaignLimit = 1, IsActive = true, ProductGroupId = 1
        });
        (await f.Context.Products.SingleAsync()).GstRate = 5m;
        await f.Context.SaveChangesAsync();
        var started = await f.Start(coupon: " test ", expected: 49999);
        f.Gateway.Amount = started.AmountPaise;
        Assert.Equal(49999, started.AmountPaise);
        Assert.Equal(started, await f.Start(coupon: "TEST", expected: 49999));
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Start(coupon: "TEST", key: "other", expected: 49999));

        var coupon = await f.Context.StorefrontCoupons.SingleAsync();
        coupon.IsActive = false;
        coupon.Value = 1;
        var zone = await f.Context.DeliveryZones.SingleAsync();
        zone.IsActive = false;
        (await f.Context.Products.SingleAsync()).Price = 900m;
        await f.Context.SaveChangesAsync();
        f.Gateway.Amount = started.AmountPaise;
        await f.Webhook("payment.captured");
        Assert.Equal("completed", (await f.Verify(started.CheckoutId))!.Status);
        var order = await f.Context.Orders.Include(x => x.Items).SingleAsync();
        var item = Assert.Single(order.Items);
        var invoice = await f.Context.Invoices.SingleAsync(x => x.IsBillingDocument);
        var redemption = await f.Context.StorefrontPurchases.SingleAsync();
        Assert.Equal(499.99m, order.TotalAmount);
        Assert.Equal(order.TotalAmount, invoice.Amount);
        Assert.Equal(order.TotalAmount, item.LineTotal);
        Assert.Equal(order.TotalAmount, item.TaxableAmount + item.CgstAmount + item.SgstAmount + item.IgstAmount);
        Assert.Equal(100.01m, item.DiscountAmount);
        Assert.Equal(100.01m, Assert.Single(InvoicePdfService.BuildRows(order)).Discount);
        Assert.Equal(PurchaseState.Completed, redemption.State);
        Assert.Equal(order.Id, redemption.OrderId);
        Assert.Equal(100.01m, redemption.Discount);
    }

    [Theory]
    [InlineData("absent")]
    [InlineData("expired")]
    [InlineData("inactive")]
    [InlineData("ineligible")]
    [InlineData("archived")]
    public async Task RejectedCouponQuotesRegularPriorityPriceAndDoesNotBlockCheckout(string reason)
    {
        await using var f = await Fixture.CreateAsync();
        var zone = await f.Context.DeliveryZones.SingleAsync();
        zone.GstTreatment = "Proportional";
        zone.PriorityDeliveryJson = JsonSerializer.Serialize(new PriorityDeliverySettings(MinimumMinutes: 60, MaximumMinutes: 120));
        if (reason != "absent")
            f.Context.StorefrontCoupons.Add(new() {
                TenantId = 1, Code = "SAVE", Kind = CouponKind.FixedAmount, Value = 10,
                IsActive = reason != "inactive", EndsUtc = reason == "expired" ? DateTime.UtcNow.AddDays(-1) : null,
                ArchivedUtc = reason == "archived" ? DateTime.UtcNow : null, MinimumOrder = reason == "ineligible" ? 500 : 0
            });
        await f.Context.SaveChangesAsync();
        var promotion = new StorefrontPromotions(f.Context, new PromotionSettings(), TimeProvider.System, false);
        var orders = new OrderService(f.Context, new InventoryService(f.Context), new OrderPricingService(f.Context),
            new ClientAccountService(f.Context), promotions: promotion);
        var address = new AddressRequest { State = "Haryana", City = "Gurugram", Line1 = "House 1", Phone = "9876543210", Pincode = "111111" };
        var quote = await orders.PriceCartAsync(1, new PriceCartRequest {
            Items = [new() { ProductId = 1, Quantity = 1 }], ShippingAddress = address,
            CouponCode = "SAVE", DeliveryMethod = "Priority"
        }, onlineOnly: true, userId: "buyer");
        Assert.False(quote.Promotion!.Applied);
        Assert.Equal(339m, quote.Total);
        Assert.Equal("1 hour to 2 hours", quote.Delivery!.Window);
        var input = new RazorpayCheckoutService.StartRequest([new(1, 1)], null, address, "SAVE",
            ExpectedAmountPaise: 32900, DeliveryMethod: "Priority");
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Checkout.StartAsync(1, "buyer", "fallback", input, default));
        Assert.Equal(0, f.Gateway.OrdersCreated);
        var order = await f.Checkout.StartAsync(1, "buyer", "fallback", input with { ExpectedAmountPaise = 33900 }, default);
        Assert.Equal(33900L, order.AmountPaise);
        Assert.Null((await f.Context.StorefrontPurchases.SingleAsync()).CouponId);
    }

    [Fact]
    public async Task FailedPaymentKeepsCapacityAndZeroValueCannotReachRazorpay()
    {
        await using var f = await Fixture.CreateAsync();
        var coupon = new StorefrontCoupon { TenantId = 1, Code = "TEST", IsActive = true,
            Kind = CouponKind.Percentage, Value = 100, CampaignLimit = 1 };
        f.Context.Add(coupon);
        await f.Context.SaveChangesAsync();
        Assert.Contains("checkout total changed", (await Assert.ThrowsAsync<InvalidOperationException>(() => f.Start(coupon: "TEST", expected: 0))).Message);
        Assert.Equal(0, f.Gateway.OrdersCreated);
        Assert.Empty(f.Context.StorefrontPurchases);
        coupon.Value = 5;
        await f.Context.SaveChangesAsync();
        var started = await f.Start(coupon: "TEST", expected: 57000);
        f.Gateway.Amount = started.AmountPaise;
        f.Gateway.Status = "failed";
        f.Gateway.Captured = false;
        await f.Webhook("payment.failed");
        Assert.Equal(PurchaseState.Reserved, (await f.Context.StorefrontPurchases.SingleAsync()).State);
        Assert.Contains("existing payment", (await Assert.ThrowsAsync<InvalidOperationException>(() => f.Start(coupon: "TEST", key: "other"))).Message);
        f.Gateway.Status = "captured";
        f.Gateway.Captured = true;
        await f.Webhook("payment.captured");
        Assert.Equal(PurchaseState.Completed, (await f.Context.StorefrontPurchases.SingleAsync()).State);
    }

    [Fact]
    public async Task DeliveryUsesDiscountedSubtotalAndFreeDeliveryCouponOnlyWaivesTheFee()
    {
        await using var f = await Fixture.CreateAsync();
        var zone = await f.Context.DeliveryZones.SingleAsync();
        zone.PriorityDeliveryJson = JsonSerializer.Serialize(new PriorityDeliverySettings("Within 2 hours"));
        (await f.Context.Products.SingleAsync()).Price = 290m;
        f.Context.StorefrontCoupons.AddRange(
            new StorefrontCoupon { TenantId = 1, Code = "MERCH", Kind = CouponKind.FixedAmount, Value = 1, IsActive = true },
            new StorefrontCoupon { TenantId = 1, Code = "SHIP", Kind = CouponKind.FreeDelivery, IsActive = true });
        await f.Context.SaveChangesAsync();
        Assert.Contains("Paid delivery", (await Assert.ThrowsAsync<InvalidOperationException>(() => f.Start(coupon: "MERCH", expected: 57900, method: "Priority"))).Message);
        zone.GstTreatment = "Proportional";
        zone.MinimumOrder = 581m;
        await f.Context.SaveChangesAsync();
        Assert.Contains("minimum order", (await Assert.ThrowsAsync<InvalidOperationException>(() => f.Start(coupon: "SHIP", expected: 58000, method: "Priority"))).Message);
        zone.MinimumOrder = 580m;
        await f.Context.SaveChangesAsync();
        var started = await f.Start(coupon: "SHIP", expected: 58000, method: "Priority");
        Assert.Equal(58000, started.AmountPaise);
        var snapshot = JsonSerializer.Deserialize<OrderPricingResult>((await f.Context.RazorpayCheckouts.SingleAsync()).PricingJson);
        Assert.True(snapshot!.Promotion!.FreeDelivery);
        Assert.Equal(0m, snapshot.Delivery!.DeliveryCharge);
        Assert.Equal(0m, snapshot.DiscountTotal);
    }

    [Fact]
    public async Task EnabledContactVerificationStopsNewGatewayOrdersUntilAccountIsVerified()
    {
        await using var f = await Fixture.CreateAsync();
        f.Verification.RequireEmail = true;
        f.Verification.RequireMobile = true;
        Assert.Contains("email", (await Assert.ThrowsAsync<InvalidOperationException>(() => f.Start())).Message);
        var account = await f.Context.Users.SingleAsync(u => u.Id == "buyer");
        account.Email = "buyer@fixture.invalid";
        account.NormalizedEmail = "BUYER@FIXTURE.INVALID";
        account.EmailConfirmed = true;
        account.EmailVerifiedAtUtc = DateTimeOffset.UtcNow;
        await f.Context.SaveChangesAsync();
        Assert.Contains("mobile", (await Assert.ThrowsAsync<InvalidOperationException>(() => f.Start())).Message);
        Assert.Equal(0, f.Gateway.OrdersCreated);
        Assert.Empty(f.Context.RazorpayCheckouts);

        account.PhoneNumber = "+919876543210";
        account.PhoneNumberConfirmed = true;
        account.MobileVerifiedAtUtc = DateTimeOffset.UtcNow;
        await f.Context.SaveChangesAsync();
        Assert.Equal(60000, (await f.Start()).AmountPaise);
    }

    [Fact]
    public async Task ContactVerificationDoesNotInterruptCapturedWebhookRecovery()
    {
        await using var f = await Fixture.CreateAsync();
        var started = await f.Start();
        f.Verification.RequireEmail = true;
        f.Verification.RequireMobile = true;
        await f.Webhook("payment.captured");
        Assert.Equal("completed", (await f.Verify(started.CheckoutId))!.Status);
        Assert.Equal(600m, (await f.Context.Orders.SingleAsync()).TotalAmount);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task UnsupportedOrUnconfiguredDeliveryDoesNotCreateGatewayOrder(bool saved, bool emptySettings)
    {
        await using var f = await Fixture.CreateAsync();
        if (emptySettings)
        {
            f.Context.DeliveryZones.Remove(await f.Context.DeliveryZones.SingleAsync());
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

        var zone = await f.Context.DeliveryZones.SingleAsync();
        zone.IsActive = false;
        zone.MinimumOrder = 999;
        zone.DeliveryCharge = 40;
        (await f.Context.ClientAddresses.SingleAsync()).PostalCode = "222222";
        await f.Context.SaveChangesAsync();

        var rejected = await Assert.ThrowsAsync<InvalidOperationException>(() => f.Start(addressId: addressId));
        Assert.Equal(DeliveryPinSettings.UnavailableMessage, rejected.Message);
        Assert.Equal(1, f.Gateway.OrdersCreated);
        Assert.Equal("completed", (await f.Verify(started.CheckoutId))!.Status);
        Assert.Equal("111111", (await f.Context.Orders.SingleAsync()).ShippingPostalCode);
        var savedQuote = JsonSerializer.Deserialize<DeliveryQuote>((await f.Context.Orders.SingleAsync()).DeliveryPricingJson!);
        Assert.Equal(0m, savedQuote!.DeliveryCharge);
        Assert.Equal(0m, savedQuote.MinimumOrder);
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
    public async Task SingleProductOrderBelowMinimumDoesNotSaveAnAddressOrAnOrder()
    {
        await using var f = await Fixture.CreateAsync();
        (await f.Context.DeliveryZones.SingleAsync()).MinimumOrder = 500;
        await f.Context.SaveChangesAsync();
        var orders = new OrderService(f.Context, new InventoryService(f.Context),
            new OrderPricingService(f.Context), new ClientAccountService(f.Context));
        var rejected = await Assert.ThrowsAsync<InvalidOperationException>(() => orders.CreateOrderAsync(1, new()
        {
            ClientId = 1,
            ProductId = 1,
            Quantity = 1,
            ShippingAddress = new AddressRequest { State = "Haryana", Pincode = "111111" },
        }, false, onlineOnly: true));
        Assert.Contains("minimum order", rejected.Message);
        Assert.Empty(f.Context.ClientAddresses);
        Assert.Empty(f.Context.Orders);
        Assert.Empty(f.Context.InventoryTransactions);
    }

    [Theory]
    [InlineData(" 111-111 ", "111111")]
    [InlineData("11111", null)]
    [InlineData("11111a", null)]
    [InlineData("०१११११", null)]
    public void NormalizesOnlySixAsciiDigits(string input, string? expected) =>
        Assert.Equal(expected, DeliveryPinSettings.Normalize(input));

    [Theory]
    [InlineData(600.01, 600, false, 0.01)]
    [InlineData(600, 600.01, true, 0)]
    [InlineData(600, 600, true, 0)]
    [InlineData(599, 599, true, 0)]
    public async Task CartAndCheckoutUseTheSameDeliveryThresholds(decimal minimum, decimal freeThreshold,
        bool allowed, decimal shortfall)
    {
        await using var f = await Fixture.CreateAsync();
        var zone = await f.Context.DeliveryZones.SingleAsync();
        zone.MinimumOrder = minimum;
        zone.DeliveryCharge = 50;
        zone.FreeDeliveryThreshold = freeThreshold;
        (await f.Context.Products.SingleAsync()).GstRate = 5m;
        await f.Context.SaveChangesAsync();
        var service = new OrderService(f.Context, new InventoryService(f.Context), new OrderPricingService(f.Context),
            new ClientAccountService(f.Context));
        var request = new PriceCartRequest { Items = [new() { ProductId = 1, Quantity = 2 }] };
        var merchandise = await service.PriceCartAsync(1, request, onlineOnly: true);
        Assert.Null(merchandise.Delivery);
        Assert.Equal(600m, merchandise.Total);
        var addressId = await f.AddAddressAsync("111111");
        request.ShippingAddressId = addressId;
        request.DeliveryMethod = "Flexible";
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.PriceCartAsync(1, request, onlineOnly: true, userId: "another-user"));
        var quote = await service.PriceCartAsync(1, request, onlineOnly: true, userId: "buyer");
        Assert.Equal(shortfall, quote.Delivery!.MinimumOrderShortfall);
        Assert.Null(quote.Delivery.FreeDeliveryRemaining);
        Assert.Equal(allowed, quote.Delivery.CanCheckout);
        Assert.Equal(600m, quote.Total);
        Assert.Equal(28.57m, quote.Taxes);
        if (!allowed)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => f.Start(addressId: addressId));
            Assert.Equal(0, f.Gateway.OrdersCreated);
            Assert.Empty(f.Context.RazorpayCheckouts);
            return;
        }
        Assert.Equal(0m, quote.Delivery.DeliveryCharge);
        var started = await f.Start(addressId: addressId);
        Assert.Equal(quote.Total * 100m, started.AmountPaise);
        await f.Verify(started.CheckoutId);
        var snapshot = await f.Context.OrderItems.AsNoTracking().SingleAsync();
        Assert.Equal(quote.Taxes, snapshot.CgstAmount + snapshot.SgstAmount + snapshot.IgstAmount);
        Assert.Equal("Buyer", (await f.Context.Orders.SingleAsync()).ShippingName);
        Assert.Equal(quote.Total, (await f.Context.Orders.SingleAsync()).TotalAmount);
        Assert.Equal(quote.Total, (await f.Context.Invoices.SingleAsync(invoice => invoice.IsBillingDocument)).Amount);
        Assert.Single(f.Context.OrderItems);
    }

    [Fact]
    public async Task CapturedCheckoutWithPreZonePricingStillFulfillsAtItsOriginalTotal()
    {
        await using var f = await Fixture.CreateAsync();
        var started = await f.Start();
        var attempt = await f.Context.RazorpayCheckouts.SingleAsync();
        var oldPricing = JsonNode.Parse(attempt.PricingJson)!.AsObject();
        Assert.True(oldPricing.Remove(nameof(OrderPricingResult.Delivery)));
        attempt.PricingJson = oldPricing.ToJsonString();
        (await f.Context.DeliveryZones.SingleAsync()).IsActive = false;
        (await f.Context.Products.SingleAsync()).Price = 999m;
        await f.Context.SaveChangesAsync();

        Assert.Equal("completed", (await f.Verify(started.CheckoutId))!.Status);
        var order = await f.Context.Orders.SingleAsync();
        Assert.Null(order.DeliveryPricingJson);
        Assert.Equal(600m, order.TotalAmount);
        Assert.Equal(order.TotalAmount, (await f.Context.Invoices.SingleAsync(invoice => invoice.IsBillingDocument)).Amount);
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
        var orders = Fixture.Orders(f.Context);
        Assert.Equal(OrderStatus.Pending, order.Status);
        await orders.UpdateOrderStatusAsync(1, order.Id, OrderStatus.Preparing, "operator");
        await orders.UpdateOrderStatusAsync(1, order.Id, OrderStatus.OutForDelivery, "operator", SelfDelivery);
        await orders.UpdateOrderStatusAsync(1, order.Id, OrderStatus.OutForDelivery, "operator", SelfDelivery);
        Assert.Single(await f.Context.CustomerEmails.Where(e => e.Kind == CustomerEmailKind.Dispatched).ToListAsync());
        await orders.UpdateOrderStatusAsync(1, order.Id, OrderStatus.Delivered, "operator");
        await orders.UpdateOrderStatusAsync(1, order.Id, OrderStatus.Delivered, "operator");
        Assert.Single(await f.Context.CustomerEmails.Where(e => e.Kind == CustomerEmailKind.Delivered).ToListAsync());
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
    [InlineData("INR", 60001, "order_sample", "pay_sample")]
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
    public async Task SignedProviderEventsForAnUnknownCheckoutCannotWriteLocalRecords()
    {
        await using var f = await Fixture.CreateAsync();
        var started = await f.Start();
        var payment = Encoding.UTF8.GetBytes("""
            {"event":"payment.captured","payload":{"payment":{"entity":{"id":"pay_other","order_id":"order_other"}}}}
            """);
        await f.Checkout.HandleWebhookAsync(payment, Sign(payment, "webhook-secret"), default);
        Assert.Equal(0, f.Gateway.PaymentFetches);

        f.Gateway.OrderId = "order_other";
        await f.RefundWebhook("refund.processed", "rfnd_other", 100);
        await f.Webhook("order.paid");

        Assert.Equal(started.CheckoutId, (await f.Context.RazorpayCheckouts.SingleAsync()).Id);
        Assert.Empty(f.Context.Orders);
        Assert.Empty(f.Context.RazorpayRefunds);
        Assert.Empty(f.Context.InventoryTransactions);
    }

    [Fact]
    public async Task AuthorizationFailureAndFailedPaymentCanRetryOnSameGatewayOrder()
    {
        await using var f = await Fixture.CreateAsync();
        var started = await f.Start();
        f.Gateway.Status = "authorized";
        f.Gateway.Captured = false;
        Assert.Equal("verifying", (await f.Verify(started.CheckoutId))!.Status);
        f.Gateway.Status = "failed";
        await f.Webhook("payment.failed");
        Assert.Equal("failed", (await f.Start()).Status);
        Assert.Equal("pay_sample", (await f.Context.RazorpayCheckouts.SingleAsync()).LastFailedPaymentId);
        Assert.Empty(f.Context.Orders);
        Assert.Empty(f.Context.CustomerEmails);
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
        Assert.Equal(2, await f.Context.CustomerEmails.CountAsync());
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

    [RefundPostgresFact]
    public async Task RefundsIncludePaidDeliveryAndKeepTheAcceptedGstInvoice()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var zone = await f.Context.DeliveryZones.SingleAsync();
        zone.PriorityDeliveryJson = JsonSerializer.Serialize(new PriorityDeliverySettings("Within 2 hours", Below599: 31.25m));
        (await f.Context.Products.SingleAsync()).Price = 250m;
        zone.GstTreatment = "Separate";
        zone.ServiceGstRate = 12m;
        zone.SacCode = "996812";
        await f.Context.SaveChangesAsync();
        var started = await f.Start(expected: 53125, method: "Priority");
        f.Gateway.Amount = started.AmountPaise;
        var orderId = (await f.Verify(started.CheckoutId))!.OrderId!.Value;
        var orders = Fixture.Orders(f.Context);
        f.Gateway.AmountRefunded = 50000;
        f.Gateway.Refunds["rfnd_items"] = (50000, "processed", "INR", "pay_sample");
        await f.RefundWebhook("refund.processed", "rfnd_items", 50000);
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.UpdateOrderStatusAsync(1, orderId, OrderStatus.Cancelled, "buyer"));
        var request = new RequestCancellation(Guid.NewGuid(), CancellationReason.ChangedMind);
        var approved = await orders.RequestCancellationAsync(1, orderId, "buyer", false, request);
        Assert.Equal(CancellationState.Approved, Assert.Single(approved!.History).State);
        Assert.Equal(31.25m, approved.RefundableAmount);
        Assert.Equal(CancellationRefundState.Queued, approved.RefundState);
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.UpdateOrderStatusAsync(1, orderId, OrderStatus.Preparing, "operator"));
        f.Gateway.Refunds["rfnd_fee"] = (3125, "pending", "INR", "pay_sample");
        await f.RefundWebhook("refund.created", "rfnd_fee", 3125);
        Assert.Equal(CancellationRefundState.Pending, (await orders.GetCancellationAsync(1, orderId, "operator", true))!.RefundState);
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.DecideCancellationAsync(1, orderId, "operator",
            request.RequestId, new(CancellationDecision.Complete)));
        f.Gateway.Refunds["rfnd_fee"] = (3125, "failed", "INR", "pay_sample");
        await f.RefundWebhook("refund.failed", "rfnd_fee", 3125);
        var failed = (await orders.GetCancellationAsync(1, orderId, "operator", true))!;
        Assert.Equal(CancellationRefundState.Failed, failed.RefundState);
        Assert.Equal(CancellationState.Approved, Assert.Single(failed.History).State);
        Assert.Equal(8m, (await f.Context.Products.SingleAsync()).Quantity);
        f.Gateway.AmountRefunded = 53125;
        f.Gateway.Status = "refunded";
        f.Gateway.Refunds["rfnd_fee"] = (3125, "processed", "INR", "pay_sample");
        await f.RefundWebhook("refund.processed", "rfnd_fee", 3125);
        await using var sibling = f.Open();
        await Task.WhenAll(
            f.ProcessRefund(orderId, request.RequestId, db: sibling),
            f.ProcessRefund(orderId, request.RequestId));
        var detail = await orders.GetOrderAsync(1, orderId, "buyer", false);
        Assert.Equal(531.25m, detail!.Refunds.Sum(r => r.Amount));
        Assert.Equal(31.25m, detail.Delivery!.DeliveryCharge);
        Assert.Equal(531.25m, (await f.Context.Invoices.SingleAsync(i => i.IsBillingDocument)).Amount);
        Assert.Equal(10m, (await f.Context.Products.AsNoTracking().SingleAsync()).Quantity);
        Assert.Single(f.Context.InventoryTransactions, t => t.Reason == "OrderCancelled");
    }

    [RefundPostgresFact]
    public async Task FullyRefundedFulfillmentRequiresStaffConfirmationAndPreservesDeliveredHistory()
    {
        foreach (var status in new[] { OrderStatus.Preparing, OrderStatus.OutForDelivery, OrderStatus.Delivered })
        {
            await using var f = await Fixture.CreateAsync(postgres: true);
            var started = await f.Start();
            var id = (await f.Verify(started.CheckoutId))!.OrderId!.Value;
            var orders = Fixture.Orders(f.Context);
            await orders.UpdateOrderStatusAsync(1, id, OrderStatus.Preparing, "operator");
            if (status != OrderStatus.Preparing) await orders.UpdateOrderStatusAsync(1, id, OrderStatus.OutForDelivery, "operator", SelfDelivery);
            if (status == OrderStatus.Delivered) await orders.UpdateOrderStatusAsync(1, id, OrderStatus.Delivered, "operator");

            f.Gateway.AmountRefunded = started.AmountPaise;
            f.Gateway.Status = "refunded";
            f.Gateway.Refunds["rfnd_full"] = (started.AmountPaise, "processed", "INR", "pay_sample");
            await f.RefundWebhook("refund.processed", "rfnd_full", started.AmountPaise);
            var request = new RequestCancellation(Guid.NewGuid(), CancellationReason.Other);
            if (status != OrderStatus.Preparing)
            {
                Assert.Equal(CancellationAction.Support, (await orders.GetCancellationAsync(1, id, "buyer", false))!.Action);
                await Assert.ThrowsAsync<InvalidOperationException>(() => orders.RequestCancellationAsync(1, id, "buyer", false, request));
            }
            await Assert.ThrowsAsync<InvalidOperationException>(() => orders.RequestCancellationAsync(1, id, "operator", true, request));
            f.Context.ChangeTracker.Clear();
            if (status == OrderStatus.Delivered)
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() => orders.RequestCancellationAsync(1, id, "operator", true, request with { FulfillmentStopped = true }));
                Assert.Equal(OrderStatus.Delivered, (await f.Context.Orders.SingleAsync()).Status);
                Assert.Equal(8m, (await f.Context.Products.SingleAsync()).Quantity);
            }
            else
            {
                var next = status == OrderStatus.Preparing ? OrderStatus.OutForDelivery : OrderStatus.Delivered;
                await Assert.ThrowsAsync<InvalidOperationException>(() => orders.UpdateOrderStatusAsync(1, id, next, "operator", next == OrderStatus.OutForDelivery ? SelfDelivery : null));
                var result = await orders.RequestCancellationAsync(1, id, "operator", true, request with { FulfillmentStopped = true });
                Assert.Equal(CancellationState.Approved, Assert.Single(result!.History).State);
                await f.ProcessRefund(id, request.RequestId);
                Assert.Equal(CancellationState.Completed, Assert.Single((await orders.GetCancellationAsync(1, id, "operator", true))!.History).State);
                Assert.Equal(8m, (await f.Context.Products.AsNoTracking().SingleAsync()).Quantity);
                Assert.False(await f.Context.InventoryTransactions.AnyAsync(t => t.Reason == "OrderCancelled"));
            }
        }
    }

    [RefundPostgresFact]
    public async Task RefundsReconcileOnceOutOfOrderAndRequireFullConfirmationBeforeCancellation()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var started = await f.Start();
        var verified = (await f.Verify(started.CheckoutId))!;
        var orderId = verified.OrderId!.Value;
        var orders = Fixture.Orders(f.Context);
        f.Gateway.Refunds["rfnd_first"] = (20000, "pending", "INR", "pay_sample");
        await f.RefundWebhook("refund.created", "rfnd_first", 20000);
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.UpdateOrderStatusAsync(1, orderId, OrderStatus.Preparing, "staff"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.RecordDeliveryBookingAsync(1, orderId, new("TEST")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.UpdateOrderStatusAsync(1, orderId, OrderStatus.Cancelled, "buyer"));
        Assert.Equal(8m, (await f.Context.Products.SingleAsync()).Quantity);
        f.Gateway.Refunds["rfnd_first"] = (20000, "failed", "INR", "pay_sample");
        await f.RefundWebhook("refund.failed", "rfnd_first", 20000);
        Assert.Equal(RazorpayRefundStatus.Failed, (await f.Context.RazorpayRefunds.SingleAsync()).Status);
        Assert.False(await f.Context.CustomerEmails.AnyAsync(e => e.Kind == CustomerEmailKind.Refund));

        f.Gateway.AmountRefunded = 20000;
        f.Gateway.Refunds["rfnd_first"] = (20000, "processed", "INR", "pay_sample");
        await using var sibling = f.Open();
        var retry = f.CreateCheckout(sibling);
        await Task.WhenAll(
            f.RefundWebhook("refund.processed", "rfnd_first", 20000),
            f.RefundWebhook("refund.created", "rfnd_first", 20000, checkout: retry));
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.UpdateOrderStatusAsync(1, orderId, OrderStatus.Cancelled, "buyer"));
        var detail = await orders.GetOrderAsync(1, orderId, "buyer", false);
        Assert.Equal(200m, Assert.Single(detail!.Refunds).Amount);

        f.Gateway.AmountRefunded = 60000;
        f.Gateway.Refunds["rfnd_excess"] = (50000, "processed", "INR", "pay_sample");
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.RefundWebhook("refund.processed", "rfnd_excess", 50000));
        f.Gateway.Status = "refunded";
        f.Gateway.Refunds["rfnd_final"] = (40000, "processed", "INR", "pay_sample");
        await f.RefundWebhook("refund.processed", "rfnd_final", 40000);
        await f.RefundWebhook("refund.failed", "rfnd_first", 20000);
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.UpdateOrderStatusAsync(1, orderId, OrderStatus.Delivered, "buyer"));
        await Task.WhenAll(orders.UpdateOrderStatusAsync(1, orderId, OrderStatus.Cancelled, "buyer"),
            Fixture.Orders(sibling).UpdateOrderStatusAsync(1, orderId, OrderStatus.Cancelled, "buyer"));
        await using var db = f.Open();
        var refunds = await db.RazorpayRefunds.ToListAsync();
        Assert.Equal(2, refunds.Count);
        Assert.All(refunds, refund => { Assert.Equal(RazorpayRefundStatus.Processed, refund.Status); Assert.NotNull(refund.PaymentInvoiceId); });
        Assert.Equal(60000, refunds.Sum(r => r.AmountPaise));
        var refundEmails = await db.CustomerEmails.Where(e => e.Kind == CustomerEmailKind.Refund).ToListAsync();
        Assert.Equal(2, refundEmails.Count);
        Assert.False(Assert.Single(refundEmails, e => e.RefundId == "rfnd_first").FullyRefunded);
        Assert.True(Assert.Single(refundEmails, e => e.RefundId == "rfnd_final").FullyRefunded);
        Assert.Single(await db.CustomerEmails.Where(e => e.Kind == CustomerEmailKind.Cancelled).ToListAsync());
        Assert.Equal(600m, (await db.Orders.SingleAsync()).AmountPaid);
        Assert.Equal(600m, (await db.InvoicePaymentAllocations.SingleAsync()).Amount);
        Assert.Single(await db.InventoryTransactions.Where(x => x.Reason == "OrderCancelled").ToListAsync());
        Assert.Equal(10m, (await db.Products.SingleAsync()).Quantity);
        var ledger = await new AdminService(db, Fixture.Orders(db), new ClientAccountService(db)).GetClientLedgerAsync(1, 1, null, null);
        Assert.Equal(2, ledger!.Entries.Count(e => e.Type == "Razorpay Refund"));
        Assert.Equal(0m, await new ClientAccountService(db).GetAvailableCreditAsync(1, 1));
    }

    [RefundPostgresFact]
    public async Task CancellationHoldsAmbiguousPaymentsAndExistingAdjustmentsForReconciliation()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var started = await f.Start();
        var id = (await f.Verify(started.CheckoutId))!.OrderId!.Value;
        var orders = Fixture.Orders(f.Context);
        var adjustment = new OrderAdjustment { TenantId = 1, OrderId = id, Amount = 10, Reason = "Historical adjustment" };
        f.Context.OrderAdjustments.Add(adjustment);
        await f.Context.SaveChangesAsync();
        var adjusted = (await orders.GetCancellationAsync(1, id, "buyer", false))!;
        Assert.Equal(CancellationAction.Request, adjusted.Action);
        Assert.Equal(CancellationRefundState.ReconciliationRequired, adjusted.RefundState);

        f.Context.OrderAdjustments.Remove(adjustment);
        f.Context.RazorpayCheckouts.Add(new RazorpayCheckout
        {
            Id = Guid.NewGuid(), TenantId = 1, ClientId = 1, UserId = "buyer", OrderId = id,
            IdempotencyKey = "legacy-second-checkout", GatewayPaymentId = "legacy-second-capture", AmountPaise = 60000
        });
        await f.Context.SaveChangesAsync();
        var request = new RequestCancellation(Guid.NewGuid(), CancellationReason.DuplicateOrder);
        var requested = (await orders.RequestCancellationAsync(1, id, "buyer", false, request))!;
        Assert.Equal(CancellationState.Requested, Assert.Single(requested.History).State);
        Assert.Null(requested.RefundableAmount);
        await using var sibling = f.Open();
        var approvals = await Task.WhenAll(
            orders.DecideCancellationAsync(1, id, "operator", request.RequestId, new(CancellationDecision.Approve)),
            Fixture.Orders(sibling).DecideCancellationAsync(1, id, "operator", request.RequestId, new(CancellationDecision.Approve)));
        Assert.All(approvals, approved =>
        {
            Assert.Equal(CancellationState.Approved, Assert.Single(approved!.History).State);
            Assert.False(approved.CanComplete);
        });
        Assert.Equal(1, await f.Context.OrderCancellations.CountAsync());
        Assert.Equal(OrderStatus.Pending, (await f.Context.Orders.SingleAsync()).Status);
        Assert.Equal(8m, (await f.Context.Products.SingleAsync()).Quantity);
    }

    [RefundPostgresFact]
    public async Task RefundWebhookValidatesSignatureGatewayDetailsAndTenantBeforeWriting()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var started = await f.Start();
        await f.Verify(started.CheckoutId);
        f.Gateway.AmountRefunded = 15000;
        f.Gateway.Refunds["rfnd_sample"] = (15000, "processed", "INR", "pay_sample");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => f.RefundWebhook("refund.processed", "rfnd_sample", 15000, signature: "invalid"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.RefundWebhook("refund.processed", "rfnd_sample", 10000));
        f.Gateway.Currency = "USD";
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.RefundWebhook("refund.processed", "rfnd_sample", 15000));
        f.Gateway.Currency = "INR";
        f.Gateway.Captured = false;
        await f.RefundWebhook("refund.processed", "rfnd_sample", 15000);
        Assert.Empty(await f.Context.RazorpayRefunds.ToListAsync());
        f.Gateway.Captured = true;
        var local = await f.Context.RazorpayCheckouts.SingleAsync();
        f.Context.Tenants.Add(new Tenant { Id = 2, Code = "foreign", Name = "Foreign" });
        local.TenantId = 2;
        await f.Context.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.RefundWebhook("refund.processed", "rfnd_sample", 15000));
        Assert.Empty(await f.Context.RazorpayRefunds.ToListAsync());
    }

    [RefundPostgresFact]
    public async Task RefundedCaptureBeforeFulfillmentNeverCreatesAnOrderEvenWithStalePaymentRead()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var started = await f.Start();
        f.Gateway.AmountRefunded = 60000;
        f.Gateway.Status = "refunded";
        f.Gateway.Refunds["rfnd_before"] = (60000, "processed", "INR", "pay_sample");
        await f.RefundWebhook("refund.processed", "rfnd_before", 60000);
        f.Gateway.Status = "captured";
        f.Gateway.AmountRefunded = 0;
        Assert.Equal("captured", (await f.Verify(started.CheckoutId))!.Status);
        Assert.Empty(await f.Context.Orders.ToListAsync());
        Assert.Empty(await f.Context.InventoryTransactions.ToListAsync());
        Assert.Null((await f.Context.RazorpayRefunds.SingleAsync()).PaymentInvoiceId);
        Assert.Equal("pay_sample", (await f.Context.RazorpayCheckouts.SingleAsync()).GatewayPaymentId);
    }

    [RefundPostgresFact]
    public async Task FailedRefundLetsCapturedCheckoutRecoverAndLinksOriginalReceipt()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var started = await f.Start();
        f.Gateway.Refunds["rfnd_before"] = (60000, "pending", "INR", "pay_sample");
        await Assert.ThrowsAsync<HttpRequestException>(() => f.RefundWebhook("refund.processed", "rfnd_before", 60000));
        await f.RefundWebhook("refund.created", "rfnd_before", 60000);
        Assert.Null((await f.Verify(started.CheckoutId))!.OrderId);
        f.Gateway.Refunds["rfnd_before"] = (60000, "failed", "INR", "pay_sample");
        await f.RefundWebhook("refund.failed", "rfnd_before", 60000);
        Assert.Equal("completed", (await f.Verify(started.CheckoutId))!.Status);
        var refund = await f.Context.RazorpayRefunds.SingleAsync();
        Assert.Equal(RazorpayRefundStatus.Failed, refund.Status);
        Assert.NotNull(refund.PaymentInvoiceId);
        Assert.Single(await f.Context.InventoryTransactions.ToListAsync());
    }

    [RefundPostgresFact]
    public async Task ApprovedCancellationResumesWithSameRefundAfterTimeoutAndFinalizesOnce()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var checkout = await f.Start();
        var id = (await f.Verify(checkout.CheckoutId))!.OrderId!.Value;
        var orders = Fixture.Orders(f.Context);
        var operation = Guid.NewGuid();
        var request = new RequestCancellation(operation, CancellationReason.ChangedMind);
        await orders.RequestCancellationAsync(1, id, "buyer", false, request);
        await orders.RequestCancellationAsync(1, id, "buyer", false, request);
        Assert.Single(await f.Context.CustomerEmails.Where(e => e.OrderId == id && e.Kind == CustomerEmailKind.CancellationRefundRequired).ToListAsync());
        Assert.False(await f.Context.CustomerEmails.AnyAsync(e => e.OrderId == id && e.Kind == CustomerEmailKind.CancellationRequested));
        await f.ProcessRefund(id, operation);
        Assert.Empty(f.Gateway.Submissions);
        Assert.Equal(RefundIntentState.Queued, (await orders.GetRefundsAsync(1, id))!.Intents.Single().State);
        await orders.RecheckRefundAsync(1, id, operation);
        f.Gateway.TimeoutNextRefund = true;
        await Task.WhenAll(f.ProcessRefund(id, operation, submit: true), f.ProcessRefund(id, operation, submit: true));
        Assert.Single(f.Gateway.Submissions);
        Assert.Equal(RefundIntentState.Ambiguous, (await orders.GetRefundsAsync(1, id))!.Intents.Single().State);
        Assert.False(await f.Context.CustomerEmails.AnyAsync(e => e.Kind == CustomerEmailKind.RefundProcessing || e.Kind == CustomerEmailKind.RefundFailed));
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.RequestRefundAsync(1, id, "operator", new(Guid.NewGuid(), null, "Duplicate")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.UpdateOrderStatusAsync(1, id, OrderStatus.Preparing, "operator"));
        await orders.RecheckRefundAsync(1, id, operation);
        await f.ProcessRefund(id, operation, submit: true);
        Assert.Equal(2, f.Gateway.Submissions.Count);
        Assert.Equal(f.Gateway.Submissions[0], f.Gateway.Submissions[1]);
        var refundId = Assert.Single(f.Gateway.Receipts).Key;
        Assert.False(await f.Context.CustomerEmails.AnyAsync(e => e.Kind == CustomerEmailKind.RefundProcessing));
        await f.RefundWebhook("refund.created", refundId, checkout.AmountPaise);
        await f.RefundWebhook("refund.created", refundId, checkout.AmountPaise);
        Assert.True((await f.Context.CustomerEmails.SingleAsync(e => e.Kind == CustomerEmailKind.RefundProcessing)).FullyRefunded);
        f.Gateway.Refunds[refundId] = (checkout.AmountPaise, "processed", "INR", "pay_sample");
        f.Gateway.AmountRefunded = checkout.AmountPaise;
        f.Gateway.Status = "refunded";
        await f.RefundWebhook("refund.processed", refundId, checkout.AmountPaise);
        await orders.RecheckRefundAsync(1, id, operation);
        await Task.WhenAll(f.ProcessRefund(id, operation), f.ProcessRefund(id, operation));
        await f.RefundWebhook("refund.failed", refundId, checkout.AmountPaise);
        await using var db = f.Open();
        Assert.Equal(OrderStatus.Cancelled, (await db.Orders.SingleAsync()).Status);
        Assert.Equal(checkout.AmountPaise, (await db.RazorpayRefunds.SingleAsync()).AmountPaise);
        Assert.Single(await db.CustomerEmails.Where(e => e.Kind == CustomerEmailKind.Refund).ToListAsync());
        Assert.Single(await db.CustomerEmails.Where(e => e.Kind == CustomerEmailKind.Cancelled).ToListAsync());
        Assert.Equal(CustomerEmailState.Suppressed, (await db.CustomerEmails.SingleAsync(e => e.Kind == CustomerEmailKind.RefundProcessing)).State);
        Assert.Equal(CustomerEmailState.Suppressed, (await db.CustomerEmails.SingleAsync(e => e.Kind == CustomerEmailKind.CancellationRefundRequired)).State);
        Assert.Single(await db.InventoryTransactions.Where(t => t.Reason == "OrderCancelled").ToListAsync());
        Assert.Equal(10m, (await db.Products.SingleAsync()).Quantity);
        Assert.Equal(RefundIntentState.Processed, (await db.RazorpayRefundIntents.SingleAsync()).State);
    }

    [RefundPostgresFact]
    public async Task StaffRefundsIncludePaginatedExternalRefundsAndPreserveDeliveredOrder()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var checkout = await f.Start();
        var id = (await f.Verify(checkout.CheckoutId))!.OrderId!.Value;
        var orders = Fixture.Orders(f.Context);
        await orders.UpdateOrderStatusAsync(1, id, OrderStatus.Preparing, "operator");
        await orders.UpdateOrderStatusAsync(1, id, OrderStatus.OutForDelivery, "operator", SelfDelivery);
        await orders.UpdateOrderStatusAsync(1, id, OrderStatus.Delivered, "operator");
        for (var i = 0; i < 100; i++) f.Gateway.Refunds[$"rfnd_old{i}"] = (100, "processed", "INR", "pay_sample");
        f.Gateway.AmountRefunded = 10000;
        f.Gateway.Refunds["rfnd_external"] = (25000, "pending", "INR", "pay_sample");
        var partial = new RequestOrderRefund(Guid.NewGuid(), 100m, "Product issue");
        Assert.Null(await orders.RequestRefundAsync(2, id, "operator", partial));
        Assert.Null(await orders.GetRefundsAsync(2, id));
        await orders.RequestRefundAsync(1, id, "operator", partial);
        await orders.RequestRefundAsync(1, id, "operator", partial);
        Assert.False(await orders.RecheckRefundAsync(2, id, partial.RequestId));
        await f.ProcessRefund(id, partial.RequestId, submit: true);
        Assert.Empty(f.Gateway.Submissions);
        Assert.Contains(100, f.Gateway.RefundOffsets);
        var summary = await orders.GetRefundsAsync(1, id);
        Assert.Equal(250m, summary!.PendingAmount);
        Assert.Equal(150m, summary.RemainingAmount);
        f.Gateway.Refunds["rfnd_external"] = (25000, "processed", "INR", "pay_sample");
        f.Gateway.AmountRefunded = 35000;
        await orders.RecheckRefundAsync(1, id, partial.RequestId);
        await f.ProcessRefund(id, partial.RequestId, submit: true);
        var provider = Assert.Single(f.Gateway.Receipts).Key;
        Assert.Equal(10000, f.Gateway.Refunds[provider].Amount);
        await orders.RecheckRefundAsync(1, id, partial.RequestId);
        await f.ProcessRefund(id, partial.RequestId, submit: true);
        var pending = (await orders.GetRefundsAsync(1, id))!;
        Assert.Equal(100m, pending.PendingAmount);
        Assert.Equal(150m, pending.RemainingAmount);
        f.Gateway.Refunds[provider] = (10000, "processed", "INR", "pay_sample");
        f.Gateway.AmountRefunded = 45000;
        await orders.RecheckRefundAsync(1, id, partial.RequestId);
        await f.ProcessRefund(id, partial.RequestId, submit: true);
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.RequestRefundAsync(1, id, "operator", new(Guid.NewGuid(), 150.01m, "Excess")));
        var full = new RequestOrderRefund(Guid.NewGuid(), null, "Refund remainder");
        await orders.RequestRefundAsync(1, id, "operator", full);
        await f.ProcessRefund(id, full.RequestId, submit: true);
        Assert.Equal(15000, f.Gateway.Refunds["rfnd_mock1"].Amount);
        f.Gateway.Refunds["rfnd_mock1"] = (15000, "processed", "INR", "pay_sample");
        f.Gateway.AmountRefunded = checkout.AmountPaise;
        f.Gateway.Status = "refunded";
        await orders.RecheckRefundAsync(1, id, full.RequestId);
        await f.ProcessRefund(id, full.RequestId, submit: true);
        Assert.Equal(OrderStatus.Delivered, (await f.Context.Orders.AsNoTracking().SingleAsync()).Status);
        Assert.Equal(8m, (await f.Context.Products.AsNoTracking().SingleAsync()).Quantity);
        Assert.Empty(await f.Context.InventoryTransactions.Where(t => t.Reason == "OrderCancelled").ToListAsync());
    }

    [RefundPostgresFact]
    public async Task LostAcceptedPartialIsReconciledWithoutReplayAndQueuesApprovedRemainder()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var checkout = await f.Start();
        var id = (await f.Verify(checkout.CheckoutId))!.OrderId!.Value;
        var orders = Fixture.Orders(f.Context);
        var partial = new RequestOrderRefund(Guid.NewGuid(), 100m, "Product issue");
        await orders.RequestRefundAsync(1, id, "operator", partial);
        f.Gateway.LoseAcceptedRefundResponse = true;
        await f.ProcessRefund(id, partial.RequestId, submit: true);
        Assert.Equal(RefundIntentState.Ambiguous, Assert.Single((await orders.GetRefundsAsync(1, id))!.Intents).State);
        var cancellationId = Guid.NewGuid();
        await orders.RequestCancellationAsync(1, id, "operator", true, new(cancellationId, CancellationReason.Other));
        var providerId = Assert.Single(f.Gateway.Receipts).Key;
        f.Gateway.AmountRefunded = 10000;
        f.Gateway.Refunds[providerId] = (10000, "processed", "INR", "pay_sample");
        await orders.RecheckRefundAsync(1, id, partial.RequestId);
        await f.ProcessRefund(id, partial.RequestId);
        Assert.Single(f.Gateway.Submissions);
        var summary = await orders.GetRefundsAsync(1, id);
        Assert.Equal(0m, summary!.RemainingAmount);
        Assert.Equal(RefundIntentState.Queued, Assert.Single(summary.Intents, i => i.Id == cancellationId).State);
        await f.ProcessRefund(id, cancellationId, submit: true);
        Assert.Equal(2, f.Gateway.Submissions.Count);
        Assert.Equal(50000, f.Gateway.Refunds["rfnd_mock1"].Amount);
    }

    [RefundPostgresFact]
    public async Task LateProcessedWebhookFinishesPreviouslyFailedCancellationWithoutNewSubmission()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var checkout = await f.Start();
        var id = (await f.Verify(checkout.CheckoutId))!.OrderId!.Value;
        var orders = Fixture.Orders(f.Context);
        var operation = Guid.NewGuid();
        await orders.RequestCancellationAsync(1, id, "buyer", false, new(operation, CancellationReason.Other));
        await f.ProcessRefund(id, operation, submit: true);
        var provider = Assert.Single(f.Gateway.Receipts).Key;
        f.Gateway.Refunds[provider] = (checkout.AmountPaise, "failed", "INR", "pay_sample");
        await orders.RecheckRefundAsync(1, id, operation);
        await f.ProcessRefund(id, operation);
        Assert.Equal(RefundIntentState.Failed, Assert.Single((await orders.GetRefundsAsync(1, id))!.Intents).State);
        Assert.Single(await f.Context.CustomerEmails.Where(e => e.Kind == CustomerEmailKind.RefundFailed).ToListAsync());
        f.Gateway.Refunds[provider] = (checkout.AmountPaise, "processed", "INR", "pay_sample");
        f.Gateway.AmountRefunded = checkout.AmountPaise;
        f.Gateway.Status = "refunded";
        await f.RefundWebhook("refund.processed", provider, checkout.AmountPaise);
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.DecideCancellationAsync(1, id, "operator", operation,
            new(CancellationDecision.Complete)));
        await f.ProcessRefund(id, operation);
        Assert.Single(f.Gateway.Submissions);
        Assert.Equal(OrderStatus.Cancelled, (await f.Context.Orders.AsNoTracking().SingleAsync()).Status);
    }

    [RefundPostgresFact]
    public async Task DisputeAndRejectionHoldCancellationAndOnlyVerifiedFailureAllowsNewRequest()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var checkout = await f.Start();
        var id = (await f.Verify(checkout.CheckoutId))!.OrderId!.Value;
        var orders = Fixture.Orders(f.Context);
        var operation = Guid.NewGuid();
        await orders.RequestCancellationAsync(1, id, "buyer", false, new(operation, CancellationReason.Other));
        f.Gateway.Disputed = true;
        await f.ProcessRefund(id, operation, submit: true);
        Assert.Empty(f.Gateway.Submissions);
        Assert.Equal(RefundIntentState.Review, Assert.Single((await orders.GetRefundsAsync(1, id))!.Intents).State);
        f.Gateway.Disputed = false;
        f.Gateway.RejectNextRefund = HttpStatusCode.BadRequest;
        await orders.RecheckRefundAsync(1, id, operation);
        await f.ProcessRefund(id, operation, submit: true);
        Assert.Single(f.Gateway.Submissions);
        Assert.Equal(RefundIntentState.Review, Assert.Single((await orders.GetRefundsAsync(1, id))!.Intents).State);
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.RequestRefundAsync(1, id, "operator", new(Guid.NewGuid(), null, "Retry")));
        await orders.RecheckRefundAsync(1, id, operation);
        await f.ProcessRefund(id, operation, submit: true);
        Assert.Equal(f.Gateway.Submissions[0], f.Gateway.Submissions[1]);
        var provider = Assert.Single(f.Gateway.Receipts).Key;
        f.Gateway.Refunds[provider] = (checkout.AmountPaise, "failed", "INR", "pay_sample");
        await orders.RecheckRefundAsync(1, id, operation);
        await f.ProcessRefund(id, operation);
        Assert.Equal(RefundIntentState.Failed, Assert.Single((await orders.GetRefundsAsync(1, id))!.Intents).State);
        Assert.Equal(CancellationState.Approved, (await f.Context.OrderCancellations.AsNoTracking().SingleAsync()).State);
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.UpdateOrderStatusAsync(1, id, OrderStatus.Preparing, "operator"));
        await orders.RequestRefundAsync(1, id, "operator", new(Guid.NewGuid(), null, "Provider confirmed failure"));
        Assert.Equal(2, (await orders.GetRefundsAsync(1, id))!.Intents.Count);
    }

    [Fact]
    public async Task FieldbookQuoteExamples()
    {
        await using var f = await Fixture.CreateAsync();
        var db = f.Context;
        var pack = await db.Products.SingleAsync();
        var zone = await db.DeliveryZones.SingleAsync();
        var extra = new Product { TenantId = 1, Name = "Second", SKU = "FB2", Price = 1100, Quantity = 10,
            IsOnlineApproved = true, StorefrontProductGroupId = 1 };
        db.Products.Add(extra);
        pack.Price = 95;
        await db.SaveChangesAsync();
        var orders = Fixture.Orders(db);
        var input = new PriceCartRequest { DeliveryPin = "111111", Items = [new() { ProductId = 1, Quantity = 2 }] };
        Task<CartPriceViewModel> Quote() => orders.PriceCartAsync(1, input, true, "buyer");
        Assert.Equal(190m, (await Quote()).Total);
        zone.GstTreatment = "Proportional";
        zone.DeliveryCharge = 20;
        await db.SaveChangesAsync();
        Assert.Equal(210m, (await Quote()).Total);
        input.Items[0].Quantity = 1;
        input.Items.Add(new() { ProductId = extra.Id, Quantity = 1 });
        var combined = await Quote();
        Assert.Equal(1195m, combined.Subtotal);
        Assert.Equal(1215m, combined.Total);
        zone.DeliveryCharge = 0;
        pack.Price = 105;
        pack.GstRate = 5;
        extra.Price = 100;
        await db.SaveChangesAsync();
        var mixed = await Quote();
        Assert.Equal(205m, mixed.Total);
        Assert.Equal(5m, mixed.Taxes);
        Assert.Empty(mixed.Delivery!.TaxLines);
        input.Items.RemoveAt(1);
        var inclusive = await Quote();
        Assert.Equal(5m, inclusive.Taxes);
        Assert.Equal(100m, inclusive.Total - inclusive.Taxes);
        pack.Price = 33.33m;
        pack.GstRate = 0;
        input.Items[0].Quantity = 3;
        await db.SaveChangesAsync();
        Assert.Equal(99.99m, (await Quote()).Total);
        Assert.Empty(db.InventoryTransactions);
    }

    [Fact]
    public async Task FieldbookDiscountThreshold()
    {
        await using var f = await Fixture.CreateAsync();
        var db = f.Context;
        var product = await db.Products.SingleAsync();
        var zone = await db.DeliveryZones.SingleAsync();
        zone.FreeDeliveryThreshold = 500;
        zone.DeliveryCharge = 40;
        zone.GstTreatment = "Proportional";
        db.StorefrontCoupons.Add(new StorefrontCoupon { TenantId = 1, Code = "SAVE", Kind = CouponKind.FixedAmount, Value = 50, IsActive = true });
        var service = new OrderService(db, new InventoryService(db), new OrderPricingService(db),
            new ClientAccountService(db), new StorefrontPromotions(db, new PromotionSettings(), TimeProvider.System, false));
        foreach (var (price, coupon, fee, gap) in new[] { (499.99m, false, 40m, .01m), (500m, false, 0m, 0m),
            (500.01m, false, 0m, 0m), (520m, true, 40m, 30m), (550m, true, 0m, 0m), (520m, false, 0m, 0m) })
        {
            product.Price = price;
            await db.SaveChangesAsync();
            var quote = await service.PriceCartAsync(1, new PriceCartRequest { DeliveryPin = "111111",
                CouponCode = coupon ? "SAVE" : null, Items = [new() { ProductId = 1, Quantity = 1 }] }, true, "buyer");
            Assert.Equal(fee, quote.Delivery!.DeliveryCharge);
            Assert.Equal(gap, quote.Delivery.FreeDeliveryRemaining);
            Assert.Equal(price - (coupon ? 50 : 0) + fee, quote.Total);
        }
    }

    [Fact]
    public async Task FieldbookCouponBoundaries()
    {
        await using var f = await Fixture.CreateAsync();
        var db = f.Context;
        var product = await db.Products.SingleAsync();
        product.Price = 100;
        var coupon = new StorefrontCoupon { TenantId = 1, Code = "REVIEW", Kind = CouponKind.FixedAmount,
            Value = 10, IsActive = true };
        db.StorefrontCoupons.Add(coupon);
        var input = new PriceCartRequest { CouponCode = coupon.Code, Items = [new() { ProductId = 1, Quantity = 1 }] };
        async Task<CartPriceViewModel> Quote()
        {
            await db.SaveChangesAsync();
            var service = new OrderService(db, new InventoryService(db), new OrderPricingService(db),
                new ClientAccountService(db), new StorefrontPromotions(db, new PromotionSettings(), TimeProvider.System, false));
            return await service.PriceCartAsync(1, input, true, "buyer");
        }
        Assert.Equal(90m, (await Quote()).Total);
        Assert.Equal(90m, (await Quote()).Total);
        input.CouponCode = null;
        Assert.Equal(100m, (await Quote()).Total);
        input.CouponCode = coupon.Code;
        coupon.Kind = CouponKind.Percentage;
        product.Price = 150;
        Assert.Equal(15m, (await Quote()).DiscountTotal);
        coupon.MaximumDiscount = 12;
        Assert.Equal(138m, (await Quote()).Total);
        coupon.Kind = CouponKind.FixedAmount;
        coupon.MaximumDiscount = null;
        coupon.Value = 200;
        Assert.InRange((await Quote()).Total, 0m, 150m);
        coupon.Value = 10;
        coupon.EndsUtc = DateTime.UtcNow.AddDays(-1);
        var expired = await Quote();
        Assert.Equal(150m, expired.Total);
        Assert.False(expired.Promotion!.Applied);
        Assert.False(string.IsNullOrWhiteSpace(expired.Promotion.Message));
        coupon.EndsUtc = null;
        coupon.StartsUtc = DateTime.UtcNow.AddDays(1);
        Assert.Equal(150m, (await Quote()).Total);
        coupon.StartsUtc = null;
        coupon.MinimumOrder = 151;
        Assert.Equal(150m, (await Quote()).Total);
        coupon.MinimumOrder = 0;
        coupon.IsActive = false;
        Assert.Equal(150m, (await Quote()).Total);
    }

    [Fact]
    public async Task FieldbookZoneSwitch()
    {
        await using var f = await Fixture.CreateAsync();
        var db = f.Context;
        var first = await db.DeliveryZones.SingleAsync();
        first.GstTreatment = "Proportional";
        first.DeliveryCharge = 20;
        first.FreeDeliveryThreshold = 600;
        var second = new DeliveryZone { TenantId = 1, Name = "Second", GstTreatment = "Proportional", IsActive = true, DeliveryCharge = 35,
            Pins = [new DeliveryZonePin { TenantId = 1, PinCode = "111112" }] };
        db.DeliveryZones.Add(second);
        await db.SaveChangesAsync();
        var input = new PriceCartRequest { DeliveryPin = "111111", Items = [new() { ProductId = 1, Quantity = 1 }] };
        Task<CartPriceViewModel> Quote() => Fixture.Orders(db).PriceCartAsync(1, input, true, "buyer");
        Assert.Equal(320m, (await Quote()).Total);
        input.DeliveryPin = " 111111 ";
        Assert.Equal(320m, (await Quote()).Total);
        input.Items[0].Quantity = 2;
        Assert.Equal(600m, (await Quote()).Total);
        input.Items[0].Quantity = 3;
        Assert.Equal(900m, (await Quote()).Total);
        input.Items[0].Quantity = 1;
        Assert.Equal(320m, (await Quote()).Total);
        input.DeliveryPin = "111112";
        Assert.Equal(335m, (await Quote()).Total);
        second.IsActive = false;
        await db.SaveChangesAsync();
        foreach (var pin in new[] { "11111", "1111111" })
        {
            input.DeliveryPin = pin;
            await Assert.ThrowsAsync<InvalidOperationException>(() => Quote());
        }
        foreach (var pin in new[] { "111112", "111113", "011111", "" })
        {
            input.DeliveryPin = pin;
            Assert.False((await Quote()).Delivery?.CanCheckout ?? false);
        }
    }

    [Fact]
    public async Task FieldbookPaymentOrdering()
    {
        await using var f = await Fixture.CreateAsync();
        var checkout = await f.Start();
        await f.Webhook("order.paid");
        Assert.Empty(f.Context.Orders);
        await f.Webhook("payment.captured");
        await f.Webhook("payment.captured");
        await f.Webhook("payment.failed");
        Assert.Equal(InvoiceStatus.Paid, (await f.Context.Orders.SingleAsync()).InvoiceStatus);
        Assert.Equal(8m, (await f.Context.Products.SingleAsync()).Quantity);
        Assert.Single(f.Context.InventoryTransactions);
        Assert.Single(f.Context.Invoices.Where(i => !i.IsBillingDocument));
        Assert.Equal("completed", (await f.Verify(checkout.CheckoutId))!.Status);
        Assert.Single(f.Context.Orders);
        Assert.Equal(1, f.Gateway.OrdersCreated);
    }

    [RefundPostgresFact]
    public async Task FieldbookUnpaidDecision()
    {
        // Historical staff order. No unpaid storefront checkout is created.
        await using var f = await Fixture.CreateAsync(postgres: true);
        var db = f.Context;
        db.Orders.Add(new Order
        {
            Id = 70, TenantId = 1, OrderNumber = "UNPAID", ClientId = 1, ProductId = 1,
            OrderDate = DateTime.UtcNow.Date, CreatedAt = DateTime.UtcNow, UnitPrice = 300, TotalAmount = 300,
            Quantity = 1, Status = OrderStatus.Pending, PaymentMethod = PaymentMethod.Cash, CancellationHistoryKnown = false
        });
        await db.SaveChangesAsync();
        var request = new RequestCancellation(Guid.NewGuid(), CancellationReason.ChangedMind);
        var pending = await Fixture.Orders(db).RequestCancellationAsync(1, 70, "buyer", false, request);
        Assert.Equal(CancellationState.Requested, Assert.Single(pending!.History).State);
        async Task Approve(ApplicationDbContext writer)
        {
            await Fixture.Orders(writer).DecideCancellationAsync(1, 70, "operator", request.RequestId,
                new(CancellationDecision.Approve, "Approved test cancellation"));
        }
        await using (var fault = f.Open())
        {
            fault.SavingChanges += (_, _) =>
            {
                if (fault.ChangeTracker.Entries<Order>().Any(e => e.Entity.Status == OrderStatus.Cancelled))
                    throw new IOException("Fixture failure before commit");
            };
            await Assert.ThrowsAsync<IOException>(() => Approve(fault));
        }
        await using (var retry = f.Open())
        {
            Assert.Equal(OrderStatus.Pending, (await retry.Orders.AsNoTracking().SingleAsync()).Status);
            Assert.Equal(10m, (await retry.Products.AsNoTracking().SingleAsync()).Quantity);
            Assert.Equal(CancellationState.Requested, (await retry.OrderCancellations.AsNoTracking().SingleAsync()).State);
            Assert.Empty(retry.InventoryTransactions);
            await Approve(retry);
        }
        await using var read = f.Open();
        Assert.Equal(OrderStatus.Cancelled, (await read.Orders.SingleAsync()).Status);
        Assert.Equal(11m, (await read.Products.SingleAsync()).Quantity);
        Assert.Equal(1m, (await read.InventoryTransactions.SingleAsync()).QuantityDelta);
        var result = (await Fixture.Orders(read).GetCancellationAsync(1, 70, "operator", true))!;
        Assert.Equal("operator", Assert.Single(result.History).DecidedBy);
        Assert.Equal(CancellationRefundState.NotRequired, result.RefundState);
        Assert.Empty(read.RazorpayRefundIntents);
    }

    [RefundPostgresFact]
    public async Task FieldbookShortCapture()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var attempt = await f.Start();
        f.Gateway.Amount = attempt.AmountPaise - 1;
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Verify(attempt.CheckoutId));
        await using var db = f.Open();
        var staff = f.CreateCheckout(db);
        var check = await staff.RecoverAsync(1, "operator", true, attempt.CheckoutId, "check", default);
        Assert.Equal("assistance", check!.Status);
        var row = Assert.Single(await staff.ListRecoveryAsync(1, null, false, null, 0, default));
        Assert.Equal(attempt.CheckoutId, row.Id);
        // Staff see the held attempt. Its provider discrepancy is still awaiting verification.
        Assert.Equal("verifying", row.History.First().Outcome);
        Assert.Empty(db.Orders);
        Assert.Empty(db.Invoices);
        Assert.Empty(db.InvoicePaymentAllocations);
        Assert.Empty(db.InventoryTransactions);
        Assert.Equal(10m, (await db.Products.SingleAsync()).Quantity);
    }

    [RefundPostgresFact]
    public Task FieldbookRejectedEvent() => NoEventChanges(false);

    [RefundPostgresFact]
    public Task FieldbookUnrelatedEvent() => NoEventChanges(true);

    private static async Task NoEventChanges(bool unrelated)
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var id = (await f.Start()).CheckoutId;
        var before = await f.Context.RazorpayCheckouts.AsNoTracking().SingleAsync();
        var body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            @event = "payment.captured", payload = new { payment = new { entity = new
            {
                id = unrelated ? "pay_other" : "pay_sample", order_id = unrelated ? "order_other" : "order_sample"
            } } }
        });
        if (unrelated)
            await f.Checkout.HandleWebhookAsync(body, Sign(body, "webhook-secret"), default);
        else
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                f.Checkout.HandleWebhookAsync(body, new string('0', 64), default));
        Assert.Equal(0, f.Gateway.PaymentFetches);
        await using var read = f.Open();
        var after = await read.RazorpayCheckouts.SingleAsync();
        Assert.Equal(id, after.Id);
        Assert.Equal(before.Version, after.Version);
        Assert.Null(after.GatewayPaymentId);
        Assert.Null(after.OrderId);
        Assert.Null(after.InvoiceId);
        Assert.Empty(read.Orders);
        Assert.Empty(read.Invoices);
        Assert.Empty(read.InventoryTransactions);
        Assert.Empty(read.InvoicePaymentAllocations);
        Assert.Equal(10m, (await read.Products.SingleAsync()).Quantity);
    }

    [RefundPostgresFact]
    public async Task FieldbookConcurrentCapture()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var id = (await f.Start()).CheckoutId;
        var body = Encoding.UTF8.GetBytes("""
            {"event":"payment.captured","payload":{"payment":{"entity":{"id":"pay_sample","order_id":"order_sample"}}}}
            """);
        var signature = Sign(body, "webhook-secret");
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task Deliver()
        {
            await using var db = f.Open();
            await gate.Task;
            try { await f.CreateCheckout(db).HandleWebhookAsync(body, signature, default); }
            catch (Exception e) when (e is DbUpdateConcurrencyException || e.GetBaseException() is PostgresException { SqlState: "40001" })
            {
                // A serialization loser gets one provider retry in a new request scope.
                await using var retry = f.Open();
                await f.CreateCheckout(retry).HandleWebhookAsync(body, signature, default);
            }
        }
        var deliveries = Task.WhenAll(Deliver(), Deliver());
        gate.SetResult();
        await deliveries;
        await using var read = f.Open();
        var order = await read.Orders.SingleAsync();
        Assert.Equal(order.Id, (await read.RazorpayCheckouts.SingleAsync(c => c.Id == id)).OrderId);
        Assert.Equal(600m, order.AmountPaid);
        Assert.Equal(2, await read.Invoices.CountAsync());
        Assert.Single(read.Invoices.Where(x => x.IsBillingDocument));
        Assert.Equal("pay_sample", (await read.Invoices.SingleAsync(x => !x.IsBillingDocument)).ReferenceNumber);
        Assert.Single(read.InvoicePaymentAllocations);
        Assert.Single(read.InventoryTransactions);
        Assert.Equal(8m, (await read.Products.SingleAsync()).Quantity);
    }

    [RefundPostgresFact]
    public async Task FieldbookReviewStock()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var address = await f.AddAddressAsync("111111");
        var quote = await Fixture.Orders(f.Context).PriceCartAsync(1, new PriceCartRequest
        {
            DeliveryPin = "111111", Items = [new() { ProductId = 1, Quantity = 2 }]
        }, true, "buyer");
        Assert.Equal(600m, quote.Total);
        await using (var other = f.Open())
        {
            (await other.Products.SingleAsync()).Quantity = 0;
            await other.SaveChangesAsync();
        }
        await using var submit = f.Open();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => f.CreateCheckout(submit)
            .StartAsync(1, "buyer", "review", new([new(1, 2)], address, null, ExpectedAmountPaise: 60000), default));
        Assert.Contains("stock", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, f.Gateway.OrdersCreated);
        Assert.Empty(submit.RazorpayCheckouts);
        Assert.Empty(submit.Orders);
        Assert.Empty(submit.InventoryTransactions);
    }

    [RefundPostgresFact]
    public async Task TwoBuyersCannotStartPaymentForTheSameLastUnit()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        (await f.Context.Products.SingleAsync()).Quantity = 1;
        f.Context.Users.Add(new ApplicationUser { Id = "other-buyer", TenantId = 1, IsActive = true });
        f.Context.Clients.Add(new Client { Id = 2, TenantId = 1, UserId = "other-buyer", ReferenceName = "Other", Name = "Other" });
        await f.Context.SaveChangesAsync();
        f.Gateway.Amount = 30000;

        async Task<(string Buyer, RazorpayCheckoutService.CheckoutResult? Result, string? Failure)> Start(string buyer)
        {
            await using var db = f.Open();
            var address = new AddressRequest { State = "Haryana", City = "Gurugram", Line1 = "House 1",
                Phone = "9876543210", Pincode = "111111" };
            try
            {
                var started = await f.CreateCheckout(db).StartAsync(1, buyer, "last-unit",
                    new([new(1, 1)], null, address, ExpectedAmountPaise: 30000), default);
                return (buyer, started, null);
            }
            catch (InvalidOperationException ex) { return (buyer, null, ex.Message); }
        }

        var attempts = await Task.WhenAll(Start("buyer"), Start("other-buyer"));
        var winner = Assert.Single(attempts, x => x.Result != null);
        Assert.Contains("temporarily held", Assert.Single(attempts, x => x.Result == null).Failure);
        Assert.Equal(1, f.Gateway.OrdersCreated);
        await using var verify = f.Open();
        var service = f.CreateCheckout(verify);
        var completed = await service.VerifyAsync(1, winner.Buyer, winner.Result!.CheckoutId, f.Payload(), default);
        Assert.NotNull(completed?.OrderId);
        Assert.Equal(completed, await service.VerifyAsync(1, winner.Buyer, winner.Result.CheckoutId, f.Payload(), default));

        await using var read = f.Open();
        Assert.Single(await read.Orders.ToListAsync());
        Assert.Single(await read.InvoicePaymentAllocations.ToListAsync());
        Assert.Single(await read.InventoryTransactions.ToListAsync());
        Assert.Equal(0m, (await read.Products.SingleAsync()).Quantity);
    }

    [RefundPostgresFact]
    public async Task FieldbookHeldCapture()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var id = (await f.Start()).CheckoutId;
        (await f.Context.Products.SingleAsync()).Quantity = 0;
        await f.Context.SaveChangesAsync();
        await using var staff = f.Open();
        var recovery = f.CreateCheckout(staff);
        Assert.Equal("captured", (await recovery.RecoverAsync(1, "operator", true, id, "check", default))!.Status);
        Assert.Equal("assistance", (await recovery.RecoverAsync(1, "operator", true, id, "retry", default))!.Status);
        var row = Assert.Single(await recovery.ListRecoveryAsync(1, null, false, "pay_sample", 0, default));
        Assert.Equal(id, row.Id);
        Assert.Equal("stock", row.History.First().Outcome);
        await using var read = f.Open();
        Assert.Equal(0m, (await read.Products.SingleAsync()).Quantity);
        Assert.Equal(1, f.Gateway.OrdersCreated);
        Assert.Empty(read.Orders);
        Assert.Empty(read.InventoryTransactions);
        Assert.Empty(read.Invoices);
        Assert.Empty(read.InvoicePaymentAllocations);
    }

    [RefundPostgresFact]
    public async Task FieldbookInvoiceFailure()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var id = (await f.Start()).CheckoutId;
        await f.Context.Database.ExecuteSqlRawAsync("ALTER TABLE \"Invoices\" ADD CONSTRAINT fieldbook_fault CHECK (false)");
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => f.Verify(id));
        Assert.Equal("fieldbook_fault", Assert.IsType<PostgresException>(error.InnerException).ConstraintName);
        await using (var read = f.Open())
        {
            Assert.Empty(read.Orders);
            Assert.Empty(read.InventoryTransactions);
            Assert.Empty(read.Invoices);
            Assert.Empty(read.InvoicePaymentAllocations);
            Assert.Equal(10m, (await read.Products.SingleAsync()).Quantity);
            await read.Database.ExecuteSqlRawAsync("ALTER TABLE \"Invoices\" DROP CONSTRAINT fieldbook_fault");
        }
        for (var i = 0; i < 2; i++)
        {
            await using var retry = f.Open();
            Assert.Equal("completed", (await f.CreateCheckout(retry).VerifyAsync(1, "buyer", id, f.Payload(), default))!.Status);
        }
        await using var final = f.Open();
        Assert.Equal(1, f.Gateway.OrdersCreated);
        Assert.Equal(600m, (await final.Orders.SingleAsync()).AmountPaid);
        Assert.Equal(8m, (await final.Products.SingleAsync()).Quantity);
        Assert.Single(final.InventoryTransactions);
        var invoice = await final.Invoices.SingleAsync(i => i.IsBillingDocument);
        var receipt = await final.Invoices.SingleAsync(i => !i.IsBillingDocument);
        Assert.Equal("pay_sample", receipt.ReferenceNumber);
        var link = await final.InvoicePaymentAllocations.SingleAsync();
        Assert.Equal(invoice.Id, link.TargetInvoiceId);
        Assert.Equal(receipt.Id, link.SourcePaymentInvoiceId);
    }

    [RefundPostgresFact]
    public async Task FieldbookRecoveryScope()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var id = (await f.Start()).CheckoutId;
        await using var device = f.Open();
        var recovery = f.CreateCheckout(device);
        Assert.Equal(id, Assert.Single(await recovery.ListRecoveryAsync(1, "buyer", false, null, 0, default)).Id);
        foreach (var (tenant, actor) in new[] { (1, "other"), (2, "buyer") })
        {
            Assert.Empty(await recovery.ListRecoveryAsync(tenant, actor, false, null, 0, default));
            Assert.Null(await recovery.RecoverAsync(tenant, actor, false, id, "check", default));
        }
        Assert.Equal(0, f.Gateway.PaymentFetches);
        Assert.Equal(1, f.Gateway.OrdersCreated);
        Assert.Empty(device.Orders);
        Assert.Empty(device.Invoices);
        Assert.Empty(device.InventoryTransactions);
    }

    [RefundPostgresFact]
    public async Task FieldbookReviewChanged()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var address = await f.AddAddressAsync("111111");
        var quote = await Fixture.Orders(f.Context).PriceCartAsync(1, new PriceCartRequest
        {
            DeliveryPin = "111111", Items = [new() { ProductId = 1, Quantity = 2 }]
        }, true, "buyer");
        Assert.Equal(600m, quote.Total);
        await using (var admin = f.Open())
        {
            (await admin.Products.SingleAsync()).Price = 350;
            await admin.SaveChangesAsync();
        }
        await using var submit = f.Open();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => f.CreateCheckout(submit)
            .StartAsync(1, "buyer", "review", new([new(1, 2)], address, null, ExpectedAmountPaise: 60000), default));
        Assert.Contains("Review the updated order summary", error.Message);
        Assert.Equal(0, f.Gateway.OrdersCreated);
        Assert.Empty(submit.RazorpayCheckouts);
        Assert.Empty(submit.Orders);
    }

    [RefundPostgresFact]
    public async Task FieldbookPaymentInterruption()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var started = await f.Start();
        f.Gateway.Captured = false;
        f.Gateway.NoPaymentAttempts = true;
        f.Gateway.StatusOffline = true;
        await using (var device = f.Open())
        {
            var interrupted = await f.CreateCheckout(device).RecoverAsync(1, "buyer", false, started.CheckoutId, "check", default);
            Assert.Equal("assistance", interrupted!.Status);
            Assert.Equal("verifying", (await device.CheckoutRecoveryEvents.SingleAsync()).Outcome);
            Assert.Empty(device.Orders);
        }
        f.Gateway.StatusOffline = false;
        await using var retry = f.Open();
        var recovery = f.CreateCheckout(retry);
        Assert.Equal(started.CheckoutId, Assert.Single(await recovery.ListRecoveryAsync(1, "buyer", false, null, 0, default)).Id);
        Assert.Equal("resumable", (await recovery.RecoverAsync(1, "buyer", false, started.CheckoutId, "check", default))!.Status);
        var status = await recovery.RecoverAsync(1, "buyer", false, started.CheckoutId, "resume", default);
        Assert.Equal("resumable", status!.Status);
        Assert.Null(status.RazorpayOrderId);
        var resumed = await f.Start(key: "pay-again");
        Assert.Equal("pending", resumed.Status);
        Assert.Equal(started.RazorpayOrderId, resumed.RazorpayOrderId);
        Assert.Equal(1, f.Gateway.OrdersCreated);
        Assert.Empty(retry.Orders);
        Assert.Empty(retry.InventoryTransactions);
    }

    [RefundPostgresFact]
    public async Task FieldbookRefundedResume()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var started = await f.Start();
        var id = (await f.Verify(started.CheckoutId))!.OrderId!.Value;
        f.Gateway.Status = "refunded";
        f.Gateway.AmountRefunded = 60000;
        f.Gateway.Refunds["rfnd_full"] = (60000, "processed", "INR", "pay_sample");
        await f.RefundWebhook("refund.processed", "rfnd_full", 60000);
        await using var db = f.Open();
        var view = await f.CreateCheckout(db).RecoverAsync(1, "buyer", false, started.CheckoutId, "resume", default);
        Assert.True(view == null || view.OrderId == id && view.Status != "payable");
        Assert.Equal(1, f.Gateway.OrdersCreated);
        Assert.Single(db.Orders);
        Assert.Equal(60000L, (await db.RazorpayRefunds.SingleAsync()).AmountPaise);
    }

    private sealed class InterruptHistory : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        public bool Interrupted { get; private set; }
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> NonQueryExecutingAsync(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("INSERT INTO \"__EFMigrationsHistory\""))
            {
                Interrupted = true;
                throw new IOException("Fieldbook interruption before migration history write");
            }
            return ValueTask.FromResult(result);
        }
    }

    [RefundPostgresFact]
    public async Task FieldbookMigrationRecovery()
    {
        var database = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(RefundDatabaseVariable));
        Assert.Equal("127.0.0.1", database.Host);
        Assert.NotEqual(5432, database.Port);
        Assert.Equal("postgres", database.Database);
        database.Database = $"smartsofto_refund_test_{Guid.NewGuid():N}";
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(database.ConnectionString).Options;
        await using var original = new ApplicationDbContext(options);
        var revisions = original.Database.GetMigrations().ToArray();
        var index = Array.FindIndex(revisions, r => r.EndsWith("_AddDairyOperations"));
        Assert.True(index > 0);
        try
        {
            await original.GetService<IMigrator>().MigrateAsync(revisions[index - 1]);
            var fault = new InterruptHistory();
            await using (var interrupted = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>(options)
                .AddInterceptors(fault).Options))
                await Assert.ThrowsAsync<IOException>(() => interrupted.GetService<IMigrator>().MigrateAsync(revisions[index]));
            Assert.True(fault.Interrupted);
            await using var retry = new ApplicationDbContext(options);
            Assert.Equal(revisions[..index], await retry.Database.GetAppliedMigrationsAsync());
            Assert.False(await retry.Database.SqlQueryRaw<bool>("SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'SupportTickets' AND column_name = 'PhoneCiphertext') AS \"Value\"").SingleAsync());
            await retry.Database.MigrateAsync();
            Assert.Equal(revisions, await retry.Database.GetAppliedMigrationsAsync());
            Assert.Empty(await retry.OrderOperations.ToListAsync());
        }
        finally { await original.Database.EnsureDeletedAsync(); }
    }

    [RefundPostgresFact]
    public async Task FieldbookReturnedPack()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var db = f.Context;
        var id = (await f.Verify((await f.Start()).CheckoutId))!.OrderId!.Value;
        var orders = Fixture.Orders(db);
        await orders.UpdateOrderStatusAsync(1, id, OrderStatus.Preparing, "operator");
        await orders.UpdateOrderStatusAsync(1, id, OrderStatus.OutForDelivery, "operator", SelfDelivery);
        var attempt = new RecordOperation(Guid.NewGuid(), 0, OperationType.DeliveryIssue, "Seal broken",
            DeliveryIssue.Returned, DeliveryNext.ReviewCancellation, "Returned unopened", DateTimeOffset.UtcNow);
        await orders.RecordOperationAsync(1, id, "operator", attempt);
        var last = (await db.OrderOperations.SingleAsync()).Id;
        var discard = new RecordOperation(Guid.NewGuid(), last, OperationType.Disposition, "Lot A failed inspection",
            Disposition: Disposition.Discarded, ProductId: 1, Quantity: 2);
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.RecordOperationAsync(1, id, "operator", discard));
        db.ChangeTracker.Clear();
        Assert.Equal(8m, (await db.Products.SingleAsync()).Quantity);
        // Seed the completed cancellation boundary without initiating a provider operation.
        (await db.Orders.SingleAsync()).Status = OrderStatus.Cancelled;
        db.OrderStatusChanges.Add(new OrderStatusChange { TenantId = 1, OrderId = id, PreviousStatus = OrderStatus.OutForDelivery,
            NewStatus = OrderStatus.Cancelled, ChangedAtUtc = DateTime.UtcNow });
        await db.SaveChangesAsync();
        Assert.True(await orders.RecordOperationAsync(1, id, "operator", discard));
        var key = await db.OrderOperations.MaxAsync(x => x.Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.RecordOperationAsync(1, id, "operator",
            discard with { RequestId = Guid.NewGuid(), LastId = key }));
        await using var read = f.Open();
        var entry = await read.OrderOperations.SingleAsync(e => e.Kind == OperationType.Disposition);
        Assert.Equal((id, 1, 2m), (entry.OrderId, entry.ProductId!.Value, entry.Quantity!.Value));
        Assert.Equal(Disposition.Discarded, entry.Disposition);
        Assert.Equal("operator", entry.ActorId);
        Assert.Equal(discard.Note, entry.Note);
        Assert.Equal(8m, (await read.Products.SingleAsync()).Quantity);
        Assert.Single(read.InventoryTransactions);
    }

    [RefundPostgresFact]
    public async Task FieldbookWorkerRestart()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var id = (await f.Verify((await f.Start()).CheckoutId))!.OrderId!.Value;
        var request = new RequestOrderRefund(Guid.NewGuid(), 100m, "Damaged pack");
        await Fixture.Orders(f.Context).RequestRefundAsync(1, id, "operator", request);
        f.Gateway.InterruptAfterAcceptance = true;
        await Assert.ThrowsAsync<IOException>(() => f.ProcessRefund(id, request.RequestId, submit: true));
        var receipt = Assert.Single(f.Gateway.Receipts);
        await using (var clock = f.Open())
        {
            var intent = await clock.RazorpayRefundIntents.SingleAsync();
            Assert.Equal(RefundIntentState.Submitting, intent.State);
            intent.NextAttemptUtc = DateTime.UtcNow.AddSeconds(-1);
            await clock.SaveChangesAsync();
        }
        f.Gateway.AmountRefunded = 10000;
        f.Gateway.Refunds[receipt.Key] = (10000, "processed", "INR", "pay_sample");
        await f.ProcessRefund(id, request.RequestId, submit: true);
        await f.ProcessRefund(id, request.RequestId, submit: true);
        await using var read = f.Open();
        Assert.Equal(RefundIntentState.Processed, (await read.RazorpayRefundIntents.SingleAsync()).State);
        Assert.Equal(receipt.Key, (await read.RazorpayRefunds.SingleAsync()).Id);
        Assert.Single(f.Gateway.Submissions);
        Assert.Equal(500m, (await Fixture.Orders(read).GetRefundsAsync(1, id))!.RemainingAmount);
    }

    [RefundPostgresFact]
    public async Task FieldbookRescheduleBoundary()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var db = f.Context;
        await f.AddAddressAsync("111111");
        var orders = Fixture.Orders(db);
        var now = DateTimeOffset.UtcNow;
        foreach (var id in new[] { 71, 72 })
            db.Orders.Add(new Order
            {
                Id = id, TenantId = 1, ClientId = 1, ProductId = 1, OrderNumber = $"DROP-{id}", Status = OrderStatus.OutForDelivery,
                PaymentMethod = PaymentMethod.Cash, OrderDate = now.UtcDateTime, CreatedAt = now.UtcDateTime,
                UnitPrice = 100, TotalAmount = 100, Quantity = 1, ShippingAddressLine1 = $"Park {id}", ShippingPostalCode = "222222"
            });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        foreach (var id in new[] { 71, 72 })
            await orders.RecordOperationAsync(1, id, "operator", new RecordOperation(Guid.NewGuid(), 0, OperationType.DeliveryIssue,
                "First attempt", id == 71 ? DeliveryIssue.Unavailable : DeliveryIssue.Address, DeliveryNext.Reschedule,
                "No reply", now, now.AddDays(1)));
        await using var read = f.Open();
        var entries = await read.OrderOperations.OrderBy(e => e.OrderId).ToListAsync();
        Assert.Equal(new[] { 71, 72 }, entries.Select(e => e.OrderId));
        Assert.Equal(new DeliveryIssue?[] { DeliveryIssue.Unavailable, DeliveryIssue.Address }, entries.Select(e => e.Issue));
        Assert.All(entries, e => Assert.Equal(now.AddDays(1).Date, e.RescheduledFor!.Value.Date));
        foreach (var order in await read.Orders.ToListAsync())
        {
            Assert.Equal(OrderStatus.OutForDelivery, order.Status);
            Assert.Equal($"Park {order.Id}", order.ShippingAddressLine1);
            Assert.Equal("222222", order.ShippingPostalCode);
            Assert.Equal(OrderStatus.OutForDelivery, (await Fixture.Orders(read).GetOrderAsync(1, order.Id, "buyer", false))!.Status);
        }
        var profile = await read.ClientAddresses.SingleAsync();
        Assert.Equal("House 1", profile.AddressLine1);
        Assert.Equal("111111", profile.PostalCode);
        Assert.Empty(await read.InventoryTransactions.ToListAsync());
        var day = DateOnly.FromDateTime(now.UtcDateTime);
        foreach (var date in new[] { day, day.AddDays(1) })
            Assert.Empty(JsonSerializer.SerializeToElement(await orders.PackingAsync(1, date)).GetProperty("lines").EnumerateArray());
    }

    [RefundPostgresFact]
    public async Task FieldbookPickingList()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var db = f.Context;
        var orders = Fixture.Orders(db);
        (await db.Products.SingleAsync()).PackLabel = "250 g";
        db.Products.Add(new Product { Id = 2, Name = "Paneer", SKU = "P2", TenantId = 1, PackLabel = "500 g", Quantity = 5 });
        var date = DateTime.UtcNow.Date;
        Order Sample(int id, OrderStatus status, PaymentMethod method = PaymentMethod.Cash) => new()
        {
            Id = id, TenantId = 1, ClientId = 1, ProductId = 1, OrderNumber = $"PICK-{id}", Status = status,
            PaymentMethod = method, OrderDate = date, CreatedAt = date, UnitPrice = 100, TotalAmount = 100, Quantity = 1,
            Items = [new() { ProductId = 1, Quantity = 1, ProductName = "Paneer", UnitPrice = 100 }]
        };
        var multi = Sample(51, OrderStatus.Preparing);
        multi.Items.Add(new() { ProductId = 2, Quantity = 2, ProductName = "Paneer", UnitPrice = 200 });
        multi.TotalAmount = 500;
        db.Orders.AddRange(multi, Sample(52, OrderStatus.Pending), Sample(53, OrderStatus.Cancelled),
            Sample(54, OrderStatus.Delivered), Sample(55, OrderStatus.Preparing, PaymentMethod.Razorpay));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var result = await orders.PackingAsync(1, DateOnly.FromDateTime(date));
        var lines = JsonSerializer.SerializeToElement(result).GetProperty("lines").EnumerateArray().ToList();
        Assert.Equal(3, lines.Count);
        Assert.Equal(2, lines.Count(l => l.GetProperty("Id").GetInt32() == 51));
        Assert.Single(lines, l => l.GetProperty("Id").GetInt32() == 52);
        Assert.Equal(2m, lines.Where(l => l.GetProperty("pack").GetString() == "250 g").Sum(l => l.GetProperty("Quantity").GetDecimal()));
        Assert.Equal(2m, Assert.Single(lines, l => l.GetProperty("pack").GetString() == "500 g").GetProperty("Quantity").GetDecimal());
        foreach (var id in new[] { 53, 54, 55 })
            await Assert.ThrowsAsync<InvalidOperationException>(() => orders.UpdateOrderStatusAsync(1, id, OrderStatus.OutForDelivery, "operator", SelfDelivery));
        Assert.Empty(db.OrderStatusChanges);
    }

    [RefundPostgresFact]
    public async Task FieldbookCancellationRace()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var id = (await f.Verify((await f.Start()).CheckoutId))!.OrderId!.Value;
        var orders = Fixture.Orders(f.Context);
        await orders.UpdateOrderStatusAsync(1, id, OrderStatus.Preparing, "operator");
        var request = new RequestCancellation(Guid.NewGuid(), CancellationReason.ChangedMind);
        await orders.RequestCancellationAsync(1, id, "buyer", false, request);
        async Task Decide(CancellationDecision decision)
        {
            await using var writer = f.Open();
            try
            {
                await Fixture.Orders(writer).DecideCancellationAsync(1, id, "operator", request.RequestId,
                    new(decision, "Test decision", true));
            }
            catch (InvalidOperationException) { }
            catch (Exception ex) when ((ex as PostgresException ?? ex.InnerException as PostgresException)?.SqlState == "40001") { }
        }
        await Task.WhenAll(Decide(CancellationDecision.Approve), Decide(CancellationDecision.Reject));
        await using var read = f.Open();
        var decision = await read.OrderCancellations.SingleAsync();
        Assert.NotNull(decision.DecidedAtUtc);
        Assert.True(decision.State is CancellationState.Approved or CancellationState.Rejected);
        Assert.Equal(decision.State == CancellationState.Approved ? 1 : 0, await read.RazorpayRefundIntents.CountAsync());
        Assert.Empty(f.Gateway.Submissions);
    }

    [RefundPostgresFact]
    public async Task FieldbookPartialCancellation()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var id = (await f.Verify((await f.Start()).CheckoutId))!.OrderId!.Value;
        f.Gateway.Refunds["rfnd_partial"] = (10000, "processed", "INR", "pay_sample");
        f.Gateway.AmountRefunded = 10000;
        await f.RefundWebhook("refund.processed", "rfnd_partial", 10000);
        var orders = Fixture.Orders(f.Context);
        await orders.RequestCancellationAsync(1, id, "buyer", false, new(Guid.NewGuid(), CancellationReason.ChangedMind));
        await using var read = f.Open();
        var staff = (await Fixture.Orders(read).GetCancellationAsync(1, id, "operator", true))!;
        var customer = (await Fixture.Orders(read).GetCancellationAsync(1, id, "buyer", false))!;
        Assert.Equal(500m, staff.RefundableAmount);
        Assert.Equal(CancellationState.Approved, Assert.Single(customer.History).State);
        Assert.Equal(customer.RefundState, staff.RefundState);
        Assert.NotEqual(CancellationRefundState.Processed, customer.RefundState);
        Assert.Equal(OrderStatus.Pending, (await read.Orders.SingleAsync()).Status);
        Assert.Equal(8m, (await read.Products.SingleAsync()).Quantity);
        Assert.Empty(f.Gateway.Submissions);
    }

    [RefundPostgresFact]
    public async Task FieldbookPricePrecision()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var pack = await f.Context.Products.AsNoTracking().SingleAsync();
        var original = pack.Price;
        foreach (var value in new[] { 95.555m, 95.999m })
        {
            pack.Price = value;
            await Assert.ThrowsAsync<ArgumentException>(() => new ProductService(f.Context).UpdateProductAsync(1, pack));
            await Assert.ThrowsAsync<ArgumentException>(() => new ProductService(f.Context).CreateProductAsync(1, new Product { Name = "Invalid", Price = value }));
            Assert.Equal(original, (await f.Context.Products.AsNoTracking().SingleAsync()).Price);
        }
        foreach (var value in new[] { 95m, 95.5m, 95.55m })
        {
            pack.Price = value;
            await using var writer = f.Open();
            Assert.True(await new ProductService(writer).UpdateProductAsync(1, pack));
            await using var read = f.Open();
            Assert.Equal(value, (await read.Products.SingleAsync()).Price);
            var quote = await Fixture.Orders(read).PriceCartAsync(1, new PriceCartRequest
            {
                DeliveryPin = "111111", Items = [new() { ProductId = 1, Quantity = 1 }]
            }, true, "buyer");
            Assert.Equal(value, quote.Subtotal);
        }
    }

    [RefundPostgresFact]
    public async Task FieldbookProductPriceHistory()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var id = (await f.Verify((await f.Start()).CheckoutId))!.OrderId!.Value;
        var db = f.Context;
        db.ChangeTracker.Clear();
        var products = new ProductService(db);
        var pack = await db.Products.AsNoTracking().SingleAsync();
        pack.Price = 95;
        pack.PackLabel = "250 g";
        Assert.True(await products.UpdateProductAsync(1, pack));
        var input = new PriceCartRequest { DeliveryPin = "111111", Items = [new() { ProductId = 1, Quantity = 2 }] };
        var quote = await Fixture.Orders(db).PriceCartAsync(1, input, true, "buyer");
        Assert.Equal(190m, quote.Subtotal);
        await using var read = f.Open();
        var original = await read.OrderItems.SingleAsync(line => line.OrderId == id);
        Assert.Equal(300m, original.UnitPrice);
        Assert.Equal(600m, (await read.Orders.SingleAsync(o => o.Id == id)).TotalAmount);
        Assert.Equal("250 g", (await new ProductService(read).GetOnlineProductAsync(1, 1))!.PackLabel);
    }

    [RefundPostgresFact]
    public async Task FieldbookSkuRace()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        // This fixture seeds product 1 explicitly, outside PostgreSQL's identity sequence.
        await f.Context.Database.ExecuteSqlRawAsync("""SELECT setval(pg_get_serial_sequence('"Products"', 'Id'), 1, true)""");
        async Task<Product?> Add(string sku, int tenant = 1)
        {
            await using var db = f.Open();
            try { return await new ProductService(db).CreateProductAsync(tenant, new Product { Name = "Fixture", SKU = sku, Price = 12 }); }
            catch (SmartSofto.Commerce.Application.Exceptions.BusinessConflictException) { return null; }
        }
        var automatic = await Task.WhenAll(Add(""), Add("  "));
        Assert.Equal(2, automatic.Select(p => p!.SKU).Distinct().Count());
        var manual = await Task.WhenAll(Add(" PNR-500 "), Add("pnr-500"));
        var winner = Assert.Single(manual, p => p != null)!;
        Assert.Equal(winner.SKU.Trim(), winner.SKU);
        var service = new ProductService(f.Context);
        Assert.True(await service.ArchiveProductAsync(1, winner.Id));
        Assert.Null(await Add("PNR-500"));
        if (!await f.Context.Tenants.AnyAsync(t => t.Id == 2))
        {
            f.Context.Tenants.Add(new Tenant { Id = 2, Name = "Second", Code = "second", IsActive = true });
            await f.Context.SaveChangesAsync();
        }
        Assert.NotNull(await Add("PNR-500", 2));
        var original = automatic.First()!;
        var assigned = original.SKU;
        original.SKU = "";
        Assert.True(await service.UpdateProductAsync(1, original));
        Assert.Equal(assigned, (await f.Context.Products.AsNoTracking().SingleAsync(p => p.Id == original.Id)).SKU);
    }

    [RefundPostgresFact]
    public async Task FieldbookSkuUniqueness()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var db = f.Context;
        var product = await db.Products.AsNoTracking().SingleAsync();
        var duplicate = new Product { Id = 2, Name = "Different stock item", SKU = product.SKU, Price = 100, Quantity = 2 };
        try { await new ProductService(db).CreateProductAsync(1, duplicate, "operator"); }
        catch (SmartSofto.Commerce.Application.Exceptions.BusinessConflictException) { }
        await using var read = f.Open();
        Assert.Single(await read.Products.Where(p => p.TenantId == 1 && p.SKU == product.SKU).ToListAsync());
        Assert.Equal(product.Id, Assert.Single(await new ProductService(read).GetOnlineProductsAsync(1)).Id);
    }

    [RefundPostgresFact]
    public async Task FieldbookStockWriteFailures()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        await using (var failed = f.Open())
        {
            // Database rejects the overlength ledger reason, after the stock mutation.
            var error = await Assert.ThrowsAsync<DbUpdateException>(() =>
                new InventoryService(failed).AdjustStock(1, 1, -1, new string('X', 51), null, "operator"));
            Assert.Equal("22001", Assert.IsType<PostgresException>(error.InnerException).SqlState);
        }
        await using var read = f.Open();
        Assert.Equal(10m, (await read.Products.AsNoTracking().SingleAsync()).Quantity);
        Assert.Empty(read.InventoryTransactions);
        var service = new InventoryService(f.Context);
        foreach (var (qty, note) in new[] { (-2, "Damaged"), (-3, "Spoiled") })
        {
            await service.AdjustStock(1, 1, qty, "StockOut", note, "operator");
            Assert.Equal(10m + qty, (await read.Products.AsNoTracking().SingleAsync()).Quantity);
            var line = await read.InventoryTransactions.AsNoTracking().SingleAsync(t => t.Note == note);
            Assert.Equal(qty, line.QuantityDelta);
            await service.AdjustStock(1, 1, -qty, "StockIn", "Restore opening balance", "operator");
        }
    }

    [RefundPostgresFact]
    public async Task FieldbookPhaseSixUpgrade()
    {
        await using var f = await Fixture.CreateAsync(postgres: true, migrate: true);
        var db = f.Context;
        var id = await LineOrder(f);
        var orders = Fixture.Orders(db);
        await orders.UpdateOrderStatusAsync(1, id, OrderStatus.Preparing, "operator");
        await orders.UpdateOrderStatusAsync(1, id, OrderStatus.OutForDelivery, "operator", SelfDelivery);
        await orders.UpdateOrderStatusAsync(1, id, OrderStatus.Delivered, "operator");
        var before = await db.Invoices.AsNoTracking().OrderBy(i => i.Id).Select(i => i.Id).ToArrayAsync();
        var migration = db.GetService<IMigrator>();
        var all = db.Database.GetMigrations().ToArray();
        var phaseSix = Array.FindIndex(all, id => id.EndsWith("_PhaseSix", StringComparison.Ordinal));
        Assert.True(phaseSix > 0);
        // Disposable fixture only. Rehearse an existing delivered order at the immediate predecessor.
        await migration.MigrateAsync(all[phaseSix - 1]);
        await db.Database.ExecuteSqlRawAsync("""UPDATE "Products" SET "SKU" = ' p1 ', "IsActive" = false WHERE "Id" = 2""");
        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.MigrateAsync());
        Assert.Contains("SKU conflicts", error.MessageText);
        Assert.Equal(all[..phaseSix], await db.Database.GetAppliedMigrationsAsync());
        await db.Database.ExecuteSqlRawAsync("""UPDATE "Products" SET "SKU" = '' WHERE "Id" = 2""");
        await Assert.ThrowsAsync<PostgresException>(() => db.Database.MigrateAsync());
        await db.Database.ExecuteSqlRawAsync("""UPDATE "Products" SET "SKU" = 'G2' WHERE "Id" = 2""");
        await db.Database.MigrateAsync();
        await using var read = f.Open();
        Assert.Equal(before, await read.Invoices.OrderBy(i => i.Id).Select(i => i.Id).ToArrayAsync());
        Assert.Equal(OrderStatus.Delivered, (await read.Orders.SingleAsync()).Status);
        Assert.Equal(66000L, (await read.RazorpayCheckouts.SingleAsync()).AmountPaise);
        Assert.All(await read.Products.ToListAsync(), p => Assert.Equal(9m, p.Quantity));
        Assert.Empty(read.OrderHandovers);
        Assert.Empty(read.LineCancellations);
    }

    [RefundPostgresFact]
    public async Task FieldbookLineCoupon()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        f.Context.StorefrontCoupons.Add(new StorefrontCoupon { TenantId = 1, Code = "SAVE", Kind = CouponKind.FixedAmount,
            MinimumOrder = 500, Value = 50, IsActive = true });
        var id = await LineOrder(f, coupon: "SAVE");
        var coupon = await f.Context.StorefrontCoupons.SingleAsync();
        coupon.MinimumOrder = 100;
        coupon.Value = 99;
        await f.Context.SaveChangesAsync();
        var orders = Fixture.Orders(f.Context);
        var input = new LineRequest(2, Guid.NewGuid(), "Changed mind");
        var q = JsonSerializer.SerializeToElement(await orders.LineChangeAsync(1, id, "buyer", false, input));
        Assert.Equal(-50, q.GetProperty("DiscountChange").GetDecimal());
        Assert.Equal(350, q.GetProperty("Refund").GetDecimal());
        var seller = JsonSerializer.SerializeToElement(await orders.LineChangeAsync(1, id, "operator", true, input));
        Assert.Equal(203.33m, seller.GetProperty("Remaining").GetDecimal());
        Assert.Equal(406.67m, seller.GetProperty("Refund").GetDecimal());
    }

    [RefundPostgresFact]
    public async Task FieldbookLineCancellation()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var id = await LineOrder(f);
        var db = f.Context;
        var orders = Fixture.Orders(db);
        var zone = await db.DeliveryZones.SingleAsync();
        zone.DeliveryCharge = 99;
        zone.FreeDeliveryThreshold = 150;
        await db.SaveChangesAsync();
        var input = new LineRequest(2, Guid.NewGuid(), "Changed mind");
        Assert.Null(await orders.LineChangeAsync(2, id, "operator", true, input));
        Assert.Null(await orders.LineChangeAsync(1, id, "stranger", false, input));
        var preview = JsonSerializer.SerializeToElement(await orders.LineChangeAsync(1, id, "buyer", false, input));
        Assert.Equal(-40, preview.GetProperty("DeliveryChange").GetDecimal());
        Assert.Equal(260, preview.GetProperty("Remaining").GetDecimal());
        Assert.Equal(400, preview.GetProperty("Refund").GetDecimal());
        input = input with { Confirmation = preview.GetProperty("confirmation").GetString() };
        async Task<bool> Confirm()
        {
            await using var other = f.Open();
            try { await Fixture.Orders(other).LineChangeAsync(1, id, "buyer", false, input); return true; }
            catch (InvalidOperationException) { return false; }
        }
        Assert.Single(await Task.WhenAll(Confirm(), Confirm()), x => x);
        var intent = await db.RazorpayRefundIntents.AsNoTracking().SingleAsync();
        Assert.Equal(40000L, intent.RequestedPaise);
        Assert.Equal(RefundIntentState.Review, intent.State);
        Assert.Equal(10, (await db.Products.AsNoTracking().SingleAsync(p => p.Id == 2)).Quantity);
        Assert.Equal(660, (await db.Orders.AsNoTracking().SingleAsync()).TotalAmount);
        Assert.Equal(2, await db.OrderItems.CountAsync());
        Assert.Equal(intent.Id, (await db.LineCancellations.SingleAsync()).RefundId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.UpdateOrderStatusAsync(1, id, OrderStatus.Preparing, "staff"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.RequestCancellationAsync(1, id, "buyer", false, new(Guid.NewGuid(), CancellationReason.Other)));
        Assert.True(await orders.RecheckRefundAsync(1, id, intent.Id));
        Assert.Equal(RefundIntentState.Review, (await db.RazorpayRefundIntents.AsNoTracking().SingleAsync()).State);
        Assert.NotEqual(CancellationAction.Automatic, (await orders.GetCancellationAsync(1, id, "buyer", false))!.Action);
        f.Gateway.AmountRefunded = 40000;
        f.Gateway.Receipts["rfnd_line"] = intent.Receipt;
        f.Gateway.Refunds["rfnd_line"] = (40000, "processed", "INR", "pay_sample");
        await f.ProcessRefund(id, intent.Id);
        await f.ProcessRefund(id, intent.Id);
        Assert.Equal(RefundIntentState.Processed, (await db.RazorpayRefundIntents.AsNoTracking().SingleAsync()).State);
        var last = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            orders.LineChangeAsync(1, id, "buyer", false, new(1, Guid.NewGuid(), "Last")));
        Assert.Contains("last product", last.Message);
        var full = await orders.RequestCancellationAsync(1, id, "buyer", false, new(Guid.NewGuid(), CancellationReason.Other));
        Assert.Equal(260m, full!.RefundableAmount);
        // Separate authorized full-order path, simulated externally reconciled outstanding amount only.
        var final = await db.RazorpayRefundIntents.AsNoTracking().SingleAsync(i => i.CancellationId != null);
        f.Gateway.AmountRefunded = 66000;
        f.Gateway.Refunds["rfnd_balance"] = (26000, "processed", "INR", "pay_sample");
        await f.ProcessRefund(id, final.Id);
        await f.ProcessRefund(id, final.Id);
        await using var read = f.Open();
        Assert.Equal(OrderStatus.Cancelled, (await read.Orders.SingleAsync()).Status);
        Assert.All(await read.Products.ToListAsync(), product => Assert.Equal(10, product.Quantity));
        Assert.Equal(66000L, await read.RazorpayRefunds.SumAsync(r => r.AmountPaise));
    }

    private static async Task<int> LineOrder(Fixture f, decimal minimum = 0, string? coupon = null, string? deliveryMethod = null)
    {
        var db = f.Context;
        var zone = await db.DeliveryZones.SingleAsync();
        zone.DeliveryCharge = 40;
        zone.GstTreatment = "Proportional";
        zone.MinimumOrder = minimum;
        zone.FreeDeliveryThreshold = 500;
        (await db.Products.SingleAsync()).Price = 220;
        db.Products.Add(new Product { Id = 2, Name = "Ghee", SKU = "G2", Price = 440m, Quantity = 10m,
            TenantId = 1, StorefrontProductGroupId = 1, IsOnlineApproved = true });
        await db.SaveChangesAsync();
        f.Gateway.Amount = coupon == null ? 66000 : 61000;
        var started = await f.Checkout.StartAsync(1, "buyer", "lines", new([new(1, 1m), new(2, 1m)], null,
            new AddressRequest { State = "Haryana", City = "Gurugram", Line1 = "House 1", Phone = "9876543210", Pincode = "111111" },
            coupon, ExpectedAmountPaise: f.Gateway.Amount, DeliveryMethod: deliveryMethod), default);
        if (deliveryMethod == null)
        {
            // Exercise historical cancellation terms on an old-style accepted delivery snapshot.
            var attempt = await db.RazorpayCheckouts.SingleAsync();
            var request = db.DeliveryPhones.ReadCheckout(attempt);
            var quote = JsonSerializer.Deserialize<OrderPricingResult>(attempt.PricingJson)!;
            var legacyPrice = quote.Total;
            await DeliveryPinSettings.ApplyToQuoteAsync(db, 1, "111111", quote);
            Assert.Equal(legacyPrice, quote.Total);
            request.DeliveryMethod = null;
            db.DeliveryPhones.StoreCheckout(attempt, request);
            attempt.PricingJson = JsonSerializer.Serialize(quote);
            await db.SaveChangesAsync();
        }
        return (await f.Verify(started.CheckoutId))!.OrderId!.Value;
    }

    [RefundPostgresFact]
    public async Task FieldbookLineApproval()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var id = await LineOrder(f);
        var orders = Fixture.Orders(f.Context);
        var request = new LineRequest(2, Guid.NewGuid(), "Wrong product");
        async Task<LineRequest> Preview(bool staff)
        {
            var q = JsonSerializer.SerializeToElement(await orders.LineChangeAsync(1, id, staff ? "operator" : "buyer", staff, request));
            return request with { Confirmation = q.GetProperty("confirmation").GetString() };
        }
        var old = await Preview(false);
        await orders.UpdateOrderStatusAsync(1, id, OrderStatus.Preparing, "operator");
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.LineChangeAsync(1, id, "buyer", false, old));
        await orders.LineChangeAsync(1, id, "buyer", false, await Preview(false));
        Assert.Empty(f.Context.RazorpayRefundIntents);
        var approve = (await Preview(true)) with { Stopped = true };
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.LineChangeAsync(1, id, "operator", true, approve));
        await orders.LineChangeAsync(1, id, "operator", true, approve with { Saleable = false });
        Assert.Equal(9, (await f.Context.Products.AsNoTracking().SingleAsync(p => p.Id == 2)).Quantity);
        Assert.Equal(2, await f.Context.LineCancellations.CountAsync());
    }

    [RefundPostgresFact]
    public async Task FieldbookLineRace()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var id = await LineOrder(f);
        async Task<LineRequest> Preview(bool admin)
        {
            var input = new LineRequest(2, Guid.NewGuid(), "Fixture");
            var q = JsonSerializer.SerializeToElement(await Fixture.Orders(f.Context).LineChangeAsync(1, id,
                admin ? "operator" : "buyer", admin, input));
            return input with { Confirmation = q.GetProperty("confirmation").GetString() };
        }
        var staff = await Preview(true);
        var buyer = await Preview(false);
        async Task<bool> Attempt(Func<OrderService, Task> change)
        {
            await using var other = f.Open();
            try { await change(Fixture.Orders(other)); return true; }
            catch (InvalidOperationException) { return false; }
        }
        var results = await Task.WhenAll(
            Attempt(o => o.LineChangeAsync(1, id, "buyer", false, buyer)),
            Attempt(o => o.LineChangeAsync(1, id, "operator", true, staff)),
            Attempt(o => o.UpdateOrderStatusAsync(1, id, OrderStatus.Preparing, "operator")));
        Assert.Single(results, ok => ok);
        await using var read = f.Open();
        Assert.Equal(results[2] ? 0 : 1, await read.LineCancellations.CountAsync());
        Assert.Equal(results[2] ? 0 : 1, await read.RazorpayRefundIntents.CountAsync());
        Assert.Equal(results[2] ? 9 : 10, (await read.Products.SingleAsync(p => p.Id == 2)).Quantity);
    }

    [RefundPostgresFact]
    public async Task FieldbookLineSequence()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var db = f.Context;
        foreach (var key in new[] { 2, 3 })
            db.Products.Add(new Product { Id = key, Name = "Fixture " + key, SKU = "T" + key, Price = 150m, Quantity = 10m,
                TenantId = 1, StorefrontProductGroupId = 1, IsOnlineApproved = true });
        await db.SaveChangesAsync();
        var started = await f.Checkout.StartAsync(1, "buyer", "sequence", new([new(1, 1m), new(2, 1m), new(3, 1m)], null,
            new AddressRequest { State = "Haryana", City = "Gurugram", Line1 = "House 1", Phone = "9876543210", Pincode = "111111" },
            ExpectedAmountPaise: 60000), default);
        var id = (await f.Verify(started.CheckoutId))!.OrderId!.Value;
        var orders = Fixture.Orders(db);
        foreach (var key in new[] { 2, 3 })
        {
            var request = new LineRequest(key, Guid.NewGuid(), "Changed mind");
            var quote = JsonSerializer.SerializeToElement(await orders.LineChangeAsync(1, id, "buyer", false, request));
            Assert.Equal(150, quote.GetProperty("Refund").GetDecimal());
            await orders.LineChangeAsync(1, id, "buyer", false, request with { Confirmation = quote.GetProperty("confirmation").GetString() });
            var intent = await db.RazorpayRefundIntents.AsNoTracking().SingleAsync(i => i.State == RefundIntentState.Review);
            Assert.Equal(15000L, intent.AmountPaise);
            var number = $"rfnd_line{key}";
            f.Gateway.AmountRefunded += 15000;
            f.Gateway.Receipts[number] = intent.Receipt;
            f.Gateway.Refunds[number] = (15000, "processed", "INR", "pay_sample");
            await f.ProcessRefund(id, intent.Id);
        }
        Assert.Equal(2, await db.LineCancellations.CountAsync());
        Assert.Equal(300m, (await orders.GetCancellationAsync(1, id, "buyer", false))!.RefundableAmount);
        var lines = JsonSerializer.SerializeToElement(await orders.PackingAsync(1, DateOnly.FromDateTime((await db.Orders.SingleAsync()).OrderDate)));
        Assert.Equal(1, Assert.Single(lines.GetProperty("lines").EnumerateArray()).GetProperty("ProductId").GetInt32());
        Assert.All(await db.Products.AsNoTracking().Where(p => p.Id != 1).ToListAsync(), p => Assert.Equal(10, p.Quantity));
    }

    [RefundPostgresFact]
    public async Task FieldbookLineMinimum()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var id = await LineOrder(f, 300);
        var orders = Fixture.Orders(f.Context);
        var input = new LineRequest(2, Guid.NewGuid(), "Unavailable");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => orders.LineChangeAsync(1, id, "buyer", false, input));
        Assert.Contains("minimum", error.Message);
        var seller = JsonSerializer.SerializeToElement(await orders.LineChangeAsync(1, id, "operator", true, input));
        Assert.Equal(440, seller.GetProperty("Refund").GetDecimal());
        Assert.Equal(0, seller.GetProperty("DeliveryChange").GetDecimal());
        Assert.Empty(f.Context.LineCancellations);
    }

    [RefundPostgresFact]
    public async Task FieldbookHandover()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var id = (await f.Verify((await f.Start()).CheckoutId))!.OrderId!.Value;
        var orders = Fixture.Orders(f.Context);
        await orders.UpdateOrderStatusAsync(1, id, OrderStatus.Preparing, "operator");
        var booking = await orders.RecordDeliveryBookingAsync(1, id, new("FB-HANDOVER"));
        Assert.Equal(booking, await orders.RecordDeliveryBookingAsync(1, id, new("FB-HANDOVER")));
        await orders.UpdateOrderStatusAsync(1, id, OrderStatus.OutForDelivery, "operator", SelfDelivery);
        await using var read = f.Open();
        var saved = await read.Orders.SingleAsync(x => x.Id == id);
        Assert.Equal("FB-HANDOVER", saved.DeliveryBookingReference);
        Assert.NotNull(saved.DeliveryBookedAtUtc);
        Assert.Equal(OrderStatus.OutForDelivery, saved.Status);
        var history = await read.OrderStatusChanges.Where(x => x.OrderId == id).OrderBy(x => x.Id).ToListAsync();
        var prepared = Assert.Single(history, x => x.NewStatus == OrderStatus.Preparing);
        var dispatched = Assert.Single(history, x => x.NewStatus == OrderStatus.OutForDelivery);
        Assert.True(prepared.ChangedAtUtc <= saved.DeliveryBookedAtUtc.Value.UtcDateTime);
        Assert.True(saved.DeliveryBookedAtUtc.Value.UtcDateTime <= dispatched.ChangedAtUtc);
    }

    [RefundPostgresFact]
    public async Task FieldbookCompetingRefunds()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        (await f.Context.Products.SingleAsync()).Price = 50;
        await f.Context.SaveChangesAsync();
        var checkout = await f.Start(expected: 10000);
        f.Gateway.Amount = 10000;
        var id = (await f.Verify(checkout.CheckoutId))!.OrderId!.Value;
        var orders = Fixture.Orders(f.Context);
        foreach (var status in new[] { OrderStatus.Preparing, OrderStatus.OutForDelivery, OrderStatus.Delivered })
            await orders.UpdateOrderStatusAsync(1, id, status, "operator", status == OrderStatus.OutForDelivery ? SelfDelivery : null);
        async Task Request()
        {
            await using var db = f.Open();
            try { await Fixture.Orders(db).RequestRefundAsync(1, id, "operator", new(Guid.NewGuid(), 75m, "Fixture")); }
            catch (InvalidOperationException) { }
            catch (Exception ex) when ((ex as PostgresException ?? ex.InnerException as PostgresException)?.SqlState == "40001") { }
        }
        await Task.WhenAll(Request(), Request());
        await using var read = f.Open();
        var intent = await read.RazorpayRefundIntents.SingleAsync();
        Assert.Equal(7500L, intent.RequestedPaise);
        Assert.Null(intent.AmountPaise); // Assigned only during worker submission.
        Assert.Empty(f.Gateway.Submissions);
    }

    [RefundPostgresFact]
    public async Task FieldbookPinAtLaunch()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var db = f.Context;
        var zone = await db.DeliveryZones.SingleAsync();
        zone.MinimumOrder = 600;
        zone.FreeDeliveryThreshold = 600.01m;
        zone.DeliveryCharge = 37.13m;
        zone.GstTreatment = "Proportional";
        (await db.Products.SingleAsync()).GstRate = 5;
        await db.SaveChangesAsync();
        var input = new PriceCartRequest { DeliveryPin = "111111", Items = [new() { ProductId = 1, Quantity = 2 }] };
        var service = Fixture.Orders(db);
        var quote = await service.PriceCartAsync(1, input, true, "buyer");
        Assert.True(quote.Delivery!.CanCheckout);
        Assert.Equal(zone.Id, quote.Delivery.ZoneId);
        Assert.Equal(37.13m, quote.Delivery.DeliveryCharge);
        Assert.Equal(637.13m, quote.Total);
        foreach (var pin in new[] { "222222", "11111" })
        {
            await using var submit = f.Open();
            var address = new AddressRequest { State = "Haryana", City = "Gurugram", Line1 = "Fixture", Phone = "9876543210", Pincode = pin };
            await Assert.ThrowsAsync<InvalidOperationException>(() => f.CreateCheckout(submit)
                .StartAsync(1, "buyer", "unsupported-" + pin, new([new(1, 2)], null, address, ExpectedAmountPaise: 63713), default));
            Assert.Equal(0, f.Gateway.OrdersCreated);
            Assert.Empty(submit.RazorpayCheckouts);
        }
        var accepted = await f.Start();
        Assert.Equal(60000, accepted.AmountPaise);
        Assert.Equal(1, f.Gateway.OrdersCreated);
    }

    [RefundPostgresFact]
    public async Task FieldbookAddressToHandover()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var db = f.Context;
        var profile = new ClientService(db);
        var address = new ClientAddressDto { Phone = "9876543210", AddressLine1 = "Fixture home", State = "Haryana",
            City = "Gurugram", PostalCode = "111111" };
        var saved = await profile.AddMyAddressAsync(1, "buyer", address);
        var identity = await db.Users.AsNoTracking().SingleAsync(u => u.Id == "buyer");
        var request = new RazorpayCheckoutService.StartRequest([new(1, 2)], saved.Id, null,
            ExpectedAmountPaise: f.Gateway.Amount, ShippingPhone: "9988776655");
        var attempt = await f.Checkout.StartAsync(1, "buyer", "fixture-original", request, default);
        await using (var second = f.Open())
            await Assert.ThrowsAsync<InvalidOperationException>(() => f.CreateCheckout(second)
                .StartAsync(1, "buyer", "different", request with { Items = [new(1, 1)] }, default));
        var placed = (await f.Verify(attempt.CheckoutId))!;
        var id = placed.OrderId!.Value;
        await using var account = f.Open();
        var editor = new ClientService(account);
        Assert.Equal(address.Phone, Assert.Single(await editor.GetMyAddressesAsync(1, "buyer")).Phone);
        address.Phone = "9011122233";
        await editor.UpdateMyAddressAsync(1, "buyer", saved.Id, address);
        await using var reload = f.Open();
        Assert.Equal(address.Phone, Assert.Single(await new ClientService(reload).GetMyAddressesAsync(1, "buyer")).Phone);
        var current = await reload.Users.SingleAsync(u => u.Id == "buyer");
        Assert.Equal(identity.PhoneNumber, current.PhoneNumber);
        Assert.Equal(identity.MobileVerifiedAtUtc, current.MobileVerifiedAtUtc);
        Assert.Equal(identity.PhoneNumberConfirmed, current.PhoneNumberConfirmed);
        var orders = Fixture.Orders(reload);
        await orders.UpdateOrderStatusAsync(1, id, OrderStatus.Preparing, "operator");
        await orders.RecordDeliveryBookingAsync(1, id, new("LOCAL-ONLY"));
        var mine = (await orders.GetOrderAsync(1, id, "buyer", false))!;
        var staff = (await orders.GetOrderAsync(1, id, "operator", true))!;
        Assert.Equal(mine.Status, staff.Status);
        Assert.Equal("9988776655", staff.ShippingAddress!.Phone);
        var resume = await f.CreateCheckout(reload).RecoverAsync(1, "buyer", false, attempt.CheckoutId, "resume", default);
        Assert.Equal(id, resume!.OrderId);
        Assert.Equal("completed", resume.Status);
        Assert.Equal(1, f.Gateway.OrdersCreated);
        Assert.Single(reload.RazorpayCheckouts);
        Assert.Single(reload.Orders);
        Assert.Equal(2, await reload.Invoices.CountAsync());
        Assert.Single(reload.InvoicePaymentAllocations);
        Assert.Single(reload.InventoryTransactions);
        Assert.Equal(8m, (await reload.Products.SingleAsync()).Quantity);
    }

    [RefundPostgresFact]
    public Task FieldbookPartialBalance() => VerifySettlement(2500, 3500);

    [RefundPostgresFact]
    public Task FieldbookFinalBalance() => VerifySettlement(2500, 7500);

    [RefundPostgresFact]
    public Task FieldbookCancelledBalance() => VerifySettlement(10000);

    private static async Task VerifySettlement(params int[] amounts)
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        (await f.Context.Products.SingleAsync()).Price = 50;
        await f.Context.SaveChangesAsync();
        var checkout = await f.Start(expected: 10000);
        f.Gateway.Amount = 10000;
        var id = (await f.Verify(checkout.CheckoutId))!.OrderId!.Value;
        var service = Fixture.Orders(f.Context);
        var original = await f.Context.Invoices.AsNoTracking().SingleAsync(i => i.IsBillingDocument);
        var receipt = await f.Context.Invoices.AsNoTracking().SingleAsync(i => !i.IsBillingDocument);
        if (amounts.Length == 1)
        {
            var request = new RequestCancellation(Guid.NewGuid(), CancellationReason.ChangedMind);
            await service.RequestCancellationAsync(1, id, "buyer", false, request);
            await service.RequestCancellationAsync(1, id, "buyer", false, request);
            await using var pending = f.Open();
            var intent = await pending.RazorpayRefundIntents.SingleAsync();
            Assert.Equal(RefundIntentState.Queued, intent.State);
            Assert.Equal(request.RequestId, intent.Id);
            var view = (await Fixture.Orders(pending).GetCancellationAsync(1, id, "buyer", false))!;
            Assert.Equal(CancellationState.Approved, Assert.Single(view.History).State);
            Assert.Equal(100m, view.RefundableAmount);
            Assert.NotEqual(CancellationRefundState.Processed, view.RefundState);
            Assert.Equal(8m, (await pending.Products.SingleAsync()).Quantity);
            Assert.Empty(pending.RazorpayRefunds);
        }
        else
            foreach (var status in new[] { OrderStatus.Preparing, OrderStatus.OutForDelivery, OrderStatus.Delivered })
                await service.UpdateOrderStatusAsync(1, id, status, "operator", status == OrderStatus.OutForDelivery ? SelfDelivery : null);

        var total = 0;
        for (var i = 0; i < amounts.Length; i++)
        {
            var key = $"rfnd_balance{i}";
            total += amounts[i];
            f.Gateway.AmountRefunded = total;
            if (total == 10000) f.Gateway.Status = "refunded";
            f.Gateway.Refunds[key] = (amounts[i], "processed", "INR", "pay_sample");
            await f.RefundWebhook("refund.processed", key, amounts[i]);
            await f.RefundWebhook("refund.processed", key, amounts[i]);
            if (amounts.Length == 1)
            {
                var operation = (await f.Context.RazorpayRefundIntents.AsNoTracking().SingleAsync()).Id;
                await f.ProcessRefund(id, operation, submit: false);
                await f.ProcessRefund(id, operation, submit: false);
            }
            await using var read = f.Open();
            var orders = Fixture.Orders(read);
            var balance = (await orders.GetRefundsAsync(1, id))!;
            Assert.Equal(total / 100m, balance.ProcessedAmount);
            Assert.Equal(100m - total / 100m, balance.RemainingAmount);
            Assert.Empty(f.Gateway.Submissions);
            var refunds = await read.RazorpayRefunds.ToListAsync();
            Assert.Equal(i + 1, refunds.Count);
            Assert.All(refunds, r => Assert.Equal(receipt.Id, r.PaymentInvoiceId));
            var ledger = await new AdminService(read, orders, new ClientAccountService(read)).GetClientLedgerAsync(1, 1, null, null);
            Assert.Equal(i + 1, ledger!.Entries.Count(e => e.Type == "Razorpay Refund"));
            Assert.Equal(original.Amount, (await read.Invoices.SingleAsync(x => x.Id == original.Id)).Amount);
            Assert.Equal(receipt.Amount, (await read.Invoices.SingleAsync(x => x.Id == receipt.Id)).Amount);
            var allocation = await read.InvoicePaymentAllocations.SingleAsync();
            Assert.Equal(receipt.Id, allocation.SourcePaymentInvoiceId);
            Assert.Equal(original.Id, allocation.TargetInvoiceId);
            Assert.Equal(100m, allocation.Amount);
            Assert.Equal(amounts.Length == 1 ? OrderStatus.Cancelled : OrderStatus.Delivered, (await read.Orders.SingleAsync()).Status);
            Assert.Equal(amounts.Length == 1 ? 10m : 8m, (await read.Products.SingleAsync()).Quantity);
        }
    }

    [RefundPostgresFact]
    public async Task FieldbookHundredRupeeRefunds()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        (await f.Context.Products.SingleAsync()).Price = 50;
        await f.Context.SaveChangesAsync();
        var checkout = await f.Start(expected: 10000);
        f.Gateway.Amount = 10000;
        var id = (await f.Verify(checkout.CheckoutId))!.OrderId!.Value;
        var orders = Fixture.Orders(f.Context);
        foreach (var status in new[] { OrderStatus.Preparing, OrderStatus.OutForDelivery, OrderStatus.Delivered })
            await orders.UpdateOrderStatusAsync(1, id, status, "operator", status == OrderStatus.OutForDelivery ? SelfDelivery : null);
        Task Refuse(decimal amount) => Assert.ThrowsAsync<InvalidOperationException>(() =>
            orders.RequestRefundAsync(1, id, "operator", new(Guid.NewGuid(), amount, "Fixture")));
        await Refuse(0);
        await Refuse(-1);
        await Refuse(100.01m);
        Assert.Empty(f.Gateway.Submissions);
        long total = 0;
        foreach (var paise in new long[] { 1, 2499, 3500, 4000 })
        {
            var key = "rfnd_example" + paise;
            f.Gateway.Refunds[key] = (paise, "pending", "INR", "pay_sample");
            await f.RefundWebhook("refund.created", key, paise);
            var pending = await orders.GetRefundsAsync(1, id);
            Assert.Equal(total / 100m, pending!.ProcessedAmount);
            Assert.Equal(paise / 100m, pending.PendingAmount);
            total += paise;
            f.Gateway.AmountRefunded = total;
            if (total == 10000) f.Gateway.Status = "refunded";
            f.Gateway.Refunds[key] = (paise, "processed", "INR", "pay_sample");
            await f.RefundWebhook("refund.processed", key, paise);
            await f.RefundWebhook("refund.processed", key, paise);
            await f.RefundWebhook("refund.created", key, paise);
            var result = await orders.GetRefundsAsync(1, id);
            Assert.Equal(100m - total / 100m, result!.RemainingAmount);
            Assert.Equal(total / 100m, result.ProcessedAmount);
            if (total == 2500) await Refuse(75.01m);
        }
        Assert.Equal(100m, (await f.Context.Invoices.SingleAsync(i=>i.IsBillingDocument)).Amount);
    }

    [RefundPostgresFact]
    public async Task FieldbookHandoverAssignments()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var id = (await f.Verify((await f.Start()).CheckoutId))!.OrderId!.Value;
        var orders = Fixture.Orders(f.Context);
        var before = (await f.Context.Orders.AsNoTracking().SingleAsync()).TotalAmount;
        await orders.UpdateOrderStatusAsync(1, id, OrderStatus.Preparing, "operator");
        Task Dispatch(HandoverRequest? request) => orders.UpdateOrderStatusAsync(1, id, OrderStatus.OutForDelivery, "operator", request);
        var input = new HandoverRequest(Guid.NewGuid(), "Self");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Dispatch(null));
        foreach (var bad in new[] { input with { Method = "Staff" }, input with { Method = "ThirdParty" },
            input with { ActualCost = -1 }, input with { ActualCost = 1.001m },
            input with { Method = "ThirdParty", Provider = "Courier", Tracking = "javascript:void(0)" } })
            await Assert.ThrowsAsync<InvalidOperationException>(() => Dispatch(bad));
        await Dispatch(input);
        await Dispatch(input);
        var first = await f.Context.OrderHandovers.SingleAsync();
        Assert.Null(first.ActualCost);
        await Dispatch(new(Guid.NewGuid(), "Staff", first.Id, 0, "Fixture staff"));
        var second = await f.Context.OrderHandovers.OrderBy(h => h.Id).LastAsync();
        Assert.Equal(0m, second.ActualCost);
        Assert.DoesNotContain("Fixture staff", second.DetailsCiphertext);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Dispatch(new(Guid.NewGuid(), "Self", first.Id)));
        await Dispatch(new(Guid.NewGuid(), "ThirdParty", second.Id, 29.50m, Provider: "Courier", Tracking: "https://example.org/a"));
        Assert.Null(await orders.HandoverHistoryAsync(2, id));
        Assert.Contains("Fixture staff", JsonSerializer.Serialize(await orders.HandoverHistoryAsync(1, id)));
        Assert.Single(f.Context.OrderStatusChanges.Where(c => c.NewStatus == OrderStatus.OutForDelivery));
        await orders.UpdateOrderStatusAsync(1, id, OrderStatus.Delivered, "operator");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Dispatch(new(Guid.NewGuid(), "Self", second.Id)));
        Assert.Equal(before, (await f.Context.Orders.AsNoTracking().SingleAsync()).TotalAmount);
    }

    [RefundPostgresFact]
    public async Task FieldbookDeliveryTimeline()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var id = (await f.Verify((await f.Start()).CheckoutId))!.OrderId!.Value;
        var orders = Fixture.Orders(f.Context);
        Task Move(OrderStatus status) => orders.UpdateOrderStatusAsync(1, id, status, "operator", status == OrderStatus.OutForDelivery ? SelfDelivery : null);
        Assert.Equal(OrderStatus.Pending, (await f.Context.Orders.SingleAsync()).Status);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Move(OrderStatus.OutForDelivery));
        await Move(OrderStatus.Preparing);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Move(OrderStatus.Delivered));
        var day = DateOnly.FromDateTime((await f.Context.Orders.SingleAsync()).OrderDate);
        var lines = JsonSerializer.SerializeToElement(await orders.PackingAsync(1, day)).GetProperty("lines");
        Assert.Equal(2m, Assert.Single(lines.EnumerateArray()).GetProperty("Quantity").GetDecimal());
        Assert.Empty(JsonSerializer.SerializeToElement(await orders.PackingAsync(1, day.AddDays(-1))).GetProperty("lines").EnumerateArray());
        await Move(OrderStatus.OutForDelivery);
        var attempt = DateTimeOffset.UtcNow;
        var input = new RecordOperation(Guid.NewGuid(), 0, OperationType.DeliveryIssue, "First attempt",
            DeliveryIssue.Unavailable, DeliveryNext.Reschedule, "No reply", attempt, attempt.AddDays(1));
        Task Save(RecordOperation op) => orders.RecordOperationAsync(1, id, "operator", op);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Save(input with { Issue = null }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Save(input with { RescheduledFor = attempt.AddDays(-1) }));
        Assert.Empty(f.Context.OrderOperations);
        await Save(input);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Save(input));
        await using var db = f.Open();
        var entry = await db.OrderOperations.AsNoTracking().SingleAsync();
        Assert.Equal(DeliveryIssue.Unavailable, entry.Issue);
        Assert.Equal(input.RescheduledFor!.Value.UtcDateTime.Date, entry.RescheduledFor!.Value.Date);
        Assert.Equal(8m, (await db.Products.AsNoTracking().SingleAsync()).Quantity);
        Assert.Equal(OrderStatus.OutForDelivery, (await db.Orders.AsNoTracking().SingleAsync()).Status);
        await Save(new(Guid.NewGuid(), entry.Id, OperationType.ResumeDelivery, "Second trip"));
        var last = await db.OrderOperations.MaxAsync(x=>x.Id);
        await Save(input with { LastId = last, RequestId = Guid.NewGuid(), Issue = DeliveryIssue.Address, AttemptAt = DateTimeOffset.UtcNow });
        last = await db.OrderOperations.MaxAsync(x=>x.Id);
        await Save(new(Guid.NewGuid(), last, OperationType.ResumeDelivery, "Address confirmed"));
        var invoice = await db.Invoices.AsNoTracking().SingleAsync(i=>i.IsBillingDocument);
        await Move(OrderStatus.Delivered);
        await Move(OrderStatus.Delivered);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Save(input with { LastId = last + 1, RequestId = Guid.NewGuid() }));
        var final = await db.Invoices.AsNoTracking().SingleAsync(i=>i.IsBillingDocument);
        Assert.Equal(invoice.Id, final.Id);
        Assert.Equal(invoice.Amount, final.Amount);
        Assert.Single(db.Invoices.Where(x=>!x.IsBillingDocument));
        Assert.Single(db.InventoryTransactions);
        Assert.Equal(2, await db.OrderOperations.CountAsync(x=>x.Kind==OperationType.DeliveryIssue));
        Assert.Single(db.OrderStatusChanges.Where(x=>x.NewStatus==OrderStatus.Delivered));
        Assert.Equal(OrderStatus.Delivered, (await db.Orders.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task FieldbookStockBoundaries()
    {
        await using var f = await Fixture.CreateAsync();
        var service = new InventoryService(f.Context);
        var other = new Product { TenantId = 1, Name = "Second", SKU = "FB2", Price = 10, Quantity = 10 };
        f.Context.Products.Add(other);
        await f.Context.SaveChangesAsync();
        Task Change(int product, int delta) =>
            service.AdjustStock(1, product, delta, delta > 0 ? "StockIn" : "StockOut", "Fixture", null);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Change(1, 0));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Change(1, -11));
        Assert.Empty(f.Context.InventoryTransactions);
        await Change(other.Id, 5);
        await using var read = f.Open();
        Assert.Equal(15m, (await read.Products.AsNoTracking().SingleAsync(p=>p.Id==other.Id)).Quantity);
        Assert.Equal(10m, (await read.Products.AsNoTracking().SingleAsync(p=>p.Id==1)).Quantity);
        await Change(1, -10);
        Assert.Equal(0m, (await read.Products.AsNoTracking().SingleAsync(p=>p.Id==1)).Quantity);
        Assert.Equal(2, await read.InventoryTransactions.CountAsync());
        foreach (var pack in await read.Products.AsNoTracking().ToListAsync())
        {
            var movements = await read.InventoryTransactions.Where(x=>x.ProductId==pack.Id).ToListAsync();
            Assert.Equal(pack.Quantity, 10m + movements.Sum(x=>x.QuantityDelta));
        }
    }

    [RefundPostgresFact]
    public async Task FieldbookCancellationDecisions()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var id = (await f.Verify((await f.Start()).CheckoutId))!.OrderId!.Value;
        var orders = Fixture.Orders(f.Context);
        var req = new RequestCancellation(Guid.NewGuid(), CancellationReason.ChangedMind);
        await orders.UpdateOrderStatusAsync(1, id, OrderStatus.Preparing, "operator");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            orders.RequestCancellationAsync(1, id, "buyer", false, req with { Reason = (CancellationReason)999 }));
        Assert.Null(await orders.RequestCancellationAsync(1, id, "operator", false, req));
        Assert.Empty((await orders.GetCancellationAsync(1, id, "buyer", false))!.History);
        await orders.RequestCancellationAsync(1, id, "buyer", false, req);
        await orders.RequestCancellationAsync(1, id, "buyer", false, req);
        var pending = (await orders.GetCancellationAsync(1, id, "operator", true))!;
        Assert.Equal(CancellationState.Requested, Assert.Single(pending.History).State);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            orders.UpdateOrderStatusAsync(1, id, OrderStatus.OutForDelivery, "operator", SelfDelivery));
        await orders.DecideCancellationAsync(1, id, "operator", req.RequestId, new(CancellationDecision.Reject, "Packing complete"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            orders.DecideCancellationAsync(1, id, "operator", req.RequestId, new(CancellationDecision.Approve, FulfillmentStopped: true)));
        var history = Assert.Single((await orders.GetCancellationAsync(1, id, "buyer", false))!.History);
        Assert.Equal(CancellationState.Rejected, history.State);
        Assert.Equal("Packing complete", history.DecisionNote);
        Assert.Empty(f.Gateway.Submissions);
        Assert.Equal(OrderStatus.Preparing, (await f.Context.Orders.SingleAsync()).Status);
        foreach (var status in new[] { OrderStatus.OutForDelivery, OrderStatus.Delivered })
        {
            await orders.UpdateOrderStatusAsync(1, id, status, "operator", status == OrderStatus.OutForDelivery ? SelfDelivery : null);
            Assert.Equal(CancellationAction.Support, (await orders.GetCancellationAsync(1, id, "buyer", false))!.Action);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                orders.RequestCancellationAsync(1, id, "buyer", false, req with { RequestId = Guid.NewGuid() }));
        }
    }

    [Fact]
    public async Task FieldbookCataloguePublication()
    {
        await using var f = await Fixture.CreateAsync();
        var db = f.Context;
        var service = new ProductService(db);
        var item = await db.Products.SingleAsync();
        item.Price = 95.50m;
        item.PackLabel = "250 g";
        var group = await db.StorefrontProductGroups.SingleAsync();
        group.Ingredients = "Milk solids";
        group.Allergens = "Milk";
        group.StorageInstructions = "Store chilled";
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var publicItem = await service.GetOnlineProductAsync(1, item.Id);
        Assert.NotNull(publicItem);
        Assert.Equal(95.50m, publicItem.Price);
        var saved = await db.StorefrontProductGroups.SingleAsync(g => g.Id == publicItem.StorefrontProductGroupId);
        Assert.Equal("Milk solids", saved.Ingredients);
        Assert.Equal("Milk", saved.Allergens);
        Assert.Equal("Store chilled", saved.StorageInstructions);
        Assert.Null(await service.GetOnlineProductAsync(2, item.Id));
        Assert.True(await service.ArchiveProductAsync(1, item.Id));
        Assert.Null(await service.GetOnlineProductAsync(1, item.Id));
        Assert.True(await service.RestoreProductAsync(1, item.Id));
        Assert.NotNull(await service.GetOnlineProductAsync(1, item.Id));
    }

    [RefundPostgresFact]
    public async Task AdminProjectsApprovedCancellationAndQueuedRefundWithoutChangingFulfillment()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var db = f.Context;
        var id = (await f.Verify((await f.Start()).CheckoutId))!.OrderId!.Value;
        var orders = Fixture.Orders(db);
        var staff = await db.Users.SingleAsync(user => user.Id == "operator");
        staff.FirstName = "QA";
        staff.LastName = "Operator";
        await db.SaveChangesAsync();
        await orders.UpdateOrderStatusAsync(1, id, OrderStatus.Preparing, staff.Id);
        await orders.UpdateOrderStatusAsync(1, id, OrderStatus.OutForDelivery, staff.Id, SelfDelivery);
        var cancellation = new RequestCancellation(Guid.NewGuid(), CancellationReason.DeliveryDelay);
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.RequestCancellationAsync(1, id, staff.Id, true, cancellation));
        var approved = await orders.RequestCancellationAsync(1, id, staff.Id, true, cancellation with { FulfillmentStopped = true });
        Assert.Equal(CancellationState.Approved, Assert.Single(approved!.History).State);
        Assert.Equal("QA Operator", Assert.Single(approved.History).DecidedByName);
        Assert.Null(Assert.Single((await orders.GetCancellationAsync(1, id, "buyer", false))!.History).DecidedByName);
        var admin = new AdminService(db, orders, new ClientAccountService(db));
        var row = Assert.Single(await admin.GetOrdersAsync(1, null, cancellationsOnly: true));
        Assert.Equal(OrderStatus.OutForDelivery, row.Status);
        Assert.Equal(CancellationState.Approved, row.ActiveCancellationState);
        Assert.Equal(RefundIntentState.Queued, row.LatestRefundIntentState);
        Assert.Empty(await admin.GetOrdersAsync(1, OrderStatus.OutForDelivery));
        Assert.Empty(await admin.GetOrdersAsync(2, null, cancellationsOnly: true));
        var refund = await orders.GetRefundsAsync(1, id);
        Assert.Equal(0m, refund!.PendingAmount);
        Assert.Equal(refund.CapturedAmount, Assert.Single(refund.Intents).Amount);
        Assert.Empty(f.Gateway.Submissions);
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.UpdateOrderStatusAsync(1, id, OrderStatus.Delivered, staff.Id));
    }

    private const string RefundDatabaseVariable = "SMARTSOFTO_RAZORPAY_TEST_POSTGRES";

    private sealed class RefundPostgresFactAttribute : FactAttribute
    {
        public RefundPostgresFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(RefundDatabaseVariable)))
                Skip = $"Set {RefundDatabaseVariable} to a disposable loopback PostgreSQL cluster.";
        }
    }

    [Fact]
    public async Task ManualRecipientDoesNotReplaceProfileOrPersistAddressWhenOptedOut()
    {
        await using var f = await Fixture.CreateAsync();
        var input = new RazorpayCheckoutService.StartRequest([new(1, 2)], null,
            new AddressRequest { Name = "Different recipient", Line1 = "House 1", City = "Gurugram", State = "Haryana", Pincode = "111111", Phone = "9876543210" },
            ExpectedAmountPaise: f.Gateway.Amount, SaveShippingAddress: false);
        var started = await f.Checkout.StartAsync(1, "buyer", "no-address-save", input, default);
        var redacted = input with
        {
            ShippingAddress = new() { Name = "Different recipient", Line1 = "House 1", City = "Gurugram", State = "Haryana", Pincode = "111111" },
            ResumeExisting = true
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Checkout.StartAsync(1, "buyer", "missing-checkout", redacted, default));
        var resumed = await f.Checkout.StartAsync(1, "buyer", "no-address-save", redacted, default);
        Assert.Equal(started.CheckoutId, resumed.CheckoutId);
        var completed = await f.Verify(started.CheckoutId);
        Assert.Equal("completed", completed!.Status);
        var order = await f.Context.Orders.SingleAsync();
        Assert.Equal("Different recipient", order.ShippingName);
        Assert.Equal("9876543210", f.Context.DeliveryPhones.Read(order));
        Assert.Equal("Buyer", (await f.Context.Clients.SingleAsync()).Name);
        Assert.Empty(await f.Context.ClientAddresses.ToListAsync());
    }

    [RefundPostgresFact]
    public async Task SavedDeliveryPhoneOverrideSurvivesAddressEditsAndCheckoutRecovery()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var db = f.Context;
        var customer = await db.Users.SingleAsync(u => u.Id == "buyer");
        customer.PhoneNumber = "+919000000001";
        customer.PhoneNumberConfirmed = true;
        customer.MobileVerifiedAtUtc = DateTime.UnixEpoch.AddDays(20000);
        db.Clients.AddRange(new Client { Id = 2, TenantId = 1, UserId = "operator", Name = "Another customer" },
            new Client { Id = 3, TenantId = 2, UserId = "buyer", Name = "Another tenant's customer" });
        await db.SaveChangesAsync();
        var clients = new ClientService(db);
        var home = new ClientAddressDto { Phone = "(98765) 43210", AddressLine1 = "Home", State = "Haryana", City = "Gurugram", PostalCode = "111111" };
        var office = new ClientAddressDto { Phone = "09123456789", AddressLine1 = "Office", State = "Haryana", City = "Gurugram", PostalCode = "111111" };
        var first = await clients.AddMyAddressAsync(1, "buyer", home);
        var second = await clients.AddMyAddressAsync(1, "buyer", office);
        Assert.Equal("9876543210", first.Phone);
        Assert.Equal("9123456789", second.Phone);
        Assert.Null(await clients.UpdateMyAddressAsync(1, "operator", first.Id, office));
        Assert.Null(await clients.UpdateMyAddressAsync(2, "buyer", first.Id, office));
        Assert.Empty(await clients.GetMyAddressesAsync(2, "buyer"));

        var input = new RazorpayCheckoutService.StartRequest([new(1, 2)], first.Id, null,
            ExpectedAmountPaise: f.Gateway.Amount, ShippingPhone: "+91 99887-76655");
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Checkout.StartAsync(2, "buyer", "foreign", input, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Checkout.StartAsync(1, "operator", "foreign", input, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Checkout.StartAsync(1, "buyer", "invalid",
            input with { ShippingPhone = "1234567890" }, default));
        var started = await f.Checkout.StartAsync(1, "buyer", "address-phone", input, default);
        Assert.Equal("9876543210", first.Phone);
        home.Phone = "9011122233";
        await clients.UpdateMyAddressAsync(1, "buyer", first.Id, home);
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Checkout.StartAsync(1, "buyer", "address-phone",
            input with { ShippingPhone = "9011122233" }, default));
        await using var restarted = f.Open();
        var recovered = await f.CreateCheckout(restarted).StartAsync(1, "buyer", "address-phone", input with { ShippingPhone = null }, default);
        Assert.Equal(started.CheckoutId, recovered.CheckoutId);
        var completed = await f.Verify(started.CheckoutId);
        var orderId = completed!.OrderId!.Value;
        home.Phone = "";
        var cleared = await clients.UpdateMyAddressAsync(1, "buyer", first.Id, home);
        Assert.True(string.IsNullOrEmpty(cleared!.Phone));
        var persistedOrder = await db.Orders.AsNoTracking().SingleAsync();
        Assert.Null(persistedOrder.ShippingPhone);
        Assert.NotNull(persistedOrder.ShippingPhoneCiphertext);
        Assert.DoesNotContain("9988776655", (await db.RazorpayCheckouts.AsNoTracking().SingleAsync()).RequestJson);
        var admin = await Fixture.Orders(db).GetOrderAsync(1, orderId, "operator", true);
        Assert.Equal("9988776655", admin!.ShippingAddress!.Phone);
        var owner = await Fixture.Orders(db).GetOrderAsync(1, orderId, "buyer", false);
        Assert.Equal("+91 •••••• 6655", owner!.ShippingAddress!.Phone);
        var payment = Assert.Single(owner.Payments);
        Assert.True(payment.IsRecordedPayment);
        Assert.Equal(PaymentMethod.Razorpay, payment.PaymentMethod);
        Assert.NotEmpty(payment.ReferenceNumber!);
        Assert.Null(await Fixture.Orders(db).GetOrderAsync(2, orderId, "operator", true));
        Assert.Null((await Fixture.Orders(db).GetOrderAsync(1, orderId, "buyer", false, includeDeliveryPhone: false))!.ShippingAddress!.Phone);
        Assert.Null(Assert.Single(await Fixture.Orders(db).GetOrdersAsync(1, "buyer", false)).ShippingAddress!.Phone);
        var verified = await db.Users.AsNoTracking().SingleAsync(u => u.Id == "buyer");
        Assert.Equal("+919000000001", verified.PhoneNumber);
        Assert.True(verified.PhoneNumberConfirmed);
        Assert.Equal(customer.MobileVerifiedAtUtc, verified.MobileVerifiedAtUtc);
        Assert.Equal("9123456789", second.Phone);
    }

    [Theory]
    [InlineData(false, "9123456789")]
    [InlineData(true, "9876543210")]
    public async Task CheckoutUsesSelectedAddressPhoneWhenOverrideIsOmitted(bool useSecondAddress, string expected)
    {
        await using var f = await Fixture.CreateAsync();
        var clients = new ClientService(f.Context);
        var first = await clients.AddMyAddressAsync(1, "buyer",
            new ClientAddressDto { Phone = "+91 91234 56789", State = "Haryana", City = "Gurugram", AddressLine1 = "House 1", PostalCode = "111111" });
        var second = await clients.AddMyAddressAsync(1, "buyer",
            new ClientAddressDto { Phone = "09876543210", State = "Haryana", City = "Gurugram", AddressLine1 = "House 1", PostalCode = "111111" });
        var started = await f.Start(addressId: useSecondAddress ? second.Id : first.Id);
        Assert.Equal("completed", (await f.Verify(started.CheckoutId))!.Status);
        Assert.Equal(expected, f.Context.DeliveryPhones.Read(await f.Context.Orders.SingleAsync()));
    }

    [Fact]
    public async Task CheckoutUsesProfileFallbackAndOnlySavesAnExplicitOverride()
    {
        await using var f = await Fixture.CreateAsync();
        var db = f.Context;
        var client = await db.Clients.SingleAsync();
        client.PhoneNumber = "+91 99887 76655";
        await db.SaveChangesAsync();
        var clients = new ClientService(db);
        var address = await clients.AddMyAddressAsync(1, "buyer",
            new ClientAddressDto { State = "Haryana", City = "Gurugram", AddressLine1 = "Test house", PostalCode = "111111" });
        var request = new RazorpayCheckoutService.StartRequest([new(1, 2)], address.Id, null,
            ExpectedAmountPaise: f.Gateway.Amount);
        var first = await f.Checkout.StartAsync(1, "buyer", "profile-phone", request, default);
        await f.Verify(first.CheckoutId);
        var saved = await db.ClientAddresses.SingleAsync();
        Assert.True(string.IsNullOrEmpty(db.DeliveryPhones.Read(saved)));
        f.Gateway.OrderId = "order_second";
        f.Gateway.PaymentId = "pay_second";
        var second = await f.Checkout.StartAsync(1, "buyer", "save-phone", request with
            { ShippingPhone = "9123456789", SaveDeliveryPhone = true }, default);
        await f.Checkout.VerifyAsync(1, "buyer", second.CheckoutId, new("order_second", "pay_second",
            Sign(Encoding.UTF8.GetBytes("order_second|pay_second"), "callback-secret")), default);
        await db.Entry(saved).ReloadAsync();
        Assert.Equal("9123456789", db.DeliveryPhones.Read(saved));
        Assert.Equal("", saved.Phone);
        Assert.Equal("+91 99887 76655", client.PhoneNumber);
        var placed = await db.Orders.OrderBy(o => o.Id).ToListAsync();
        Assert.Equal(new[] { "9988776655", "9123456789" }, placed.Select(db.DeliveryPhones.Read));
    }

    [Fact]
    public async Task DeliveryPhoneCiphertextAuthenticatesItsRecordAndRequiresTheRightKey()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var ring = new DeliveryPhoneKeyRing("first", new Dictionary<string, byte[]> { ["first"] = key });
        await using var f = await Fixture.CreateAsync(phoneKeys: ring);
        var phone = "9876543210";
        var first = new Order { Id = 10, TenantId = 1, ClientId = 1 };
        var second = new Order { Id = 11, TenantId = 1, ClientId = 1 };
        f.Context.DeliveryPhones.Set(first, phone);
        f.Context.DeliveryPhones.Set(second, phone);
        Assert.Equal(phone, f.Context.DeliveryPhones.Read(first));
        Assert.NotEqual(first.ShippingPhoneCiphertext, second.ShippingPhoneCiphertext);
        second.ShippingPhoneCiphertext = first.ShippingPhoneCiphertext;
        Assert.Throws<CryptographicException>(() => f.Context.DeliveryPhones.Read(second));
        first.TenantId = 2;
        Assert.Throws<CryptographicException>(() => f.Context.DeliveryPhones.Read(first));
        first.TenantId = 1;

        var wrong = new DeliveryPhoneKeyRing("first", new Dictionary<string, byte[]> { ["first"] = RandomNumberGenerator.GetBytes(32) });
        await using var wrongDb = f.Open(wrong);
        Assert.Throws<CryptographicException>(() => wrongDb.DeliveryPhones.Read(first));
        var retired = new DeliveryPhoneKeyRing("second", new Dictionary<string, byte[]> { ["second"] = RandomNumberGenerator.GetBytes(32) });
        await using var retiredDb = f.Open(retired);
        Assert.Throws<CryptographicException>(() => retiredDb.DeliveryPhones.Read(first));
        await using var unconfigured = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().Options);
        Assert.Throws<CryptographicException>(() => unconfigured.DeliveryPhones.Set(first, phone));
        Assert.Throws<CryptographicException>(() => new DeliveryPhoneKeyRing("first",
            new Dictionary<string, byte[]> { ["first"] = new byte[16] }));

        var parts = first.ShippingPhoneCiphertext!.Split('.');
        var tag = Convert.FromBase64String(parts[4]);
        tag[0] ^= 1;
        parts[4] = Convert.ToBase64String(tag);
        first.ShippingPhoneCiphertext = string.Join('.', parts);
        Assert.Throws<CryptographicException>(() => f.Context.DeliveryPhones.Read(first));
    }

    [RefundPostgresFact]
    public async Task DeliveryPhoneBackfillResumesSafelyAndRotatesWithoutChangingCapturedPhones()
    {
        var oldKey = RandomNumberGenerator.GetBytes(32);
        var nextKey = RandomNumberGenerator.GetBytes(32);
        var oldRing = new DeliveryPhoneKeyRing("old", new Dictionary<string, byte[]> { ["old"] = oldKey });
        await using var f = await Fixture.CreateAsync(postgres: true, phoneKeys: oldRing);
        var db = f.Context;
        var maintenance = new DeliveryPhoneMaintenance(db);
        await maintenance.RegisterKeysAsync();
        var started = await f.Start();
        var address = new ClientAddress { ClientId = 1, TenantId = 1, Phone = "+91 99887-76655" };
        var order = new Order { TenantId = 1, ClientId = 1, ProductId = 1, OrderNumber = "Phone-migration-fixture", ShippingPhone = "91234 56789" };
        db.AddRange(address, order);
        await db.SaveChangesAsync();
        var attempt = await db.RazorpayCheckouts.SingleAsync();
        var legacy = JsonSerializer.Deserialize<MultiOrderRequest>(attempt.RequestJson)!;
        legacy.ShippingAddress!.Phone = "9876543210";
        legacy.BillingAddress = new() { Phone = "9123456789" };
        legacy.Phone = "9000000001";
        attempt.RequestJson = JsonSerializer.Serialize(legacy);
        attempt.ShippingPhoneCiphertext = "v1.unknown.invalid";
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        await using var stale = f.Open();
        var staleAddress = await stale.ClientAddresses.SingleAsync(a => a.Id == address.Id);
        await Assert.ThrowsAsync<CryptographicException>(() => maintenance.RunAsync(DeliveryPhoneOperation.Copy));
        Assert.NotNull((await db.ClientAddresses.AsNoTracking().SingleAsync(a => a.Id == address.Id)).PhoneCiphertext);
        stale.DeliveryPhones.Set(staleAddress, "9011122233");
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => stale.SaveChangesAsync());
        db.ChangeTracker.Clear();
        var repaired = await db.RazorpayCheckouts.SingleAsync();
        repaired.ShippingPhoneCiphertext = null;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.Equal(1, await maintenance.RunAsync(DeliveryPhoneOperation.Copy));
        Assert.Equal(0, await maintenance.RunAsync(DeliveryPhoneOperation.Copy));
        await maintenance.RunAsync(DeliveryPhoneOperation.Verify);
        await Assert.ThrowsAsync<CryptographicException>(() => maintenance.RunAsync(DeliveryPhoneOperation.VerifyClean));
        Assert.Equal(3, await maintenance.RunAsync(DeliveryPhoneOperation.Scrub));
        Assert.Equal(0, await maintenance.RunAsync(DeliveryPhoneOperation.Scrub));
        await maintenance.RunAsync(DeliveryPhoneOperation.VerifyClean);
        var blocked = await Assert.ThrowsAsync<PostgresException>(() =>
            db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE "ClientAddresses" SET "Phone" = {"9876543210"} WHERE "Id" = {address.Id}"""));
        Assert.Equal(PostgresErrorCodes.CheckViolation, blocked.SqlState);
        var blockedOrder = await Assert.ThrowsAsync<PostgresException>(() =>
            db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE "Orders" SET "ShippingPhone" = {"9876543210"} WHERE "Id" = {order.Id}"""));
        Assert.Equal(PostgresErrorCodes.CheckViolation, blockedOrder.SqlState);
        var blockedCheckout = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "RazorpayCheckouts"
            SET "RequestJson" = jsonb_set("RequestJson"::jsonb, ARRAY['BillingAddress','Phone'], to_jsonb({"9123456789"}::text))::text
            WHERE "Id" = {attempt.Id}
            """));
        Assert.Equal(PostgresErrorCodes.CheckViolation, blockedCheckout.SqlState);

        var clean = await db.RazorpayCheckouts.AsNoTracking().SingleAsync();
        foreach (var value in new[] { legacy.ShippingAddress.Phone, legacy.BillingAddress.Phone, legacy.Phone })
            Assert.DoesNotContain(value!, clean.RequestJson);
        var cleanAddress = await db.ClientAddresses.AsNoTracking().SingleAsync(a => a.Id == address.Id);
        Assert.Empty(cleanAddress.Phone);
        Assert.Equal("+91 99887-76655", db.DeliveryPhones.Read(cleanAddress));
        var cleanOrder = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == order.Id);
        Assert.Null(cleanOrder.ShippingPhone);
        Assert.Equal("91234 56789", db.DeliveryPhones.Read(cleanOrder));

        var nextRing = new DeliveryPhoneKeyRing("next", new Dictionary<string, byte[]> { ["old"] = oldKey, ["next"] = nextKey });
        await using var rotating = f.Open(nextRing);
        var rotation = new DeliveryPhoneMaintenance(rotating);
        await rotation.RegisterKeysAsync();
        Assert.Equal(3, await rotation.RunAsync(DeliveryPhoneOperation.Rotate));
        Assert.Equal(0, await rotation.RunAsync(DeliveryPhoneOperation.Rotate));
        var nextOnly = new DeliveryPhoneKeyRing("next", new Dictionary<string, byte[]> { ["next"] = nextKey });
        await using var restarted = f.Open(nextOnly);
        await new DeliveryPhoneMaintenance(restarted).RegisterKeysAsync();
        var checkout = f.CreateCheckout(restarted);
        var completed = await checkout.VerifyAsync(1, "buyer", started.CheckoutId, f.Payload(), default);
        Assert.Equal("completed", completed!.Status);
        var captured = await restarted.Orders.AsNoTracking().SingleAsync(o => o.Id == completed.OrderId);
        Assert.Null(captured.ShippingPhone);
        Assert.Equal("9876543210", restarted.DeliveryPhones.Read(captured));
        Assert.StartsWith("v1.next.", captured.ShippingPhoneCiphertext);
        // Initial retail phone encryption consumes a nonce before this fixture simulates a legacy checkout.
        Assert.Equal(1 + 3 + 3 + 2, await restarted.DeliveryPhoneNonces.CountAsync());

        await using var staleKeys = f.Open(oldRing);
        await Assert.ThrowsAsync<CryptographicException>(() => new DeliveryPhoneMaintenance(staleKeys).RegisterKeysAsync());
        var replaced = new DeliveryPhoneKeyRing("next", new Dictionary<string, byte[]> { ["next"] = RandomNumberGenerator.GetBytes(32) });
        await using var replacement = f.Open(replaced);
        await Assert.ThrowsAsync<CryptographicException>(() => new DeliveryPhoneMaintenance(replacement).RegisterKeysAsync());
    }

    [Theory]
    [InlineData("Gurugram", "HR", null)]
    [InlineData("Delhi", "Haryana", "9876543210")]
    [InlineData("Gurugram", "Delhi", "9876543210")]
    [InlineData("Gurgaon", "06", "1234567890")]
    public async Task InvalidRetailContactOrAreaCannotReserve(string city, string state, string? phone)
    {
        await using var f = await Fixture.CreateAsync();
        var address = new AddressRequest { State = state, City = city, Line1 = "House 3", Phone = phone, Pincode = "111111" };
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Checkout.StartAsync(1, "buyer", "area",
            new([new(1, 2)], null, address, ExpectedAmountPaise: f.Gateway.Amount), default));
        Assert.Empty(f.Context.StorefrontPurchases);
        Assert.Equal(0, f.Gateway.OrdersCreated);
    }

    [Fact]
    public async Task ManipulatedTotalAndAmbiguousGatewaySetupCannotCreateAnotherCharge()
    {
        await using var f = await Fixture.CreateAsync();
        var addressId = await f.AddAddressAsync("111111");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => f.Checkout.StartAsync(1, "buyer", "bad-total",
            new([new(1, 2)], addressId, null, ExpectedAmountPaise: 1), default));
        Assert.Contains("total changed", error.Message);
        Assert.Empty(f.Context.RazorpayCheckouts);
        f.Gateway.Currency = "USD";
        await Assert.ThrowsAsync<HttpRequestException>(() => f.Start());
        f.Context.ChangeTracker.Clear();
        f.Gateway.Currency = "INR";
        var id = (await f.Context.RazorpayCheckouts.SingleAsync()).Id;
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Start());
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Checkout.RecoverAsync(1, "buyer", false, id, "release", default));
        Assert.Equal("verifying", (await f.Checkout.RecoverAsync(1, "buyer", false, id, "check", default))!.Status);
        Assert.Equal(1, f.Gateway.OrdersCreated);
    }

    [Fact]
    public async Task PreGatewayInterruptionCanBeReleasedOnceAndReplaced()
    {
        await using var f = await Fixture.CreateAsync();
        var id = (await f.Start()).CheckoutId;
        var row = await f.Context.RazorpayCheckouts.SingleAsync();
        // Model a crash immediately after committing the reservation, before entering the gateway fence.
        row.GatewayCreationStartedUtc = null;
        row.GatewayOrderId = null;
        await f.Context.SaveChangesAsync();
        Assert.Equal("released", (await f.Checkout.RecoverAsync(1, "buyer", false, id, "release", default))!.Status);
        Assert.Null(await f.Checkout.RecoverAsync(1, "buyer", false, id, "release", default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Start());
        Assert.NotEqual(id, (await f.Start(key: "new-checkout")).CheckoutId);
        Assert.Empty(f.Context.Orders);
    }

    [Fact]
    public async Task AnotherDeviceChecksProviderBeforeResumeAndRecoversOnce()
    {
        await using var f = await Fixture.CreateAsync();
        var started = await f.Start();
        var id = started.CheckoutId;
        await using var device = f.Open();
        var service = f.CreateCheckout(device);
        Assert.Empty(await service.ListRecoveryAsync(1, "operator", false, null, 0, default));
        Assert.Null(await service.RecoverAsync(1, "operator", false, id, "resume", default));
        Assert.Null(await service.RecoverAsync(2, "operator", true, id, "check", default));
        Assert.Equal(id, Assert.Single(await service.ListRecoveryAsync(1, "buyer", false, null, 0, default)).Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Start(key: "another"));
        f.Gateway.Status = "created";
        f.Gateway.Captured = false;
        Assert.Equal("pending", (await service.RecoverAsync(1, "buyer", false, id, "check", default))!.Status);
        Assert.Equal("pending", (await service.RecoverAsync(1, "buyer", false, id, "resume", default))!.Status);
        f.Gateway.Status = "authorized";
        Assert.Equal("authorized", (await service.RecoverAsync(1, "buyer", false, id, "resume", default))!.Status);
        f.Gateway.Status = "failed";
        Assert.Equal("failed", (await service.RecoverAsync(1, "buyer", false, id, "resume", default))!.Status);
        f.Gateway.Status = "captured";
        f.Gateway.Captured = true;
        var result = await service.RecoverAsync(1, "buyer", false, id, "check", default);
        Assert.Equal("completed", result!.Status);
        await f.Webhook("payment.captured");
        Assert.Equal(result.OrderId, (await f.Verify(id))!.OrderId);
        Assert.Single(device.InventoryTransactions);
        Assert.Single(device.Orders);
        Assert.Single(device.InvoicePaymentAllocations);
        Assert.Equal(1, f.Gateway.OrdersCreated);
    }

    [RefundPostgresFact]
    public async Task ReviewedAmountAndFlexibleDefaultApplyOnlyToNewCheckout()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var db = f.Context;
        var zone = await db.DeliveryZones.SingleAsync();
        zone.DeliveryCharge = 35;
        zone.GstTreatment = "Proportional";
        await db.SaveChangesAsync();
        var addressId = await f.AddAddressAsync("111111");
        var request = new RazorpayCheckoutService.StartRequest([new(1, 2)], addressId, null);
        foreach (var amount in new long?[] { null, 0, 63500 })
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => f.Checkout.StartAsync(1, "buyer",
                "reviewed-total", request with { ExpectedAmountPaise = amount }, default));
            Assert.Contains("Review the updated order summary", error.Message);
        }
        Assert.Empty(db.RazorpayCheckouts);
        Assert.Empty(db.StorefrontPurchases);
        Assert.Equal(0, f.Gateway.OrdersCreated);

        var started = await f.Checkout.StartAsync(1, "buyer", "reviewed-total",
            request with { ExpectedAmountPaise = 60000 }, default);
        var snapshot = JsonSerializer.Deserialize<OrderPricingResult>((await db.RazorpayCheckouts.SingleAsync()).PricingJson);
        Assert.Equal("Flexible", snapshot!.Delivery!.Method);
        Assert.Equal(0m, snapshot.Delivery.DeliveryCharge);
        Assert.Equal(started, await f.Checkout.StartAsync(1, "buyer", "reviewed-total", request, default));

        f.Gateway.NoPaymentAttempts = true;
        f.Gateway.Captured = false;
        async Task<RazorpayCheckoutService.CheckoutResult> Pay(string key)
        {
            await using var device = f.Open();
            return await f.CreateCheckout(device).StartAsync(1, "buyer", key, request with { ExpectedAmountPaise = 60000 }, default);
        }
        foreach (var resumed in await Task.WhenAll(Pay("pay-a"), Pay("pay-b")))
        {
            Assert.Equal("pending", resumed.Status);
            Assert.Equal(started.RazorpayOrderId, resumed.RazorpayOrderId);
            Assert.Equal(started.AmountPaise, resumed.AmountPaise);
        }
        Assert.Equal(1, f.Gateway.OrdersCreated);
        Assert.Empty(db.InventoryTransactions);
    }

    [Theory]
    [InlineData("product")]
    [InlineData("quantity")]
    [InlineData("address")]
    [InlineData("method")]
    [InlineData("coupon")]
    [InlineData("pricing")]
    public async Task PayReplacesAnUnattemptedCheckoutWhenAnyAcceptedTermsChange(string change)
    {
        await using var f = await Fixture.CreateAsync();
        var db = f.Context;
        var addressId = await f.AddAddressAsync("111111");
        var save = new StorefrontCoupon { TenantId = 1, Code = "SAVE", Kind = CouponKind.FixedAmount,
            Value = 1m, IsActive = true, CampaignLimit = 1 };
        db.StorefrontCoupons.AddRange(save, new StorefrontCoupon { TenantId = 1, Code = "NEW", Kind = CouponKind.FixedAmount,
            Value = 1m, IsActive = true });
        db.Products.Add(new Product { Id = 2, TenantId = 1, Name = "Alternate item", SKU = "P2", Price = 300m,
            Quantity = 10m, StorefrontProductGroupId = 1, IsOnlineApproved = true });
        var zone = await db.DeliveryZones.SingleAsync();
        zone.PriorityDeliveryJson = JsonSerializer.Serialize(new PriorityDeliverySettings("Within 2 hours"));
        await db.SaveChangesAsync();
        var request = new RazorpayCheckoutService.StartRequest([new(1, 1), new(2, 1)], addressId, null,
            CouponCode: "SAVE", ExpectedAmountPaise: 59900);
        var original = await f.Checkout.StartAsync(1, "buyer", "opened", request, default);
        f.Gateway.Amount = 59900;
        f.Gateway.Captured = false;
        f.Gateway.NoPaymentAttempts = true;

        var pricing = new OrderPricingService(db);
        var promotions = new StorefrontPromotions(db, new PromotionSettings(), TimeProvider.System, false);
        var orderService = new OrderService(db, new InventoryService(db), pricing, new ClientAccountService(db), promotions);
        var quote = await orderService.PriceCartAsync(1, new PriceCartRequest
        {
            Items = [new() { ProductId = 1, Quantity = 1 }, new() { ProductId = 2, Quantity = 1 }],
            CouponCode = "SAVE", DeliveryMethod = "Flexible", ShippingAddressId = addressId
        }, true, "buyer");
        Assert.Equal(599m, quote.Total);
        Assert.True(quote.Promotion!.Applied);
        Assert.Equal(original.CheckoutId, (await f.Checkout.StartAsync(1, "buyer", "same", request, default)).CheckoutId);

        switch (change)
        {
            case "product": request = request with { Items = [new(2, 2)] }; break;
            case "quantity": request = request with { Items = [new(1, 2), new(2, 1)], ExpectedAmountPaise = 89900 }; break;
            case "address": (await db.ClientAddresses.SingleAsync()).AddressLine1 = "Updated address at same PIN"; break;
            case "method": request = request with { DeliveryMethod = "Priority" }; break;
            case "coupon": request = request with { CouponCode = "NEW" }; break;
            case "pricing":
                (await db.Products.SingleAsync(p => p.Id == 1)).Price = 310m;
                (await db.Products.SingleAsync(p => p.Id == 2)).Price = 290m;
                break;
        }
        await db.SaveChangesAsync();
        f.Gateway.NextOrderId = "order_updated";
        var next = await f.Checkout.StartAsync(1, "buyer", "updated", request, default);
        Assert.NotEqual(original.CheckoutId, next.CheckoutId);
        Assert.Equal("order_updated", next.RazorpayOrderId);
        Assert.Equal(request.ExpectedAmountPaise, next.AmountPaise);
        Assert.Equal(2, f.Gateway.OrdersCreated);
        Assert.Equal("released", (await f.Checkout.RecoverAsync(1, "buyer", false, original.CheckoutId, "check", default))!.Status);
        Assert.Single(await db.StorefrontPurchases.ToListAsync(), p => p.State == PurchaseState.Reserved);
        Assert.Empty(db.Orders);
        Assert.Empty(db.InventoryTransactions);
    }

    [RefundPostgresFact]
    public async Task ReplacingAbandonedButterCheckoutSerializesRetriesAndHoldsLateCapture()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var db = f.Context;
        var first = await db.Products.SingleAsync();
        first.Name = "Salted Butter";
        first.Price = 173m;
        db.Products.Add(new Product { Id = 2, TenantId = 1, Name = "Replacement basket", SKU = "P2", Price = 435m,
            Quantity = 10, StorefrontProductGroupId = 1, IsOnlineApproved = true });
        await db.SaveChangesAsync();
        var addressId = await f.AddAddressAsync("111111");
        var request = new RazorpayCheckoutService.StartRequest([new(1, 1)], addressId, null, ExpectedAmountPaise: 17300);
        var original = await f.Checkout.StartAsync(1, "buyer", "butter", request, default);
        f.Gateway.Amount = 17300;
        f.Gateway.Captured = false;
        var edited = request with { Items = [new(2, 1)], ExpectedAmountPaise = 43500 };

        foreach (var status in new[] { "created", "authorized" })
        {
            f.Gateway.Status = status;
            await Assert.ThrowsAsync<InvalidOperationException>(() => f.Checkout.StartAsync(1, "buyer", "blocked", edited, default));
        }
        Assert.Single(await db.StorefrontPurchases.ToListAsync(), p => p.State == PurchaseState.Reserved);
        f.Gateway.NoPaymentAttempts = true;
        f.Gateway.NextOrderId = "order_updated";
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Checkout.StartAsync(1, "buyer", "stale", edited with { ExpectedAmountPaise = 17300 }, default));
        Assert.Equal(1, f.Gateway.OrdersCreated);

        async Task Pay(string key)
        {
            await using var device = f.Open();
            try { await f.CreateCheckout(device).StartAsync(1, "buyer", key, edited, default); }
            catch (InvalidOperationException ex) when (ex.Message.Contains("verified") || ex.Message.Contains("existing payment")) { }
        }
        await Task.WhenAll(Pay("edit-a"), Pay("edit-b"));
        await using var verify = f.Open();
        var recovered = f.CreateCheckout(verify);
        var next = await recovered.StartAsync(1, "buyer", "edit-c", edited, default);
        Assert.NotEqual(original.CheckoutId, next.CheckoutId);
        Assert.Equal(43500, next.AmountPaise);
        Assert.Equal(2, f.Gateway.OrdersCreated);
        Assert.Equal(2, await verify.RazorpayCheckouts.CountAsync());
        Assert.Single(await verify.CheckoutRecoveryEvents.ToListAsync(), e => e.CheckoutId == original.CheckoutId && e.Outcome == "superseded");

        f.Gateway.NoPaymentAttempts = false;
        f.Gateway.Captured = true;
        f.Gateway.Status = "captured";
        f.Gateway.PaymentId = "pay_updated";
        var proof = new RazorpayCheckoutService.VerifyRequest("order_updated", "pay_updated",
            Sign(Encoding.UTF8.GetBytes("order_updated|pay_updated"), "callback-secret"));
        var complete = await recovered.VerifyAsync(1, "buyer", next.CheckoutId, proof, default);
        Assert.Equal("completed", complete!.Status);
        Assert.Equal(complete.OrderId, (await recovered.VerifyAsync(1, "buyer", next.CheckoutId, proof, default))!.OrderId);

        f.Gateway.OrderId = "order_sample";
        f.Gateway.PaymentId = "pay_sample";
        f.Gateway.Amount = 17300;
        db.ChangeTracker.Clear();
        await f.Webhook("payment.captured");
        db.ChangeTracker.Clear();
        await f.Webhook("payment.captured");
        Assert.Equal("financialReview", (await recovered.RecoverAsync(1, "buyer", false, original.CheckoutId, "check", default))!.Status);
        Assert.Single(await verify.Orders.ToListAsync());
        Assert.Single(await verify.InvoicePaymentAllocations.ToListAsync());
        Assert.Equal(2, Assert.Single(await verify.InventoryTransactions.ToListAsync()).ProductId);
    }

    [RefundPostgresFact]
    public async Task ConfirmedFailureReleasesCouponAndAllowsModifiedCheckoutWhileHoldingLateCapture()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var db = f.Context;
        db.StorefrontCoupons.Add(new StorefrontCoupon { TenantId = 1, Code = "RETRY", Kind = CouponKind.FixedAmount,
            Value = 1m, IsActive = true, CampaignLimit = 1 });
        db.StorefrontCoupons.Add(new StorefrontCoupon { TenantId = 1, Code = "EDITED", Kind = CouponKind.FixedAmount,
            Value = 2m, IsActive = true });
        db.Products.Add(new Product { Id = 2, Name = "Second product", SKU = "P2", Price = 200m, Quantity = 10m,
            TenantId = 1, StorefrontProductGroupId = 1, IsOnlineApproved = true });
        var zone = await db.DeliveryZones.SingleAsync();
        zone.GstTreatment = "Proportional";
        zone.PriorityDeliveryJson = JsonSerializer.Serialize(new PriorityDeliverySettings("Within 2 hours"));
        var address = await new ClientService(db).AddMyAddressAsync(1, "buyer", new ClientAddressDto
        {
            AddressLine1 = "Second delivery address", Phone = "9123456789", City = "Gurugram", State = "Haryana", PostalCode = "111111"
        });
        await db.SaveChangesAsync();
        f.Gateway.Amount = 59900;
        var original = await f.Start(coupon: "RETRY");
        f.Gateway.Captured = false;
        f.Gateway.Status = "authorized";
        Assert.Equal("authorized", (await f.Checkout.RecoverAsync(1, "buyer", false, original.CheckoutId, "release", default))!.Status);
        Assert.Equal(PurchaseState.Reserved, (await db.StorefrontPurchases.AsNoTracking().SingleAsync()).State);
        Assert.Null(await f.Checkout.RecoverAsync(1, "operator", false, original.CheckoutId, "release", default));
        f.Gateway.Status = "failed";
        var retired = await f.Checkout.RecoverAsync(1, "buyer", false, original.CheckoutId, "release", default);
        Assert.Equal("failedReleased", retired!.Status);
        Assert.Null(retired.RazorpayOrderId);
        Assert.Equal("failedReleased", (await f.Checkout.RecoverAsync(1, "buyer", false, original.CheckoutId, "check", default))!.Status);
        Assert.Empty(await db.InventoryTransactions.ToListAsync());
        Assert.All(await db.Products.AsNoTracking().ToListAsync(), product => Assert.Equal(10m, product.Quantity));
        Assert.Equal(PurchaseState.Released, (await db.StorefrontPurchases.AsNoTracking().SingleAsync()).State);

        f.Gateway.OrderId = "order_second";
        f.Gateway.PaymentId = "pay_second";
        f.Gateway.Amount = 24700;
        f.Gateway.Captured = true;
        f.Gateway.Status = "captured";
        f.Gateway.Method = "upi";
        var next = await f.Checkout.StartAsync(1, "buyer", "changed", new([new(2, 1)], address.Id, null,
            "EDITED", ExpectedAmountPaise: 24700, DeliveryMethod: "Priority"), default);
        var proof = new RazorpayCheckoutService.VerifyRequest("order_second", "pay_second",
            Sign(Encoding.UTF8.GetBytes("order_second|pay_second"), "callback-secret"));
        var completed = await f.Checkout.VerifyAsync(1, "buyer", next.CheckoutId, proof, default);
        var order = Assert.Single(await db.Orders.AsNoTracking().ToListAsync());
        Assert.Equal(completed!.OrderId, order.Id);
        Assert.Equal(247m, order.TotalAmount);
        Assert.Equal(2, (await db.OrderItems.SingleAsync()).ProductId);
        Assert.Equal("9123456789", db.DeliveryPhones.Read(order));
        var detail = await Fixture.Orders(db).GetOrderAsync(1, order.Id, "operator", true);
        Assert.Equal("Priority", detail!.Delivery!.Method);
        Assert.Equal("UPI", Assert.Single(detail.Payments).PaymentInstrument);

        f.Gateway.OrderId = "order_sample";
        f.Gateway.PaymentId = "pay_sample";
        f.Gateway.Amount = 59900;
        db.ChangeTracker.Clear();
        await f.Webhook("payment.captured");
        await f.Webhook("payment.captured");
        Assert.Equal("financialReview", (await f.Checkout.RecoverAsync(1, "buyer", false, original.CheckoutId, "check", default))!.Status);
        Assert.Equal(PurchaseState.Released, (await db.StorefrontPurchases.AsNoTracking().SingleAsync(p => p.CheckoutId == original.CheckoutId)).State);
        Assert.Single(await db.Orders.ToListAsync());
        Assert.Single(await db.InventoryTransactions.ToListAsync());
        Assert.Single(await db.InvoicePaymentAllocations.ToListAsync());
        Assert.Empty(f.Gateway.Submissions);
    }

    [RefundPostgresFact]
    public async Task FinancialReviewHoldsLateCaptureUntilVerifiedExternalRefund()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var id = (await f.Start()).CheckoutId;
        var product = await f.Context.Products.SingleAsync();
        product.Quantity = 0;
        await f.Context.SaveChangesAsync();
        await using var staff = f.Open();
        var service = f.CreateCheckout(staff);
        Assert.Equal("captured", (await service.RecoverAsync(1, "operator", true, id, "check", default))!.Status);
        Assert.Equal("assistance", (await service.RecoverAsync(1, "operator", true, id, "retry", default))!.Status);
        var row = Assert.Single(await service.ListRecoveryAsync(1, null, false, "pay_sample", 0, default));
        Assert.Equal("stock", row.History.First().Outcome);
        await service.RecoverAsync(1, "operator", true, id, "financialReview", default);
        product.Quantity = 5;
        await f.Context.SaveChangesAsync();
        f.Context.ChangeTracker.Clear(); // The webhook runs in a new request scope.
        await f.Webhook("payment.captured");
        await service.RecoverAsync(1, "operator", true, id, "retry", default);
        Assert.Empty(staff.Orders);
        Assert.Empty(staff.InventoryTransactions);
        Assert.Empty(f.Gateway.Submissions);
        f.Gateway.AmountRefunded = 60000;
        f.Gateway.Refunds["rfnd_external"] = (60000, "pending", "INR", "pay_sample");
        Assert.Equal("refundPending", (await service.RecoverAsync(1, "operator", true, id, "check", default))!.Status);
        f.Gateway.Refunds["rfnd_external"] = (60000, "processed", "INR", "pay_sample");
        Assert.Equal("refunded", (await service.RecoverAsync(1, "operator", true, id, "check", default))!.Status);
        await f.RefundWebhook("refund.processed", "rfnd_external", 60000);
        Assert.Single(staff.RazorpayRefunds);
        Assert.Empty(await service.ListRecoveryAsync(1, null, false, null, 0, default));
        Assert.Equal("refunded", Assert.Single(await service.ListRecoveryAsync(1, null, true, null, 0, default)).Status);
    }

    [RefundPostgresFact]
    public async Task OrderlessRefundRequestLocksOutRecoveryAndRequiresProviderEvidence()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var id = (await f.Start()).CheckoutId;
        await f.Checkout.RecoverAsync(1, "operator", true, id, "check", default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Checkout.RecoverAsync(1, "buyer", false, id, "requestRefund", default));
        Assert.Null(await f.Checkout.RecoverAsync(2, "admin", true, id, "requestRefund", default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Checkout.RecoverAsync(1, "operator", true, id, "requestRefund", default));
        await f.Checkout.RecoverAsync(1, "operator", true, id, "financialReview", default);
        f.Gateway.Captured = false;
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Checkout.RecoverAsync(1, "operator", true, id, "requestRefund", default));
        f.Gateway.Captured = true;
        f.Gateway.AmountRefunded = 10000;
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Checkout.RecoverAsync(1, "operator", true, id, "requestRefund", default));
        f.Gateway.Refunds["rfnd_partial"] = (10000, "processed", "INR", "pay_sample");
        await f.RefundWebhook("refund.processed", "rfnd_partial", 10000);
        async Task Resolve(string action)
        {
            await using var db = f.Open();
            try { await f.CreateCheckout(db).RecoverAsync(1, "operator", true, id, action, default); }
            catch (DbUpdateConcurrencyException) { }
        }
        await Task.WhenAll(Resolve("retry"), Resolve("requestRefund"), Resolve("requestRefund"));
        await Resolve("requestRefund");
        await using var verification = f.Open();
        Assert.Equal(50000L, (await verification.CheckoutRecoveryEvents.SingleAsync(e => e.RequestedRefundPaise != null)).RequestedRefundPaise);
        var view = Assert.Single(await f.CreateCheckout(verification).ListRecoveryAsync(1, "buyer", false, null, 0, default));
        Assert.Equal("refundRequested", view.Status);
        Assert.Equal(10000, view.RefundedPaise);
        Assert.Empty(view.History);
        f.Gateway.Refunds["rfnd_second"] = (50000, "pending", "INR", "pay_sample");
        f.Gateway.Refunds["rfnd_declined"] = (50000, "failed", "INR", "pay_sample");
        await Resolve("check");
        Assert.True(Assert.Single(await f.Checkout.ListRecoveryAsync(1, "buyer", false, null, 0, default)).HasFailedRefund);
        Assert.Equal("refundPending", Assert.Single(await f.Checkout.ListRecoveryAsync(1, null, false, null, 0, default)).Status);
        f.Gateway.Refunds["rfnd_second"] = (50000, "processed", "INR", "pay_sample");
        f.Gateway.AmountRefunded = 50000; // The payment total still excludes one of the two refunds.
        await Resolve("check");
        var awaiting = Assert.Single(await f.Checkout.ListRecoveryAsync(1, null, false, null, 0, default));
        Assert.Equal("refundPending", awaiting.Status);
        Assert.Equal(10000, awaiting.RefundedPaise);
        f.Gateway.AmountRefunded = 60000;
        await Resolve("check");
        Assert.Empty(await f.Checkout.ListRecoveryAsync(1, null, false, null, 0, default));
        Assert.Equal("refunded", Assert.Single(await f.Checkout.ListRecoveryAsync(1, null, true, null, 0, default)).Status);
        Assert.Equal("refunded", (await f.CreateCheckout(verification).RecoverAsync(1, "admin", true, id, "requestRefund", default))!.Status);
        Assert.Empty(verification.Orders);
        Assert.Empty(verification.Invoices);
        Assert.Empty(verification.InventoryTransactions);
        Assert.Empty(verification.ClientAccountTransactions);
        Assert.Empty(f.Gateway.Submissions);
    }

    [RefundPostgresFact]
    public async Task ConcurrentStaffRetriesAndWebhookFulfillOnce()
    {
        await using var f = await Fixture.CreateAsync(postgres: true);
        var id = (await f.Start()).CheckoutId;
        await f.Checkout.RecoverAsync(1, "operator", true, id, "check", default);
        async Task Retry()
        {
            await using var db = f.Open();
            try { await f.CreateCheckout(db).RecoverAsync(1, "operator", true, id, "retry", default); }
            catch (DbUpdateConcurrencyException) { }
            catch (Exception ex) when ((ex as PostgresException ?? ex.InnerException as PostgresException)?.SqlState == "40001") { }
        }
        await Task.WhenAll(Retry(), Retry());
        f.Context.ChangeTracker.Clear();
        await f.Webhook("payment.captured");
        Assert.NotNull((await f.Checkout.RecoverAsync(1, "operator", true, id, "retry", default))!.OrderId);
        Assert.Single(f.Context.Orders);
        Assert.Single(f.Context.InventoryTransactions);
        Assert.Single(f.Context.StorefrontPurchases, x => x.State == PurchaseState.Completed);
        Assert.Single(f.Context.InvoicePaymentAllocations);
    }

    private static string Sign(byte[] body, string secret) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));

    private sealed class Fixture(SqliteConnection? connection, DbContextOptions<ApplicationDbContext> dbOptions, ApplicationDbContext context, HttpClient http, FakeGateway gateway,
        ContactVerificationSettings verification, DeliveryPhoneKeyRing phoneKeys) : IAsyncDisposable
    {
        internal ApplicationDbContext Context => context;
        internal FakeGateway Gateway => gateway;
        internal ContactVerificationSettings Verification => verification;
        internal RazorpayCheckoutService Checkout => CreateCheckout(context);
        internal ApplicationDbContext Open(DeliveryPhoneKeyRing? overrideKeys = null) => new(dbOptions, () => overrideKeys ?? phoneKeys);
        internal static OrderService Orders(ApplicationDbContext db) =>
            new(db, new InventoryService(db), new OrderPricingService(db), new ClientAccountService(db));
        internal RazorpayCheckoutService CreateCheckout(ApplicationDbContext db, bool submitRefunds = false) => new(
            db, Orders(db), new OrderPricingService(db), http,
            Options.Create(new RazorpaySettings { KeyId = "rzp_test_example", KeySecret = "callback-secret", WebhookSecret = "webhook-secret",
                RefundSubmissionEnabled = submitRefunds }),
            new ContactVerificationPolicy(db, Options.Create(verification)),
            new StorefrontPromotions(db, new PromotionSettings(), TimeProvider.System, false));

        internal async Task ProcessRefund(int orderId, Guid id, bool submit = false, ApplicationDbContext? db = null)
        {
            if (db != null) { await CreateCheckout(db, submit).ProcessRefundIntentAsync(1, orderId, id, default); return; }
            await using var worker = Open();
            await CreateCheckout(worker, submit).ProcessRefundIntentAsync(1, orderId, id, default);
        }

        internal Task<RazorpayCheckoutService.CheckoutResult> Start(string pin = "111111", int? addressId = null,
            string? coupon = null, string key = "checkout-1", long? expected = null, string? method = null) =>
            Checkout.StartAsync(1, "buyer", key,
                new([new(1, 1m), new(1, 1m)], addressId,
                    addressId.HasValue ? null : new AddressRequest { State = "Haryana", City = "Gurugram", Line1 = "House 1", Phone = "9876543210", Pincode = pin },
                    coupon, ExpectedAmountPaise: expected ?? Gateway.Amount, DeliveryMethod: method), default);

        internal async Task<int> AddAddressAsync(string pin)
        {
            var address = new ClientAddress { ClientId = 1, TenantId = 1, State = "Haryana", City = "Gurugram", AddressLine1 = "House 1", Phone = "9876543210", PostalCode = pin };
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

        internal Task RefundWebhook(string name, string refundId, long amount, string? signature = null, RazorpayCheckoutService? checkout = null)
        {
            var body = JsonSerializer.SerializeToUtf8Bytes(new
            {
                @event = name, payload = new { refund = new { entity = new { id = refundId, payment_id = "pay_sample", amount, currency = "INR" } } }
            });
            return (checkout ?? Checkout).HandleWebhookAsync(body, signature ?? Sign(body, "webhook-secret"), default);
        }

        internal static async Task<Fixture> CreateAsync(bool postgres = false, DeliveryPhoneKeyRing? phoneKeys = null, bool migrate = false)
        {
            var builder = new DbContextOptionsBuilder<ApplicationDbContext>();
            SqliteConnection? connection = null;
            if (postgres)
            {
                var database = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(RefundDatabaseVariable));
                Assert.Equal("127.0.0.1", database.Host);
                Assert.NotEqual(5432, database.Port);
                Assert.Equal("postgres", database.Database);
                database.Database = $"smartsofto_refund_test_{Guid.NewGuid():N}";
                builder.UseNpgsql(database.ConnectionString);
            }
            else
            {
                connection = new SqliteConnection("Data Source=:memory:");
                await connection.OpenAsync();
                builder.UseSqlite(connection);
            }
            phoneKeys ??= new("test", new Dictionary<string, byte[]> { ["test"] = RandomNumberGenerator.GetBytes(32) });
            var context = new ApplicationDbContext(builder.Options, () => phoneKeys);
            if (migrate) await context.Database.MigrateAsync();
            else await context.Database.EnsureCreatedAsync();
            context.DeliveryZones.Add(new DeliveryZone { TenantId = 1, Name = "Default delivery", IsActive = true,
                Pins = [new DeliveryZonePin { TenantId = 1, PinCode = "111111" }] });
            context.Users.AddRange(new ApplicationUser { Id = "buyer", TenantId = 1, IsActive = true },
                new ApplicationUser { Id = "operator", TenantId = 1, IsActive = true });
            context.Clients.Add(new Client { Id = 1, Name = "Buyer", ReferenceName = "Buyer", UserId = "buyer", TenantId = 1 });
            context.SellerProfiles.Add(new SellerProfile { AdminUserId = "buyer", State = "Haryana", GstStateCode = "06", TenantId = 1 });
            // Migrated databases already contain tenant 1's active baseline categories.
            if (!migrate) context.StorefrontCategories.Add(new StorefrontCategory { Id = 1, TenantId = 1, Name = "Paneer", Slug = "paneer", IsActive = true });
            context.StorefrontProductGroups.Add(new StorefrontProductGroup { Id = 1, TenantId = 1, DisplayName = "Paneer", StorefrontCategoryId = 1 });
            context.Products.Add(new Product { Id = 1, Name = "Paneer", SKU = "P1", Price = 300m, Quantity = 10m,
                TenantId = 1, StorefrontProductGroupId = 1, IsOnlineApproved = true });
            await context.SaveChangesAsync();
            var gateway = new FakeGateway();
            return new Fixture(connection, builder.Options, context, new HttpClient(gateway) { BaseAddress = new Uri("https://test.invalid/v1/") }, gateway, new(), phoneKeys);
        }

        public async ValueTask DisposeAsync()
        {
            http.Dispose();
            if (connection == null) await context.Database.EnsureDeletedAsync();
            await context.DisposeAsync();
            if (connection != null) await connection.DisposeAsync();
        }
    }

    private sealed class FakeGateway : HttpMessageHandler
    {
        internal int OrdersCreated { get; private set; }
        internal int PaymentFetches { get; private set; }
        internal string Currency { get; set; } = "INR";
        internal long Amount { get; set; } = 60000;
        internal string OrderId { get; set; } = "order_sample";
        internal string? NextOrderId { get; set; }
        internal string PaymentId { get; set; } = "pay_sample";
        internal string Status { get; set; } = "captured";
        internal string? Method { get; set; }
        internal bool Captured { get; set; } = true;
        internal long AmountRefunded { get; set; }
        internal Dictionary<string, (long Amount, string Status, string Currency, string PaymentId)> Refunds { get; } = [];
        internal Dictionary<string, string> Receipts { get; } = [];
        internal List<(string Key, string Body)> Submissions { get; } = [];
        internal List<int> RefundOffsets { get; } = [];
        internal bool Disputed { get; set; }
        internal bool TimeoutNextRefund { get; set; }
        internal bool StatusOffline { get; set; }
        internal bool NoPaymentAttempts { get; set; }
        internal bool LoseAcceptedRefundResponse { get; set; }
        internal bool InterruptAfterAcceptance { get; set; }
        internal HttpStatusCode? RejectNextRefund { get; set; }
        private object Refund(string id)
        {
            var refund = Refunds[id];
            return new { id, amount = refund.Amount, status = refund.Status, currency = refund.Currency, payment_id = refund.PaymentId,
                receipt = Receipts.GetValueOrDefault(id) };
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("Basic", request.Headers.Authorization?.Scheme);
            if (StatusOffline && request.Method == HttpMethod.Get) throw new HttpRequestException("Fixture provider unavailable.");
            if (request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath.EndsWith("/refund", StringComparison.Ordinal))
            {
                var key = Assert.Single(request.Headers.GetValues("X-Refund-Idempotency"));
                var body = await request.Content!.ReadAsStringAsync(ct);
                Submissions.Add((key, body));
                if (TimeoutNextRefund) { TimeoutNextRefund = false; throw new TaskCanceledException(); }
                if (RejectNextRefund is { } rejection) { RejectNextRefund = null; return new(rejection); }
                using var json = JsonDocument.Parse(body);
                var payload = json.RootElement;
                Assert.Equal(key, payload.GetProperty("receipt").GetString());
                Assert.Equal("normal", payload.GetProperty("speed").GetString());
                var id = $"rfnd_mock{Receipts.Count}";
                Receipts[id] = key;
                Refunds[id] = (payload.GetProperty("amount").GetInt64(), "pending", Currency, PaymentId);
                if (InterruptAfterAcceptance) throw new IOException("Fieldbook worker interrupted after mock acceptance");
                if (LoseAcceptedRefundResponse) { LoseAcceptedRefundResponse = false; throw new TaskCanceledException(); }
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(Refund(id)) };
            }
            if (request.Method == HttpMethod.Post)
            {
                Assert.EndsWith("/orders", request.RequestUri!.AbsolutePath);
                OrdersCreated++;
                var json = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
                if (NextOrderId is { } next)
                {
                    OrderId = next;
                    NextOrderId = null;
                    Amount = json.GetProperty("amount").GetInt64();
                }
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

            if (request.RequestUri?.AbsolutePath.EndsWith("/orders", StringComparison.Ordinal) == true)
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { items = Array.Empty<object>() }) };
            if (request.RequestUri?.AbsolutePath.EndsWith("/orders/" + OrderId, StringComparison.Ordinal) == true)
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { id = OrderId, currency = Currency, amount = Amount,
                    attempts = NoPaymentAttempts ? 0 : 1, amount_paid = Captured ? Amount : 0,
                    status = NoPaymentAttempts ? "created" : Captured ? "paid" : "attempted" }) };
            if (request.RequestUri?.AbsolutePath.EndsWith("/orders/" + OrderId + "/payments", StringComparison.Ordinal) == true)
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { count = NoPaymentAttempts ? 0 : 1, items = NoPaymentAttempts ? [] : new[] {
                    new { id = PaymentId, order_id = OrderId, amount = Amount, currency = Currency, status = Status, captured = Captured } } }) };
            if (request.RequestUri?.AbsolutePath.EndsWith("/disputes", StringComparison.Ordinal) == true)
            {
                var items = Disputed ? new[] { new { id = "disp_mock", payment_id = PaymentId } } : [];
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { count = items.Length, items }) };
            }
            if (request.RequestUri?.AbsolutePath.EndsWith("/refunds", StringComparison.Ordinal) == true)
            {
                var offset = int.Parse(request.RequestUri.Query.Split("skip=")[1]);
                Assert.Contains("count=100", request.RequestUri.Query);
                RefundOffsets.Add(offset);
                var items = Refunds.Keys.Skip(offset).Take(100).Select(Refund).ToArray();
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { count = items.Length, items }) };
            }
            if (request.RequestUri?.AbsolutePath.Contains("/refunds/", StringComparison.Ordinal) == true)
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                var id = request.RequestUri.Segments[^1];
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(Refund(id)) };
            }
            PaymentFetches++;
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    id = PaymentId, order_id = OrderId, amount = Amount, currency = Currency, status = Status,
                    captured = Captured, amount_refunded = AmountRefunded, method = Method
                })
            };
        }
    }
}
