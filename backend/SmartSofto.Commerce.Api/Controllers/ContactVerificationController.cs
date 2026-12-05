using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SmartSofto.Commerce.Api.Services;
using SmartSofto.Commerce.Application.Interfaces;

namespace SmartSofto.Commerce.Api.Controllers;

[ApiController]
[Authorize(Roles = "User")]
[Route("api/customer/contact-verification")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ContactVerificationController(
    CustomerContactVerification verification, ICurrentTenantService tenant, ICurrentUserService user) : ControllerBase
{
    public sealed record IssueRequest(string Channel, string? Destination, string? Password);
    public sealed record ConfirmRequest(Guid ChallengeId, string? Code);

    [HttpGet]
    public Task<IActionResult> Get(CancellationToken ct) =>
        ExecuteAsync((tenantId, userId) => verification.GetStatusAsync(tenantId, userId, ct));

    [HttpPost("request")]
    [RequestSizeLimit(4096)]
    [EnableRateLimiting(ContactVerificationRateLimits.Policy)]
    public Task<IActionResult> Issue(IssueRequest request, CancellationToken ct) =>
        ExecuteAsync((tenantId, userId) => verification.IssueAsync(tenantId, userId,
            request.Channel, request.Destination, request.Password, ct));

    [HttpPost("confirm")]
    [RequestSizeLimit(4096)]
    [EnableRateLimiting(ContactVerificationRateLimits.Policy)]
    public Task<IActionResult> Confirm(ConfirmRequest request, CancellationToken ct) =>
        ExecuteAsync((tenantId, userId) => verification.ConfirmAsync(tenantId, userId, request.ChallengeId, request.Code, ct));

    private async Task<IActionResult> ExecuteAsync<T>(Func<int, string, Task<T>> action)
    {
        if (tenant.TenantId is not int tenantId || user.UserId is not { Length: > 0 } userId)
            return Unauthorized();
        try { return Ok(await action(tenantId, userId)); }
        catch (ContactVerificationException ex) { return StatusCode(ex.StatusCode, new { message = ex.Message }); }
        catch (Exception ex) when (ContactVerificationException.IsWriteConflict(ex))
        {
            return Conflict(new { message = "The verification changed or the contact is unavailable. Try again." });
        }
    }
}
