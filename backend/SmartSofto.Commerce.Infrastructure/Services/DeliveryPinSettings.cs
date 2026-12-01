using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;

namespace SmartSofto.Commerce.Infrastructure.Services;

public static class DeliveryPinSettings
{
    private const string PropertyName = "deliveryPinCodes";
    public const string UnavailableMessage = "Delivery is unavailable for this PIN code.";

    private static JsonObject ReadSettings(string? json) =>
        string.IsNullOrWhiteSpace(json) ? new JsonObject() : JsonNode.Parse(json)!.AsObject();

    public static string? Normalize(string? value)
    {
        if (value is null) return null;
        var pin = string.Concat(value.Where(c => !char.IsWhiteSpace(c) && c != '-'));
        return pin.Length == 6 && pin.All(c => c is >= '0' and <= '9') ? pin : null;
    }

    public static IReadOnlyList<string> ReadPinCodes(string? json)
    {
        if (ReadSettings(json)[PropertyName] is not JsonArray pins) return [];
        return pins.Select(pin => pin?.GetValue<string>())
            .OfType<string>()
            .Select(Normalize)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .OrderBy(pin => pin, StringComparer.Ordinal)
            .ToList();
    }

    public static string ReplacePinCodes(string? json, IEnumerable<string> values)
    {
        var settings = ReadSettings(json);
        var pins = values.Select(value => Normalize(value)
                ?? throw new InvalidOperationException("Enter only six-digit delivery PIN codes."))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(pin => pin, StringComparer.Ordinal);
        settings[PropertyName] = new JsonArray(pins.Select(pin => (JsonNode?)JsonValue.Create(pin)).ToArray());
        return settings.ToJsonString();
    }

    public static async Task<bool> IsServiceableAsync(
        ApplicationDbContext context, int tenantId, string? postalCode, CancellationToken cancellationToken = default)
    {
        var pin = Normalize(postalCode);
        if (pin is null) return false;
        var settings = await context.Tenants.AsNoTracking().Where(tenant => tenant.Id == tenantId && tenant.IsActive)
            .Select(tenant => tenant.SettingsJson).SingleOrDefaultAsync(cancellationToken);
        return ReadPinCodes(settings).Contains(pin, StringComparer.Ordinal);
    }

    internal static async Task EnsureServiceableAsync(ApplicationDbContext context, int tenantId, string? postalCode)
    {
        if (!await IsServiceableAsync(context, tenantId, postalCode))
            throw new InvalidOperationException(UnavailableMessage);
    }
}
