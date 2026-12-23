using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Infrastructure.Services;

public sealed partial class RazorpayCheckoutService
{
    private const string Superseded = "superseded";
    public sealed record RecoveryRow(Guid Id, DateTime CreatedUtc, long AmountPaise, string Status, int? OrderId,
        string? Customer, string? PaymentId, string? GatewayOrderId, string? OrderNumber,
        IReadOnlyList<RecoveryStep> History, string? Items, long? RequestedPaise, long PendingPaise, long RefundedPaise, bool HasFailedRefund);
    public sealed record RecoveryStep(DateTime CreatedUtc, string Action, string Outcome, string ActorId);
    private sealed record OrderStatusResponse(string Id, string Status, long Amount, string Currency,
        int? Attempts, [property: System.Text.Json.Serialization.JsonPropertyName("amount_paid")] long? AmountPaid);
    private sealed record OrderPayments(int? Count, List<GatewayPayment>? Items);

    private IQueryable<RazorpayCheckout> Unreleased(int tenantId) =>
        context.RazorpayCheckouts.AsNoTracking().Where(x => x.TenantId == tenantId &&
            (x.GatewayPaymentId != null || !context.StorefrontPurchases.Any(p => p.TenantId == tenantId &&
                p.CheckoutId == x.Id && p.State == PurchaseState.Released)));

    private IQueryable<RazorpayCheckout> OpenCheckouts(int tenantId) =>
        Unreleased(tenantId).Where(x => x.OrderId == null && (x.GatewayPaymentId == null ||
            (context.RazorpayRefunds.Where(r => r.CheckoutId == x.Id && r.PaymentId == x.GatewayPaymentId &&
                r.Status == RazorpayRefundStatus.Processed).Sum(r => (long?)r.AmountPaise) ?? 0) < x.AmountPaise));

    public async Task<List<RecoveryRow>> ListRecoveryAsync(int tenantId, string? owner, bool resolved, string? search,
        int offset, CancellationToken ct)
    {
        var query = Unreleased(tenantId);
        if (owner != null)
            query = query.Where(x => x.UserId == owner && x.OrderId == null);
        else if (resolved)
        {
            var open = OpenCheckouts(tenantId);
            query = query.Where(x => x.OrderId != null && context.CheckoutRecoveryEvents.Any(e => e.CheckoutId == x.Id)
                || x.OrderId == null && !open.Any(y => y.Id == x.Id));
        }
        else query = OpenCheckouts(tenantId);

        if (owner == null && !string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            Guid.TryParse(term, out var reference);
            query = query.Where(x => x.Id == reference || x.GatewayPaymentId == term || x.GatewayOrderId == term ||
                context.Clients.Any(c => c.TenantId == tenantId && c.Id == x.ClientId && c.Name.Contains(term)) ||
                context.Orders.Any(o => o.TenantId == tenantId && o.Id == x.OrderId && o.OrderNumber == term));
        }
        var rows = await query.OrderByDescending(x => x.GatewayPaymentId != null).ThenByDescending(x => x.CreatedUtc)
            .ThenBy(x => x.Id).Skip(owner == null ? Math.Max(0, offset) : 0).Take(owner == null ? 50 : int.MaxValue)
            .Select(x => new
            {
                x.Id, x.CreatedUtc, x.AmountPaise, x.OrderId, x.GatewayCreationStartedUtc, x.GatewayPaymentId, x.GatewayOrderId, x.LastFailedPaymentId,
                Pricing = owner != null ? x.PricingJson : null,
                Customer = owner == null ? context.Clients.Where(c => c.Id == x.ClientId && c.TenantId == tenantId)
                    .Select(c => c.Name).FirstOrDefault() : null,
                Number = context.Orders.Where(o => o.Id == x.OrderId && o.TenantId == tenantId).Select(o => o.OrderNumber).FirstOrDefault(),
                Requested = context.CheckoutRecoveryEvents.Where(e => e.CheckoutId == x.Id && e.RequestedRefundPaise != null)
                    .Select(e => e.RequestedRefundPaise).FirstOrDefault(),
                Pending = context.RazorpayRefunds.Where(r => r.CheckoutId == x.Id && r.PaymentId == x.GatewayPaymentId
                    && r.Status == RazorpayRefundStatus.Pending).Sum(r => (long?)r.AmountPaise) ?? 0,
                Processed = context.RazorpayRefunds.Where(r => r.CheckoutId == x.Id && r.PaymentId == x.GatewayPaymentId
                    && r.Status == RazorpayRefundStatus.Processed).Sum(r => (long?)r.AmountPaise) ?? 0,
                FailedRefund = context.RazorpayRefunds.Any(r => r.CheckoutId == x.Id && r.PaymentId == x.GatewayPaymentId
                    && r.Status == RazorpayRefundStatus.Failed),
                Review = context.CheckoutRecoveryEvents.Any(e => e.CheckoutId == x.Id && e.Action == "financialReview"),
                Last = context.CheckoutRecoveryEvents.Where(e => e.CheckoutId == x.Id).OrderByDescending(e => e.Id)
                    .Select(e => e.Outcome).FirstOrDefault()
            }).ToListAsync(ct);
        var ids = rows.Select(x => x.Id).ToArray();
        var history = owner != null ? [] : await context.CheckoutRecoveryEvents.AsNoTracking()
            .Where(e => ids.Contains(e.CheckoutId)).OrderByDescending(e => e.Id).ToListAsync(ct);
        return rows.Select(x => new RecoveryRow(x.Id, x.CreatedUtc, x.AmountPaise,
            x.OrderId != null ? "completed" : x.Processed == x.AmountPaise ? "refunded" : x.Pending > 0 ? "refundPending"
            : x.Requested != null ? "refundRequested"
            : x.Review ? "financialReview" : x.Processed > 0 || x.Last is "stock" or "assistance" ? "assistance"
            : x.GatewayPaymentId != null ? "captured" : x.Last == "verifying" ? "verifying"
            : x.GatewayCreationStartedUtc == null && x.GatewayOrderId == null ? "unsent" : x.LastFailedPaymentId != null ? "failed" : "pending", x.OrderId, x.Customer,
            owner == null ? x.GatewayPaymentId : null, owner == null ? x.GatewayOrderId : null, x.Number,
            history.Where(e => e.CheckoutId == x.Id).Select(e => new RecoveryStep(e.CreatedUtc, e.Action, e.Outcome, e.ActorId)).ToList(),
            x.Pricing == null ? null : string.Join(", ", JsonSerializer.Deserialize<OrderPricingResult>(x.Pricing)!.Lines
                .Select(l => $"{l.ProductName} × {l.Quantity:0.###}")),
            x.Requested, x.Pending, x.Processed, x.FailedRefund)).ToList();
    }

    public async Task<CheckoutResult?> RecoverAsync(int tenantId, string actor, bool staff, Guid id, string action, CancellationToken ct)
    {
        if (staff ? action is not ("check" or "retry" or "financialReview" or "requestRefund" or "release") : action is not ("check" or "resume" or "release"))
            throw new InvalidOperationException("Invalid payment recovery action.");
        var attempt = await Unreleased(tenantId).SingleOrDefaultAsync(x => x.Id == id && (staff || x.UserId == actor), ct);
        if (attempt == null)
        {
            // A reload may still hold this ID. Return a terminal result for this owner only.
            var retired = await context.RazorpayCheckouts.AsNoTracking()
                .Where(x => x.TenantId == tenantId && x.Id == id && (staff || x.UserId == actor))
                .Select(x => new { Checkout = x, Outcome = context.CheckoutRecoveryEvents.Where(e => e.CheckoutId == x.Id
                    && e.Action == "release" && (e.Outcome == "failedReleased" || e.Outcome == Superseded))
                    .Select(e => e.Outcome).FirstOrDefault() }).SingleOrDefaultAsync(ct);
            return retired?.Outcome == null ? null : Result(retired.Checkout) with
            {
                Status = retired.Outcome == Superseded ? "released" : "failedReleased", RazorpayOrderId = null
            };
        }
        if (attempt.OrderId != null) return Result(attempt);
        if (action == "requestRefund") return await RequestOrderlessRefundAsync(attempt, actor, ct);
        var entry = new CheckoutRecoveryEvent { CheckoutId = id, ActorId = actor, Action = action, CreatedUtc = DateTime.UtcNow };
        if (action == "release" && promotions != null)
        {
            var sent = attempt.GatewayOrderId != null;
            if (sent)
            {
                var checkedPayment = await CheckProviderAsync(attempt, "check", staff, ct);
                if (checkedPayment.Status != "failed") return checkedPayment;
            }
            await using var tx = await context.Database.BeginTransactionAsync(ct);
            await promotions.LockTenantAsync(tenantId, ct);
            var purchase = await context.StorefrontPurchases.SingleOrDefaultAsync(p => p.TenantId == tenantId && p.CheckoutId == id, ct);
            if (sent)
            {
                var locked = await context.RazorpayCheckouts.SingleAsync(x => x.TenantId == tenantId && x.Id == id, ct);
                await context.Entry(locked).ReloadAsync(ct);
                if (locked.GatewayPaymentId != null || locked.OrderId != null) return Result(locked);
                if (purchase?.State == PurchaseState.Released)
                    return Result(locked) with { Status = "failedReleased", RazorpayOrderId = null };
                if (purchase?.State != PurchaseState.Reserved || locked.GatewayOrderId != attempt.GatewayOrderId ||
                    locked.LastFailedPaymentId == null)
                    throw new InvalidOperationException("This payment may still complete. Check its status before continuing.");
                await SaveAttemptAsync(locked, ct);
                promotions.ReleaseReservation(purchase, actor);
            }
            else if (purchase == null || !await promotions.ReleaseUnsentAsync(purchase, actor, ct))
                throw new InvalidOperationException("This payment may still complete. Check the original payment or contact support.");
            entry.Outcome = sent ? "failedReleased" : "released";
            context.CheckoutRecoveryEvents.Add(entry);
            await context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Result(attempt) with { Status = entry.Outcome, RazorpayOrderId = null };
        }
        if (action == "financialReview")
        {
            if (attempt.GatewayPaymentId == null) throw new InvalidOperationException("Reconcile the capture first.");
            await using var transaction = await context.Database.BeginTransactionAsync(ct);
            var locked = await context.RazorpayCheckouts.SingleAsync(x => x.TenantId == tenantId && x.Id == id, ct);
            await SaveAttemptAsync(locked, ct);
            if (locked.OrderId != null) return Result(locked);
            if (!await context.CheckoutRecoveryEvents.AnyAsync(e => e.CheckoutId == id && e.Action == action, ct))
            {
                entry.Outcome = "financialReview";
                context.CheckoutRecoveryEvents.Add(entry);
                await context.SaveChangesAsync(ct);
            }
            await transaction.CommitAsync(ct);
            return Result(locked) with { Status = entry.Action };
        }

        CheckoutResult result;
        try
        {
            result = await CheckProviderAsync(attempt, action, staff, ct);
            entry.Outcome = result.Status;
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or JsonException
            || ex is TaskCanceledException && !ct.IsCancellationRequested)
        {
            // A capture can have committed before fulfillment rolled back. Never flush failed order writes.
            context.ChangeTracker.Clear();
            var current = await Unreleased(tenantId).SingleAsync(x => x.Id == id, ct);
            entry.Outcome = ex is HttpRequestException or TaskCanceledException ? "verifying"
                : ex.Message.Contains("Insufficient stock", StringComparison.OrdinalIgnoreCase) ? "stock" : "assistance";
            result = Result(current) with { Status = current.OrderId != null ? "completed" : "assistance" };
        }
        context.CheckoutRecoveryEvents.Add(entry);
        await context.SaveChangesAsync(ct);
        return result;
    }

    // An operator work item only. Never create an order, a payment receipt or an outbound submission.
    private async Task<CheckoutResult> RequestOrderlessRefundAsync(RazorpayCheckout attempt, string actor, CancellationToken ct)
    {
        var id = attempt.Id;
        var events = context.CheckoutRecoveryEvents.Where(e => e.CheckoutId == id);
        if (attempt.GatewayPaymentId is not string paymentId || !IsGatewayId(paymentId, "pay") ||
            !await events.AnyAsync(e => e.Action == "financialReview", ct))
            throw new InvalidOperationException("First verify the capture and place fulfillment on financial review.");
        if (await events.AnyAsync(e => e.RequestedRefundPaise != null, ct))
        {
            var existing = await context.RazorpayRefunds.AsNoTracking()
                .Where(r => r.CheckoutId == id && r.PaymentId == paymentId).ToListAsync(ct);
            return Result(attempt) with { Status =
                existing.Where(r => r.Status == RazorpayRefundStatus.Processed).Sum(r => r.AmountPaise) == attempt.AmountPaise
                    ? "refunded" : existing.Any(r => r.Status == RazorpayRefundStatus.Pending) ? "refundPending" : "refundRequested" };
        }

        var payment = await SendAsync<GatewayPayment>(HttpMethod.Get, $"payments/{paymentId}", null, ct);
        if (payment.Id != paymentId || payment.OrderId != attempt.GatewayOrderId ||
            payment.Amount != attempt.AmountPaise || payment.Currency != Currency || !payment.Captured ||
            payment.Status is not ("captured" or "refunded") || payment.AmountRefunded < 0 || payment.AmountRefunded > payment.Amount)
            throw new InvalidOperationException("Razorpay could not verify the original captured amount.");
        var refunds = await ReadRefundPagesAsync<GatewayRefund>($"payments/{paymentId}/refunds", r => r.Id, ct);
        foreach (var refund in refunds)
        {
            if (refund.PaymentId != paymentId) throw new HttpRequestException();
            await ReconcileRefundAsync(refund, "refund." + refund.Status, ct);
        }
        if (refunds.Any(r => r.Status == "pending") || payment.AmountRefunded != refunds.Where(r => r.Status == "processed").Sum(r => r.Amount)
            || await HasProviderDisputeAsync(payment, ct))
            throw new InvalidOperationException("Check pending refunds, disputes and gateway totals before requesting a refund.");

        await using var tx = await context.Database.BeginTransactionAsync(ct);
        var locked = await context.RazorpayCheckouts.SingleAsync(x => x.TenantId == attempt.TenantId && x.Id == id, ct);
        await context.Entry(locked).ReloadAsync(ct);
        if (locked.OrderId != null || locked.GatewayPaymentId != paymentId || locked.AmountPaise != payment.Amount)
            throw new InvalidOperationException("Payment changed. Refresh the case.");
        await SaveAttemptAsync(locked, ct);
        var journal = await context.RazorpayRefunds.AsNoTracking().Where(r => r.CheckoutId == id).ToListAsync(ct);
        if (journal.Any(r => r.PaymentId != paymentId || r.Status == RazorpayRefundStatus.Pending)
            || journal.Where(r => r.Status == RazorpayRefundStatus.Processed).Sum(r => r.AmountPaise) != payment.AmountRefunded)
            throw new InvalidOperationException("Reconcile the payment and refunds before continuing.");
        if (payment.AmountRefunded == payment.Amount) return Result(locked) with { Status = "refunded" };
        if (payment.Status != "captured") throw new InvalidOperationException("Check the captured payment status.");
        if (!await events.AnyAsync(e => e.RequestedRefundPaise != null, ct))
        {
            context.CheckoutRecoveryEvents.Add(new() { CheckoutId = id, CreatedUtc = DateTime.UtcNow, ActorId = actor,
                Action = "requestRefund", Outcome = "refundRequested", RequestedRefundPaise = payment.Amount - payment.AmountRefunded });
            await context.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return Result(locked) with { Status = "refundRequested" };
    }

    private async Task<CheckoutResult> CheckProviderAsync(RazorpayCheckout attempt, string action, bool staff, CancellationToken ct)
    {
        var id = attempt.Id;
        if (attempt.GatewayOrderId == null)
        {
            if (attempt.GatewayCreationStartedUtc == null) return Result(attempt) with { Status = "unsent" };
            var receipt = id.ToString("N");
            var matches = await SendAsync<GatewayOrders>(HttpMethod.Get, $"orders?receipt={receipt}", null, ct);
            var remote = matches.Items?.SingleOrDefault(x => x.Receipt == receipt);
            if (remote == null || remote.Currency != Currency || remote.Amount != attempt.AmountPaise || !IsGatewayId(remote.Id, "order"))
                return Result(attempt) with { Status = "verifying" };
            var tracked = await context.RazorpayCheckouts.SingleAsync(x => x.Id == id && x.TenantId == attempt.TenantId, ct);
            if (tracked.GatewayOrderId != null && tracked.GatewayOrderId != remote.Id) throw new InvalidOperationException();
            tracked.GatewayOrderId = remote.Id;
            await SaveAttemptAsync(tracked, ct);
            attempt = tracked;
        }

        var paymentId = attempt.GatewayPaymentId;
        if (paymentId == null)
        {
            var (order, payments) = await ReadOrderPaymentsAsync(attempt, ct);
            var captured = payments.SingleOrDefault(p => p.Captured && p.Status is "captured" or "refunded");
            paymentId = captured?.Id;
            if (paymentId == null)
            {
                if (order.Status is not ("created" or "attempted") || order.AmountPaid != 0 || order.Attempts != payments.Count ||
                    payments.Any(p => p.Captured || p.Status is not ("created" or "authorized" or "failed")))
                    return Result(attempt) with { Status = "verifying" };
                var showCustomerStatus = !staff && (action is "check" or "resume");
                if (payments.Any(p => p.Status == "authorized"))
                    return Result(attempt) with { Status = showCustomerStatus ? "authorized" : "verifying" };
                if (payments.Any(p => p.Status == "created"))
                    return Result(attempt) with { Status = showCustomerStatus ? "pending" : "verifying" };
                if (payments.Count > 0)
                    return await VerifyGatewayPaymentAsync(attempt, payments[^1].Id, ct);
                var unattempted = IsUnattempted(order, payments) && attempt.LastFailedPaymentId == null;
                return Result(attempt) with
                {
                    Status = unattempted ? (showCustomerStatus ? "resumable" : "pending") : "verifying",
                    RazorpayOrderId = null
                };
            }
        }

        var verified = await VerifyGatewayPaymentAsync(attempt, paymentId, ct, fulfill: false);
        if (verified.OrderId != null || verified.Status != "captured") return verified;
        // A refund webhook may have been missed. Reconcile through the existing verified, idempotent path.
        var refunds = await ReadRefundPagesAsync<GatewayRefund>($"payments/{paymentId}/refunds", r => r.Id, ct);
        foreach (var refund in refunds)
        {
            if (refund.PaymentId != paymentId) throw new HttpRequestException();
            await ReconcileRefundAsync(refund, "refund." + refund.Status, ct);
        }
        var history = await context.RazorpayRefunds.AsNoTracking()
            .Where(r => r.CheckoutId == id && r.PaymentId == paymentId).ToListAsync(ct);
        var processed = history.Where(r => r.Status == RazorpayRefundStatus.Processed).Sum(r => r.AmountPaise);
        if (processed == attempt.AmountPaise) return verified with { Status = "refunded" };
        if (history.Any(r => r.Status == RazorpayRefundStatus.Pending)) return verified with { Status = "refundPending" };
        if (await context.CheckoutRecoveryEvents.AnyAsync(e => e.CheckoutId == id && e.RequestedRefundPaise != null, ct))
            return verified with { Status = "refundRequested" };
        if (await context.CheckoutRecoveryEvents.AnyAsync(e => e.CheckoutId == id && e.Action == "financialReview", ct))
            return verified with { Status = "financialReview" };
        if (processed > 0) return verified with { Status = "assistance" };
        return !staff || action == "retry" ? await VerifyGatewayPaymentAsync(attempt, paymentId, ct) : verified;
    }

    private async Task<(OrderStatusResponse Order, List<GatewayPayment> Payments)> ReadOrderPaymentsAsync(
        RazorpayCheckout attempt, CancellationToken ct)
    {
        var path = $"orders/{attempt.GatewayOrderId}";
        var order = await SendAsync<OrderStatusResponse>(HttpMethod.Get, path, null, ct);
        var list = await SendAsync<OrderPayments>(HttpMethod.Get, path + "/payments", null, ct);
        if (order.Id != attempt.GatewayOrderId || order.Amount != attempt.AmountPaise || order.Currency != Currency ||
            list.Items == null || list.Count != list.Items.Count || list.Items.Any(p => p == null || p.OrderId != order.Id ||
                p.Currency != Currency || p.Amount != order.Amount || !IsGatewayId(p.Id, "pay")) ||
            list.Items.Select(p => p.Id).Distinct().Count() != list.Items.Count)
            throw new HttpRequestException("Razorpay could not verify the checkout's payment attempts.");
        return (order, list.Items);
    }

    private static bool IsUnattempted(OrderStatusResponse order, List<GatewayPayment> payments) =>
        order.Status == "created" && order.AmountPaid == 0 && order.Attempts == 0 && payments.Count == 0;
}

