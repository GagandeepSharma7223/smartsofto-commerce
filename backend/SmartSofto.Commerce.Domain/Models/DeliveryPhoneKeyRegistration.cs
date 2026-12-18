namespace SmartSofto.Commerce.Domain.Models;

public sealed class DeliveryPhoneKeyRegistration
{
    public string KeyId { get; init; } = null!;
    public string Fingerprint { get; init; } = null!;
}
