using System.ComponentModel.DataAnnotations;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Application.DTOs;

public enum CancellationAction { Automatic, Request, Support, Unavailable }
public enum CancellationDecision { Approve = 1, Reject, Complete }
public enum CancellationRefundState { NotRequired, Required, Pending, Failed, Processed, ReconciliationRequired, Submitting, Ambiguous, Queued }

public sealed record RequestCancellation(Guid RequestId, CancellationReason Reason,
    [StringLength(500)] string? Comment = null, bool FulfillmentStopped = false);
public sealed record DecideCancellation(CancellationDecision Decision,
    [StringLength(500)] string? Note = null, bool FulfillmentStopped = false);

public sealed record CancellationHistoryEntry(Guid Id, CancellationState State, CancellationReason Reason,
    string? Comment, DateTime RequestedAtUtc, DateTime? DecidedAtUtc, DateTime? CompletedAtUtc, string? DecisionNote,
    string? RequestedBy, string? DecidedBy, string? CompletedBy);
public sealed record OrderCancellationView(CancellationAction Action, string Message, bool AdminCanInitiate,
    bool RequiresStoppedConfirmation, bool CanComplete, InvoiceStatus PaymentStatus, CancellationRefundState RefundState,
    decimal? RefundableAmount, decimal ProcessedRefund, decimal PendingRefund, IReadOnlyList<CancellationHistoryEntry> History);
