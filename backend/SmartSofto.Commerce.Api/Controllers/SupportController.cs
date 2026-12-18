using System.Threading.RateLimiting;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SmartSofto.Commerce.Api.Services;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Api.Controllers;

[ApiController]
[Route("api/support")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SupportController(SupportService support, ICurrentTenantService tenant, ICurrentUserService user,
    IOptions<SupportSettings> settings) : ControllerBase
{
    [HttpGet("contact")]
    [AllowAnonymous]
    public IActionResult Contact()
    {
        var s = settings.Value;
        return Ok(new { email = SupportSettings.Address(s.Email), s.Phone, s.WhatsApp, s.Hours,
            s.GrievanceName, s.GrievanceDesignation, grievanceEmail = SupportSettings.Address(s.GrievanceEmail), s.GrievancePhone });
    }

    [HttpPost("enquiries")]
    [AllowAnonymous]
    [EnableRateLimiting(SupportRateLimit.Name)]
    [RequestSizeLimit(32768)]
    public async Task<IActionResult> Enquiry(CreateSupport input, CancellationToken ct)
    {
        // Accept the honeypot response without writing data or revealing why.
        if (!string.IsNullOrWhiteSpace(input.Website)) return Accepted();
        var store = await support.GetStoreTenantAsync(ct);
        if (store == 0) return StatusCode(503);
        return await CreateAsync(store, null, input, ct);
    }

    [HttpPost("tickets")]
    [Authorize(Roles = "User")]
    [EnableRateLimiting(SupportRateLimit.Name)]
    [RequestSizeLimit(32768)]
    public async Task<IActionResult> Create(CreateSupport input, CancellationToken ct) =>
        await ResolveActorAsync(ct) is { } actor ? await CreateAsync(actor.Tenant, actor.UserId, input, ct) : NotFound();

    [HttpGet("tickets")]
    [Authorize(Roles = "User")]
    public async Task<IActionResult> Mine([FromQuery] int page, CancellationToken ct) =>
        await ResolveActorAsync(ct) is { } actor
            ? Ok(await support.ListAsync(actor.Tenant, actor.UserId, false, null, null, null, null, null, page, ct)) : NotFound();

    [HttpGet("tickets/{id:long}")]
    [Authorize(Roles = "User")]
    public Task<IActionResult> MyTicket(long id, CancellationToken ct) => DetailAsync(id, false, ct);

    [HttpPost("tickets/{id:long}/actions")]
    [Authorize(Roles = "User")]
    [EnableRateLimiting(SupportRateLimit.Name)]
    [RequestSizeLimit(32768)]
    public Task<IActionResult> MyAction(long id, ChangeSupport input, CancellationToken ct) => ChangeAsync(id, input, false, ct);

    [HttpGet("admin/tickets")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Queue([FromQuery] SupportStatus? status, [FromQuery] SupportCategory? category,
        [FromQuery] string? search, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] int page, CancellationToken ct)
    {
        if (await ResolveActorAsync(ct) is not { } actor) return NotFound();
        if (search?.Length > 96 || from > to || to == DateOnly.MaxValue
            || status.HasValue && !Enum.IsDefined(status.Value) || category.HasValue && !Enum.IsDefined(category.Value))
            return BadRequest("Check the selected filters.");
        return Ok(await support.ListAsync(actor.Tenant, actor.UserId, true, status, category, search,
            from?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), to?.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), page, ct));
    }

    [HttpGet("admin/tickets/{id:long}")]
    [Authorize(Roles = "Admin")]
    public Task<IActionResult> StaffTicket(long id, CancellationToken ct) => DetailAsync(id, true, ct);

    [HttpGet("admin/staff")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Staff(CancellationToken ct) =>
        await ResolveActorAsync(ct) is { } actor ? Ok(await support.StaffAsync(actor.Tenant, ct)) : NotFound();

    [HttpPost("admin/tickets/{id:long}/actions")]
    [Authorize(Roles = "Admin")]
    [RequestSizeLimit(32768)]
    public Task<IActionResult> StaffAction(long id, ChangeSupport input, CancellationToken ct) => ChangeAsync(id, input, true, ct);

    private async Task<(int Tenant, string UserId)?> ResolveActorAsync(CancellationToken ct)
    {
        if (tenant.TenantId is not int tenantId || tenantId <= 0 || user.UserId is not string userId
            || tenantId != await support.GetStoreTenantAsync(ct) || !await support.IsActiveAsync(tenantId, userId, ct)) return null;
        return (tenantId, userId);
    }

    private async Task<IActionResult> CreateAsync(int tenantId, string? userId, CreateSupport input, CancellationToken ct)
    {
        try
        {
            var id = await support.CreateAsync(tenantId, userId, input, ct);
            return id.HasValue ? Ok(new { id, reference = $"FM-SUP-{id:D6}" }) : NotFound();
        }
        catch (ArgumentException ex) { return BadRequest(ex.Message); }
        catch (SupportConflictException ex) { return Conflict(ex.Message); }
    }

    private async Task<IActionResult> DetailAsync(long id, bool staff, CancellationToken ct)
    {
        if (await ResolveActorAsync(ct) is not { } actor) return NotFound();
        var result = await support.GetAsync(actor.Tenant, id, actor.UserId, staff, ct);
        return result == null ? NotFound() : Ok(result);
    }

    private async Task<IActionResult> ChangeAsync(long id, ChangeSupport input, bool staff, CancellationToken ct)
    {
        if (await ResolveActorAsync(ct) is not { } actor) return NotFound();
        try { return await support.ChangeAsync(actor.Tenant, id, actor.UserId, staff, input, ct) ? NoContent() : NotFound(); }
        catch (ArgumentException ex) { return BadRequest(ex.Message); }
        catch (SupportConflictException ex) { return Conflict(ex.Message); }
        catch (DbUpdateConcurrencyException) { return Conflict("This request changed. Refresh it and try again."); }
    }
}

public sealed class SupportRateLimit : IRateLimiterPolicy<string>
{
    public const string Name = "support-submission";
    public RateLimitPartition<string> GetPartition(HttpContext context)
    {
        var ip = context.Connection.RemoteIpAddress;
        if (ip?.IsIPv4MappedToIPv6 == true) ip = ip.MapToIPv4();
        var actor = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var key = context.User.Identity?.IsAuthenticated == true && actor != null ? "user:" + actor : "ip:" + ip;
        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new()
        {
            PermitLimit = 8, Window = TimeSpan.FromMinutes(5), QueueLimit = 0
        });
    }

    public Func<OnRejectedContext, CancellationToken, ValueTask> OnRejected => (context, _) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return ValueTask.CompletedTask;
    };
}
