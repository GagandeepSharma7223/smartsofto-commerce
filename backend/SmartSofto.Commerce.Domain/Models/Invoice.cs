using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SmartSofto.Commerce.Domain.Models
{
    public class Invoice
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public string InvoiceNumber { get; set; } = string.Empty;

        public int? OrderId { get; set; }

        [ForeignKey("OrderId")]
        public Order? Order { get; set; }

        public int? ClientId { get; set; }

        [ForeignKey("ClientId")]
        public Client? Client { get; set; }

        public bool IsConsolidated { get; set; }

        public bool IsBillingDocument { get; set; } = true;

        [Column(TypeName = "date")]
        public DateTime? BillingPeriodStart { get; set; }

        [Column(TypeName = "date")]
        public DateTime? BillingPeriodEnd { get; set; }

        [Column(TypeName = "date")]
        public DateTime? DueDate { get; set; }

        [Required]
        [Column(TypeName = "decimal(18,2)")]
        public decimal Amount { get; set; }

        [Required]
        [Column(TypeName = "integer")]
        public PaymentMethod PaymentMethod { get; set; }

        public string? ReferenceNumber { get; set; }

        public string? Notes { get; set; }

        [Required]
        [Column(TypeName = "integer")]
        public InvoiceStatus Status { get; set; } = InvoiceStatus.Unpaid;

        [Column(TypeName = "date")]
        public DateTime InvoiceDate { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime CreatedUtc { get; set; }

        public DateTime? UpdatedAt { get; set; }

        [System.Text.Json.Serialization.JsonIgnore]
        public string? IssuedPartiesJson { get; set; }

        public int? SellerProfileId { get; set; }

        [ForeignKey("SellerProfileId")]
        public SellerProfile? SellerProfile { get; set; }

        [StringLength(100)]
        public string? BuyerBusinessName { get; set; }

        [StringLength(20)]
        public string? BuyerGstin { get; set; }

        [NotMapped]
        public string? OrderNumber { get; set; }

        [NotMapped]
        public string? ClientName { get; set; }

        public int TenantId { get; set; } = 1;
    }
}
