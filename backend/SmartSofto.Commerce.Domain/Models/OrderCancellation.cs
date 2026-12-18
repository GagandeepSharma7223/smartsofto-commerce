using System.ComponentModel.DataAnnotations;

namespace SmartSofto.Commerce.Domain.Models;

public enum CancellationState { Requested, Approved, Rejected, Completed }
public enum CancellationReason { OrderedByMistake = 1, ChangedMind, IncorrectAddress, DuplicateOrder, DeliveryDelay, Other }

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
