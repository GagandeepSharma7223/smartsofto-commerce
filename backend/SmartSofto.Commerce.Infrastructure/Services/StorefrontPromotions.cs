using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Shared;

namespace SmartSofto.Commerce.Infrastructure.Services;

public sealed class PromotionSettings
{
    public string? IdentityKeyBase64 { get; set; }
    public bool EnableIntroductoryCampaigns { get; set; }

    public static byte[]? ReadKey(string? encoded)
    {
        if (string.IsNullOrWhiteSpace(encoded)) return null;
        try
        {
            var key = Convert.FromBase64String(encoded);
            return key.Length >= 32 ? key : null;
        }
        catch (FormatException) { return null; }
    }
}

public sealed class StorefrontPromotions(
    ApplicationDbContext db, PromotionSettings settings, TimeProvider clock, bool verificationReady)
{
    private readonly byte[]? identityKey = PromotionSettings.ReadKey(settings.IdentityKeyBase64);
    public bool IntroductoryReady => settings.EnableIntroductoryCampaigns && verificationReady && identityKey is not null;
    public bool DeliveryPhoneRestrictionReady => identityKey is not null;

    public static string? NormalizeCode(string? code) =>
        string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpperInvariant();

    public static bool ValidCode(string code) => code.Length <= 40 && Regex.IsMatch(code, @"\A[A-Z0-9][A-Z0-9_-]*\z");

    // Called inside a transaction. The tenant lock covers every checkout, campaign change and release.
    public async Task LockTenantAsync(int tenantId, CancellationToken ct)
    {
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlInterpolatedAsync($"""SELECT "Id" FROM "Tenants" WHERE "Id" = {tenantId} FOR NO KEY UPDATE""", ct);
    }

    // Caller holds the same tenant lock as the gateway creation fence.
    public async Task<bool> ReleaseUnsentAsync(StorefrontPurchase purchase, string actor, CancellationToken ct)
    {
        if (purchase.State == PurchaseState.Released) return true;
        var checkout = await db.RazorpayCheckouts.AsNoTracking().SingleOrDefaultAsync(
            x => x.TenantId == purchase.TenantId && x.Id == purchase.CheckoutId, ct);
        if (purchase.State != PurchaseState.Reserved
            || checkout is not { GatewayCreationStartedUtc: null, GatewayOrderId: null, GatewayPaymentId: null, OrderId: null })
            return false;
        ReleaseReservation(purchase, actor);
        return true;
    }

    // Caller must have confirmed the final provider outcome and locked the checkout and tenant.
    internal void ReleaseReservation(StorefrontPurchase purchase, string actor)
    {
        purchase.State = PurchaseState.Released;
        purchase.ReleasedUtc = clock.GetUtcNow().UtcDateTime;
        purchase.ReleasedByUserId = actor;
        purchase.EmailFingerprint = purchase.MobileFingerprint = purchase.HouseholdFingerprint = null;
        purchase.DeliveryPhoneFingerprint = null;
    }

    public async Task<PromotionQuote?> WelcomeAsync(int tenantId, string userId, int clientId,
        AddressRequest shipping, OrderPricingResult pricing, CancellationToken ct, string? method = null)
    {
        if (!IntroductoryReady || !await db.Users.AnyAsync(u => u.TenantId == tenantId &&
            u.Id == userId && u.IsActive && u.EmailConfirmed && u.EmailVerifiedAtUtc != null &&
            u.PhoneNumberConfirmed && u.MobileVerifiedAtUtc != null, ct)) return null;
        var codes = await db.StorefrontCoupons.AsNoTracking().Where(c => c.TenantId == tenantId && c.IsActive && c.FirstOrderOnly)
            .OrderBy(c => c.Id).Select(c => c.Code).ToListAsync(ct);
        foreach (var code in codes)
        {
            // Quote on a copy: discovery must neither reserve nor change the cart.
            var preview = new OrderPricingResult { Lines = pricing.Lines.Select(l => new PricingLineResult
                { ProductId = l.ProductId, LineGross = l.LineGross, LineNet = l.LineNet, DiscountAmount = l.DiscountAmount }).ToList() };
            await EvaluateAsync(tenantId, userId, clientId, code, shipping.Pincode, shipping, preview, false, ct, method);
            if (preview.Promotion is not { Applied: true } offer) continue;
            await DeliveryPinSettings.ApplyToQuoteAsync(db, tenantId, shipping.Pincode, preview, ct, method);
            if (preview.Delivery?.CanCheckout == true && preview.Total >= RazorpayCheckoutService.MinimumAmount) return offer;
        }
        return null;
    }

    public async Task<StorefrontPurchase> EvaluateAsync(int tenantId, string? userId, int clientId, string? code,
        string? pin, AddressRequest? address, OrderPricingResult pricing, bool reserving, CancellationToken ct, string? deliveryMethod = null,
        Guid? replacingCheckoutId = null)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var purchase = new StorefrontPurchase
        {
            TenantId = tenantId, ClientId = clientId, UserId = userId ?? "", CreatedUtc = now
        };
        if (userId != null && identityKey != null)
        {
            var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenantId
                && x.Id == userId && x.IsActive, ct);
            purchase.EmailFingerprint = Fingerprint(tenantId, "email",
                user is { EmailConfirmed: true, EmailVerifiedAtUtc: not null } ? user.NormalizedEmail : null);
            purchase.MobileFingerprint = Fingerprint(tenantId, "mobile",
                user is { PhoneNumberConfirmed: true, MobileVerifiedAtUtc: not null } ? user.PhoneNumber : null);
            purchase.HouseholdFingerprint = Fingerprint(tenantId, "household", NormalizeHousehold(address));
        }

        var purchases = db.StorefrontPurchases.AsNoTracking().Where(x => x.TenantId == tenantId && x.State != PurchaseState.Released);
        // At quote time, an owner's own provisional reservation must not consume their coupon twice.
        // A payment start may exclude only the reservation it can reuse or release under the tenant lock.
        if (userId != null && clientId > 0 && (!reserving || replacingCheckoutId.HasValue))
            purchases = purchases.Where(x => !(x.State == PurchaseState.Reserved && x.UserId == userId && x.ClientId == clientId
                && x.CheckoutId != null && (!reserving || x.CheckoutId == replacingCheckoutId)));
        var sameIdentity = purchases.Where(x => (clientId > 0 && x.ClientId == clientId)
            || (userId != null && x.UserId == userId)
            || (purchase.EmailFingerprint != null && x.EmailFingerprint == purchase.EmailFingerprint)
            || (purchase.MobileFingerprint != null && x.MobileFingerprint == purchase.MobileFingerprint));
        if (code == null) return purchase;

        StorefrontPurchase Reject(string message)
        {
            pricing.AcceptedCoupon = null;
            pricing.Promotion = new PromotionQuote(code.Length <= 40 ? code : "", false, message);
            return purchase;
        }

        if (!ValidCode(code)) return Reject("Enter a valid coupon code.");
        var coupon = await db.StorefrontCoupons.AsNoTracking().SingleOrDefaultAsync(
            x => x.TenantId == tenantId && x.Code == code && x.IsActive && x.ArchivedUtc == null, ct);
        if (coupon == null || coupon.StartsUtc > now || coupon.EndsUtc <= now)
            return Reject("This coupon is unavailable.");

        if (coupon.FirstOrderOnly && reserving && await purchases.AnyAsync(x => x.State == PurchaseState.Reserved && x.Introductory
            && ((clientId > 0 && x.ClientId == clientId) || (userId != null && x.UserId == userId)
                || (purchase.EmailFingerprint != null && x.EmailFingerprint == purchase.EmailFingerprint)
                || (purchase.MobileFingerprint != null && x.MobileFingerprint == purchase.MobileFingerprint)
                || (x.HouseholdRestricted && purchase.HouseholdFingerprint != null
                    && x.HouseholdFingerprint == purchase.HouseholdFingerprint)), ct))
            return Reject("An introductory checkout is already reserved. Resume that checkout or contact support.");

        var couponUses = purchases.Where(x => x.CouponId == coupon.Id);
        string? deliveryPhoneFingerprint = null;
        if (coupon.RestrictDeliveryPhone)
        {
            if (userId == null) return Reject("Sign in to use this coupon.");
            if (!DeliveryPhoneRestrictionReady) return Reject("This coupon is currently unavailable.");
            deliveryPhoneFingerprint = DeliveryPhoneFingerprint(tenantId, address?.Phone);
            if (deliveryPhoneFingerprint == null && reserving)
                return Reject("Enter a valid delivery phone to use this coupon.");
            if (deliveryPhoneFingerprint != null &&
                await DeliveryPhoneAlreadyUsedAsync(couponUses, tenantId, deliveryPhoneFingerprint, ct))
                return Reject("This delivery phone is already associated with a use of this coupon.");
        }
        if (coupon.CampaignLimit is int capacity && await couponUses.CountAsync(ct) >= capacity)
            return Reject("This coupon has reached its redemption limit.");
        if ((coupon.CustomerLimit.HasValue || coupon.FirstOrderOnly) && clientId == 0 && (userId == null || !coupon.FirstOrderOnly || reserving))
            return Reject("Sign in to check whether this coupon is available for your account.");
        if (coupon.CustomerLimit is int customerLimit
            && await sameIdentity.CountAsync(x => x.CouponId == coupon.Id, ct) >= customerLimit)
            return Reject("You have reached the limit for this coupon.");
        if (pricing.Lines.Sum(x => Round(x.LineGross)) < coupon.MinimumOrder)
            return Reject($"This coupon requires a merchandise subtotal of ₹{coupon.MinimumOrder:0.00}.");

        var normalizedPin = DeliveryPinSettings.Normalize(pin);
        var zone = normalizedPin == null ? null : await DeliveryPinSettings.FindZoneAsync(db, tenantId, normalizedPin, ct);
        if (coupon.DeliveryZoneId.HasValue && zone?.Id != coupon.DeliveryZoneId)
            return Reject("This coupon is unavailable for the selected delivery PIN code.");

        long? exceptionId = null;
        if (coupon.FirstOrderOnly)
        {
            if (!IntroductoryReady) return Reject("This introductory coupon is currently unavailable.");
            if (purchase.EmailFingerprint == null || purchase.MobileFingerprint == null)
                return Reject("Verify your account email and mobile number to use this coupon.");

            var comparable = coupon.RestrictHousehold && purchase.HouseholdFingerprint != null;
            var household = purchases.Where(x => comparable && x.HouseholdFingerprint == purchase.HouseholdFingerprint);
            if (await sameIdentity.AnyAsync(x => x.State == PurchaseState.Reserved, ct)
                || await household.AnyAsync(x => x.State == PurchaseState.Reserved, ct))
                return Reject("A checkout is already pending for this purchase identity.");
            var previous = await sameIdentity.AnyAsync(ct) || await household.AnyAsync(ct)
                || await HasHistoricalMatchAsync(purchase, comparable, ct);
            if (previous || (coupon.RestrictHousehold && !comparable))
            {
                exceptionId = await db.StorefrontCouponExceptions.AsNoTracking()
                    .Where(x => x.TenantId == tenantId && x.CouponId == coupon.Id && x.ClientId == clientId
                        && x.ExpiresUtc > now && !purchases.Any(p => p.ExceptionId == x.Id))
                    .OrderBy(x => x.Id).Select(x => (long?)x.Id).FirstOrDefaultAsync(ct);
                if (exceptionId == null)
                    return Reject(previous ? "This offer is available for a first storefront purchase only."
                        : "This delivery address needs review for the introductory offer. Contact support.");
            }
        }

        var eligible = pricing.Lines.Where(x => x.LineNet > 0).ToArray();
        if (coupon.ProductGroupId.HasValue || coupon.CategoryId.HasValue)
        {
            var ids = eligible.Select(x => x.ProductId).ToArray();
            var matchingIds = await db.Products.AsNoTracking().Where(x => x.TenantId == tenantId && ids.Contains(x.Id)
                && (!coupon.ProductGroupId.HasValue || x.StorefrontProductGroupId == coupon.ProductGroupId)
                && (!coupon.CategoryId.HasValue || (x.StorefrontProductGroup != null
                    && x.StorefrontProductGroup.StorefrontCategoryId == coupon.CategoryId))).Select(x => x.Id).ToListAsync(ct);
            eligible = eligible.Where(x => matchingIds.Contains(x.ProductId)).ToArray();
        }
        if (eligible.Length == 0) return Reject("Add an eligible product to use this coupon.");

        pricing.AcceptedCoupon = new(coupon.Kind, coupon.Value, coupon.MinimumOrder, coupon.MaximumDiscount,
            eligible.Select(x => x.ProductId).ToArray());
        decimal discount = 0;
        var freeDelivery = coupon.Kind == CouponKind.FreeDelivery;
        if (freeDelivery)
        {
            if (zone == null) return Reject("Select a serviceable delivery address to use this coupon.");
            var delivery = DeliveryPinSettings.UnwaivedFee(zone, pricing.Lines.Sum(x => Round(x.LineNet)), deliveryMethod);
            if (delivery is null) return Reject("The selected delivery option is unavailable.");
            if (delivery == 0) return Reject("Delivery is already free for this cart.");
            if (coupon.MaximumDiscount is decimal cap && delivery > cap)
                return Reject("The delivery charge exceeds this coupon’s maximum discount.");
        }
        else
        {
            discount = CouponDiscount(pricing.AcceptedCoupon, eligible);
            if (discount <= 0) return Reject("This coupon does not discount the current cart.");
            if (pricing.Lines.Sum(x => Round(x.LineNet)) - discount < RazorpayCheckoutService.MinimumAmount)
                return Reject("This coupon must leave at least ₹1 payable.");
            Allocate(eligible, discount);
            pricing.DiscountTotal = pricing.Lines.Sum(x => x.DiscountAmount);
        }
        pricing.Promotion = new PromotionQuote(code, true, freeDelivery ? "Free delivery applied." : "Coupon applied.",
            discount, freeDelivery);
        purchase.CouponId = coupon.Id;
        purchase.CouponCode = coupon.Code;
        purchase.ExceptionId = exceptionId;
        purchase.Discount = discount;
        purchase.FreeDelivery = freeDelivery;
        purchase.Introductory = coupon.FirstOrderOnly;
        purchase.HouseholdRestricted = coupon.RestrictHousehold;
        purchase.DeliveryPhoneFingerprint = deliveryPhoneFingerprint;
        return purchase;
    }

    private string? DeliveryPhoneFingerprint(int tenantId, string? phone) =>
        Fingerprint(tenantId, "delivery-phone", IndianMobile.DeliveryDigits(phone));

    private async Task<bool> DeliveryPhoneAlreadyUsedAsync(IQueryable<StorefrontPurchase> uses,
        int tenantId, string fingerprint, CancellationToken ct)
    {
        if (await uses.AnyAsync(x => x.DeliveryPhoneFingerprint == fingerprint, ct)) return true;

        // Historical reservations and redemptions use their accepted phone, never the current saved address.
        var historical = await (from entry in uses
                                join checkout in db.RazorpayCheckouts.AsNoTracking()
                                    on new { entry.TenantId, entry.CheckoutId } equals
                                       new { checkout.TenantId, CheckoutId = (Guid?)checkout.Id }
                                where entry.DeliveryPhoneFingerprint == null
                                select checkout).ToListAsync(ct);
        try
        {
            return historical.Any(checkout => DeliveryPhoneFingerprint(tenantId,
                db.DeliveryPhones.ReadCheckout(checkout).ShippingAddress?.Phone) == fingerprint);
        }
        catch (Exception ex) when (ex is CryptographicException or System.Text.Json.JsonException)
        {
            // The customer can still order at the normal price if an accepted snapshot cannot be read.
            return true;
        }
    }

    private async Task<bool> HasHistoricalMatchAsync(StorefrontPurchase purchase, bool compareHousehold, CancellationToken ct)
    {
        // Pre-migration snapshots carry an accepted address but no verified-contact fingerprints.
        // Deliberately retain that provenance and compare current verified contacts where available.
        var earlier = await (from entry in db.StorefrontPurchases.AsNoTracking()
                             join checkout in db.RazorpayCheckouts.AsNoTracking() on entry.CheckoutId equals checkout.Id
                             join user in db.Users.AsNoTracking() on new { entry.TenantId, Id = entry.UserId }
                                 equals new { user.TenantId, user.Id } into accounts
                             from account in accounts.DefaultIfEmpty()
                             where entry.TenantId == purchase.TenantId
                                && (entry.State == PurchaseState.Completed || entry.State == PurchaseState.Captured)
                                && (entry.EmailFingerprint == null || entry.MobileFingerprint == null
                                    || (compareHousehold && entry.HouseholdFingerprint == null))
                             select new { checkout.RequestJson,
                                 Email = entry.EmailFingerprint == null && account.EmailConfirmed && account.EmailVerifiedAtUtc != null
                                     ? account.NormalizedEmail : null,
                                 Mobile = entry.MobileFingerprint == null && account.PhoneNumberConfirmed && account.MobileVerifiedAtUtc != null
                                     ? account.PhoneNumber : null,
                                 CompareAddress = compareHousehold && entry.HouseholdFingerprint == null })
            .ToListAsync(ct);
        return earlier.Any(x =>
            purchase.EmailFingerprint == Fingerprint(purchase.TenantId, "email", x.Email)
            || purchase.MobileFingerprint == Fingerprint(purchase.TenantId, "mobile", x.Mobile)
            || (x.CompareAddress && purchase.HouseholdFingerprint == Fingerprint(purchase.TenantId, "household",
                NormalizeHousehold(System.Text.Json.JsonSerializer.Deserialize<MultiOrderRequest>(x.RequestJson)?.ShippingAddress))));
    }

    internal static decimal CouponDiscount(CouponTerms terms, IReadOnlyList<PricingLineResult> eligible)
    {
        var subtotal = eligible.Sum(x => Round(x.LineNet));
        var amount = terms.Kind == CouponKind.Percentage ? Round(subtotal * terms.Value / 100m) : terms.Value;
        return Math.Min(subtotal, Math.Min(amount, terms.Cap ?? amount));
    }

    public static void Allocate(IReadOnlyList<PricingLineResult> lines, decimal discount)
    {
        foreach (var (line, amount) in ProportionalShares(lines.OrderBy(x => x.ProductId), x => x.LineNet, discount))
        {
            line.DiscountAmount += amount;
            line.LineNet = Round(line.LineNet) - amount;
        }
    }

    // Largest remainder in paise. Callers supply the stable tie-break order.
    internal static IEnumerable<(T Line, decimal Amount)> ProportionalShares<T>(
        IEnumerable<T> ordered, Func<T, decimal> weight, decimal totalAmount)
    {
        var paise = new BigInteger(Round(totalAmount) * 100m);
        var weights = ordered.Select(line => (Line: line, Value: Round(weight(line)) * 100m)).ToList();
        var gross = new BigInteger(weights.Sum(x => x.Value));
        var shares = weights.Select((entry, index) =>
        {
            var whole = BigInteger.DivRem(paise * new BigInteger(entry.Value), gross, out var remainder);
            return new { entry.Line, Index = index, Whole = whole, Remainder = remainder };
        }).OrderByDescending(x => x.Remainder).ThenBy(x => x.Index).ToList();
        var remaining = paise - shares.Aggregate(BigInteger.Zero, (total, share) => total + share.Whole);
        foreach (var share in shares)
        {
            var extra = remaining > 0 ? 1 : 0;
            remaining -= extra;
            var amount = (decimal)(share.Whole + extra) / 100m;
            yield return (share.Line, amount);
        }
    }

    private string? Fingerprint(int tenantId, string purpose, string? value) =>
        identityKey == null || string.IsNullOrWhiteSpace(value) ? null : Convert.ToHexString(HMACSHA256.HashData(
            identityKey, Encoding.UTF8.GetBytes(FormattableString.Invariant($"freshmooz-promotion:v1:{tenantId}:{purpose}:{value}"))));

    public static string? NormalizeHousehold(AddressRequest? address)
    {
        if (address == null || string.IsNullOrWhiteSpace(address.Line1)
            || string.IsNullOrWhiteSpace(address.City) || string.IsNullOrWhiteSpace(address.State)
            || DeliveryPinSettings.Normalize(address.Pincode) is not { } pin) return null;
        var street = NormalizeText($"{address.Line1} {address.Line2}");
        if (Regex.IsMatch(street, @"\b(?:flat|apt|apartment|unit|house|door|plot)[0-9]")) return null;
        street = Regex.Replace(street, @"\b(?:flat|apt|apartment|unit)\s+(?:no\s+)?", "unit ");
        street = Regex.Replace(street, @"\b(?:house|door|plot)\s+(?:no\s+)?", "house ");
        const string housePattern = @"\bhouse\s+([a-z]*[0-9][a-z0-9/-]*)\b";
        const string unitPattern = @"\bunit\s+([a-z]*[0-9][a-z0-9/-]*)\b";
        if (Regex.IsMatch(street, @"\A(?:no\s+)?[a-z]*[0-9][a-z0-9/-]*\b")
            && !Regex.IsMatch(street, housePattern))
            street = "house " + Regex.Replace(street, @"\Ano\s+", "");
        var house = Regex.Matches(street, housePattern);
        var unit = Regex.Matches(street, unitPattern);
        if (house.Count > 1 || unit.Count > 1 || (street.Contains("unit ") && unit.Count != 1)) return null;
        if (house.Count == 0 && (unit.Count == 0
            || !Regex.IsMatch(street, @"\b(?:building|tower|block|apartments|residency|residences)\b"))) return null;
        var premise = house.Count == 1 ? house[0].Groups[1].Value : "";
        var flat = unit.Count == 1 ? unit[0].Groups[1].Value : "";
        var remainder = NormalizeText(Regex.Replace(Regex.Replace(street, housePattern, " "), unitPattern, " "));
        return $"{premise}|{flat}|{remainder}|{NormalizeText(address.City)}|{NormalizeText(address.State)}|{pin}";
    }

    private static string NormalizeText(string value) =>
        Regex.Replace(value.Normalize(NormalizationForm.FormKC).ToLower(CultureInfo.InvariantCulture)
            .Replace("–", "-").Replace("—", "-"), @"[^\p{L}\p{N}/-]+", " ").Trim();

    private static decimal Round(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);
}
