using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using SmartSofto.Commerce.Application.Settings;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Api.Services;

public static class JwtAuthentication
{
    public static void AddCommerceJwtAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection("JwtSettings").Get<JwtSettings>();
        if (settings is null || string.IsNullOrWhiteSpace(settings.Issuer) || string.IsNullOrWhiteSpace(settings.Audience)
            || settings.ExpirationInHours <= 0 || !ValidKey(settings.SecretKey))
        {
            throw new InvalidOperationException("Configure JwtSettings with a secure signing key, issuer, audience and positive expiry.");
        }

        services.AddSingleton<IOptions<JwtSettings>>(Options.Create(settings));
        services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
            options.DefaultForbidScheme = JwtBearerDefaults.AuthenticationScheme;
        }).AddJwtBearer(options =>
        {
            options.IncludeErrorDetails = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,
                ValidIssuer = settings.Issuer,
                ValidAudience = settings.Audience,
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(settings.SecretKey))
            };
            options.Events = new JwtBearerEvents { OnTokenValidated = ValidateSessionAsync };
        });
    }

    private static bool ValidKey(string? key) => !string.IsNullOrWhiteSpace(key)
        && key == key.Trim() && Encoding.UTF8.GetByteCount(key) >= 32 && key.Distinct().Count() > 1
        && !key.Contains("change-me", StringComparison.OrdinalIgnoreCase)
        && !key.Contains("placeholder", StringComparison.OrdinalIgnoreCase)
        // Reject the two previously shipped keys even when explicitly configured.
        && Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))) is not
            ("AA847BBE1E5A4A45ADB8A5F6F68C365339CC35A313A6DD0E93D14EED0E8369DA"
            or "32DB80D9BD83E20A4FD60C4E0078BE3E870D4AD2C25F2FDE14C5D9B821F77A34");

    private static async Task ValidateSessionAsync(TokenValidatedContext context)
    {
        var principal = context.Principal;
        var subject = principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        var roles = principal?.FindAll(ClaimTypes.Role).Select(x => x.Value).ToArray();
        if (string.IsNullOrEmpty(subject) || !int.TryParse(principal?.FindFirstValue("tenant_id"), out var tenant) || tenant <= 0
            || roles is not [{ } role] || role is not ("Admin" or "User"))
        {
            context.Fail("Invalid account session.");
            return;
        }

        var db = context.HttpContext.RequestServices.GetRequiredService<ApplicationDbContext>();
        var normalizedRole = role.ToUpperInvariant();
        var user = await db.Users.AsNoTracking().Where(u => u.Id == subject && u.TenantId == tenant && u.IsActive
            && db.Tenants.Any(t => t.Id == tenant && t.IsActive)
            && db.UserRoles.Any(membership => membership.UserId == u.Id
                && db.Roles.Any(r => r.Id == membership.RoleId && r.NormalizedName == normalizedRole)))
            .Select(u => new { u.SecurityStamp, u.PasswordHash })
            .SingleOrDefaultAsync(context.HttpContext.RequestAborted);

        // Contact verification can rotate the Identity stamp during checkout. A password change
        // replaces the password hash and revokes prior customer tokens without interrupting verification.
        var valid = user != null && (role == "Admin"
            ? !string.IsNullOrEmpty(user.SecurityStamp)
                && principal!.FindFirstValue(JwtService.StaffSessionClaim) == JwtService.HashSecurityStamp(user.SecurityStamp)
            : !string.IsNullOrEmpty(user.PasswordHash)
                && principal!.FindFirstValue(JwtService.CustomerSessionClaim) == context.HttpContext.RequestServices
                    .GetRequiredService<JwtService>().BindCustomerPassword(user.PasswordHash));
        if (!valid)
            context.Fail("Invalid account session.");
    }
}
