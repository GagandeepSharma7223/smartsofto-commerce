namespace SmartSofto.Commerce.Domain.Models;

public sealed class ProductImage
{
    public Guid Id { get; set; }
    public int ProductId { get; set; }
    public int SortOrder { get; set; }
    public bool IsPrimary { get; set; }
}
