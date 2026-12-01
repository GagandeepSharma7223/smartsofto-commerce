using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Api.Controllers;

[ApiController]
public sealed class DeliveryController(ApplicationDbContext context, ICurrentTenantService tenant) : ControllerBase
{
    public sealed record PinSettingsRequest(string[] PinCodes);

    [HttpGet("/api/delivery/serviceability")]
    [Authorize]
    public async Task<IActionResult> Check([FromQuery] string pin, CancellationToken ct)
    {
        if (tenant.TenantId is not int tenantId) return Unauthorized();
        Response.Headers.CacheControl = "no-store";
        return Ok(new { serviceable = await DeliveryPinSettings.IsServiceableAsync(context, tenantId, pin, ct) });
    }

    [HttpGet("/api/admin/delivery/pins")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        if (tenant.TenantId is not int tenantId) return Unauthorized();
        var current = await context.Tenants.AsNoTracking().SingleOrDefaultAsync(x => x.Id == tenantId, ct);
        if (current is null) return NotFound();
        return Ok(new { pinCodes = DeliveryPinSettings.ReadPinCodes(current.SettingsJson) });
    }

    [HttpPut("/api/admin/delivery/pins")]
    [Authorize(Roles = "Admin")]
    [RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> Update(PinSettingsRequest request, CancellationToken ct)
    {
        if (tenant.TenantId is not int tenantId) return Unauthorized();
        var current = await context.Tenants.SingleOrDefaultAsync(x => x.Id == tenantId, ct);
        if (current is null) return NotFound();
        string settings;
        try
        {
            settings = DeliveryPinSettings.ReplacePinCodes(current.SettingsJson, request.PinCodes);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
        current.SettingsJson = settings;
        await context.SaveChangesAsync(ct);
        return Ok(new { pinCodes = DeliveryPinSettings.ReadPinCodes(settings) });
    }
}
