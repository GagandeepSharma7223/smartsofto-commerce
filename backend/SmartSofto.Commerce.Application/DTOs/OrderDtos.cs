using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Application.DTOs
{
    public class OrderLineRequest
    {
        public int ProductId { get; set; }
        public decimal Quantity { get; set; }
        public decimal? UnitPrice { get; set; }
        public decimal? DiscountAmount { get; set; }
    }

    public class AddressRequest
    {
        public string? Label { get; set; }
        public string? Name { get; set; }
        public string? Phone { get; set; }
        public string? Line1 { get; set; }
        public string? Line2 { get; set; }
        public string? City { get; set; }
        public string? State { get; set; }
        public string? Pincode { get; set; }
        public string? Country { get; set; }
    }

    public class AddressSnapshotDto
    {
        public string? Name { get; set; }
        public string? Phone { get; set; }
        public string? Line1 { get; set; }
        public string? Line2 { get; set; }
        public string? City { get; set; }
        public string? State { get; set; }
        public string? PostalCode { get; set; }
        public string? Country { get; set; }
    }

    public class MultiOrderRequest
    {
        public DateTime? OrderDate { get; set; }
        public OrderStatus? InitialOrderStatus { get; set; }
        public int? ClientId { get; set; }
        public int? ProductId { get; set; }
        public decimal Quantity { get; set; }
        public PaymentMethod? PaymentMethod { get; set; }
        public decimal? PaymentAmount { get; set; }
        public DateTime? PaymentDate { get; set; }
        public decimal? ApplyCreditAmount { get; set; }
        public string? Notes { get; set; }
        public string? CustomerName { get; set; }
        public string? Email { get; set; }
        public string? Phone { get; set; }
        public string? Address { get; set; }
        public int? ShippingAddressId { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public bool? SaveShippingAddress { get; set; }
        public AddressRequest? ShippingAddress { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? CouponCode { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? DeliveryMethod { get; set; }
        public AddressRequest? BillingAddress { get; set; }
        public List<OrderLineRequest>? Items { get; set; }
        public List<OrderLineRequest>? Lines { get; set; }
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class UpdateOrderRequest
    {
        public required string? Notes { get; init; }
    }

    public class PriceCartLine
    {
        public int ProductId { get; set; }
        public decimal Quantity { get; set; }
        [JsonPropertyName("qty")]
        public decimal Qty { get => Quantity; set => Quantity = value; }
        public decimal? UnitPrice { get; set; }
        public decimal? DiscountAmount { get; set; }
    }

    public class PriceCartRequest
    {
        public List<PriceCartLine> Items { get; set; } = new();
        public string? DeliveryPin { get; set; }
        public string? DeliveryMethod { get; set; }
        public int? ShippingAddressId { get; set; }
        public string? ShippingPhone { get; set; }
        public AddressRequest? ShippingAddress { get; set; }
        public string? CouponCode { get; set; }
    }

    public class OrderItemViewModel
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public string? ProductName { get; set; }
        public string? Sku { get; set; }
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal DiscountAmount { get; set; }
        public decimal LineTotal { get; set; }
    }

    public class OrderPaymentViewModel
    {
        public int InvoiceId { get; set; }
        public bool IsReceipt { get; set; }
        public string InvoiceNumber { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public PaymentMethod PaymentMethod { get; set; }
        public InvoiceStatus Status { get; set; }
        public string? ReferenceNumber { get; set; }
        public string? Note { get; set; }
        public DateTime InvoiceDate { get; set; }
        public DateTime CreatedAt { get; set; }
        public bool? IsRecordedPayment { get; set; }
        public string? PaymentInstrument { get; set; }
    }

    public class OrderAdjustmentViewModel
    {
        public long Id { get; set; }
        public int? InvoiceId { get; set; }
        public string? InvoiceNumber { get; set; }
        public string Type { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string Reason { get; set; } = string.Empty;
        public string? Note { get; set; }
        public DateTime CreatedUtc { get; set; }
    }

    public class OrderViewModel
    {
        public int Id { get; set; }
        public string OrderNumber { get; set; } = string.Empty;
        public DateTime OrderDate { get; set; }
        public int ClientId { get; set; }
        public string? ClientName { get; set; }
        public string? ClientEmail { get; set; }
        public string? ClientPhone { get; set; }
        public int ProductId { get; set; }
        public string? ProductName { get; set; }
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal TotalAmount { get; set; }
        public DeliveryQuote? Delivery { get; set; }
        public decimal? MerchandiseSubtotal { get; set; }
        public decimal? MerchandiseDiscount { get; set; }
        public string? CouponCode { get; set; }
        public decimal MerchandiseCgst { get; set; }
        public decimal MerchandiseSgst { get; set; }
        public decimal MerchandiseIgst { get; set; }
        public bool BillingSameAsShipping { get; set; }
        public decimal AdjustmentTotal { get; set; }
        public decimal AdjustedTotalAmount { get; set; }
        public decimal SettledAmount { get; set; }
        public decimal BalanceDue { get; set; }
        public OrderStatus Status { get; set; }
        public PaymentMethod PaymentMethod { get; set; }
        public InvoiceStatus InvoiceStatus { get; set; }
        public decimal AmountPaid { get; set; }
        public decimal AppliedCreditAmount { get; set; }
        public string? Notes { get; set; }
        public int? InvoiceId { get; set; }
        public string? InvoiceNumber { get; set; }
        public DateTime? InvoiceDate { get; set; }
        public int? DownloadableInvoiceId { get; set; }
        public AddressSnapshotDto? ShippingAddress { get; set; }
        public AddressSnapshotDto? BillingAddress { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public List<OrderItemViewModel> Items { get; set; } = new();
        public List<OrderPaymentViewModel> Payments { get; set; } = new();
        public decimal ManualRefunded { get; set; }
        public List<OrderRefundViewModel> Refunds { get; set; } = new();
        public List<OrderAdjustmentViewModel> Adjustments { get; set; } = new();
        public DeliveryBookingResult? DeliveryBooking { get; set; }
        public List<OrderStatusChangeViewModel>? StatusHistory { get; set; }
    }

    public sealed record DeliveryBookingRequest(
        [Required, StringLength(100)] string Reference, DateTimeOffset? BookedAt = null);
    public sealed record DeliveryBookingResult(string Reference, DateTimeOffset BookedAtUtc);
    public sealed record OrderStatusChangeViewModel(OrderStatus PreviousStatus, OrderStatus NewStatus,
        DateTime ChangedAtUtc, string? ChangedByUserId, string? ChangedByName = null);

    public sealed record OrderRefundViewModel(string Reference, decimal Amount, string Status, DateTime ObservedUtc);

    public class CartPriceViewModel
    {
        public PromotionQuote? Promotion { get; set; }
        public PromotionQuote? WelcomeOffer { get; set; }
        public DeliveryQuote? Delivery { get; set; }
        public decimal TotalItems { get; set; }
        public decimal Subtotal { get; set; }
        public decimal DiscountTotal { get; set; }
        public decimal Total { get; set; }
        public decimal Taxes { get; set; }
        public List<CartPriceItemViewModel> Items { get; set; } = new();
    }

    public class CartPriceItemViewModel
    {
        public int ProductId { get; set; }
        public string? ProductName { get; set; }
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal DiscountAmount { get; set; }
        public decimal LineTotal { get; set; }
    }

    public class OrderCreateItemResult
    {
        public int ProductId { get; set; }
        public string? ProductName { get; set; }
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal DiscountAmount { get; set; }
        public decimal LineTotal { get; set; }
    }

    public class OrderCreateResult
    {
        public int Id { get; set; }
        public string OrderNumber { get; set; } = string.Empty;
        public int ClientId { get; set; }
        public string? ClientName { get; set; }
        public int ProductId { get; set; }
        public string? ProductName { get; set; }
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal TotalAmount { get; set; }
        public OrderStatus Status { get; set; }
        public string? Notes { get; set; }
        public PaymentMethod PaymentMethod { get; set; }
        public int InvoiceId { get; set; }
        public string InvoiceNumber { get; set; } = string.Empty;
        public InvoiceStatus InvoiceStatus { get; set; }
        public DateTime CreatedAt { get; set; }
        public List<OrderCreateItemResult> Items { get; set; } = new();
        public decimal AmountPaid { get; set; }
        public decimal AppliedCreditAmount { get; set; }
    }

    public class OrderStatusResult
    {
        [JsonPropertyName("id")]
        public int Id { get; set; }

        [JsonPropertyName("orderNumber")]
        public string OrderNumber { get; set; } = string.Empty;

        [JsonPropertyName("status")]
        public OrderStatus Status { get; set; }

        [JsonPropertyName("updatedAt")]
        public DateTime? UpdatedAt { get; set; }
    }
}



