namespace SmartSofto.Commerce.Domain.Models;

public class DeliveryZone
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public decimal MinimumOrder { get; set; }
    public string? PriorityDeliveryJson { get; set; }
    public decimal DeliveryCharge { get; set; }
    public string? GstTreatment { get; set; }
    public decimal? ServiceGstRate { get; set; }
    public string? SacCode { get; set; }
    public decimal? FreeDeliveryThreshold { get; set; }
    public ICollection<DeliveryZonePin> Pins { get; set; } = new List<DeliveryZonePin>();
}

public class DeliveryZonePin
{
    public int TenantId { get; set; }
    public string PinCode { get; set; } = string.Empty;
    public int DeliveryZoneId { get; set; }
    public DeliveryZone Zone { get; set; } = null!;
}

public sealed record PriorityDeliverySettings(string Window, decimal Below199 = 49m,
    decimal Below399 = 39m, decimal Below599 = 19m);
