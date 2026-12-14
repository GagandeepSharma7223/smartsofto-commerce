namespace SmartSofto.Commerce.Domain.Models;

public enum RazorpayRefundStatus { Pending, Failed, Processed }

public sealed class RazorpayRefund
{
    public string Id { get; set; } = string.Empty;
    public Guid CheckoutId { get; set; }
    public RazorpayCheckout Checkout { get; set; } = null!;
    public string PaymentId { get; set; } = string.Empty;
    public int? PaymentInvoiceId { get; set; }
    public long AmountPaise { get; set; }
    public RazorpayRefundStatus Status { get; set; }
    public DateTime ObservedUtc { get; set; }
}
