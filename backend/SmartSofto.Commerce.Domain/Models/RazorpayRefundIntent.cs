using System.ComponentModel.DataAnnotations;

namespace SmartSofto.Commerce.Domain.Models;

public enum RefundIntentState { Queued, Submitting, Pending, Ambiguous, Review, Processed, Failed, Resolved }

public sealed class RazorpayRefundIntent
{
    public Guid Id { get; init; }
    public int TenantId { get; init; }
    public int OrderId { get; init; }
    public Guid CheckoutId { get; init; }
    public Guid? CancellationId { get; init; }
    [MaxLength(64)] public string PaymentId { get; init; } = null!;
    [MaxLength(3)] public string Currency { get; init; } = "INR";
    [MaxLength(40)] public string Receipt { get; init; } = null!;
    [MaxLength(450)] public string RequestedByUserId { get; init; } = null!;
    [MaxLength(200)] public string Reason { get; init; } = null!;
    public long? RequestedPaise { get; init; }
    public long? AmountPaise { get; set; }
    public string? RequestJson { get; set; }
    [MaxLength(64)] public string? ProviderRefundId { get; set; }
    public RefundIntentState State { get; set; }
    public DateTime CreatedUtc { get; init; }
    public DateTime NextAttemptUtc { get; set; }
    public DateTime? FirstSubmittedUtc { get; set; }
    public DateTime? LastCheckedUtc { get; set; }
}
