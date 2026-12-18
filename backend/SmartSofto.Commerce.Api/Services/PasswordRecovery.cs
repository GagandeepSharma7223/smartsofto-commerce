using System.Threading.Channels;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Identity;

namespace SmartSofto.Commerce.Api.Services;

public sealed class PasswordRecovery(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    IWebHostEnvironment environment,
    ILogger<PasswordRecovery> logger) : BackgroundService
{
    public const string RequestPolicy = "password-recovery-request";
    public const string ResetPolicy = "password-recovery-reset";

    private readonly Channel<(string Email, int? TenantId)> _requests = Channel.CreateBounded<(string, int?)>(
        new BoundedChannelOptions(100) { SingleReader = true });

    public void Enqueue(string email, int? tenantId = null)
    {
        if (!_requests.Writer.TryWrite((email, tenantId)))
            logger.LogWarning("Password recovery queue is full.");
    }

    internal static async Task<ApplicationUser?> FindCustomerAsync(UserManager<ApplicationUser> users,
        int tenantId, string? email, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var normalized = users.NormalizeEmail(email.Trim());
        var user = await users.Users.SingleOrDefaultAsync(x =>
            x.TenantId == tenantId && x.NormalizedEmail == normalized && x.IsActive, ct);
        return user is not null && await users.IsInRoleAsync(user, "User") && !await users.IsInRoleAsync(user, "Admin")
            ? user : null;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var (email, tenantId) in _requests.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var user = tenantId is int tenant
                    ? await FindCustomerAsync(users, tenant, email, stoppingToken)
                    : await users.FindByEmailAsync(email);
                if (user is not { IsActive: true, Email: not null })
                    continue;

                var staff = !tenantId.HasValue && await users.IsInRoleAsync(user, "Admin");
                var baseUrl = staff ? configuration["StaffRecoveryBaseUrl"] ?? "https://admin.freshmooz.com"
                    : configuration["StorefrontBaseUrl"] ?? (environment.IsDevelopment() ? "http://localhost:3001" : "https://freshmooz.com");
                if (!environment.IsDevelopment() && (staff ? StaffOrigin(baseUrl) == null : TransactionalEmail.StorefrontOrigin(baseUrl) == null))
                {
                    logger.LogWarning("Password recovery has an invalid application origin.");
                    continue;
                }
                var token = await users.GeneratePasswordResetTokenAsync(user);
                var link = QueryHelpers.AddQueryString($"{baseUrl.TrimEnd('/')}/reset-password",
                    new Dictionary<string, string?> { ["email"] = user.Email, ["token"] = token });
                var query = link.IndexOf('?');
                link = link[..query] + "#" + link[(query + 1)..];
                var sender = scope.ServiceProvider.GetRequiredService<IEmailSender>();
                var template = await TransactionalEmail.ForTenantAsync(
                    scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(), user.TenantId, stoppingToken);
                var lifetime = users.Options.Tokens.PasswordResetTokenProvider == TokenOptions.DefaultProvider
                    ? scope.ServiceProvider.GetService<IOptions<DataProtectionTokenProviderOptions>>()?.Value.TokenLifespan
                    : null;
                var expiry = lifetime is { } duration && duration > TimeSpan.Zero
                    ? duration.TotalHours % 1 == 0
                        ? FormattableString.Invariant($"{duration.TotalHours:0} {(duration.TotalHours == 1 ? "hour" : "hours")}")
                        : FormattableString.Invariant($"{duration.TotalMinutes:0.##} minutes")
                    : null;
                await sender.SendAsync(user.Email, template.PasswordReset(link, expiry), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception)
            {
                // SMTP errors can include the destination address; do not log their contents.
                logger.LogWarning("Could not process password recovery ({ErrorType}).", exception.GetType().Name);
            }
        }
    }

    internal static Uri? StaffOrigin(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.IdnHost is "admin.freshmooz.com" or "admin.smartsofto.com"
        && (string.Equals(value, $"https://{uri.IdnHost}", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(value, $"https://{uri.IdnHost}/", StringComparison.OrdinalIgnoreCase)) ? uri : null;

    public static void ConfigureRateLimits(RateLimiterOptions options)
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.OnRejected = async (context, cancellationToken) =>
        {
            await context.HttpContext.Response.WriteAsJsonAsync(
                new { message = "Too many password recovery attempts. Please try again later." },
                cancellationToken);
        };
        options.AddPolicy(RequestPolicy, context => PerIp(context, 5));
        options.AddPolicy(ResetPolicy, context => PerIp(context, 10));
    }

    private static RateLimitPartition<string> PerIp(HttpContext context, int permitLimit)
    {
        var ip = context.Connection.RemoteIpAddress;
        if (ip?.IsIPv4MappedToIPv6 == true)
            ip = ip.MapToIPv4();

        return RateLimitPartition.GetFixedWindowLimiter(ip?.ToString() ?? "unknown", _ => new()
        {
            PermitLimit = permitLimit,
            Window = TimeSpan.FromMinutes(15),
            QueueLimit = 0
        });
    }
}
