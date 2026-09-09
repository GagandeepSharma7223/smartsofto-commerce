using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SmartSofto.Commerce.Domain.Models
{
    public class InvoicePaymentAllocation
    {
        [Key]
        public long Id { get; set; }

        public int TenantId { get; set; }
        public Tenant? Tenant { get; set; }

        public int ClientId { get; set; }
        public Client? Client { get; set; }

        public int TargetInvoiceId { get; set; }
        public Invoice? TargetInvoice { get; set; }

        public long? SourceClientAccountTransactionId { get; set; }
        public ClientAccountTransaction? SourceClientAccountTransaction { get; set; }

        public int? SourcePaymentInvoiceId { get; set; }
        public Invoice? SourcePaymentInvoice { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal Amount { get; set; }

        [Column(TypeName = "date")]
        public DateTime EffectiveDate { get; set; }

        public DateTime CreatedUtc { get; set; }
    }
}
