using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace SmartSofto.Commerce.Domain.Models
{
    public enum ProductType
    {
        RawMaterial = 1,
        Packaging = 2,
        FinishedGood = 3,
        Other = 4
    }

    public enum Unit
    {
        Piece = 1,
        Kilogram = 2,
        Gram = 3,
        Liter = 4,
        Other = 5
    }

    public class Product
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [StringLength(100)]
        public string Name { get; set; } = string.Empty;

        [StringLength(500)]
        public string? Description { get; set; }

        public static string PricePrecisionMessage => "Please enter a price with a maximum of two decimal places.";

        public bool HasValidPricePrecision() => Price.Scale <= 2;

        [StringLength(50)]
        public string SKU { get; set; } = string.Empty;

        [Required]
        [Column(TypeName = "decimal(18,2)")]
        public decimal Price { get; set; }

        [Required]
        [Column(TypeName = "decimal(18,2)")]
        public decimal CostPrice { get; set; }

        [Required]
        [Column(TypeName = "decimal(5,2)")]
        public decimal GstRate { get; set; } = 0;

        [StringLength(20)]
        public string? HsnCode { get; set; }

        [Required]
        [Column(TypeName = "decimal(18,3)")]
        public decimal Quantity { get; set; }

        [Required]
        [Column(TypeName = "integer")]
        public ProductType Type { get; set; } = ProductType.FinishedGood;

        [Required]
        [Column(TypeName = "integer")]
        public Unit Unit { get; set; } = Unit.Piece;

        public DateTime CreatedAt { get; set; }

        [StringLength(256)]
        public string? ImageFileName { get; set; }

        public bool IsLooseQuantity { get; set; }

        public bool IsActive { get; set; } = true;

        public bool IsOnlineApproved { get; set; }

        public int? StorefrontProductGroupId { get; set; }

        [JsonIgnore]
        public StorefrontProductGroup? StorefrontProductGroup { get; set; }

        [StringLength(80)]
        public string? PackLabel { get; set; }

        public DateTime? UpdatedAt { get; set; }

        public int TenantId { get; set; } = 1;
    }
}
