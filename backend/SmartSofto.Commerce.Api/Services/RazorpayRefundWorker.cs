using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Api.Services;

public sealed class RazorpayRefundWorker(IServiceScopeFactory scopes, ILogger<RazorpayRefundWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await RunBatchAsync(stoppingToken); }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Could not poll Razorpay refund intents ({FailureType}).", ex.GetType().Name);
            }
        }
    }

    private async Task RunBatchAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var settings = scope.ServiceProvider.GetRequiredService<IOptions<RazorpaySettings>>().Value;
        if (string.IsNullOrWhiteSpace(settings.KeyId) || string.IsNullOrWhiteSpace(settings.KeySecret)) return;
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        if (!db.Database.IsNpgsql()) return;
        var now = DateTime.UtcNow;
        var batch = await db.RazorpayRefundIntents.Where(r => r.NextAttemptUtc <= now && (r.State <= RefundIntentState.Review
            || r.State == RefundIntentState.Failed && db.RazorpayRefunds.Any(refund => refund.Id == r.ProviderRefundId
                && refund.CheckoutId == r.CheckoutId && refund.Status == RazorpayRefundStatus.Processed)))
            .OrderBy(r => r.NextAttemptUtc).Take(10).Select(r => new { r.TenantId, r.OrderId, r.Id }).ToListAsync(ct);
        foreach (var job in batch)
        {
            try
            {
                await using var jobScope = scopes.CreateAsyncScope();
                await jobScope.ServiceProvider.GetRequiredService<RazorpayCheckoutService>()
                    .ProcessRefundIntentAsync(job.TenantId, job.OrderId, job.Id, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Razorpay refund reconciliation will be retried ({FailureType}).", ex.GetType().Name);
                var retryAt = DateTime.UtcNow.AddMinutes(1);
                await db.RazorpayRefundIntents.Where(r => r.TenantId == job.TenantId && r.OrderId == job.OrderId && r.Id == job.Id
                    && r.NextAttemptUtc <= now)
                    .ExecuteUpdateAsync(update => update.SetProperty(r => r.NextAttemptUtc, retryAt), ct);
            }
        }
    }
}
