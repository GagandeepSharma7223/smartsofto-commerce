namespace SmartSofto.Commerce.Domain.Models;

public enum SupportCategory { General, Delivery, MissingItem, IncorrectItem, Damaged, Quality, Payment, Refund, Cancellation, Account, Other, Incomplete, Bulk }
public enum SupportStatus { Open, InProgress, AwaitingCustomer, Resolved, Closed }
public enum SupportAction { Reply, RequestInformation, Resolve, Close, Reopen, InternalNote, Assign, AffectedItem, AuthorizeReplacement, IssueReplacement, RefundReview, Clarification, ManualResolution }

public sealed class SupportTicket
{
    public long Id { get; set; }
    public int TenantId { get; init; }
    public Guid RequestId { get; init; }
    public string? OwnerId { get; init; }
    public int? OrderId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string? PhoneCiphertext { get; set; }
    public string? GuestEmail { get; init; }
    public string? AssignedToId { get; set; }
    public SupportCategory Category { get; init; }
    public SupportStatus Status { get; set; }
    public DateTime CreatedUtc { get; init; }
    public DateTime UpdatedUtc { get; set; }
    public DateTime AcknowledgeByUtc { get; init; }
    public DateTime ResolveByUtc { get; init; }
    public DateTime? StaffRespondedUtc { get; set; }
    public DateTime? ResolvedUtc { get; set; }
    public int Version { get; set; }
    public List<SupportEntry> Entries { get; init; } = [];
}

public sealed class SupportEntry
{
    public long Id { get; set; }
    public long TicketId { get; set; }
    public Guid RequestId { get; init; }
    public string? ActorId { get; init; }
    public string? AssignedToId { get; init; }
    public bool Staff { get; init; }
    public int? OrderItemId { get; init; }
    public decimal? Quantity { get; init; }
    public string? Body { get; init; }
    public SupportAction Action { get; init; }
    public SupportStatus FromStatus { get; init; }
    public SupportStatus ToStatus { get; init; }
    public DateTime CreatedUtc { get; init; }
}
