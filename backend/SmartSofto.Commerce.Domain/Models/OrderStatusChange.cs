using System.ComponentModel.DataAnnotations;

namespace SmartSofto.Commerce.Domain.Models;

public enum OperationType { DeliveryIssue, ResumeDelivery, Disposition }
public enum DeliveryIssue { Unavailable, Unreachable, Address, Delay, Partner, Returned, Other }
public enum DeliveryNext { Contact, Reschedule, ReviewCancellation }
public enum Disposition { Discarded, Damaged, Expired, OtherLoss }

// Private, append-only staff history. No stock movement for goods already deducted on order creation.
public sealed class OrderOperation
{
    public long Id { get; set; }
    public Guid RequestId { get; init; }
    public int TenantId { get; init; }
    public int OrderId { get; init; }
    public OperationType Kind { get; init; }
    public DeliveryIssue? Issue { get; init; }
    public DeliveryNext? Next { get; init; }
    public DateTimeOffset? AttemptAt { get; init; }
    public DateTimeOffset? RescheduledFor { get; init; }
    [MaxLength(300)] public string? ContactOutcome { get; init; }
    public Disposition? Disposition { get; init; }
    public int? ProductId { get; init; }
    public decimal? Quantity { get; init; }
    [MaxLength(500)] public required string Note { get; init; }
    [MaxLength(450)] public required string ActorId { get; init; }
    public DateTime CreatedUtc { get; init; }
}

public sealed class OrderStatusChange
{
    public int Id { get; set; }
    public int TenantId { get; init; }
    public int OrderId { get; init; }
    public OrderStatus PreviousStatus { get; init; }
    public OrderStatus NewStatus { get; init; }
    public DateTime ChangedAtUtc { get; init; }

    [MaxLength(450)]
    public string? ChangedByUserId { get; init; }
}
