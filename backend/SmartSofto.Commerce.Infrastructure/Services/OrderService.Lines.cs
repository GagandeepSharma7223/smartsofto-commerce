using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Domain.Models;
using System.Text.Json;
using System.Security.Cryptography;

namespace SmartSofto.Commerce.Infrastructure.Services;

public record LineRequest(int ProductId, Guid RequestId, string? Reason = null, string? Confirmation = null,
    bool Stopped = false, bool? Saleable = null, bool Reject = false);

public partial class OrderService
{
    private const string ReviewLines = "Manual financial review required. Contact support before changing this order.";
    private record Breakdown(int ProductId, string Product, decimal Quantity, decimal Value, decimal DiscountChange,
        decimal DeliveryChange, decimal IncludedTaxChange, decimal Remaining, decimal Refund, bool ApprovalRequired,
        OrderStatus Stage, string? Booking, DateTimeOffset? Booked, long Version, bool Seller);
    private IQueryable<LineCancellation> Changes(int tenant, int id) =>
        _context.LineCancellations.AsNoTracking().Where(e => e.TenantId == tenant && e.OrderId == id);

    private Task<bool> PendingLineAsync(int tenant, int id) => Changes(tenant, id)
        .AnyAsync(e => e.Action == "Requested" && !_context.LineCancellations.Any(d =>
            d.TenantId == tenant && d.OrderId == id && d.RequestId == e.RequestId && d.Action != "Requested"));

    private async Task<bool> LineHoldAsync(int tenant, int id) => await PendingLineAsync(tenant, id) ||
        await Changes(tenant, id).AnyAsync(e => e.Action == "Approved" && !_context.RazorpayRefundIntents.Any(i =>
            i.TenantId == tenant && i.OrderId == id && i.Id == e.RefundId && i.State == RefundIntentState.Processed));

    private Task<List<int>> RemovedAsync(Order order) => Changes(order.TenantId, order.Id)
        .Where(e => e.Action == "Approved").Select(e => e.ProductId).ToListAsync();

    // Recalculate strictly from the accepted checkout. Seller shortages retain the allocated
    // net prices of surviving lines and cannot introduce a charge or withdraw a benefit.
    private static void RemoveProduct(OrderPricingResult pricing, int product, bool seller)
    {
        var original = pricing.Delivery!;
        var zone = pricing.AcceptedZone!;
        if (pricing.Lines.RemoveAll(l => l.ProductId == product) != 1) throw new InvalidOperationException(ReviewLines);
        if (pricing.Lines.Count == 0)
            throw new InvalidOperationException("This is the last product. Confirm full order cancellation separately.");
        if (seller)
        {
            zone = new DeliveryZone { Id = zone.Id, Name = zone.Name, DeliveryCharge = original.DeliveryCharge!.Value,
                GstTreatment = zone.GstTreatment, ServiceGstRate = zone.ServiceGstRate, SacCode = zone.SacCode };
        }
        else if (pricing.AcceptedCoupon is { } terms)
        {
            foreach (var line in pricing.Lines)
            {
                line.DiscountAmount = 0;
                line.LineNet = line.LineGross;
            }
            var eligible = pricing.Lines.Where(l => terms.Eligible.Contains(l.ProductId)).ToArray();
            var applies = eligible.Length > 0 && pricing.Lines.Sum(l => l.LineGross) >= terms.Minimum;
            var waived = terms.Kind == CouponKind.FreeDelivery;
            if (applies && !waived)
                StorefrontPromotions.Allocate(eligible, StorefrontPromotions.CouponDiscount(terms, eligible));
            pricing.Promotion = pricing.Promotion! with { Applied = applies, FreeDelivery = applies && waived };
        }
        pricing.DiscountTotal = pricing.Lines.Sum(l => l.DiscountAmount);
        DeliveryPinSettings.ApplyZone(pricing, original.PinCode, zone, original.Method,
            seller ? original : null);
        if (pricing.Delivery!.MinimumOrderShortfall > 0)
            throw new InvalidOperationException("Below the original delivery minimum. Keep the items or request full order cancellation separately.");
        if (!pricing.Delivery.CanCheckout || pricing.Total <= 0) throw new InvalidOperationException(ReviewLines);
    }

    private static decimal Tax(OrderPricingResult quote) => quote.Delivery!.IncludedGst +
        quote.Lines.Sum(l => l.LineNet - TaxableAmountFromInclusivePrice(l.LineNet, l.GstRate));

    private static Breakdown CalculateLine(Order order, RazorpayCheckout capture, List<LineCancellation> history,
        int product, bool seller, decimal balance)
    {
        OrderPricingResult? q;
        try { q = JsonSerializer.Deserialize<OrderPricingResult>(capture.PricingJson); }
        catch (JsonException) { throw new InvalidOperationException(ReviewLines); }
        if (q?.AcceptedZone == null || q.Delivery?.CanCheckout != true || q.Total != order.TotalAmount ||
            q.Total != capture.AmountPaise / 100m || q.Lines.Count != order.Items.Count ||
            q.Lines.Select(l => l.ProductId).Distinct().Count() != q.Lines.Count ||
            q.Lines.Any(l => !order.Items.Any(i => i.ProductId == l.ProductId && i.Quantity == l.Quantity &&
                i.UnitPrice == l.UnitPrice && i.LineTotal == l.LineNet)) ||
            (q.Promotion?.Applied == true) != (q.AcceptedCoupon != null) ||
            q.DiscountTotal != (q.Promotion?.Discount ?? 0) ||
            q.Total != q.Lines.Sum(l => l.LineNet) + q.Delivery.DeliveryCharge)
            throw new InvalidOperationException(ReviewLines);
        foreach (var prior in history.Where(e => e.Action == "Approved"))
        {
            if (!seller && prior.Seller) throw new InvalidOperationException(ReviewLines);
            RemoveProduct(q, prior.ProductId, prior.Seller);
        }
        if (q.Total != balance) throw new InvalidOperationException(ReviewLines);
        var selected = q.Lines.SingleOrDefault(l => l.ProductId == product)
            ?? throw new InvalidOperationException("Refresh the remaining products.");
        var discount = q.DiscountTotal;
        var delivery = q.Delivery.DeliveryCharge!.Value;
        var tax = Tax(q);
        RemoveProduct(q, product, seller);
        var refund = balance - q.Total;
        if (refund <= 0 || refund > balance || refund != RoundMoney(refund)) throw new InvalidOperationException(ReviewLines);
        return new(product, selected.ProductName ?? "", selected.Quantity, selected.LineGross, q.DiscountTotal - discount,
            delivery - q.Delivery!.DeliveryCharge!.Value, Tax(q) - tax, q.Total, refund, NeedsStoppedConfirmation(order),
            order.Status, order.DeliveryBookingReference, order.DeliveryBookedAtUtc, history.LastOrDefault()?.Id ?? 0, seller);
    }

    public async Task<object?> LineChangeAsync(int tenant, int id, string actor, bool admin, LineRequest? input)
    {
        var query = CancellationOrderQuery(tenant, id, actor, admin);
        if (!await query.AnyAsync()) return null;
        await using var tx = await _context.Database.BeginTransactionAsync();
        await LockOrderAsync(tenant, id);
        var order = await query.AsNoTracking().Include(o => o.Items).SingleOrDefaultAsync();
        if (order == null) return null;
        var history = await Changes(tenant, id).OrderBy(e => e.Id).ToListAsync();
        var pending = history.LastOrDefault()?.Action == "Requested" ? history.Last() : null;
        var approved = history.Where(e => e.Action == "Approved").ToList();
        var intents = await RefundIntents(tenant, id).AsNoTracking().ToListAsync();
        bool Completed(LineCancellation e) => intents.Any(i => i.Id == e.RefundId && i.State == RefundIntentState.Processed);
        if (input == null)
        {
            var lines = order.Items.Where(i => !approved.Any(e => e.ProductId == i.ProductId))
                .Select(i => new { i.ProductId, i.ProductName, i.Quantity }).ToList();
            return new {
                lines, canChange = order.Status is OrderStatus.Pending or OrderStatus.Preparing &&
                    approved.All(Completed) && !await HasActiveCancellationAsync(tenant, id) && !await HasActiveRefundAsync(tenant, id),
                pending = pending == null ? null : new { pending.ProductId, pending.RequestId, reason = admin ? pending.Reason : null },
                history = history.Select(e => {
                    var saved = JsonSerializer.Deserialize<Breakdown>(e.QuoteJson)!;
                    return new { e.ProductId, saved.Product, e.Quantity, e.Action, e.Seller, e.CreatedUtc,
                        saved.Refund, saved.Remaining, reconciled = Completed(e), reason = admin ? e.Reason : null };
                })
            };
        }

        if (input.RequestId == Guid.Empty || input.ProductId <= 0) throw new InvalidOperationException("Refresh the item request.");
        if (history.Any(e => e.RequestId == input.RequestId && (e.ActorId == actor || e.Action != "Requested")))
            throw new InvalidOperationException("Request already recorded. Refresh the order.");
        if (pending != null && (!admin || pending.ProductId != input.ProductId || pending.RequestId != input.RequestId))
            throw new InvalidOperationException("Resolve the open item request first.");
        var seller = admin && pending == null;
        var reason = pending?.Reason ?? input.Reason?.Trim();
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 160 || reason.Any(char.IsControl))
            throw new InvalidOperationException("Provide a short cancellation reason.");
        if (input.Reject)
        {
            if (pending == null || !admin) throw new InvalidOperationException("No matching request.");
            Record("Rejected", pending.InvoiceId, pending.Quantity, pending.QuoteJson, null, false);
            await _context.SaveChangesAsync();
            await tx.CommitAsync();
            return new { outcome = "Request rejected. Items retained." };
        }
        if (order.Status is not (OrderStatus.Pending or OrderStatus.Preparing) || await HasActiveCancellationAsync(tenant, id))
            throw new InvalidOperationException("Order cannot be changed at this stage. Contact support.");
        var payment = await ReadCancellationPaymentAsync(order);
        if (!order.CancellationHistoryKnown || order.AppliedCreditAmount != 0 || order.InvoiceStatus != InvoiceStatus.Paid ||
            order.AmountPaid != order.TotalAmount || payment.Capture is not { } capture || payment.Refundable is not decimal balance ||
            payment.State != CancellationRefundState.Required || payment.Pending != 0 ||
            await HasActiveRefundAsync(tenant, id) || approved.Any(e => !Completed(e)) ||
            intents.Any(i => !approved.Any(e => e.RefundId == i.Id)) ||
            await _context.ConsolidatedInvoiceOrders.AnyAsync(c => c.TenantId == tenant && c.OrderId == id))
            throw new InvalidOperationException(ReviewLines);

        var quote = CalculateLine(order, capture, history, input.ProductId, seller, balance);
        var json = JsonSerializer.Serialize(quote);
        if (pending != null && JsonSerializer.Deserialize<Breakdown>(pending.QuoteJson) != (quote with { Version = history.SkipLast(1).LastOrDefault()?.Id ?? 0 }))
            throw new InvalidOperationException("Terms changed. Reject the request and obtain fresh confirmation.");
        var confirmation = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {
            tenant, id, actor, input.RequestId, reason, quote, capture.Id, capture.InvoiceId
        })));
        if (input.Confirmation == null)
            return new { quote.Product, quote.Quantity, quote.Value, quote.DiscountChange, quote.DeliveryChange,
                quote.IncludedTaxChange, quote.Remaining, quote.Refund, quote.ApprovalRequired, confirmation };
        if (input.Confirmation != confirmation) throw new InvalidOperationException("Order changed. Review a new cancellation preview.");

        var requestOnly = !admin && quote.ApprovalRequired;
        if (admin) RequireFulfillmentStopped(order, input.Stopped);
        if (admin && order.Status == OrderStatus.Preparing && input.Saleable == null)
            throw new InvalidOperationException("Verify product condition before restoring stock.");
        var restock = !requestOnly && (order.Status == OrderStatus.Pending || input.Saleable == true);
        if (restock)
            await _inventoryService.AdjustStock(tenant, quote.ProductId, quote.Quantity, "OrderCancelled",
                "Cancelled product", actor, "Order", id.ToString(), allowNegative: true, useHistoricalQuantity: true);
        Guid? refundId = null;
        if (!requestOnly)
        {
            var intent = NewRefund(order, capture, Guid.NewGuid(), actor, "Item cancellation", checked((long)(quote.Refund * 100m)));
            // Reconciliation only. No live submission until statutory treatment is approved.
            intent.State = RefundIntentState.Review;
            intent.AmountPaise = intent.RequestedPaise;
            _context.RazorpayRefundIntents.Add(intent);
            refundId = intent.Id;
        }
        Record(requestOnly ? "Requested" : "Approved", capture.InvoiceId!.Value, quote.Quantity, json, refundId, restock);
        await _context.SaveChangesAsync();
        await tx.CommitAsync();
        return new { outcome = requestOnly ? "Awaiting staff approval." : "Item cancelled. Refund awaiting financial review." };

        void Record(string action, int invoice, decimal quantity, string snapshot, Guid? refund, bool restored) =>
            _context.LineCancellations.Add(new() {
                TenantId = tenant, OrderId = id, InvoiceId = invoice, ProductId = input.ProductId, Quantity = quantity,
                RequestId = input.RequestId, ActorId = actor, Seller = seller, Action = action, Reason = reason,
                CreatedUtc = DateTime.UtcNow, QuoteJson = snapshot, RefundId = refund, Restocked = restored
            });
    }
}
