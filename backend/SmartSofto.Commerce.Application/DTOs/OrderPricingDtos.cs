using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Application.DTOs
{
    public class PricingLineInput
    {
        public int ProductId { get; set; }
        public decimal Quantity { get; set; }
        public decimal? UnitPrice { get; set; }
        public decimal? DiscountAmount { get; set; }
    }

    public class PricingLineResult
    {
        public int ProductId { get; set; }
        public string? ProductName { get; set; }
        public Unit Unit { get; set; }
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal DiscountAmount { get; set; }
        public decimal LineGross { get; set; }
        public decimal LineNet { get; set; }
        public decimal AvailableQuantity { get; set; }
        public string? HsnCode { get; set; }
        public decimal GstRate { get; set; }
    }

    public record CouponTerms(CouponKind Kind, decimal Value, decimal Minimum, decimal? Cap, int[] Eligible);

    public class OrderPricingResult
    {
        // Internal accepted checkout context. Never projected onto the public delivery quote.
        public CouponTerms? AcceptedCoupon { get; set; }
        public DeliveryZone? AcceptedZone { get; set; }
        public string? SellerState { get; set; }
        public decimal TotalItems { get; set; }
        public decimal Subtotal { get; set; }
        public decimal DiscountTotal { get; set; }
        public decimal Total { get; set; }
        public List<PricingLineResult> Lines { get; set; } = new();
        public DeliveryQuote? Delivery { get; set; }
        public PromotionQuote? Promotion { get; set; }
    }

    public sealed record PromotionQuote(string Code, bool Applied, string Message,
        decimal Discount = 0, bool FreeDelivery = false);

    public sealed record DeliveryTaxLine(decimal Amount, decimal GstRate, string? SacCode,
        decimal TaxableAmount, decimal CgstAmount, decimal SgstAmount, decimal IgstAmount);

    public sealed record DeliveryOption(string Method, string? Window, decimal? Charge,
        decimal? NextThreshold = null, decimal? NextCharge = null);

    public sealed record DeliveryQuote(
        string PinCode, int? ZoneId, string? ZoneName, decimal MinimumOrder, decimal MinimumOrderShortfall,
        decimal? DeliveryCharge, decimal? FreeDeliveryThreshold, decimal? FreeDeliveryRemaining)
    {
        public string? GstTreatment { get; init; }
        public string? Method { get; init; }
        public string? Window { get; init; }
        public List<DeliveryOption>? Options { get; init; }
        public List<DeliveryTaxLine> TaxLines { get; init; } = new();
        public decimal IncludedGst => TaxLines.Sum(line => line.Amount - line.TaxableAmount);
        public bool Serviceable => ZoneId.HasValue;
        public bool PaidDeliveryDisabled => Serviceable && !DeliveryCharge.HasValue;
        public bool CanCheckout => Serviceable && MinimumOrderShortfall == 0 && DeliveryCharge.HasValue;
    }
}
