using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SmartSofto.Commerce.Domain.Models;

public class StorefrontCategory
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    [Required, StringLength(120)] public string Name { get; set; } = "";
    [Required, StringLength(80)] public string Slug { get; set; } = "";
    [StringLength(1000)] public string? Description { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; }
    public bool ShowOnHomepage { get; set; }
    public int? RepresentativeProductGroupId { get; set; }
    [JsonIgnore] public StorefrontProductGroup? RepresentativeProductGroup { get; set; }
}
