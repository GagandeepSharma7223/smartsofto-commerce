namespace SmartSofto.Commerce.Infrastructure.Identity;

public sealed class CustomerContactChallenge
{
    public Guid Id { get; set; }
    public int TenantId { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string Channel { get; set; } = string.Empty;
    public string Destination { get; set; } = string.Empty;
    public string NormalizedDestination { get; set; } = string.Empty;
    public string? SecurityStamp { get; set; }
    public byte[] CodeHash { get; set; } = [];
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public int FailedAttempts { get; set; }
    public Guid Version { get; set; }
}
