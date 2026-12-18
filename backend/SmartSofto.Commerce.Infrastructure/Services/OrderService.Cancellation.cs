using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Infrastructure.Services;

public partial class OrderService
{
    private sealed record CancellationPayment(CancellationRefundState State, decimal? Refundable = null,
        decimal Processed = 0, decimal Pending = 0, RazorpayCheckout? Capture = null)
    {
        public bool CanComplete => State is CancellationRefundState.NotRequired or CancellationRefundState.Processed;
    }

    public async Task<OrderCancellationView?> GetCancellationAsync(int tenantId, int id, string userId, bool isAdmin)
    {
        var order = await CancellationOrderQuery(tenantId, id, userId, isAdmin).AsNoTracking().SingleOrDefaultAsync();
        return order == null ? null : await CancellationViewAsync(order, isAdmin);
    }

    public async Task<OrderCancellationView?> RequestCancellationAsync(int tenantId, int id, string userId, bool isAdmin,
        RequestCancellation request)
    {
        if (request.RequestId == Guid.Empty || !Enum.IsDefined(request.Reason))
            throw new InvalidOperationException("Select a cancellation reason and submit a valid request.");
        // Check visibility first, and check again after taking the order/client locks.
        var orderQuery = CancellationOrderQuery(tenantId, id, userId, isAdmin);
        if (!await orderQuery.AnyAsync()) return null;
        await using var transaction = await _context.Database.BeginTransactionAsync();
        await LockOrderAsync(tenantId, id);
        var order = await orderQuery.Include(o => o.Items).SingleOrDefaultAsync();
        if (order == null) return null;

        if (await Cancellations(order).AnyAsync(r => r.Id == request.RequestId))
            return await CancellationViewAsync(order, isAdmin);
        var active = await Cancellations(order).SingleOrDefaultAsync(r => r.State == CancellationState.Requested || r.State == CancellationState.Approved);
        if (active != null) return await CancellationViewAsync(order, isAdmin);
        if (order.Status is OrderStatus.Delivered or OrderStatus.Cancelled || (!isAdmin && order.Status == OrderStatus.OutForDelivery))
            throw new InvalidOperationException("This order cannot be cancelled here. Contact support for help.");

        var payment = await ReadCancellationPaymentAsync(order);
        if (isAdmin) RequireFulfillmentStopped(order, request.FulfillmentStopped);
        var cancellation = NewCancellation(order, userId, request);
        _context.OrderCancellations.Add(cancellation);
        await SuppressPendingOrderEmailsAsync(order, CustomerEmailKind.CancellationRejected);
        if (isAdmin || CanAutoApprove(order, payment))
        {
            ApproveCancellation(cancellation, userId, isAdmin && request.FulfillmentStopped, null);
            if (payment.State == CancellationRefundState.NotRequired)
            {
                await ApplyOrderStatusAsync(order, OrderStatus.Cancelled, userId);
                CompleteCancellation(cancellation, userId);
            }
            else await QueueCancellationRefundAsync(order, cancellation, payment, userId);
        }
        await QueueCancellationEmailAsync(order, cancellation, !payment.CanComplete && payment.Capture != null);
        await _context.SaveChangesAsync();
        await transaction.CommitAsync();
        return await CancellationViewAsync(order, isAdmin);
    }

    public async Task<OrderCancellationView?> DecideCancellationAsync(int tenantId, int id, string userId, Guid requestId,
        DecideCancellation decision)
    {
        if (!Enum.IsDefined(decision.Decision)) throw new InvalidOperationException("Choose a valid cancellation decision.");
        await using var transaction = await _context.Database.BeginTransactionAsync();
        await LockOrderAsync(tenantId, id);
        var order = await CancellationOrderQuery(tenantId, id, userId, true).Include(o => o.Items).SingleOrDefaultAsync();
        if (order == null) return null;
        var cancellation = await Cancellations(order).SingleOrDefaultAsync(r => r.Id == requestId);
        if (cancellation == null) return null;
        if (IsRepeatDecision(cancellation.State, decision.Decision))
            return await CancellationViewAsync(order, true);
        var refundRequired = false;

        if (decision.Decision == CancellationDecision.Reject)
        {
            if (cancellation.State != CancellationState.Requested)
                throw new InvalidOperationException("Only a requested cancellation can be rejected.");
            if (string.IsNullOrWhiteSpace(decision.Note)) throw new InvalidOperationException("Enter a reason for rejecting the request.");
            cancellation.State = CancellationState.Rejected;
            cancellation.DecisionNote = decision.Note.Trim();
            cancellation.DecidedAtUtc = DateTime.UtcNow;
            cancellation.DecidedByUserId = userId;
        }
        else
        {
            if (order.Status is OrderStatus.Delivered or OrderStatus.Cancelled)
                throw new InvalidOperationException("This order cannot change to Cancelled. Preserve its fulfillment history and reconcile any refund separately.");
            var payment = await ReadCancellationPaymentAsync(order);
            refundRequired = !payment.CanComplete && payment.Capture != null;
            var canComplete = payment.CanComplete && !await HasActiveRefundAsync(tenantId, id);
            if (decision.Decision == CancellationDecision.Approve)
            {
                if (cancellation.State != CancellationState.Requested)
                    throw new InvalidOperationException("Only a requested cancellation can be approved.");
                RequireFulfillmentStopped(order, decision.FulfillmentStopped);
                ApproveCancellation(cancellation, userId, decision.FulfillmentStopped, decision.Note?.Trim());
            }
            else if (cancellation.State != CancellationState.Approved || !canComplete)
            {
                throw new InvalidOperationException("Approve cancellation and reconcile the full payment refund before completing it.");
            }
            if (canComplete && (decision.Decision == CancellationDecision.Complete || payment.State == CancellationRefundState.NotRequired))
            {
                RequireFulfillmentStopped(order, cancellation.FulfillmentStopped);
                await ApplyOrderStatusAsync(order, OrderStatus.Cancelled, userId);
                CompleteCancellation(cancellation, userId);
            }
            else if (decision.Decision == CancellationDecision.Approve)
                await QueueCancellationRefundAsync(order, cancellation, payment, userId);
        }
        await SuppressPendingOrderEmailsAsync(order, CustomerEmailKind.CancellationRequested);
        await QueueCancellationEmailAsync(order, cancellation, refundRequired);
        await _context.SaveChangesAsync();
        await transaction.CommitAsync();
        return await CancellationViewAsync(order, true);
    }

    private async Task QueueCancellationEmailAsync(Order order, OrderCancellation cancellation, bool refundRequired)
    {
        var kind = cancellation.State switch
        {
            CancellationState.Requested => CustomerEmailKind.CancellationRequested,
            CancellationState.Rejected => CustomerEmailKind.CancellationRejected,
            CancellationState.Approved when refundRequired => CustomerEmailKind.CancellationRefundRequired,
            _ => (CustomerEmailKind?)null
        };
        if (kind is { } emailKind) await QueueOrderEmailAsync(order, emailKind, cancellation.Id);
    }

    private IQueryable<Order> CancellationOrderQuery(int tenantId, int id, string userId, bool isAdmin) =>
        _context.Orders.Where(o => o.TenantId == tenantId && o.Id == id &&
            (isAdmin || _context.Clients.Any(c => c.Id == o.ClientId && c.TenantId == tenantId && c.UserId == userId && c.IsActive)));

    private IQueryable<OrderCancellation> Cancellations(Order order) =>
        _context.OrderCancellations.Where(c => c.TenantId == order.TenantId && c.OrderId == order.Id);

    private Task<bool> HasActiveCancellationAsync(int tenantId, int id) =>
        _context.OrderCancellations.AnyAsync(c => c.TenantId == tenantId && c.OrderId == id &&
            (c.State == CancellationState.Requested || c.State == CancellationState.Approved));

    private static bool HasDeliveryBooking(Order order) =>
        order.DeliveryBookingReference != null || order.DeliveryBookedAtUtc != null;

    private static bool NeedsStoppedConfirmation(Order order) =>
        HasDeliveryBooking(order) || order.Status is OrderStatus.Preparing or OrderStatus.OutForDelivery;

    private static void RequireFulfillmentStopped(Order order, bool stopped)
    {
        if (NeedsStoppedConfirmation(order) && !stopped)
            throw new InvalidOperationException("Confirm that preparation or delivery has stopped and any booking is resolved.");
    }

    private static bool CanAutoApprove(Order order, CancellationPayment payment) =>
        order.Status == OrderStatus.Pending && order.CancellationHistoryKnown && !HasDeliveryBooking(order)
        && order.AppliedCreditAmount == 0 && payment.State is (CancellationRefundState.NotRequired
            or CancellationRefundState.Required or CancellationRefundState.Processed);

    private static OrderCancellation NewCancellation(Order order, string userId, RequestCancellation request) => new()
    {
        TenantId = order.TenantId, OrderId = order.Id, Id = request.RequestId,
        Reason = request.Reason, Comment = request.Comment?.Trim(), RequestedByUserId = userId, RequestedAtUtc = DateTime.UtcNow
    };

    private static void ApproveCancellation(OrderCancellation cancellation, string userId, bool stopped, string? note)
    {
        cancellation.State = CancellationState.Approved;
        cancellation.DecidedAtUtc = DateTime.UtcNow;
        cancellation.DecidedByUserId = userId;
        cancellation.FulfillmentStopped = stopped;
        cancellation.DecisionNote = note;
    }

    private static void CompleteCancellation(OrderCancellation cancellation, string userId)
    {
        cancellation.State = CancellationState.Completed;
        cancellation.CompletedAtUtc = DateTime.UtcNow;
        cancellation.CompletedByUserId = userId;
    }

    private static bool IsRepeatDecision(CancellationState state, CancellationDecision decision) => (state, decision) is
        (CancellationState.Rejected, CancellationDecision.Reject) or
        (CancellationState.Approved or CancellationState.Completed, CancellationDecision.Approve) or
        (CancellationState.Completed, CancellationDecision.Complete);

    private async Task<OrderCancellationView> CancellationViewAsync(Order order, bool isAdmin)
    {
        var history = await Cancellations(order).AsNoTracking().OrderByDescending(c => c.RequestedAtUtc).ThenByDescending(c => c.Id)
            .Select(c => new CancellationHistoryEntry(c.Id, c.State, c.Reason, c.Comment, c.RequestedAtUtc,
                c.DecidedAtUtc, c.CompletedAtUtc, c.DecisionNote, isAdmin ? c.RequestedByUserId : null,
                isAdmin ? c.DecidedByUserId : null, isAdmin ? c.CompletedByUserId : null)).ToListAsync();
        var active = history.FirstOrDefault(c => c.State is CancellationState.Requested or CancellationState.Approved);
        var payment = await ReadCancellationPaymentAsync(order);
        var intentState = await _context.RazorpayRefundIntents.Where(i => i.TenantId == order.TenantId && i.OrderId == order.Id)
            .OrderByDescending(i => i.CreatedUtc).Select(i => (RefundIntentState?)i.State).FirstOrDefaultAsync();
        var refundState = intentState switch
        {
            RefundIntentState.Queued when payment.State == CancellationRefundState.Required => CancellationRefundState.Queued,
            RefundIntentState.Submitting => CancellationRefundState.Submitting,
            RefundIntentState.Pending => CancellationRefundState.Pending,
            RefundIntentState.Ambiguous => CancellationRefundState.Ambiguous,
            RefundIntentState.Review => CancellationRefundState.ReconciliationRequired,
            RefundIntentState.Failed when !payment.CanComplete => CancellationRefundState.Failed,
            RefundIntentState.Processed when active == null && payment.Processed > 0 => CancellationRefundState.Processed,
            _ => payment.State
        };
        var (action, message) = (order.Status, active?.State) switch
        {
            (OrderStatus.Cancelled, _) => (CancellationAction.Unavailable, "This order was cancelled."),
            (OrderStatus.Delivered, _) => (CancellationAction.Support, "Contact support for a refund or a product issue. The order remains delivered."),
            (_, CancellationState.Requested) => (CancellationAction.Unavailable, "Cancellation is awaiting admin review."),
            (_, CancellationState.Approved) => (CancellationAction.Unavailable, "Cancellation is approved. Fulfillment is on hold until cancellation is completed."),
            (OrderStatus.OutForDelivery, _) => (CancellationAction.Support, "This order is out for delivery. Contact support for help."),
            _ when CanAutoApprove(order, payment) => (CancellationAction.Automatic,
                payment.State == CancellationRefundState.NotRequired ? "This order can be cancelled now." : "Cancellation will be approved and completed after the refund is reconciled."),
            _ => (CancellationAction.Request, "This order needs admin review before it can be cancelled.")
        };
        return new(action, message, isAdmin && active == null && order.Status is not (OrderStatus.Delivered or OrderStatus.Cancelled),
            NeedsStoppedConfirmation(order), isAdmin && active?.State == CancellationState.Approved && payment.CanComplete
                && !await HasActiveRefundAsync(order.TenantId, order.Id),
            order.InvoiceStatus, refundState, payment.Refundable, payment.Processed, payment.Pending, history);
    }

    private async Task<CancellationPayment> ReadCancellationPaymentAsync(Order order)
    {
        var review = new CancellationPayment(CancellationRefundState.ReconciliationRequired);
        var checkouts = _context.RazorpayCheckouts.AsNoTracking().Where(c =>
            c.TenantId == order.TenantId && c.OrderId == order.Id);
        if (order.PaymentMethod != PaymentMethod.Razorpay)
        {
            if (order.AmountPaid != 0 || (order.InvoiceStatus != InvoiceStatus.Unpaid && order.AppliedCreditAmount <= 0)
                || await checkouts.AnyAsync()
                || await _context.InvoicePaymentAllocations.AnyAsync(a => a.TenantId == order.TenantId
                    && a.ClientId == order.ClientId && a.SourcePaymentInvoiceId != null
                    && (a.TargetInvoice!.OrderId == order.Id || a.SourcePaymentInvoice!.OrderId == order.Id
                        || _context.ConsolidatedInvoiceOrders.Any(link => link.TenantId == order.TenantId
                            && link.InvoiceId == a.TargetInvoiceId && link.OrderId == order.Id))))
                return review;
            return new(CancellationRefundState.NotRequired, 0);
        }

        var linked = await checkouts.Take(2).ToListAsync();
        if (linked.Count != 1) return review;
        var checkout = linked[0];
        if (checkout.GatewayPaymentId is not string paymentId || checkout.ClientId != order.ClientId
            || checkout.InvoiceId == null || checkout.AmountPaise <= 0)
            return review;
        int receiptId;
        try { receiptId = await RazorpayCheckoutService.ReconcilePaymentReceiptAsync(_context, checkout, order.Id, paymentId, default); }
        catch (InvalidOperationException) { return review; }
        var refunds = await _context.RazorpayRefunds.AsNoTracking().Where(r => r.CheckoutId == checkout.Id && r.PaymentId == paymentId)
            .Select(r => new { r.Status, r.AmountPaise, r.PaymentInvoiceId }).ToListAsync();
        var processed = refunds.Where(r => r.Status == RazorpayRefundStatus.Processed && r.PaymentInvoiceId == receiptId).Sum(r => r.AmountPaise);
        var pending = refunds.Where(r => r.Status == RazorpayRefundStatus.Pending).Sum(r => r.AmountPaise);
        if (order.AmountPaid * 100 != checkout.AmountPaise || order.AppliedCreditAmount != 0 || refunds.Any(r => r.PaymentInvoiceId != receiptId)
            || processed > checkout.AmountPaise || pending > checkout.AmountPaise - processed
            || await _context.OrderAdjustments.AnyAsync(a => a.OrderId == order.Id && a.TenantId == order.TenantId))
            return review with { Processed = processed / 100m, Pending = pending / 100m };

        var remaining = checkout.AmountPaise - processed;
        var state = remaining == 0 ? CancellationRefundState.Processed : pending > 0 ? CancellationRefundState.Pending
            : refunds.Any(r => r.Status == RazorpayRefundStatus.Failed) ? CancellationRefundState.Failed : CancellationRefundState.Required;
        return new(state, (remaining - pending) / 100m, processed / 100m, pending / 100m, checkout);
    }
}
