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

    public class OrderPricingResult
    {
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

    public sealed record DeliveryQuote(
        string PinCode, int? ZoneId, string? ZoneName, decimal MinimumOrder, decimal MinimumOrderShortfall,
        decimal? DeliveryCharge, decimal? FreeDeliveryThreshold, decimal? FreeDeliveryRemaining)
    {
        public bool Serviceable => ZoneId.HasValue;
        public bool PaidDeliveryDisabled => Serviceable && !DeliveryCharge.HasValue;
        public bool CanCheckout => Serviceable && MinimumOrderShortfall == 0 && DeliveryCharge.HasValue;
    }
}
