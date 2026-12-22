namespace SmartSofto.Commerce.Domain.Models;

public sealed class OrderHandover
{
    public long Id { get; set; }
    public int TenantId { get; set; }
    public int OrderId { get; set; }
    public Guid RequestId { get; set; }
    public string ActorId { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    public string Method { get; set; } = "";
    public decimal? ActualCost { get; set; }
    public string? DetailsCiphertext { get; set; }
}
