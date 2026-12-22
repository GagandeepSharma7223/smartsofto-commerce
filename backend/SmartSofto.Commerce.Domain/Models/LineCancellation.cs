namespace SmartSofto.Commerce.Domain.Models;

// Append-only operational events. Approval links the original invoice to a distinct refund intent.
public sealed class LineCancellation
{
    public long Id { get; init; }
    public int TenantId { get; init; }
    public int OrderId { get; init; }
    public int InvoiceId { get; init; }
    public Guid RequestId { get; init; }
    public Guid? RefundId { get; init; }
    public string ActorId { get; init; } = "";
    public DateTime CreatedUtc { get; init; }
    public int ProductId { get; init; }
    public decimal Quantity { get; init; }
    public bool Seller { get; init; }
    public string Reason { get; init; } = "";
    public string Action { get; init; } = "";
    public string QuoteJson { get; init; } = "";
    public bool Restocked { get; init; }
}
