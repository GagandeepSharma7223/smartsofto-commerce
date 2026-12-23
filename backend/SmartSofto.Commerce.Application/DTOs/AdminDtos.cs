using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Application.DTOs
{
    public class AdminDashboardSummaryDto
    {
        [JsonPropertyName("productsCount")]
        public int ProductsCount { get; set; }

        [JsonPropertyName("ordersCount")]
        public int OrdersCount { get; set; }

        [JsonPropertyName("revenue7d")]
        public decimal Revenue7d { get; set; }

        [JsonPropertyName("revenue30d")]
        public decimal Revenue30d { get; set; }

        [JsonPropertyName("unpaidInvoices")]
        public int UnpaidInvoices { get; set; }

        [JsonPropertyName("partiallyPaidInvoices")]
        public int PartiallyPaidInvoices { get; set; }
    }

    public class AdminOrderSummaryDto
    {
        public string? DeliveryMethod { get; set; }
        public bool HasDeliveryIssue { get; set; }
        public bool HasActiveCancellation { get; set; }
        public CancellationState? ActiveCancellationState { get; set; }
        public RefundIntentState? LatestRefundIntentState { get; set; }
        public RazorpayRefundStatus? LatestProviderRefundStatus { get; set; }
        public int Id { get; set; }
        public string OrderNumber { get; set; } = string.Empty;
        public int ClientId { get; set; }
        public string? ClientName { get; set; }
        public int ProductId { get; set; }
        public string? ProductName { get; set; }
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal TotalAmount { get; set; }
        public decimal AdjustmentTotal { get; set; }
        public decimal AdjustedTotalAmount { get; set; }
        public int AdjustmentCount { get; set; }
        public OrderStatus Status { get; set; }
        public PaymentMethod PaymentMethod { get; set; }
        public InvoiceStatus InvoiceStatus { get; set; }
        public decimal AmountPaid { get; set; }
        public decimal AppliedCreditAmount { get; set; }
        public decimal SettledAmount { get; set; }
        public DateTime OrderDate { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public decimal RemainingAmount { get; set; }
    }

    public class AdminInvoiceSummaryDto
    {
        public bool IsCancelled { get; set; }
        public int Id { get; set; }
        public string InvoiceNumber { get; set; } = string.Empty;
        public bool IsConsolidated { get; set; }
        public int? OrderId { get; set; }
        public string? OrderNumber { get; set; }
        public string? ClientName { get; set; }
        public decimal Amount { get; set; }
        public PaymentMethod PaymentMethod { get; set; }
        public string? ReferenceNumber { get; set; }
        public InvoiceStatus Status { get; set; }
        public string? Notes { get; set; }
        public DateTime InvoiceDate { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public decimal? OrderTotalAmount { get; set; }
        public decimal? OrderAdjustmentTotal { get; set; }
        public decimal? OrderAdjustedTotalAmount { get; set; }
        public int? OrderAdjustmentCount { get; set; }
        public decimal? OrderAmountPaid { get; set; }
        public decimal? OrderAppliedCreditAmount { get; set; }
        public decimal? OrderSettledAmount { get; set; }
        public InvoiceStatus? OrderInvoiceStatus { get; set; }
        public decimal PresentationPaymentReceived { get; set; }
        public decimal PresentationCreditApplied { get; set; }
        public PaymentMethod? PresentationPaymentMethod { get; set; }
        public int ExplicitPaymentAllocationCount { get; set; }
    }

    public class AdminCreateInvoiceRequest
    {
        public int OrderId { get; set; }
        public decimal Amount { get; set; }
        public PaymentMethod PaymentMethod { get; set; }
        public string? ReferenceNumber { get; set; }
        public string? Notes { get; set; }
    }

    public class AdminInvoiceCreateResultDto
    {
        public int Id { get; set; }
        public string InvoiceNumber { get; set; } = string.Empty;
        public int OrderId { get; set; }
        public decimal Amount { get; set; }
        public PaymentMethod PaymentMethod { get; set; }
        public InvoiceStatus Status { get; set; }
        public string? ReferenceNumber { get; set; }
        public string? Notes { get; set; }
        public DateTime InvoiceDate { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class AdminMonthlyRevenueDto
    {
        [JsonPropertyName("month")]
        public int Month { get; set; }

        [JsonPropertyName("total")]
        public decimal Total { get; set; }
    }

    public class AdminTotalRevenueDto
    {
        [JsonPropertyName("total")]
        public decimal Total { get; set; }
    }

    public class ClientCreditBalanceDto
    {
        public int ClientId { get; set; }
        public string? ClientName { get; set; }
        public decimal AvailableCredit { get; set; }
        public decimal OutstandingAmount { get; set; }
    }

    public class ConsolidatedInvoiceRequest
    {
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
    }

    public class ConsolidatedInvoiceDto
    {
        public int? InvoiceId { get; set; }
        public string? InvoiceNumber { get; set; }
        public int ClientId { get; set; }
        public string ClientName { get; set; } = string.Empty;
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public DateTime? DueDate { get; set; }
        public decimal TaxableAmount { get; set; }
        public decimal CgstAmount { get; set; }
        public decimal SgstAmount { get; set; }
        public decimal IgstAmount { get; set; }
        public decimal TotalAmount { get; set; }
        public decimal SettledAmount { get; set; }
        public decimal BalanceDue { get; set; }
        public InvoiceStatus Status { get; set; }
        public IReadOnlyList<ConsolidatedInvoiceLineDto> Lines { get; set; } = [];
    }

    public class ConsolidatedInvoiceLineDto
    {
        public int OrderId { get; set; }
        public string OrderNumber { get; set; } = string.Empty;
        public DateTime OrderDate { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public Unit Unit { get; set; }
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public string? HsnCode { get; set; }
        public decimal GstRate { get; set; }
        public decimal TaxableAmount { get; set; }
        public decimal CgstAmount { get; set; }
        public decimal SgstAmount { get; set; }
        public decimal IgstAmount { get; set; }
        public decimal LineTotal { get; set; }
    }

    public class ClientAccountTransactionDto
    {
        public long Id { get; set; }
        public int ClientId { get; set; }
        public int TenantId { get; set; }
        public ClientAccountTransactionType Type { get; set; }
        public decimal Amount { get; set; }
        public PaymentMethod? PaymentMethod { get; set; }
        public string ReferenceType { get; set; } = string.Empty;
        public string? ReferenceId { get; set; }
        public string? ReferenceNumber { get; set; }
        public string? Note { get; set; }
        public DateTime EffectiveDate { get; set; }
        public DateTime CreatedUtc { get; set; }
    }

    public class ClientLedgerDto
    {
        public int ClientId { get; set; }
        public string ClientName { get; set; } = string.Empty;
        public decimal Outstanding { get; set; }
        public decimal AvailableCredit { get; set; }
        public decimal NetBalance { get; set; }
        public IReadOnlyList<ClientLedgerEntryDto> Entries { get; set; } = [];
    }

    public class ClientLedgerEntryDto
    {
        public DateTime Date { get; set; }
        public string Type { get; set; } = string.Empty;
        public string? Reference { get; set; }
        public string Description { get; set; } = string.Empty;
        public decimal Debit { get; set; }
        public decimal Credit { get; set; }
        public decimal Balance { get; set; }
    }

    public class AdminCreateAdvancePaymentRequest
    {
        public decimal Amount { get; set; }
        public PaymentMethod PaymentMethod { get; set; }
        public string? ReferenceNumber { get; set; }
        public string? Note { get; set; }
        public DateTime? EffectiveDate { get; set; }
    }

    public class OrderAdjustmentDto
    {
        public long Id { get; set; }
        public int OrderId { get; set; }
        public int? InvoiceId { get; set; }
        public string? InvoiceNumber { get; set; }
        public int TenantId { get; set; }
        public OrderAdjustmentType Type { get; set; }
        public decimal Amount { get; set; }
        public string Reason { get; set; } = string.Empty;
        public string? Note { get; set; }
        public DateTime CreatedUtc { get; set; }
    }

    public class AdminCreateOrderAdjustmentRequest
    {
        public OrderAdjustmentType Type { get; set; } = OrderAdjustmentType.Discount;
        public decimal Amount { get; set; }
        public string Reason { get; set; } = string.Empty;
        public string? Note { get; set; }
    }
}
