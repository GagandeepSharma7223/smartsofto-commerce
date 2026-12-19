using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure;

namespace SmartSofto.Commerce.Api.Services;

internal sealed record OrderEmailContent(TransactionalMessage? Message = null, int? InvoiceId = null, bool Wait = false)
{
    internal static async Task<OrderEmailContent> PrepareAsync(IServiceProvider services, ApplicationDbContext db,
        CustomerEmail email, TransactionalEmail template, string greeting, Uri origin, CancellationToken ct)
    {
        var orders = services.GetRequiredService<IOrderService>();
        var order = email.OrderId is int orderId ? await orders.GetOrderAsync(email.TenantId, orderId, email.UserId, isAdmin: false, includeDeliveryPhone: false) : null;
        if (email.OrderId.HasValue && (order == null || !await db.Clients.AnyAsync(c => c.TenantId == email.TenantId
            && c.Id == order.ClientId && c.UserId == email.UserId && c.IsActive, ct))) return new();

        var orderLink = new Uri(origin, order == null ? "/orders" : $"/order/{order.Id}");
        var action = order == null ? "View Orders" : "View Order";
        if (email.Kind is CustomerEmailKind.Refund or CustomerEmailKind.RefundProcessing or CustomerEmailKind.RefundFailed)
        {
            if (email.Kind == CustomerEmailKind.Refund && email.RefundId?.StartsWith("manual-", StringComparison.Ordinal) == true)
            {
                if (order == null || !Guid.TryParseExact(email.RefundId[7..], "N", out var id)) return new();
                var record = await db.ManualRefunds.AsNoTracking().SingleOrDefaultAsync(r =>
                    r.TenantId == email.TenantId && r.OrderId == order.Id && r.Id == id, ct);
                if (record == null) return new();
                return new(template.Compose("Refund recorded", $"{greeting}, our team confirmed the return of funds.",
                    (action, orderLink.AbsoluteUri), [("Order", order.OrderNumber),
                    ("Refund amount", TransactionalEmail.Money(record.Amount)), ("Method", record.Method.ToString()),
                    ("Refund date", record.RefundDate.ToString("dd MMM yyyy", CultureInfo.InvariantCulture))],
                    status: "Confirmed by staff", storefront: origin));
            }
            var expected = email.Kind switch
            {
                CustomerEmailKind.RefundProcessing => RazorpayRefundStatus.Pending,
                CustomerEmailKind.RefundFailed => RazorpayRefundStatus.Failed,
                _ => RazorpayRefundStatus.Processed
            };
            var refund = await db.RazorpayRefunds.AsNoTracking().Where(r => r.Id == email.RefundId
                && r.Status == expected && r.Checkout.GatewayPaymentId == r.PaymentId
                && r.Checkout.TenantId == email.TenantId && r.Checkout.UserId == email.UserId && r.Checkout.OrderId == email.OrderId
                && db.Clients.Any(c => c.TenantId == email.TenantId && c.Id == r.Checkout.ClientId && c.UserId == email.UserId && c.IsActive))
                .Select(r => new { r.Id, r.AmountPaise, r.CheckoutId, r.PaymentId, Capture = r.Checkout.AmountPaise, r.ObservedUtc }).SingleOrDefaultAsync(ct);
            if (refund == null) return new();
            if (email.Kind != CustomerEmailKind.Refund)
            {
                if (order == null || await db.RazorpayRefunds.Where(r => r.CheckoutId == refund.CheckoutId
                    && r.PaymentId == refund.PaymentId && r.Status == RazorpayRefundStatus.Processed)
                    .SumAsync(r => (long?)r.AmountPaise, ct) >= refund.Capture) return new();
                if (email.Kind == CustomerEmailKind.RefundFailed && await db.RazorpayRefundIntents.AnyAsync(i =>
                    i.TenantId == email.TenantId && i.OrderId == order.Id && i.CheckoutId == refund.CheckoutId
                    && i.AmountPaise == refund.AmountPaise && i.ProviderRefundId != refund.Id
                    && i.CreatedUtc > refund.ObservedUtc && i.State != RefundIntentState.Failed, ct)) return new();
                return new(RefundUpdate(template, email.Kind, greeting, order.OrderNumber, refund.Id,
                    refund.AmountPaise, email.FullyRefunded, orderLink, origin));
            }
            var title = email.FullyRefunded ? "Full refund processed" : "Partial refund processed";
            List<(string, string)> details = [("Refund reference", refund.Id), ("Refund amount", TransactionalEmail.Money(refund.AmountPaise / 100m))];
            if (order != null) details.Insert(0, ("Order", order.OrderNumber));
            else details.Insert(0, ("Checkout reference", refund.CheckoutId.ToString()));
            return new(template.Compose(title, $"{greeting}, Razorpay has processed your refund.",
                (action, orderLink.AbsoluteUri), details, status: "Processed by Razorpay",
                note: "Your payment provider will post the credit to your original payment method.", storefront: origin));
        }

        if (order == null) return new();
        if (email.Kind == CustomerEmailKind.Dispatched)
        {
            if (order.Status != OrderStatus.OutForDelivery) return new();
            var dispatched = await db.OrderStatusChanges.AsNoTracking()
                .Where(c => c.TenantId == email.TenantId && c.OrderId == order.Id && c.NewStatus == OrderStatus.OutForDelivery)
                .Select(c => (DateTime?)c.ChangedAtUtc).SingleOrDefaultAsync(ct);
            return dispatched is { } at ? new(Dispatch(template, greeting, order.OrderNumber, at, orderLink, origin)) : new();
        }
        if (email.Kind is CustomerEmailKind.CancellationRequested or CustomerEmailKind.CancellationRejected or CustomerEmailKind.CancellationRefundRequired)
        {
            var separator = email.Id.LastIndexOf(':');
            if (separator < 0 || !Guid.TryParseExact(email.Id[(separator + 1)..], "D", out var requestId)
                || email.Id != CustomerEmail.CancellationKey(order.Id, email.Kind, requestId)
                || order.Status is OrderStatus.Delivered or OrderStatus.Cancelled) return new();
            var latest = await db.OrderCancellations.AsNoTracking()
                .Where(c => c.TenantId == email.TenantId && c.OrderId == order.Id)
                .OrderByDescending(c => c.RequestedAtUtc).ThenByDescending(c => c.Id).FirstOrDefaultAsync(ct);
            var expected = email.Kind switch
            {
                CustomerEmailKind.CancellationRequested => CancellationState.Requested,
                CustomerEmailKind.CancellationRejected => CancellationState.Rejected,
                _ => CancellationState.Approved
            };
            if (latest?.Id != requestId || latest.State != expected) return new();
            if (expected == CancellationState.Approved && order.PaymentMethod != PaymentMethod.Razorpay &&
                (await db.ManualRefunds.Where(r => r.TenantId == email.TenantId && r.OrderId == order.Id &&
                    r.CancellationId == requestId).Select(r => r.Amount).ToListAsync(ct)).Sum() >= order.AmountPaid) return new();
            if (expected == CancellationState.Approved && await db.RazorpayCheckouts.AnyAsync(c =>
                c.TenantId == email.TenantId && c.OrderId == order.Id && c.UserId == email.UserId
                && db.RazorpayRefunds.Where(r => r.CheckoutId == c.Id && r.PaymentId == c.GatewayPaymentId
                    && r.Status == RazorpayRefundStatus.Processed).Sum(r => (long?)r.AmountPaise) >= c.AmountPaise, ct)) return new();
            return new(CancellationUpdate(template, email.Kind, greeting, order.OrderNumber, orderLink, origin));
        }
        if (email.Kind is CustomerEmailKind.Delivered or CustomerEmailKind.Cancelled)
        {
            var status = email.Kind == CustomerEmailKind.Delivered ? OrderStatus.Delivered : OrderStatus.Cancelled;
            if (order.Status != status) return new();
            var label = status == OrderStatus.Delivered ? "delivered" : "cancelled";
            List<(string, string)> details = [("Order", order.OrderNumber)];
            if (status == OrderStatus.Cancelled)
            {
                var reason = await db.OrderCancellations.AsNoTracking()
                    .Where(c => c.TenantId == email.TenantId && c.OrderId == order.Id && c.State == CancellationState.Completed
                        && c.RequestedByUserId == email.UserId)
                    .OrderByDescending(c => c.CompletedAtUtc).Select(c => (CancellationReason?)c.Reason).FirstOrDefaultAsync(ct);
                var description = reason switch
                {
                    CancellationReason.OrderedByMistake => "Ordered by mistake",
                    CancellationReason.ChangedMind => "Changed mind",
                    CancellationReason.IncorrectAddress => "Incorrect delivery address",
                    CancellationReason.DuplicateOrder => "Duplicate order",
                    CancellationReason.DeliveryDelay => "Delivery delay",
                    _ => null
                };
                if (description != null) details.Add(("Cancellation reason", description));
            }
            return new(template.Compose($"Order {label}", $"{greeting}, your order has been {label}.",
                (action, orderLink.AbsoluteUri), details, status: status.ToString(), storefront: origin));
        }

        if (email.Kind is not (CustomerEmailKind.OrderConfirmed or CustomerEmailKind.Invoice)
            || email.Kind == CustomerEmailKind.OrderConfirmed && order.Status == OrderStatus.Cancelled) return new();
        if (!await db.RazorpayCheckouts.AnyAsync(c => c.TenantId == email.TenantId && c.UserId == email.UserId
            && c.ClientId == order.ClientId && c.OrderId == order.Id && c.GatewayPaymentId != null && c.InvoiceId != null, ct))
            return new();
        if (email.Kind == CustomerEmailKind.Invoice && await db.CustomerEmails.AnyAsync(e =>
            e.Id == CustomerEmail.OrderKey(order.Id, CustomerEmailKind.OrderConfirmed) && e.State == CustomerEmailState.Pending, ct))
            return new(Wait: true);

        InvoicePdfResult? pdf = null;
        if (order.DownloadableInvoiceId is int invoiceId)
        {
            var reservation = await db.CustomerEmails.Where(e => e.TenantId == email.TenantId && e.InvoiceId == invoiceId)
                .Select(e => (CustomerEmailState?)e.State).SingleOrDefaultAsync(ct);
            if (reservation != null && email.Kind == CustomerEmailKind.Invoice)
                return new(Wait: reservation != CustomerEmailState.Sent);
            if (reservation == null)
            {
                try
                {
                    pdf = await services.GetRequiredService<IInvoicePdfService>().GenerateInvoicePdfAsync(email.TenantId, invoiceId);
                    if (pdf is { HasConfigurationError: true } || pdf?.Content.Length == 0) pdf = null;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    services.GetRequiredService<ILogger<CustomerEmailWorker>>()
                        .LogWarning("Could not render customer invoice email ({FailureType}).", ex.GetType().Name);
                }
            }
        }

        if (email.Kind == CustomerEmailKind.Invoice)
            return pdf == null ? new(Wait: true) : new(template.Compose("Your FreshMooz invoice",
                $"{greeting}, your invoice is ready to download from your order.",
                ("Download Invoice", new Uri(orderLink, "#invoice").AbsoluteUri),
                [("Order", order.OrderNumber), ("Invoice", pdf.InvoiceNumber)],
                status: "Invoice available", storefront: origin), order.DownloadableInvoiceId);

        var lines = await db.OrderItems.AsNoTracking().Where(x => x.OrderId == order.Id && x.TenantId == email.TenantId)
            .OrderBy(x => x.Id).Select(x => new { x.ProductName, x.Quantity, x.Unit, x.UnitPrice, x.LineTotal, x.DiscountAmount,
                Pack = x.Product!.TenantId == email.TenantId && x.Product.Name == x.ProductName ? x.Product.PackLabel : null }).ToListAsync(ct);
        var address = order.ShippingAddress;
        var shipping = string.Join(", ", new[] { address?.Name, address?.Line1, address?.Line2, address?.City,
            address?.State, address?.PostalCode, address?.Country }.Where(x => !string.IsNullOrWhiteSpace(x)));
        List<(string, string)> summary = [
            ("Order", order.OrderNumber),
            ("Order date", order.OrderDate.ToString("d MMM yyyy", CultureInfo.InvariantCulture)),
            ("Payment status", "Paid via Razorpay")
        ];
        if (order.Delivery?.DeliveryCharge is decimal delivery)
            summary.Add(("Delivery", delivery == 0 ? "Free delivery" : TransactionalEmail.Money(delivery)));
        summary.Add(("Order total", TransactionalEmail.Money(order.TotalAmount)));
        summary.Add(("Amount paid", TransactionalEmail.Money(order.AmountPaid)));
        if (shipping.Length > 0) summary.Add(("Delivery address", shipping));
        if (pdf != null) summary.Add(("Attached invoice", pdf.InvoiceNumber));
        var items = lines.Select(x => new EmailOrderLine(x.ProductName ?? "Product", x.Pack,
            $"{x.Quantity.ToString("0.###", CultureInfo.InvariantCulture)} {x.Unit}".Trim(),
            x.UnitPrice, x.LineTotal, x.DiscountAmount ?? 0m)).ToList();
        return new(template.Compose("Order confirmed", $"{greeting}, your FreshMooz order is confirmed.",
            (action, orderLink.AbsoluteUri), summary, items, "Confirmed", storefront: origin,
            note: pdf != null ? "You can also download the invoice from your order." : null,
            invoicePdf: pdf?.Content), pdf == null ? null : order.DownloadableInvoiceId);
    }

    internal static TransactionalMessage Dispatch(TransactionalEmail template, string greeting, string orderNumber,
        DateTime dispatched, Uri orderLink, Uri origin) =>
        template.Compose("Your order is on its way", $"{greeting}, your FreshMooz order has been handed over for delivery.",
            ("View Order", orderLink.AbsoluteUri),
            [("Order", orderNumber), ("Dispatch date", dispatched.AddMinutes(330).ToString("d MMM yyyy", CultureInfo.InvariantCulture))],
            status: "Out for delivery", storefront: origin);

    internal static TransactionalMessage CancellationUpdate(TransactionalEmail template, CustomerEmailKind kind,
        string greeting, string orderNumber, Uri orderLink, Uri origin)
    {
        var (title, description, status) = kind switch
        {
            CustomerEmailKind.CancellationRequested => ("Cancellation request received", "We received your cancellation request and it is awaiting review.", "Awaiting review"),
            CustomerEmailKind.CancellationRejected => ("Cancellation request declined", "We couldn’t approve your cancellation request. You can check the current status in your order.", "Request declined"),
            _ => ("Cancellation approved, refund pending", "Your request was approved. Cancellation will be completed once the required refund is confirmed.", "Approved · Refund pending")
        };
        return template.Compose(title, $"{greeting}. {description}", ("View Order", orderLink.AbsoluteUri),
            [("Order", orderNumber)], status: status, storefront: origin);
    }

    internal static TransactionalMessage RefundUpdate(TransactionalEmail template, CustomerEmailKind kind, string greeting,
        string orderNumber, string refundId, long amountPaise, bool full, Uri orderLink, Uri origin)
    {
        var processing = kind == CustomerEmailKind.RefundProcessing;
        return template.Compose(processing ? "Refund processing" : "Refund could not be completed",
            processing ? $"{greeting}, Razorpay has accepted your refund for processing."
                : $"{greeting}, your refund could not be completed at this time. View your order for the latest status.",
            ("View Order", orderLink.AbsoluteUri),
            [("Order", orderNumber), ("Refund amount", TransactionalEmail.Money(amountPaise / 100m)),
                ("Refund type", full ? "Full remaining balance" : "Partial refund"), ("Refund reference", refundId)],
            status: processing ? "Processing at Razorpay" : "Refund failed", storefront: origin);
    }
}
