using System.ComponentModel.DataAnnotations;

namespace SmartSofto.Commerce.Domain.Models;

public enum CancellationState { Requested, Approved, Rejected, Completed }
public enum CancellationReason { OrderedByMistake = 1, ChangedMind, IncorrectAddress, DuplicateOrder, DeliveryDelay, Other }

// An immutable record of money already returned against one manual receipt.
public sealed class ManualRefund
{
    public Guid Id { get; init; }
    public int TenantId { get; init; }
    public int OrderId { get; init; }
    public Guid CancellationId { get; init; }
    public int PaymentInvoiceId { get; init; }
    public decimal Amount { get; init; }
    public PaymentMethod Method { get; init; }
    public DateOnly RefundDate { get; init; }
    [MaxLength(100)] public string Reference { get; init; } = "";
    [MaxLength(200)] public string Reason { get; init; } = "";
    [MaxLength(450)] public string ConfirmedBy { get; init; } = "";
    public DateTime ConfirmedUtc { get; init; }
}

public sealed class OrderCancellation
{
    public int TenantId { get; init; }
    public int OrderId { get; init; }
    public Guid Id { get; init; }
    public CancellationState State { get; set; }
    public CancellationReason Reason { get; init; }
    [MaxLength(500)] public string? Comment { get; init; }
    [MaxLength(450)] public string RequestedByUserId { get; init; } = null!;
    public DateTime RequestedAtUtc { get; init; }
    [MaxLength(450)] public string? DecidedByUserId { get; set; }
    public DateTime? DecidedAtUtc { get; set; }
    [MaxLength(500)] public string? DecisionNote { get; set; }
    public bool FulfillmentStopped { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    [MaxLength(450)] public string? CompletedByUserId { get; set; }
}
