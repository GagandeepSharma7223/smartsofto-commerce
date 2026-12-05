using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Infrastructure.Services;

public static class DeliveryPinSettings
{
    public const string UnavailableMessage = "Delivery is unavailable for this PIN code.";
    public const string DefaultZoneName = "Default delivery";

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

    internal static Task<DeliveryZone?> FindZoneAsync(ApplicationDbContext context, int tenantId, string pin, CancellationToken ct) =>
        context.DeliveryZonePins.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.PinCode == pin && x.Zone.IsActive
                && context.Tenants.Any(tenant => tenant.Id == tenantId && tenant.IsActive))
            .Select(x => x.Zone).SingleOrDefaultAsync(ct);

    internal static async Task ApplyToQuoteAsync(ApplicationDbContext context, int tenantId, string? postalCode,
        OrderPricingResult pricing, CancellationToken ct = default)
    {
        pricing.Subtotal = pricing.Lines.Sum(line => decimal.Round(line.LineNet, 2, MidpointRounding.AwayFromZero));
        pricing.Total = pricing.Subtotal;
        if (string.IsNullOrWhiteSpace(postalCode)) return;

        var pin = Normalize(postalCode) ?? throw new InvalidOperationException("Enter a six-digit delivery PIN code.");
        var zone = await FindZoneAsync(context, tenantId, pin, ct);
        if (zone is null)
        {
            pricing.Delivery = new DeliveryQuote(pin, null, null, 0, 0, null, null, null);
            return;
        }

        var minimumShortfall = Math.Max(0, zone.MinimumOrder - pricing.Subtotal);
        decimal? freeRemaining = zone.FreeDeliveryThreshold is decimal threshold
            ? Math.Max(0, threshold - pricing.Subtotal) : null;
        // Positive charges are unavailable until their GST treatment is implemented.
        var waived = pricing.Promotion is { Applied: true, FreeDelivery: true };
        var charge = zone.DeliveryCharge == 0 || freeRemaining == 0 || waived ? 0m : (decimal?)null;
        if (waived) freeRemaining = null;
        pricing.Delivery = new DeliveryQuote(pin, zone.Id, zone.Name, zone.MinimumOrder, minimumShortfall,
            charge, zone.FreeDeliveryThreshold, freeRemaining);
        if (charge.HasValue) pricing.Total += charge.Value;
    }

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
