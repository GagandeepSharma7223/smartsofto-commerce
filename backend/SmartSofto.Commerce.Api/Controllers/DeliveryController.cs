using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Api.Services;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Api.Controllers;

[ApiController]
public sealed class DeliveryController(ApplicationDbContext context, ICurrentTenantService tenant) : ControllerBase
{
    public sealed record PinSettingsRequest(string[] PinCodes);
    public sealed record ZoneSettings(int? Id, string Name, bool IsActive, decimal MinimumOrder,
        decimal DeliveryCharge, decimal? FreeDeliveryThreshold, string[] PinCodes,
        string? GstTreatment = null, decimal? ServiceGstRate = null, string? SacCode = null, PriorityDeliverySettings? Priority = null);
    public sealed record ZoneSettingsRequest(Guid? Version, ZoneSettings[] Zones);

    [HttpGet("/api/delivery/serviceability")]
    [AllowAnonymous]
    [EnableRateLimiting(DeliveryPinRateLimitPolicy.Name)]
    public async Task<IActionResult> Check([FromQuery] string? pin, CancellationToken ct, [FromQuery] bool details = false)
    {
        Response.Headers.CacheControl = "no-store";
        if (pin is null or { Length: > 32 } || DeliveryPinSettings.Normalize(pin) is not { } normalized)
            return BadRequest(new { serviceable = false });
        if (User.Identity?.IsAuthenticated == true && !tenant.HasTenant) return Unauthorized();

        var tenantId = tenant.GetTenantIdOrDefault(1);
        var zone = await DeliveryPinSettings.FindZoneAsync(context, tenantId, normalized, ct);
        if (!details || zone is null) return Ok(new { serviceable = zone is not null });
        // Never expose the internal zone name, tax settings or other PINs.
        var feeAvailable = zone.DeliveryCharge == 0 ||
            DeliveryPinSettings.ValidTreatment(zone.GstTreatment, zone.ServiceGstRate, zone.SacCode);
        return Ok(new
        {
            serviceable = true,
            zone.MinimumOrder,
            deliveryCharge = feeAvailable ? (decimal?)zone.DeliveryCharge : null,
            zone.FreeDeliveryThreshold,
            flexibleDelivery = DeliveryPinSettings.FlexibleOption
        });
    }

    [HttpGet("/api/admin/delivery/zones")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> GetZones(CancellationToken ct)
    {
        if (tenant.TenantId is not int tenantId) return Unauthorized();
        var current = await context.Tenants.AsNoTracking().SingleOrDefaultAsync(x => x.Id == tenantId, ct);
        if (current is null) return NotFound();
        var zones = await context.DeliveryZones.AsNoTracking().Include(x => x.Pins)
            .Where(x => x.TenantId == tenantId).OrderBy(x => x.Id).ToListAsync(ct);
        return Ok(SettingsResponse(current, zones));
    }

    [HttpPut("/api/admin/delivery/zones")]
    [Authorize(Roles = "Admin")]
    [RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> UpdateZones(ZoneSettingsRequest request, CancellationToken ct)
    {
        if (tenant.TenantId is not int tenantId) return Unauthorized();
        var current = await context.Tenants.SingleOrDefaultAsync(x => x.Id == tenantId, ct);
        if (current is null) return NotFound();
        if (request.Version != current.DeliveryZonesVersion)
            return Conflict("Delivery settings changed. Reload before saving.");
        var zones = await context.DeliveryZones.Include(x => x.Pins)
            .Where(x => x.TenantId == tenantId).ToListAsync(ct);
        return await SaveZones(current, zones, request.Zones, ct);
    }

    // Retain the previous admin contract for a single free default zone during rollout.
    [HttpGet("/api/admin/delivery/pins")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        if (tenant.TenantId is not int tenantId) return Unauthorized();
        if (!await context.Tenants.AnyAsync(x => x.Id == tenantId, ct)) return NotFound();
        var pins = await context.DeliveryZonePins.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.Zone.IsActive).OrderBy(x => x.PinCode)
            .Select(x => x.PinCode).ToListAsync(ct);
        return Ok(new { pinCodes = pins });
    }

    [HttpPut("/api/admin/delivery/pins")]
    [Authorize(Roles = "Admin")]
    [RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> Update(PinSettingsRequest request, CancellationToken ct)
    {
        if (tenant.TenantId is not int tenantId) return Unauthorized();
        var current = await context.Tenants.SingleOrDefaultAsync(x => x.Id == tenantId, ct);
        if (current is null) return NotFound();
        var zones = await context.DeliveryZones.Include(x => x.Pins)
            .Where(x => x.TenantId == tenantId).ToListAsync(ct);
        if (zones.Count > 1 || zones.Any(zone => zone.Name != DeliveryPinSettings.DefaultZoneName ||
            !zone.IsActive || zone.MinimumOrder != 0 || zone.DeliveryCharge != 0 || zone.FreeDeliveryThreshold.HasValue))
            return Conflict("Use the Delivery Zones settings to update this tenant.");
        var saved = await SaveZones(current, zones,
            [new(zones.FirstOrDefault()?.Id, DeliveryPinSettings.DefaultZoneName, true, 0, 0, null, request.PinCodes)], ct);
        return saved is OkObjectResult ? await Get(ct) : saved;
    }

    private async Task<IActionResult> SaveZones(Tenant current, List<DeliveryZone> existing, ZoneSettings[]? input, CancellationToken ct)
    {
        if (input is null || input.Any(zone => zone is null))
            return BadRequest("Supply the delivery zones.");
        var existingById = existing.ToDictionary(zone => zone.Id);
        var submittedIds = input.Where(zone => zone.Id.HasValue).Select(zone => zone.Id!.Value);
        if (!submittedIds.Order().SequenceEqual(existingById.Keys.Order()))
            return BadRequest("Include each existing zone once. Deactivate a zone to stop delivery.");

        var assignedPins = new HashSet<string>(StringComparer.Ordinal);
        var normalized = new List<(ZoneSettings Settings, string[] Pins)>();
        foreach (var zone in input)
        {
            if (string.IsNullOrWhiteSpace(zone.Name) || zone.Name.Trim().Length > 100)
                return BadRequest("Enter a zone name of up to 100 characters.");
            if (!ValidAmount(zone.MinimumOrder) || !ValidAmount(zone.DeliveryCharge) ||
                (zone.FreeDeliveryThreshold is decimal threshold && !ValidAmount(threshold)))
                return BadRequest("Enter non-negative delivery amounts with at most two decimal places.");
            if (zone.GstTreatment is null or "Disabled")
            {
                if (zone.ServiceGstRate != null || zone.SacCode != null)
                    return BadRequest("Select separate service GST before entering a rate or SAC.");
            }
            else if (!DeliveryPinSettings.ValidTreatment(zone.GstTreatment, zone.ServiceGstRate, zone.SacCode))
                return BadRequest("Choose allocation or enter a service GST percentage and six-digit SAC.");
            if (zone.Priority is { } priority && (priority.Window?.Trim().Length > 80 ||
                priority.MaximumMinutes is <= 0 || priority.MinimumMinutes is < 0 ||
                (priority.MinimumMinutes.HasValue && (!priority.MaximumMinutes.HasValue || priority.MinimumMinutes > priority.MaximumMinutes)) ||
                (priority.MaximumMinutes.HasValue && !string.IsNullOrWhiteSpace(priority.Window)) ||
                !ValidAmount(priority.Below199) || !ValidAmount(priority.Below399) || !ValidAmount(priority.Below599) ||
                priority.Below199 < priority.Below399 || priority.Below399 < priority.Below599))
                return BadRequest("Check the Priority delivery time range and enter non-increasing fees.");
            if (zone.PinCodes is null) return BadRequest("Supply a PIN list for each zone.");
            var pins = zone.PinCodes.Select(DeliveryPinSettings.Normalize).Distinct(StringComparer.Ordinal).ToArray();
            if (pins.Any(pin => pin is null)) return BadRequest("Enter only six-digit delivery PIN codes.");
            foreach (var pin in pins)
                if (!assignedPins.Add(pin!)) return BadRequest($"PIN code {pin} is assigned to more than one zone.");
            normalized.Add((zone, pins.Select(pin => pin!).ToArray()));
        }

        var existingPins = existing.SelectMany(zone => zone.Pins).ToDictionary(pin => pin.PinCode);
        context.DeliveryZonePins.RemoveRange(existingPins.Values.Where(pin => !assignedPins.Contains(pin.PinCode)));
        foreach (var (settings, pins) in normalized)
        {
            var zone = settings.Id is int id ? existingById[id] : new DeliveryZone { TenantId = current.Id };
            if (settings.Id is null)
            {
                context.DeliveryZones.Add(zone);
                existing.Add(zone);
            }
            zone.Name = settings.Name.Trim();
            zone.IsActive = settings.IsActive;
            zone.MinimumOrder = settings.MinimumOrder;
            zone.DeliveryCharge = settings.DeliveryCharge;
            zone.FreeDeliveryThreshold = settings.FreeDeliveryThreshold;
            // Older admin clients omit the tax fields. Preserve an existing selection.
            if (settings.GstTreatment != null)
            {
                zone.GstTreatment = settings.GstTreatment == "Disabled" ? null : settings.GstTreatment;
                zone.ServiceGstRate = settings.ServiceGstRate;
                zone.SacCode = settings.SacCode;
            }
            // Older clients omit Priority. A blank window keeps it unavailable.
            if (settings.Priority is { } priority)
                zone.PriorityDeliveryJson = System.Text.Json.JsonSerializer.Serialize(priority with { Window = priority.Window?.Trim() });
            foreach (var pinCode in pins)
            {
                if (existingPins.TryGetValue(pinCode, out var pin)) pin.Zone = zone;
                else zone.Pins.Add(new DeliveryZonePin { TenantId = current.Id, PinCode = pinCode });
            }
        }

        current.DeliveryZonesVersion = Guid.NewGuid();
        try { await context.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict("Delivery settings changed. Reload before saving."); }
        var persisted = await context.DeliveryZones.AsNoTracking().Include(zone => zone.Pins)
            .Where(zone => zone.TenantId == current.Id).ToListAsync(ct);
        return Ok(SettingsResponse(current, persisted));
    }

    private static bool ValidAmount(decimal amount) =>
        amount >= 0 && amount <= 9999999999999999.99m && decimal.Round(amount, 2) == amount;

    private static object SettingsResponse(Tenant tenant, IEnumerable<DeliveryZone> zones) => new
    {
        version = tenant.DeliveryZonesVersion,
        zones = zones.OrderBy(zone => zone.Id).Select(zone => new ZoneSettings(zone.Id, zone.Name, zone.IsActive,
            zone.MinimumOrder, zone.DeliveryCharge, zone.FreeDeliveryThreshold,
            zone.Pins.Select(pin => pin.PinCode).Order(StringComparer.Ordinal).ToArray(),
            zone.GstTreatment ?? "Disabled", zone.ServiceGstRate, zone.SacCode, DeliveryPinSettings.ReadPriority(zone))).ToArray()
    };
}
