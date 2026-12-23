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

public sealed record PriorityDeliverySettings(string? Window = null, decimal Below199 = 49m,
    decimal Below399 = 39m, decimal Below599 = 19m, int? MinimumMinutes = null, int? MaximumMinutes = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string? DisplayWindow => MaximumMinutes is int maximum
        ? MinimumMinutes is int minimum && minimum > 0 && minimum < maximum
            ? $"{Duration(minimum)} to {Duration(maximum)}"
            : $"Within {Duration(maximum)}"
        : string.IsNullOrWhiteSpace(Window) ? null : Window;

    private static string Duration(int minutes) =>
        minutes % 60 == 0 ? $"{minutes / 60} hour{(minutes == 60 ? "" : "s")}" : $"{minutes} minutes";
}
