namespace SmartSofto.Commerce.Domain.Models;

public sealed class FinancialOperation
{
    public int TenantId { get; set; }
    public Guid Id { get; set; }
    public DateTime CreatedUtc { get; set; }
}
