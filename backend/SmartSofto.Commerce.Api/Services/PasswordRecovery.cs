using System.Net;
using System.Threading.Channels;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using SmartSofto.Commerce.Application.Interfaces;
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

    private readonly Channel<string> _requests = Channel.CreateBounded<string>(
        new BoundedChannelOptions(100) { SingleReader = true });

    public void Enqueue(string email)
    {
        if (!_requests.Writer.TryWrite(email))
            logger.LogWarning("Password recovery queue is full.");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var email in _requests.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var user = await users.FindByEmailAsync(email);
                if (user is not { IsActive: true, Email: not null })
                    continue;

                var token = await users.GeneratePasswordResetTokenAsync(user);
                var storefront = configuration["StorefrontBaseUrl"]
                    ?? (environment.IsDevelopment() ? "http://localhost:3001" : "https://freshmooz.com");
                var link = QueryHelpers.AddQueryString($"{storefront.TrimEnd('/')}/reset-password",
                    new Dictionary<string, string?> { ["email"] = user.Email, ["token"] = token });
                var sender = scope.ServiceProvider.GetRequiredService<IEmailSender>();
                await sender.SendAsync(user.Email, "Reset your password",
                    $"<a href=\"{WebUtility.HtmlEncode(link)}\">Reset your FreshMooz password</a>");
            }
            catch (Exception exception)
            {
                // SMTP errors can include the destination address; do not log their contents.
                logger.LogWarning("Could not process password recovery ({ErrorType}).", exception.GetType().Name);
            }
        }
    }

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
