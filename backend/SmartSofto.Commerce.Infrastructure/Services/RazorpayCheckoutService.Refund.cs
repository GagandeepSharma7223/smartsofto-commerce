using System.Net;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Infrastructure.Services;

public sealed partial class RazorpayCheckoutService
{
    private sealed record RefundPage<T>(int Count, List<T> Items);
    private sealed record GatewayDispute(string Id, [property: JsonPropertyName("payment_id")] string PaymentId);

    public async Task ProcessRefundIntentAsync(int tenantId, int orderId, Guid id, CancellationToken ct)
    {
        if (!context.Database.IsNpgsql() || string.IsNullOrWhiteSpace(_settings.KeyId) || string.IsNullOrWhiteSpace(_settings.KeySecret))
            return;
        var query = context.RazorpayRefundIntents.Where(r => r.TenantId == tenantId && r.OrderId == orderId && r.Id == id);
        var checkoutId = await query.Select(r => (Guid?)r.CheckoutId).SingleOrDefaultAsync(ct);
        if (checkoutId == null) return;

        // The advisory lock serializes provider calls per checkout without opening a transaction.
        var key = $"freshmooz-refund:{checkoutId:D}";
        await context.Database.OpenConnectionAsync(ct);
        try
        {
            var locked = await context.Database.SqlQuery<bool>($"""SELECT pg_try_advisory_lock(hashtextextended({key}, 0)) AS "Value" """)
                .SingleAsync(ct);
            if (!locked) return;
            try
            {
                var intent = await query.SingleAsync(ct);
                if (intent.NextAttemptUtc > DateTime.UtcNow || intent.State > RefundIntentState.Review
                    && (intent.State != RefundIntentState.Failed || !await context.RazorpayRefunds.AnyAsync(r => r.Id == intent.ProviderRefundId
                        && r.CheckoutId == intent.CheckoutId && r.Status == RazorpayRefundStatus.Processed, ct))) return;
                await ProcessLockedRefundAsync(intent, ct);
            }
            finally
            {
                await context.Database.SqlQuery<bool>($"""SELECT pg_advisory_unlock(hashtextextended({key}, 0)) AS "Value" """)
                    .SingleAsync(CancellationToken.None);
            }
        }
        finally { await context.Database.CloseConnectionAsync(); }
    }

    private async Task ProcessLockedRefundAsync(RazorpayRefundIntent intent, CancellationToken ct)
    {
        var checkout = await context.RazorpayCheckouts.AsNoTracking().SingleAsync(x => x.Id == intent.CheckoutId
            && x.TenantId == intent.TenantId && x.OrderId == intent.OrderId, ct);
        if (checkout.GatewayPaymentId != intent.PaymentId || !IsGatewayId(intent.PaymentId, "pay") || intent.Currency != Currency)
        {
            await UpdateRefundIntentAsync(intent, RefundIntentState.Review, TimeSpan.FromMinutes(15), ct);
            return;
        }
        var payment = await SendAsync<GatewayPayment>(HttpMethod.Get, $"payments/{intent.PaymentId}", null, ct);
        if (payment.Id != intent.PaymentId || payment.OrderId != checkout.GatewayOrderId || payment.Amount != checkout.AmountPaise
            || payment.Currency != intent.Currency || !payment.Captured || payment.Status is not ("captured" or "refunded")
            || payment.AmountRefunded < 0 || payment.AmountRefunded > payment.Amount)
        {
            await UpdateRefundIntentAsync(intent, RefundIntentState.Review, TimeSpan.FromMinutes(15), ct);
            return;
        }

        var refunds = await ReadRefundPagesAsync<GatewayRefund>($"payments/{intent.PaymentId}/refunds", r => r.Id, ct);
        if (refunds.Any(r => !IsGatewayId(r.Id, "rfnd") || r.PaymentId != payment.Id || r.Currency != payment.Currency
            || r.Amount <= 0 || r.Amount > payment.Amount || r.Status is not ("pending" or "failed" or "processed")))
        {
            await UpdateRefundIntentAsync(intent, RefundIntentState.Review, TimeSpan.FromMinutes(15), ct);
            return;
        }
        var processed = refunds.Where(r => r.Status == "processed").Sum(r => r.Amount);
        var pending = refunds.Where(r => r.Status == "pending").Sum(r => r.Amount);
        if (processed > payment.AmountRefunded || pending > payment.Amount - processed || payment.AmountRefunded > processed + pending)
        {
            await UpdateRefundIntentAsync(intent, RefundIntentState.Review, TimeSpan.FromMinutes(15), ct);
            return;
        }
        foreach (var refund in refunds)
        {
            var state = refund.Status switch { "processed" => RazorpayRefundStatus.Processed, "failed" => RazorpayRefundStatus.Failed,
                _ => RazorpayRefundStatus.Pending };
            await PersistRefundAsync(checkout, payment, refund, state, ct);
        }

        var matching = refunds.Where(r => r.Receipt == intent.Receipt || r.Id == intent.ProviderRefundId).ToList();
        if (matching.Count > 1 || matching.Count == 1 && matching[0].Amount != intent.AmountPaise)
        {
            await UpdateRefundIntentAsync(intent, RefundIntentState.Review, TimeSpan.FromMinutes(15), ct);
            return;
        }
        if (matching.SingleOrDefault() is { } remote)
        {
            intent.ProviderRefundId = remote.Id;
            var reconciled = await context.RazorpayRefunds.AsNoTracking().SingleAsync(r => r.Id == remote.Id
                && r.CheckoutId == checkout.Id && r.PaymentId == intent.PaymentId, ct);
            if (remote.Status == "pending" || reconciled.Status == RazorpayRefundStatus.Pending)
            {
                await UpdateRefundIntentAsync(intent, RefundIntentState.Pending, TimeSpan.FromMinutes(1), ct);
                return;
            }
            if (reconciled.Status == RazorpayRefundStatus.Failed)
            {
                if (processed == payment.Amount && !await HasProviderDisputeAsync(payment, ct))
                    await FinishRefundIntentAsync(intent, RefundIntentState.Resolved, ct);
                else if (processed == payment.Amount)
                    await UpdateRefundIntentAsync(intent, RefundIntentState.Review, TimeSpan.FromMinutes(15), ct);
                else await UpdateRefundIntentAsync(intent, RefundIntentState.Failed, TimeSpan.Zero, ct);
                return;
            }
            if (remote.Status != "processed" || await HasProviderDisputeAsync(payment, ct))
            {
                await UpdateRefundIntentAsync(intent, RefundIntentState.Review, TimeSpan.FromMinutes(15), ct);
                return;
            }
            await FinishRefundIntentAsync(intent, RefundIntentState.Processed, ct);
            return;
        }
        if (intent.ProviderRefundId != null)
        {
            await UpdateRefundIntentAsync(intent, RefundIntentState.Review, TimeSpan.FromMinutes(15), ct);
            return;
        }
        if (pending > 0)
        {
            await UpdateRefundIntentAsync(intent, intent.State, TimeSpan.FromMinutes(1), ct);
            return;
        }
        if (processed == payment.Amount)
        {
            if (!await HasProviderDisputeAsync(payment, ct))
                await FinishRefundIntentAsync(intent, RefundIntentState.Resolved, ct);
            else await UpdateRefundIntentAsync(intent, RefundIntentState.Review, TimeSpan.FromMinutes(15), ct);
            return;
        }
        if (!_settings.RefundSubmissionEnabled || intent.State == RefundIntentState.Review)
        {
            await UpdateRefundIntentAsync(intent, intent.State, TimeSpan.FromMinutes(15), ct);
            return;
        }
        if (payment.Status != "captured" || await HasProviderDisputeAsync(payment, ct))
        {
            await UpdateRefundIntentAsync(intent, RefundIntentState.Review, TimeSpan.FromMinutes(15), ct);
            return;
        }
        if (!await orders.PrepareRefundSubmissionAsync(intent, processed, ct))
        {
            await UpdateRefundIntentAsync(intent, RefundIntentState.Review, TimeSpan.FromMinutes(15), ct);
            return;
        }

        GatewayRefund submitted;
        try
        {
            submitted = await SendAsync<GatewayRefund>(HttpMethod.Post, $"payments/{intent.PaymentId}/refund",
                intent.RequestJson, ct, intent.Receipt);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is { } code && (int)code is >= 400 and < 500
            && code is not (HttpStatusCode.Conflict or HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout))
        {
            await UpdateRefundIntentAsync(intent, RefundIntentState.Review, TimeSpan.FromMinutes(15), ct);
            return;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException))
        {
            await UpdateRefundIntentAsync(intent, RefundIntentState.Ambiguous, TimeSpan.FromMinutes(1), ct);
            return;
        }
        if (!IsGatewayId(submitted.Id, "rfnd") || submitted.PaymentId != intent.PaymentId || submitted.Receipt != intent.Receipt
            || submitted.Currency != intent.Currency || submitted.Amount != intent.AmountPaise)
        {
            await UpdateRefundIntentAsync(intent, RefundIntentState.Review, TimeSpan.FromMinutes(15), ct);
            return;
        }
        intent.ProviderRefundId = submitted.Id;
        // A POST response is provisional. Poll or accept an authenticated webhook to populate the refund journal.
        await UpdateRefundIntentAsync(intent, RefundIntentState.Pending, TimeSpan.FromSeconds(15), ct);
    }

    private async Task<bool> HasProviderDisputeAsync(GatewayPayment payment, CancellationToken ct)
    {
        var disputes = await ReadRefundPagesAsync<GatewayDispute>(
            $"disputes?from={Math.Max(0, payment.CreatedAt)}", dispute => dispute.Id, ct);
        return disputes.Any(d => !IsGatewayId(d.PaymentId, "pay") || d.PaymentId == payment.Id);
    }

    private async Task<List<T>> ReadRefundPagesAsync<T>(string path, Func<T, string> key, CancellationToken ct)
    {
        const int pageSize = 100;
        var result = new List<T>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var separator = path.Contains('?') ? '&' : '?';
        for (var offset = 0; offset < 5000; offset += pageSize)
        {
            var page = await SendAsync<RefundPage<T>>(HttpMethod.Get, $"{path}{separator}count={pageSize}&skip={offset}", null, ct);
            if (page.Items == null || page.Items.Count > pageSize || page.Count != page.Items.Count
                || page.Items.Any(item => item == null || string.IsNullOrWhiteSpace(key(item)) || !seen.Add(key(item))))
                throw new HttpRequestException("Razorpay pagination could not be verified.");
            result.AddRange(page.Items);
            if (page.Items.Count < pageSize) return result;
        }
        throw new HttpRequestException("Razorpay pagination exceeded the reconciliation limit.");
    }

    private async Task FinishRefundIntentAsync(RazorpayRefundIntent intent, RefundIntentState state, CancellationToken ct)
    {
        intent.State = state;
        intent.LastCheckedUtc = DateTime.UtcNow;
        await orders.AdvanceApprovedCancellationAsync(intent, ct);
        await context.SaveChangesAsync(ct);
    }

    private async Task UpdateRefundIntentAsync(RazorpayRefundIntent intent, RefundIntentState state, TimeSpan delay,
        CancellationToken ct)
    {
        // A failed intent can be revisited after a processed webhook. Only a verified result may change it again.
        if (intent.State != RefundIntentState.Failed) intent.State = state;
        intent.LastCheckedUtc = DateTime.UtcNow;
        intent.NextAttemptUtc = intent.LastCheckedUtc.Value.Add(delay);
        await context.SaveChangesAsync(ct);
    }
}
