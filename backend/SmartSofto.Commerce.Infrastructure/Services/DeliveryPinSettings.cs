using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Infrastructure.Services;

public static class DeliveryPinSettings
{
    public const string UnavailableMessage = "Delivery is unavailable for this PIN code.";
    public const string DefaultZoneName = "Default delivery";

    // V1 has one jurisdiction. Active zone PINs are the tenant's Gurugram allowlist.
    internal static bool IsHaryana(string? value) =>
        value?.Trim().ToUpperInvariant() is "06" or "HR" or "IN-HR" or "HARYANA";

    internal static void ValidateRetailArea(AddressRequest address)
    {
        if (!IsHaryana(address.State) || address.City?.Trim().ToUpperInvariant() is not ("GURUGRAM" or "GURGAON")
            || (!string.IsNullOrWhiteSpace(address.Country) && address.Country.Trim().ToUpperInvariant() is not ("IN" or "INDIA")))
            throw new InvalidOperationException("Delivery is available only in Gurugram, Haryana, India at supported PIN codes.");
        if (string.IsNullOrWhiteSpace(address.Line1))
            throw new InvalidOperationException("Enter the delivery street address.");
        address.State = "Haryana";
        address.City = "Gurugram";
        address.Country = "India";
        address.Pincode = Normalize(address.Pincode) ?? throw new InvalidOperationException("Enter a six-digit delivery PIN code.");
    }

    public static string? Normalize(string? value)
    {
        if (value is null) return null;
        var pin = string.Concat(value.Where(c => !char.IsWhiteSpace(c) && c != '-'));
        return pin.Length == 6 && pin.All(c => c is >= '0' and <= '9') ? pin : null;
    }

    public static async Task<bool> IsServiceableAsync(
        ApplicationDbContext context, int tenantId, string? postalCode, CancellationToken cancellationToken = default)
    {
        var pin = Normalize(postalCode);
        return pin is not null && await FindZoneAsync(context, tenantId, pin, cancellationToken) is not null;
    }

    public static Task<DeliveryZone?> FindZoneAsync(ApplicationDbContext context, int tenantId, string pin, CancellationToken ct) =>
        context.DeliveryZonePins.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.PinCode == pin && x.Zone.IsActive
                && context.Tenants.Any(tenant => tenant.Id == tenantId && tenant.IsActive))
            .Select(x => x.Zone).SingleOrDefaultAsync(ct);

    internal static async Task ApplyToQuoteAsync(ApplicationDbContext context, int tenantId, string? postalCode,
        OrderPricingResult pricing, CancellationToken ct = default, string? method = null)
    {
        ValidateMethod(method);
        // LineNet already includes product and allocated coupon discounts. Delivery and its tax are added below.
        Merchandise(pricing);
        if (string.IsNullOrWhiteSpace(postalCode)) return;

        var pin = Normalize(postalCode) ?? throw new InvalidOperationException("Enter a six-digit delivery PIN code.");
        var zone = await FindZoneAsync(context, tenantId, pin, ct);
        if (zone is null)
        {
            pricing.Delivery = new DeliveryQuote(pin, null, null, 0, 0, null, null, null);
            return;
        }

        pricing.AcceptedZone = new DeliveryZone { Id = zone.Id, Name = zone.Name, MinimumOrder = zone.MinimumOrder,
            FreeDeliveryThreshold = zone.FreeDeliveryThreshold, DeliveryCharge = zone.DeliveryCharge,
            PriorityDeliveryJson = zone.PriorityDeliveryJson,
            GstTreatment = zone.GstTreatment, ServiceGstRate = zone.ServiceGstRate, SacCode = zone.SacCode };
        ApplyZone(pricing, pin, zone, method);
    }

    private static void Merchandise(OrderPricingResult pricing)
    {
        pricing.Subtotal = pricing.Lines.Sum(line => decimal.Round(line.LineNet, 2, MidpointRounding.AwayFromZero));
        pricing.Total = pricing.Subtotal;
    }

    internal static void ApplyZone(OrderPricingResult pricing, string pin, DeliveryZone zone,
        string? method = null, DeliveryQuote? retainedDelivery = null)
    {
        Merchandise(pricing);
        var minimumShortfall = Math.Max(0, zone.MinimumOrder - pricing.Subtotal);
        decimal? freeRemaining = zone.FreeDeliveryThreshold is decimal threshold
            ? Math.Max(0, threshold - pricing.Subtotal) : null;
        var configured = ValidTreatment(zone.GstTreatment, zone.ServiceGstRate, zone.SacCode);
        var waived = pricing.Promotion is { Applied: true, FreeDelivery: true };
        decimal? charge = zone.DeliveryCharge == 0 || freeRemaining == 0 || waived ? 0m
            : configured && (zone.GstTreatment == "Separate" || pricing.Subtotal > 0) ? zone.DeliveryCharge : null;
        if (waived) freeRemaining = null;
        List<DeliveryOption>? options = null;
        string? window = null;
        if (retainedDelivery != null)
        {
            charge = retainedDelivery.DeliveryCharge;
            window = retainedDelivery.Window;
        }
        else if (method != null)
        {
            var priority = PriorityQuote(zone, pricing.Subtotal, configured, waived);
            var flexible = FlexibleOption;
            options = [flexible, priority];
            var selected = method == "Flexible" ? flexible : priority;
            charge = selected.Charge;
            window = selected.Window;
            freeRemaining = null;
        }
        pricing.Delivery = new DeliveryQuote(pin, zone.Id, zone.Name, zone.MinimumOrder, minimumShortfall,
            charge, method == null ? zone.FreeDeliveryThreshold : null, freeRemaining)
        {
            Method = method,
            Window = window,
            Options = options,
            GstTreatment = charge > 0 ? zone.GstTreatment : null,
            TaxLines = charge > 0 ? TaxLines(zone, pricing.Lines, charge.Value) : []
        };
        if (charge.HasValue) pricing.Total += charge.Value;
    }

    private static void ValidateMethod(string? method)
    {
        if (method is not (null or "Flexible" or "Priority"))
            throw new InvalidOperationException("Select Flexible or Priority delivery.");
    }

    public static DeliveryOption FlexibleOption { get; } = new("Flexible", "Within 24 hours", 0);

    internal static decimal? UnwaivedFee(DeliveryZone zone, decimal subtotal, string? method)
    {
        ValidateMethod(method);
        var configured = ValidTreatment(zone.GstTreatment, zone.ServiceGstRate, zone.SacCode);
        return method switch
        {
            "Flexible" => 0,
            "Priority" => PriorityQuote(zone, subtotal, configured, false).Charge,
            _ when zone.DeliveryCharge == 0 || subtotal >= zone.FreeDeliveryThreshold => 0,
            _ => zone.DeliveryCharge
        };
    }

    private static DeliveryOption PriorityQuote(DeliveryZone zone, decimal subtotal, bool taxConfigured, bool waived)
    {
        var settings = ReadPriority(zone);
        if (settings?.DisplayWindow is not { } window) return new("Priority", null, null);
        (decimal Threshold, decimal Fee)[] tiers = [(0, settings.Below199), (199, settings.Below399),
            (399, settings.Below599), (599, 0)];
        var fee = tiers.Last(tier => subtotal >= tier.Threshold).Fee;
        if (waived || fee == 0) return new("Priority", window, 0);
        if (!taxConfigured || (zone.GstTreatment == "Proportional" && subtotal == 0))
            return new("Priority", window, null);
        var next = tiers.First(tier => tier.Threshold > subtotal && tier.Fee < fee);
        return new("Priority", window, fee, next.Threshold, next.Fee);
    }

    public static PriorityDeliverySettings? ReadPriority(DeliveryZone zone) => zone.PriorityDeliveryJson is { } json
        ? System.Text.Json.JsonSerializer.Deserialize<PriorityDeliverySettings>(json) : null;

    public static bool ValidTreatment(string? treatment, decimal? rate, string? sac) => treatment switch
    {
        "Proportional" => rate == null && sac == null,
        "Separate" => rate is >= 0 and <= 100 && decimal.Round(rate.Value, 2) == rate
            && sac is { Length: 6 } && sac.StartsWith("99", StringComparison.Ordinal) && sac.All(char.IsAsciiDigit),
        _ => false
    };

    private static List<DeliveryTaxLine> TaxLines(DeliveryZone zone, List<PricingLineResult> lines, decimal charge)
    {
        static DeliveryTaxLine Line(decimal amount, decimal rate, string? sac) =>
            new(amount, rate, sac, OrderService.TaxableAmountFromInclusivePrice(amount, rate), 0, 0, 0);

        if (zone.GstTreatment == "Separate")
            return [Line(charge, zone.ServiceGstRate!.Value, zone.SacCode)];

        var rates = lines.GroupBy(line => line.GstRate).OrderBy(group => group.Key);
        return StorefrontPromotions.ProportionalShares(rates,
                group => group.Sum(line => decimal.Round(line.LineNet, 2, MidpointRounding.AwayFromZero)), charge)
            .Where(share => share.Amount > 0)
            .Select(share => Line(share.Amount, share.Line.Key, null)).ToList();
    }

    internal static DeliveryQuote? FromOrder(Order order) => ReadOrderQuote(order.DeliveryPricingJson);

    internal static string? OrderDeliveryMethod(string? json) => ReadOrderQuote(json) is { } delivery
        ? delivery.Method ?? "Delivery" : null;

    private static DeliveryQuote? ReadOrderQuote(string? json) => string.IsNullOrWhiteSpace(json)
        ? null : System.Text.Json.JsonSerializer.Deserialize<DeliveryQuote>(json);

    internal static void EnsureCheckoutAllowed(DeliveryQuote? delivery)
    {
        if (delivery is not { Serviceable: true })
            throw new InvalidOperationException(UnavailableMessage);
        if (delivery.MinimumOrderShortfall > 0)
            throw new InvalidOperationException($"Add ₹{delivery.MinimumOrderShortfall:0.00} to meet the minimum order for this delivery zone.");
        if (delivery.PaidDeliveryDisabled)
            throw new InvalidOperationException("Paid delivery is currently unavailable for this PIN code.");
    }

    internal static async Task EnsureServiceableAsync(ApplicationDbContext context, int tenantId, string? postalCode)
    {
        if (!await IsServiceableAsync(context, tenantId, postalCode))
            throw new InvalidOperationException(UnavailableMessage);
    }
}
