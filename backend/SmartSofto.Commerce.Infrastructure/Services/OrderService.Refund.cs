using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Infrastructure.Services;

public partial class OrderService
{
    private IQueryable<RazorpayRefundIntent> RefundIntents(int tenantId, int id) =>
        _context.RazorpayRefundIntents.Where(r => r.TenantId == tenantId && r.OrderId == id);

    private static IQueryable<RazorpayRefundIntent> ActiveRefunds(IQueryable<RazorpayRefundIntent> intents) =>
        intents.Where(r => r.State <= RefundIntentState.Review);

    private Task<bool> HasActiveRefundAsync(int tenantId, int orderId) => RefundIntents(tenantId, orderId).AnyAsync(r =>
        r.State <= RefundIntentState.Review || r.State == RefundIntentState.Failed && _context.RazorpayRefunds.Any(refund =>
            refund.Id == r.ProviderRefundId && refund.CheckoutId == r.CheckoutId && refund.Status == RazorpayRefundStatus.Processed));

    private static RazorpayRefundIntent NewRefund(Order order, RazorpayCheckout capture, Guid id, string userId,
        string reason, long? requestedPaise, Guid? cancellationId = null)
    {
        var receiptHash = SHA256.HashData(Encoding.UTF8.GetBytes($"{order.TenantId}/{order.Id}/{id:D}"));
        var now = DateTime.UtcNow;
        return new RazorpayRefundIntent
        {
            Id = id, TenantId = order.TenantId, OrderId = order.Id, CheckoutId = capture.Id, PaymentId = capture.GatewayPaymentId!,
            Receipt = $"fm_{Convert.ToHexString(receiptHash.AsSpan(0, 16)).ToLowerInvariant()}",
            RequestedByUserId = userId, Reason = reason, RequestedPaise = requestedPaise, CancellationId = cancellationId,
            CreatedUtc = now, NextAttemptUtc = now
        };
    }

    private async Task QueueCancellationRefundAsync(Order order, OrderCancellation cancellation, CancellationPayment payment, string userId)
    {
        if (payment.Capture is not { } capture || payment.Refundable == null)
            return;
        var existing = RefundIntents(order.TenantId, order.Id);
        if (await ActiveRefunds(existing).AnyAsync() || await existing.AnyAsync(r => r.CancellationId == cancellation.Id)) return;
        _context.RazorpayRefundIntents.Add(NewRefund(order, capture, cancellation.Id, userId,
            $"Approved cancellation ({cancellation.Reason})", null, cancellation.Id));
    }

    public async Task<OrderRefundView?> GetRefundsAsync(int tenantId, int id)
    {
        var order = await _context.Orders.AsNoTracking().SingleOrDefaultAsync(o => o.TenantId == tenantId && o.Id == id);
        if (order == null) return null;
        var payment = await ReadCancellationPaymentAsync(order);
        var intents = await RefundIntents(tenantId, id).AsNoTracking().OrderByDescending(r => r.CreatedUtc)
            .Select(r => new
            {
                r.Id, r.State, r.AmountPaise, r.RequestedPaise, r.ProviderRefundId, r.CreatedUtc, r.LastCheckedUtc,
                InProviderBalance = _context.RazorpayRefunds.Any(p => p.CheckoutId == r.CheckoutId && p.PaymentId == r.PaymentId
                    && p.Id == r.ProviderRefundId && (p.Status == RazorpayRefundStatus.Pending || p.Status == RazorpayRefundStatus.Processed))
            }).ToListAsync();
        var summary = intents.Select(r => new RefundIntentView(r.Id, r.State, (r.AmountPaise ?? r.RequestedPaise) / 100m
            ?? (r.State <= RefundIntentState.Review ? payment.Refundable : null), r.ProviderRefundId, r.CreatedUtc, r.LastCheckedUtc)).ToList();
        var held = intents.Where(r => r.State <= RefundIntentState.Review && !r.InProviderBalance)
            .Sum(r => (r.AmountPaise ?? r.RequestedPaise) / 100m ?? payment.Refundable ?? 0m);
        var available = payment.Refundable is decimal balance ? (decimal?)Math.Max(0m, balance - held) : null;
        var cancellationApproved = await Cancellations(order).AnyAsync(c => c.State == CancellationState.Approved);
        return new(payment.Capture?.AmountPaise / 100m, payment.Processed, payment.Pending, available,
            order.Status != OrderStatus.Cancelled && payment.Capture != null && available > 0
                && payment.Pending == 0 && !await LineHoldAsync(tenantId, id) && !await HasActiveRefundAsync(tenantId, id),
            false, cancellationApproved, payment.State, summary);
    }

    public async Task<OrderRefundView?> RequestRefundAsync(int tenantId, int id, string userId, RequestOrderRefund request)
    {
        var reason = request.Reason?.Trim();
        if (request.RequestId == Guid.Empty || string.IsNullOrWhiteSpace(reason) || reason.Length > 200)
            throw new InvalidOperationException("Enter a refund reason and submit a valid request.");
        if (request.Amount is decimal amount) FinancialWrite.ValidateAmount(amount, "Refund amount");
        await using var transaction = await _context.Database.BeginTransactionAsync();
        await LockOrderAsync(tenantId, id);
        var order = await _context.Orders.SingleOrDefaultAsync(o => o.TenantId == tenantId && o.Id == id);
        if (order == null) return null;
        var intents = RefundIntents(tenantId, id);
        var repeat = await intents.SingleOrDefaultAsync(r => r.Id == request.RequestId);
        if (repeat != null)
        {
            if (repeat.RequestedPaise != request.Amount * 100m || repeat.Reason != reason)
                throw new InvalidOperationException("This refund request was already recorded with different details.");
            return await GetRefundsAsync(tenantId, id);
        }
        if (await LineHoldAsync(tenantId, id) || await HasActiveRefundAsync(tenantId, id))
            throw new InvalidOperationException("Reconcile the active refund before starting another.");
        var payment = await ReadCancellationPaymentAsync(order);
        if (order.Status == OrderStatus.Cancelled || payment.Capture == null || payment.Pending > 0 || payment.Refundable is not > 0)
            throw new InvalidOperationException("There is no eligible captured balance. Reconcile any pending or uncertain amounts first.");
        if (request.Amount > payment.Refundable)
            throw new InvalidOperationException("The refund exceeds the remaining captured balance.");
        if (request.Amount.HasValue && await Cancellations(order).AnyAsync(c => c.State == CancellationState.Approved))
            throw new InvalidOperationException("Use a full remaining refund for an approved cancellation.");
        _context.RazorpayRefundIntents.Add(NewRefund(order, payment.Capture, request.RequestId, userId, reason,
            request.Amount.HasValue ? checked((long)(request.Amount.Value * 100m)) : null));
        await _context.SaveChangesAsync();
        await transaction.CommitAsync();
        return await GetRefundsAsync(tenantId, id);
    }

    public async Task<bool> RecheckRefundAsync(int tenantId, int id, Guid refundId)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync();
        await LockOrderAsync(tenantId, id);
        var refund = await ActiveRefunds(RefundIntents(tenantId, id)).SingleOrDefaultAsync(r => r.Id == refundId);
        if (refund == null) return false;
        var reviewOnly = await Changes(tenantId, id).AnyAsync(e => e.RefundId == refundId);
        await ActiveRefunds(RefundIntents(tenantId, id)).Where(r => r.Id == refundId)
            .ExecuteUpdateAsync(update => update.SetProperty(r => r.NextAttemptUtc, DateTime.UtcNow)
                .SetProperty(r => r.State, r => reviewOnly || r.State != RefundIntentState.Review ? r.State
                    : r.FirstSubmittedUtc == null ? RefundIntentState.Queued : RefundIntentState.Ambiguous));
        await transaction.CommitAsync();
        return true;
    }

    internal async Task<bool> PrepareRefundSubmissionAsync(RazorpayRefundIntent intent, long providerProcessedPaise,
        CancellationToken ct)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        await LockOrderAsync(intent.TenantId, intent.OrderId);
        var order = await _context.Orders.SingleAsync(o => o.TenantId == intent.TenantId && o.Id == intent.OrderId, ct);
        var payment = await ReadCancellationPaymentAsync(order);
        var approval = await Cancellations(order).AsNoTracking().SingleOrDefaultAsync(c => c.State == CancellationState.Approved, ct);
        var remaining = payment.Refundable == null ? 0 : checked((long)(payment.Refundable.Value * 100m));
        var amount = intent.AmountPaise ?? intent.RequestedPaise ?? remaining;
        // Operational line adjustments are reconciliation-only, even after a manual recheck.
        var eligible = !await Changes(intent.TenantId, intent.OrderId).AnyAsync(e => e.RefundId == intent.Id, ct)
            && order.Status != OrderStatus.Cancelled && payment.Capture?.Id == intent.CheckoutId
            && payment.Processed * 100m == providerProcessedPaise && payment.Pending == 0 && amount > 0 && amount <= remaining
            && (intent.CancellationId == null || intent.CancellationId == approval?.Id)
            && (approval == null || ((!NeedsStoppedConfirmation(order) || approval.FulfillmentStopped)
                && (amount == remaining || intent.CancellationId == null && intent.CreatedUtc <= approval.DecidedAtUtc)));
        if (eligible)
        {
            intent.AmountPaise = amount;
            intent.RequestJson ??= JsonSerializer.Serialize(new { amount, speed = "normal", receipt = intent.Receipt });
            intent.FirstSubmittedUtc ??= DateTime.UtcNow;
            intent.State = RefundIntentState.Submitting;
        }
        else intent.State = RefundIntentState.Review;
        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return eligible;
    }

    internal async Task AdvanceApprovedCancellationAsync(RazorpayRefundIntent intent, CancellationToken ct)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        await LockOrderAsync(intent.TenantId, intent.OrderId);
        var order = await _context.Orders.Include(o => o.Items).SingleAsync(o => o.TenantId == intent.TenantId && o.Id == intent.OrderId, ct);
        if (order.Status is OrderStatus.Delivered or OrderStatus.Cancelled) return;
        var approval = await Cancellations(order).SingleOrDefaultAsync(c => c.State == CancellationState.Approved, ct);
        if (approval == null || NeedsStoppedConfirmation(order) && !approval.FulfillmentStopped) return;
        var payment = await ReadCancellationPaymentAsync(order);
        if (payment.Capture?.Id != intent.CheckoutId) return;
        var actor = approval.DecidedByUserId ?? approval.RequestedByUserId;
        if (payment.State == CancellationRefundState.Processed)
        {
            var inventoryActor = await _context.Users.AnyAsync(u => u.TenantId == order.TenantId && u.Id == actor, ct) ? actor : null;
            await ApplyOrderStatusAsync(order, OrderStatus.Cancelled, inventoryActor);
            CompleteCancellation(approval, actor);
        }
        else if (intent.State == RefundIntentState.Processed)
        {
            await _context.SaveChangesAsync(ct);
            await QueueCancellationRefundAsync(order, approval, payment, actor);
        }
        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
