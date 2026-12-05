using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace SmartSofto.Commerce.Api.Services;

public static class ContactVerificationRateLimits
{
    public const string Policy = "customer-contact-verification";

    public static void Configure(RateLimiterOptions options)
    {
        options.AddPolicy(Policy, context =>
        {
            var ip = context.Connection.RemoteIpAddress;
            if (ip?.IsIPv4MappedToIPv6 == true) ip = ip.MapToIPv4();
            return RateLimitPartition.GetFixedWindowLimiter(ip?.ToString() ?? "unknown", _ => new()
            {
                PermitLimit = 24, Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
            });
        });
        var perAccount = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        {
            if (!HttpMethods.IsPost(context.Request.Method) ||
                !context.Request.Path.StartsWithSegments("/api/customer/contact-verification") ||
                context.User.FindFirstValue(ClaimTypes.NameIdentifier) is not { } userId)
                return RateLimitPartition.GetNoLimiter(string.Empty);
            return RateLimitPartition.GetFixedWindowLimiter(userId, _ => new()
            {
                PermitLimit = 12, Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
            });
        });
        options.GlobalLimiter = options.GlobalLimiter is { } existing
            ? PartitionedRateLimiter.CreateChained(existing, perAccount) : perAccount;
        var previousRejection = options.OnRejected;
        options.OnRejected = (context, ct) =>
        {
            if (!context.HttpContext.Request.Path.StartsWithSegments("/api/customer/contact-verification"))
                return previousRejection?.Invoke(context, ct) ?? ValueTask.CompletedTask;
            var response = context.HttpContext.Response;
            response.Headers.CacheControl = "no-store";
            if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return new ValueTask(response.WriteAsJsonAsync(new { message = "Too many verification requests. Try again later." }, ct));
        };
    }
}
