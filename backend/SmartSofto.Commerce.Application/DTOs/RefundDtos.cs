using System.ComponentModel.DataAnnotations;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Application.DTOs;

public sealed record RequestOrderRefund(Guid RequestId, decimal? Amount, [Required, StringLength(200)] string Reason);
public sealed record RefundIntentView(Guid Id, RefundIntentState State, decimal? Amount, string? ProviderRefundId, DateTime CreatedUtc,
    DateTime? LastCheckedUtc);
public sealed record OrderRefundView(decimal? CapturedAmount, decimal ProcessedAmount, decimal PendingAmount,
    decimal? RemainingAmount, bool CanRequest, bool SubmissionEnabled, bool CancellationApproved,
    CancellationRefundState RefundState, IReadOnlyList<RefundIntentView> Intents);
