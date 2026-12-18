using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartSofto.Commerce.Api.Services;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Identity;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Api.Controllers;

[ApiController]
[Route("api/auth/customer")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(16384)]
public sealed class StorefrontAuthController(
    ApplicationDbContext db, IConfiguration configuration, UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn, JwtService jwt, PasswordRecovery recovery,
    CustomerContactVerification verification, ILogger<StorefrontAuthController> logger) : ControllerBase
{
    public sealed record Credentials([Required, EmailAddress, StringLength(256)] string Email,
        [Required] string Password, string? FirstName = null, string? LastName = null, string? ConfirmPassword = null);
    public sealed record ResetLink(string? Email, string? Token);
    public sealed class RegistrationResponse : LoginResponse
    {
        public bool VerificationEmailSent { get; init; }
    }

    [HttpPost("login")]
    [EnableRateLimiting(LegacyLoginRateLimitPolicy.Name)]
    public async Task<ActionResult<LoginResponse>> Login(Credentials request, CancellationToken ct)
    {
        var user = await CustomerAsync(request.Email, ct);
        if (user is null || !(await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true)).Succeeded)
            return Unauthorized(new { message = "Invalid email or password." });
        return Ok(Session(user));
    }

    [HttpPost("register")]
    [RequestSizeLimit(4096)]
    [EnableRateLimiting(ContactVerificationRateLimits.RegistrationPolicy)]
    public async Task<ActionResult<LoginResponse>> Register(Credentials request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.FirstName))
            return BadRequest(new { message = "Please enter your first name." });
        if (request.ConfirmPassword != null && !string.Equals(request.Password, request.ConfirmPassword, StringComparison.Ordinal))
            return BadRequest(new { message = "Passwords do not match." });

        var tenant = await TenantAsync(ct);
        if (tenant is null) return StatusCode(503, new { message = "Registration is currently unavailable." });
        var user = new ApplicationUser
        {
            UserName = $"customer-{Guid.NewGuid():N}", Email = request.Email.Trim(),
            FirstName = request.FirstName.Trim(), LastName = request.LastName?.Trim(), TenantId = tenant.Value
        };
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            IdentityResult result;
            try
            {
                result = await users.CreateAsync(user, request.Password);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return Conflict(new { message = "An account could not be created with that email." });
            }
            if (!result.Succeeded)
                return BadRequest(new { message = "Registration failed.", errors = result.Errors.Select(x => x.Description) });
            if (!(await users.AddToRoleAsync(user, "User")).Succeeded)
                return StatusCode(503, new { message = "Registration could not be completed." });
            await transaction.CommitAsync(ct);
        }

        var verificationEmailSent = false;
        try
        {
            await verification.IssueAsync(tenant.Value, user.Id, "email", null, null, ct);
            verificationEmailSent = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning("Could not initiate registration email verification.");
        }
        var session = Session(user);
        return Ok(new RegistrationResponse { Token = session.Token, User = session.User, VerificationEmailSent = verificationEmailSent });
    }

    [HttpPost("forgot-password")]
    [EnableRateLimiting(PasswordRecovery.RequestPolicy)]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordDto request, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(request.Email) && await TenantAsync(ct) is int tenant)
            recovery.Enqueue(request.Email.Trim(), tenant);
        return Ok(new { message = "If the account exists, a reset link has been sent." });
    }

    [HttpPost("validate-reset")]
    [EnableRateLimiting(PasswordRecovery.ResetPolicy)]
    public async Task<IActionResult> ValidateReset(ResetLink request, CancellationToken ct)
    {
        var user = await CustomerAsync(request.Email, ct);
        if (user is null || string.IsNullOrWhiteSpace(request.Token) ||
            !await users.VerifyUserTokenAsync(user, users.Options.Tokens.PasswordResetTokenProvider,
                UserManager<ApplicationUser>.ResetPasswordTokenPurpose, request.Token))
            return InvalidLink();
        return Ok(new { email = user.Email });
    }

    [HttpPost("reset-password")]
    [EnableRateLimiting(PasswordRecovery.ResetPolicy)]
    public async Task<IActionResult> ResetPassword(ResetPasswordDto request, CancellationToken ct)
    {
        var user = await CustomerAsync(request.Email, ct);
        if (user is null || string.IsNullOrWhiteSpace(request.Token)) return InvalidLink();
        if (string.IsNullOrWhiteSpace(request.NewPassword))
            return BadRequest(new { message = "Enter a new password." });
        var result = await users.ResetPasswordAsync(user, request.Token, request.NewPassword);
        if (result.Errors.Any(x => x.Code is nameof(IdentityErrorDescriber.InvalidToken) or nameof(IdentityErrorDescriber.ConcurrencyFailure)))
            return InvalidLink();
        if (!result.Succeeded)
            return BadRequest(new { message = "Password reset failed.", errors = result.Errors.Select(x => x.Description) });
        return NoContent();
    }

    private BadRequestObjectResult InvalidLink() =>
        BadRequest(new { code = "invalid_reset_link", message = "This password reset link is invalid or expired." });

    private Task<int?> TenantAsync(CancellationToken ct)
    {
        // The anonymous storefront API uses a server-configured tenant, never a request-supplied ID.
        var code = configuration["StorefrontTenantCode"] ?? "freshmooz";
        return db.Tenants.Where(x => x.Code == code && x.IsActive).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct);
    }

    private async Task<ApplicationUser?> CustomerAsync(string? email, CancellationToken ct) =>
        await TenantAsync(ct) is int tenant ? await PasswordRecovery.FindCustomerAsync(users, tenant, email, ct) : null;

    private LoginResponse Session(ApplicationUser user) => new()
    {
        Token = jwt.GenerateToken(user, "User"),
        User = new UserDto { Id = user.Id, Username = user.UserName!, DisplayName = user.DisplayName, Email = user.Email, Role = "User" }
    };
}
