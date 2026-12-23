namespace SmartSofto.Commerce.Domain.Models;

public enum CouponKind { Percentage, FixedAmount, FreeDelivery }
public enum PurchaseState { Reserved, Captured, Completed, Released }

public sealed class StorefrontCoupon
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public string Code { get; set; } = "";
    public CouponKind Kind { get; set; }
    public bool IsActive { get; set; }
    public DateTime? ArchivedUtc { get; set; }
    public bool FirstOrderOnly { get; set; }
    public bool RestrictHousehold { get; set; }
    public bool RestrictDeliveryPhone { get; set; }
    public decimal Value { get; set; }
    public decimal MinimumOrder { get; set; }
    public decimal? MaximumDiscount { get; set; }
    public DateTime? StartsUtc { get; set; }
    public DateTime? EndsUtc { get; set; }
    public int? CampaignLimit { get; set; }
    public int? CustomerLimit { get; set; }
    public int? DeliveryZoneId { get; set; }
    public int? ProductGroupId { get; set; }
    public int? CategoryId { get; set; }
}

public sealed class StorefrontPurchase
{
    public long Id { get; set; }
    public int TenantId { get; set; }
    public int ClientId { get; set; }
    public string UserId { get; set; } = "";
    public Guid? CheckoutId { get; set; }
    public int? OrderId { get; set; }
    public int? CouponId { get; set; }
    public string? CouponCode { get; set; }
    public long? ExceptionId { get; set; }
    public PurchaseState State { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime? ReleasedUtc { get; set; }
    public string? ReleasedByUserId { get; set; }
    public decimal Discount { get; set; }
    public bool FreeDelivery { get; set; }
    public bool Introductory { get; set; }
    public bool HouseholdRestricted { get; set; }
    public string? EmailFingerprint { get; set; }
    public string? MobileFingerprint { get; set; }
    public string? HouseholdFingerprint { get; set; }
    public string? DeliveryPhoneFingerprint { get; set; }
}

public sealed class StorefrontCouponException
{
    public long Id { get; set; }
    public int TenantId { get; set; }
    public int CouponId { get; set; }
    public int ClientId { get; set; }
    public string ApprovedByUserId { get; set; } = "";
    public string Reason { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    public DateTime ExpiresUtc { get; set; }
}
