using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Infrastructure.Services;

public sealed record RecordOperation(Guid RequestId, long LastId, OperationType Kind, string Note,
    DeliveryIssue? Issue = null, DeliveryNext? Next = null, string? ContactOutcome = null,
    DateTimeOffset? AttemptAt = null, DateTimeOffset? RescheduledFor = null,
    Disposition? Disposition = null, int? ProductId = null, decimal? Quantity = null);

public partial class OrderService
{
    private IQueryable<OrderOperation> Operations(int tenant, int orderId) =>
        _context.OrderOperations.AsNoTracking().Where(e => e.TenantId == tenant && e.OrderId == orderId);

    private async Task<string?> FulfillmentHoldAsync(Order order)
    {
        if (await LineHoldAsync(order.TenantId, order.Id)) return "Resolve the item request or reconcile its exact refund first.";
        if (await HasActiveCancellationAsync(order.TenantId, order.Id)) return "Resolve the active cancellation first.";
        if (await HasActiveRefundAsync(order.TenantId, order.Id)) return "Reconcile the open refund first.";
        if (order.Status == OrderStatus.OutForDelivery && await Operations(order.TenantId, order.Id)
            .OrderByDescending(e => e.Id).Select(e => (OperationType?)e.Kind).FirstOrDefaultAsync() == OperationType.DeliveryIssue)
            return "Resolve the delivery exception before confirming delivery.";
        if (order.PaymentMethod != PaymentMethod.Razorpay)
            return await _context.RazorpayCheckouts.AnyAsync(c => c.TenantId == order.TenantId && c.OrderId == order.Id)
                ? "Review the payment method and linked checkout." : null;
        var payment = await ReadCancellationPaymentAsync(order);
        if (order.InvoiceStatus != InvoiceStatus.Paid || order.AmountPaid != order.TotalAmount || payment.Capture == null)
            return "Reconcile the Razorpay capture before changing order status.";
        if (payment.Pending > 0) return "Wait for the pending refund to reconcile.";
        return payment.Refundable <= 0 ? "A fully refunded Razorpay order cannot advance in fulfillment." : null;
    }

    public async Task<object> PackingAsync(int tenant, DateOnly? date)
    {
        var day = date ?? DateOnly.FromDateTime(GetBusinessToday());
        var start = day.ToDateTime(TimeOnly.MinValue);
        var orders = await _context.Orders.AsNoTracking().Include(o => o.Items)
            .Where(o => o.TenantId == tenant && o.OrderDate == start &&
                (o.Status == OrderStatus.Pending || o.Status == OrderStatus.Preparing))
            .OrderBy(o => o.Id).ToListAsync();
        var lines = new List<object>();
        var productIds = orders.SelectMany(GetOrderLines).Select(x => x.ProductId).Distinct().ToArray();
        var packs = await _context.Products.AsNoTracking().Where(p => p.TenantId == tenant && productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.PackLabel);
        foreach (var order in orders)
        {
            if (await FulfillmentHoldAsync(order) != null) continue;
            var removed = await RemovedAsync(order);
            foreach (var line in GetOrderLines(order).Where(l => !removed.Contains(l.ProductId)))
            {
                var item = order.Items.FirstOrDefault(i => i.ProductId == line.ProductId);
                lines.Add(new { order.Id, order.OrderNumber, order.Status, line.ProductId, line.Quantity,
                    name = item?.ProductName ?? order.ProductName, unit = item?.Unit.ToString(),
                    pack = packs.GetValueOrDefault(line.ProductId) });
            }
        }
        return new { day, lines };
    }

    public async Task<object?> OperationsAsync(int tenant, int id)
    {
        var order = await _context.Orders.AsNoTracking().Include(o => o.Items)
            .SingleOrDefaultAsync(o => o.TenantId == tenant && o.Id == id);
        if (order == null) return null;
        var history = await Operations(tenant, id).OrderByDescending(e => e.Id).ToListAsync();
        var cancelledAfterPreparation = order.Status == OrderStatus.Cancelled &&
            await _context.OrderStatusChanges.AnyAsync(c => c.TenantId == tenant && c.OrderId == id &&
                c.NewStatus == OrderStatus.Cancelled && c.PreviousStatus != OrderStatus.Pending);
        var staff = await StaffDisplayNamesAsync(tenant, history.Select(entry => entry.ActorId));
        return new { history, staff, cancelledAfterPreparation, hold = await FulfillmentHoldAsync(order) };
    }

    public async Task<bool> RecordOperationAsync(int tenant, int id, string actor, RecordOperation input)
    {
        if (input.RequestId == Guid.Empty || !Enum.IsDefined(input.Kind) || string.IsNullOrWhiteSpace(actor) ||
            string.IsNullOrWhiteSpace(input.Note) || input.Note.Length > 500)
            throw new InvalidOperationException("Enter the staff notes or resolution (up to 500 characters).");
        await using var tx = await _context.Database.BeginTransactionAsync();
        await LockOrderAsync(tenant, id);
        var order = await _context.Orders.Include(o => o.Items).SingleOrDefaultAsync(o => o.TenantId == tenant && o.Id == id);
        if (order == null) return false;
        var entries = await Operations(tenant, id).OrderByDescending(e => e.Id).ToListAsync();
        var latest = entries.FirstOrDefault();
        if (entries.Any(e => e.RequestId == input.RequestId) || input.LastId != (latest?.Id ?? 0))
            throw new InvalidOperationException("The history changed or this action was recorded. Refresh the order.");
        var issue = input.Kind == OperationType.DeliveryIssue;
        var disposition = input.Kind == OperationType.Disposition;
        if (!issue && (input.Issue != null || input.Next != null || input.ContactOutcome != null ||
            input.AttemptAt != null || input.RescheduledFor != null) ||
            !disposition && (input.Disposition != null || input.ProductId != null || input.Quantity != null))
            throw new InvalidOperationException("Check the fields for this action.");
        if (disposition)
        {
            if (order.Status != OrderStatus.Cancelled || !await _context.OrderStatusChanges.AnyAsync(c =>
                c.TenantId == tenant && c.OrderId == id && c.NewStatus == OrderStatus.Cancelled &&
                c.PreviousStatus != OrderStatus.Pending))
                throw new InvalidOperationException("Record disposition here only after a prepared or dispatched order is cancelled.");
            var removed = await RemovedAsync(order);
            var remaining = GetOrderLines(order).Where(l => !removed.Contains(l.ProductId)).Where(l => l.ProductId == input.ProductId).Sum(l => l.Quantity)
                - entries.Where(e => e.ProductId == input.ProductId).Sum(e => e.Quantity ?? 0);
            if (input.Disposition is not { } reason || !Enum.IsDefined(reason) || input.Quantity is not decimal quantity ||
                quantity <= 0 || quantity > remaining || decimal.Round(quantity, 3) != quantity)
                throw new InvalidOperationException("Choose a disposition and a quantity within the remaining order quantity.");
        }
        else
        {
            if (order.Status != OrderStatus.OutForDelivery)
                throw new InvalidOperationException("Only dispatched orders can have delivery attempts.");
            if (issue)
            {
                if (input.Issue is not { } reason || !Enum.IsDefined(reason) || input.Next is not { } next || !Enum.IsDefined(next)
                    || string.IsNullOrWhiteSpace(input.ContactOutcome) || input.ContactOutcome.Length > 300
                    || input.AttemptAt is not { } attempt || attempt > DateTimeOffset.UtcNow || attempt.UtcDateTime < order.CreatedAt
                    || (next == DeliveryNext.Reschedule) != input.RescheduledFor.HasValue || input.RescheduledFor <= attempt)
                    throw new InvalidOperationException("Check the attempt time, contact outcome, reason and next action. Reschedule after the attempt.");
            }
            else if (latest?.Kind != OperationType.DeliveryIssue || await HasActiveCancellationAsync(tenant, id))
                throw new InvalidOperationException("Resolve an open delivery issue before resuming, with no outstanding cancellation.");
        }
        _context.OrderOperations.Add(new() {
            TenantId = tenant, OrderId = id, ActorId = actor, RequestId = input.RequestId, Kind = input.Kind,
            AttemptAt = input.AttemptAt?.ToUniversalTime(), RescheduledFor = input.RescheduledFor?.ToUniversalTime(),
            Issue = input.Issue, Next = input.Next, ContactOutcome = input.ContactOutcome?.Trim(),
            ProductId = input.ProductId, Quantity = input.Quantity, Disposition = input.Disposition,
            Note = input.Note.Trim(), CreatedUtc = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();
        await tx.CommitAsync();
        return true;
    }
}

