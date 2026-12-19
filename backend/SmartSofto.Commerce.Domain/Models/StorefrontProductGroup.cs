using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SmartSofto.Commerce.Domain.Models;

public class StorefrontProductGroup
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    [Required, StringLength(120)] public string DisplayName { get; set; } = "";
    public int? StorefrontCategoryId { get; set; }
    [JsonIgnore] public StorefrontCategory? StorefrontCategory { get; set; }
    [StringLength(4000)] public string? Description { get; set; }
    [StringLength(2000)] public string? Ingredients { get; set; }
    [StringLength(2000)] public string? Allergens { get; set; }
    [StringLength(2000)] public string? Nutrition { get; set; }
    [StringLength(2000)] public string? StorageInstructions { get; set; }
    public int? FeaturedRank { get; set; }
}
