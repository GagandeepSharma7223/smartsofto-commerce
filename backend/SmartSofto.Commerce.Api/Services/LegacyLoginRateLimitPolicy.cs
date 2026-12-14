using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace SmartSofto.Commerce.Api.Services;

public sealed class LegacyLoginRateLimitPolicy : IRateLimiterPolicy<string>
{
    public const string Name = "legacy-login";

    public RateLimitPartition<string> GetPartition(HttpContext context)
    {
        var ip = context.Connection.RemoteIpAddress;
        if (ip?.IsIPv4MappedToIPv6 == true) ip = ip.MapToIPv4();
        return RateLimitPartition.GetFixedWindowLimiter(ip?.ToString() ?? "unknown", _ => new()
        {
            PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
        });
    }

    public Func<OnRejectedContext, CancellationToken, ValueTask> OnRejected => (context, ct) =>
    {
        var response = context.HttpContext.Response;
        response.StatusCode = StatusCodes.Status429TooManyRequests;
        response.Headers.CacheControl = "no-store";
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return new ValueTask(response.WriteAsJsonAsync(new { message = "Too many sign-in attempts. Try again later." }, ct));
    };
}
