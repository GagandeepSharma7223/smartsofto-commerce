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
        var order = email.OrderId is int orderId ? await orders.GetOrderAsync(email.TenantId, orderId, email.UserId, isAdmin: false) : null;
        if (email.OrderId.HasValue && (order == null || !await db.Clients.AnyAsync(c => c.TenantId == email.TenantId
            && c.Id == order.ClientId && c.UserId == email.UserId && c.IsActive, ct))) return new();

        var orderLink = new Uri(origin, order == null ? "/orders" : $"/order/{order.Id}");
        var action = order == null ? "View Orders" : "View Order";
        if (email.Kind == CustomerEmailKind.Refund)
        {
            var refund = await db.RazorpayRefunds.AsNoTracking().Where(r => r.Id == email.RefundId
                && r.Status == RazorpayRefundStatus.Processed && r.Checkout.GatewayPaymentId == r.PaymentId
                && r.Checkout.TenantId == email.TenantId && r.Checkout.UserId == email.UserId && r.Checkout.OrderId == email.OrderId
                && db.Clients.Any(c => c.TenantId == email.TenantId && c.Id == r.Checkout.ClientId && c.UserId == email.UserId && c.IsActive))
                .Select(r => new { r.AmountPaise, r.CheckoutId }).SingleOrDefaultAsync(ct);
            if (refund == null) return new();
            var title = email.FullyRefunded ? "Full refund processed" : "Partial refund processed";
            var reference = order == null ? $"Checkout reference {refund.CheckoutId}" : $"Order {order.OrderNumber}";
            return new(template.Notification(title, $"{greeting}, your refund has been processed.",
                $"{reference}\nAmount refunded in this transaction: {Money(refund.AmountPaise / 100m)}", action, orderLink));
        }

        if (order == null) return new();
        if (email.Kind is CustomerEmailKind.Delivered or CustomerEmailKind.Cancelled)
        {
            var status = email.Kind == CustomerEmailKind.Delivered ? OrderStatus.Delivered : OrderStatus.Cancelled;
            if (order.Status != status) return new();
            var label = status == OrderStatus.Delivered ? "delivered" : "cancelled";
            return new(template.Notification($"Order {label}", $"{greeting}, your order has been {label}.",
                $"Order {order.OrderNumber}", action, orderLink));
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
            return pdf == null ? new(Wait: true) : new(template.Notification("Your FreshMooz invoice",
                $"{greeting}, your invoice is ready.", $"Invoice {pdf.InvoiceNumber}\nOrder {order.OrderNumber}",
                "Download Invoice", new Uri(orderLink, "#invoice")), order.DownloadableInvoiceId);

        var lines = await db.OrderItems.AsNoTracking().Where(x => x.OrderId == order.Id && x.TenantId == email.TenantId)
            .OrderBy(x => x.Id).Select(x => new { x.ProductName, x.Quantity, x.Unit, x.UnitPrice, x.LineTotal, x.DiscountAmount,
                Pack = x.Product!.TenantId == email.TenantId && x.Product.Name == x.ProductName ? x.Product.PackLabel : null }).ToListAsync(ct);
        var address = order.ShippingAddress;
        var shipping = string.Join(", ", new[] { address?.Name, address?.Line1, address?.Line2, address?.City,
            address?.State, address?.PostalCode, address?.Country }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var summary = new List<string> { $"Order {order.OrderNumber} · {order.OrderDate.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}" };
        summary.AddRange(lines.Select(x => $"{x.ProductName}{(string.IsNullOrWhiteSpace(x.Pack) ? "" : $" ({x.Pack})")} — " +
            $"{x.Quantity.ToString("0.###", CultureInfo.InvariantCulture)} {x.Unit} × {Money(x.UnitPrice)} · {Money(x.LineTotal)}"));
        summary.Add($"Discounts: {Money(lines.Sum(x => x.DiscountAmount ?? 0m))}");
        if (order.Delivery?.DeliveryCharge is decimal delivery) summary.Add($"Delivery: {Money(delivery)}");
        summary.Add($"Order total: {Money(order.TotalAmount)}");
        summary.Add("Payment status: Paid via Razorpay");
        if (shipping.Length > 0) summary.Add($"Delivery address: {shipping}");
        if (pdf != null) summary.Add($"Attached invoice: {pdf.InvoiceNumber}. You can also download it from your order.");
        return new(template.Notification("Order confirmed", $"{greeting}, your FreshMooz order is confirmed.",
            string.Join('\n', summary), action, orderLink, pdf?.Content), pdf == null ? null : order.DownloadableInvoiceId);
    }

    private static string Money(decimal value) => $"INR {value.ToString("0.00", CultureInfo.InvariantCulture)}";
}
