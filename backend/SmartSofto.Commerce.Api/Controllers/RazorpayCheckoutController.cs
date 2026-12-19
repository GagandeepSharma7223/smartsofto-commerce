using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Infrastructure.Services;
using Npgsql;

namespace SmartSofto.Commerce.Api.Controllers;

[ApiController]
[Authorize]
[RequestSizeLimit(65536)]
[Route("api/checkout/razorpay")]
public sealed class RazorpayCheckoutController(
    RazorpayCheckoutService checkout, ICurrentTenantService tenant, ICurrentUserService user) : ControllerBase
{
    [Authorize(Roles = "User")]
    [HttpPost("orders")]
    public Task<IActionResult> Start(
        RazorpayCheckoutService.StartRequest request, [FromHeader(Name = "Idempotency-Key")] string? key,
        CancellationToken ct) => ExecuteAsync(async () =>
    {
        if (tenant.TenantId is not int tenantId || user.UserId is not { Length: > 0 } userId) return Unauthorized();
        return Ok(await checkout.StartAsync(tenantId, userId, key ?? string.Empty, request, ct));
    });

    [HttpPost("orders/{checkoutId:guid}/verify")]
    public Task<IActionResult> Verify(
        Guid checkoutId, RazorpayCheckoutService.VerifyRequest request, CancellationToken ct) => ExecuteAsync(async () =>
    {
        if (tenant.TenantId is not int tenantId || user.UserId is not { Length: > 0 } userId) return Unauthorized();
        var result = await checkout.VerifyAsync(tenantId, userId, checkoutId, request, ct);
        return result == null ? NotFound() : Ok(result);
    });

    [Authorize(Roles = "User")]
    [HttpGet("recovery")]
    public async Task<IActionResult> Mine(CancellationToken ct)
    {
        if (tenant.TenantId is not int t || user.UserId is not { Length: > 0 } actor) return Unauthorized();
        return Ok(await checkout.ListRecoveryAsync(t, actor, false, null, 0, ct));
    }

    [Authorize(Roles = "Admin")]
    [HttpGet("/api/admin/payment-exceptions")]
    public async Task<IActionResult> Exceptions(bool resolved, string? search, int offset, CancellationToken ct)
    {
        if (tenant.TenantId is not int t) return Unauthorized();
        return Ok(await checkout.ListRecoveryAsync(t, null, resolved, search, offset, ct));
    }

    [Authorize(Roles = "User")]
    [HttpPost("recovery/{id:guid}/{operation}")]
    public Task<IActionResult> Recover(Guid id, string operation, CancellationToken ct) => Recover(id, operation, false, ct);

    [Authorize(Roles = "Admin")]
    [HttpPost("/api/admin/payment-exceptions/{id:guid}/{operation}")]
    public Task<IActionResult> Resolve(Guid id, string operation, CancellationToken ct) => Recover(id, operation, true, ct);

    private Task<IActionResult> Recover(Guid id, string operation, bool staff, CancellationToken ct) => ExecuteAsync(async () =>
    {
        if (tenant.TenantId is not int t || user.UserId is not { Length: > 0 } actor) return Unauthorized();
        var result = await checkout.RecoverAsync(t, actor, staff, id, operation, ct);
        return result == null ? NotFound() : Ok(result);
    });

    [AllowAnonymous]
    [HttpPost("webhook")]
    [RequestSizeLimit(64 * 1024)]
    public Task<IActionResult> Webhook(CancellationToken ct) => ExecuteAsync(async () =>
    {
        using var body = new MemoryStream();
        await Request.Body.CopyToAsync(body, ct);
        await checkout.HandleWebhookAsync(body.ToArray(), Request.Headers["X-Razorpay-Signature"].ToString(), ct);
        return NoContent();
    });

    private async Task<IActionResult> ExecuteAsync(Func<Task<IActionResult>> operation)
    {
        if (!checkout.IsConfigured) return StatusCode(503, "Razorpay Test Mode is not configured.");
        try
        {
            return await operation();
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
        catch (Exception ex) when (IsConcurrentCheckout(ex))
        {
            return Conflict("Checkout is being processed. Retry the same checkout.");
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
        catch (JsonException)
        {
            return BadRequest("Invalid Razorpay message.");
        }
        catch (KeyNotFoundException)
        {
            return BadRequest("Invalid Razorpay webhook payload.");
        }
        catch (HttpRequestException)
        {
            return StatusCode(502, "Razorpay could not be reached or returned an unexpected response. Retry the same checkout.");
        }
        catch (OperationCanceledException) when (!HttpContext.RequestAborted.IsCancellationRequested)
        {
            return StatusCode(504, "Razorpay timed out. Retry the same checkout.");
        }
    }

    private static bool IsConcurrentCheckout(Exception exception) => exception is DbUpdateConcurrencyException
        || (exception as PostgresException ?? exception.InnerException as PostgresException)?.SqlState
            is PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.UniqueViolation;
}
