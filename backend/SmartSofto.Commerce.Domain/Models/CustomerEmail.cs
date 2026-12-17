namespace SmartSofto.Commerce.Domain.Models;

public enum CustomerEmailState { Pending, Submitting, Sent, Suppressed }
public enum CustomerEmailKind { Welcome, OrderConfirmed, Invoice, Delivered, Cancelled, Refund }

public sealed class CustomerEmail
{
    public string Id { get; init; } = null!;
    public int TenantId { get; init; }
    public string UserId { get; init; } = null!;
    public CustomerEmailKind Kind { get; init; }
    public int? OrderId { get; init; }
    public string? RefundId { get; init; }
    public bool FullyRefunded { get; init; }
    public int? InvoiceId { get; set; }
    public CustomerEmailState State { get; set; }
    public DateTime NextAttemptUtc { get; set; } = DateTime.UtcNow;

    public static string OrderKey(int orderId, CustomerEmailKind kind) => $"order:{orderId}:{kind}";
}
