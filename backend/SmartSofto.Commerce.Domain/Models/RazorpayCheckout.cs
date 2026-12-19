namespace SmartSofto.Commerce.Domain.Models;

public sealed class RazorpayCheckout
{
    public DateTime? GatewayCreationStartedUtc { get; set; }
    public Guid Id { get; set; }
    public int TenantId { get; set; }
    public int ClientId { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string IdempotencyKey { get; set; } = string.Empty;
    [System.Text.Json.Serialization.JsonIgnore]
    public string RequestJson { get; set; } = string.Empty;
    [System.Text.Json.Serialization.JsonIgnore]
    public string? ShippingPhoneCiphertext { get; set; }
    public string PricingJson { get; set; } = string.Empty;
    public long AmountPaise { get; set; }
    public string? GatewayOrderId { get; set; }
    public string? GatewayPaymentId { get; set; }
    public string? LastFailedPaymentId { get; set; }
    public int? OrderId { get; set; }
    public int? InvoiceId { get; set; }
    public DateTime CreatedUtc { get; set; }
    public Guid Version { get; set; }
}

// No request payloads, contact data, gateway secrets or free-form exception text.
public sealed class CheckoutRecoveryEvent
{
    public long Id { get; set; }
    public Guid CheckoutId { get; set; }
    public string ActorId { get; set; } = "";
    public string Action { get; set; } = "";
    public long? RequestedRefundPaise { get; init; }
    public string Outcome { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
}
