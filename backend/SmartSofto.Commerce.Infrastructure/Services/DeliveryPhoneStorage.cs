using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Infrastructure.Services;

public sealed class DeliveryPhoneStorage(ApplicationDbContext db, Func<DeliveryPhoneKeyRing>? ring)
{
    internal DeliveryPhoneKeyRing Keys => ring?.Invoke() ?? throw new CryptographicException("Delivery phone protection is unavailable.");
    internal static string Context(ClientAddress address) =>
        FormattableString.Invariant($"address/{address.TenantId}/{address.ClientId}/{address.Id}");
    internal static string Context(SupportTicket ticket) =>
        FormattableString.Invariant($"support/{ticket.TenantId}/{ticket.RequestId:D}");
    public string? Read(SupportTicket ticket) => Read(ticket.PhoneCiphertext, null, Context(ticket));
    public void Set(SupportTicket ticket, string phone) => ticket.PhoneCiphertext = Protect(phone, Context(ticket));

    internal static string Context(OrderHandover h) =>
        FormattableString.Invariant($"handover/{h.TenantId}/{h.OrderId}/{h.RequestId:D}");
    internal static string Context(Order order) =>
        FormattableString.Invariant($"order/{order.TenantId}/{order.ClientId}/{order.Id}");
    internal static string Context(RazorpayCheckout checkout) =>
        FormattableString.Invariant($"checkout/{checkout.TenantId}/{checkout.ClientId}/{checkout.Id:D}");

    public string? Read(ClientAddress address) => Read(address.PhoneCiphertext, address.Phone, Context(address));
    public string? Read(Order order) => Read(order.ShippingPhoneCiphertext, order.ShippingPhone, Context(order));
    internal string? Read(string? encrypted, string? legacy, string context) =>
        encrypted == null ? legacy : Keys.Unprotect(encrypted, context).Phone;

    public void Set(ClientAddress address, string? phone)
    {
        // A legacy value may be replaced by its owner. Existing ciphertext must authenticate before replacement.
        if (address.PhoneCiphertext != null) _ = Read(address);
        if (!string.IsNullOrEmpty(address.Phone)) _ = Keys;
        address.PhoneCiphertext = Protect(phone, Context(address));
        address.Phone = string.Empty;
    }

    public void Set(Order order, string? phone) =>
        order.ShippingPhoneCiphertext = Protect(phone, Context(order));

    internal string? Protect(string? value, string context)
    {
        if (string.IsNullOrEmpty(value)) return null;
        var protectedPhone = Keys.Protect(value, context);
        // The unique reservation and ciphertext commit together. A collision fails the write.
        db.DeliveryPhoneNonces.Add(new() { Nonce = protectedPhone.Nonce });
        return protectedPhone.Envelope;
    }

    internal MultiOrderRequest ReadCheckout(RazorpayCheckout checkout)
    {
        var request = JsonSerializer.Deserialize<MultiOrderRequest>(checkout.RequestJson)
            ?? throw new CryptographicException("Invalid checkout snapshot.");
        if (checkout.ShippingPhoneCiphertext != null)
        {
            var phones = JsonSerializer.Deserialize<CheckoutPhones>(Read(checkout.ShippingPhoneCiphertext, null, Context(checkout))!)
                ?? throw new CryptographicException("Invalid checkout snapshot.");
            if (request.ShippingAddress != null) request.ShippingAddress.Phone = phones.Shipping;
            if (request.BillingAddress != null) request.BillingAddress.Phone = phones.Billing;
            request.Phone = phones.Contact;
        }
        return request;
    }

    internal void StoreCheckout(RazorpayCheckout checkout, MultiOrderRequest request)
    {
        checkout.RequestJson = JsonSerializer.Serialize(request);
        var snapshot = new CheckoutPhoneSnapshot(checkout.RequestJson);
        checkout.ShippingPhoneCiphertext = Protect(snapshot.Payload, Context(checkout));
        checkout.RequestJson = snapshot.WithoutPhone();
    }
}

// Remove only phone data. Keep other retained JSON, including fields an older snapshot may contain.
internal sealed record CheckoutPhones(string? Shipping, string? Billing, string? Contact);

internal sealed class CheckoutPhoneSnapshot(string json)
{
    private readonly JsonObject root = JsonNode.Parse(json)?.AsObject()
        ?? throw new CryptographicException("Invalid checkout snapshot.");
    private JsonObject? Shipping => root["ShippingAddress"]?.AsObject();
    private JsonObject? Billing => root["BillingAddress"]?.AsObject();
    internal string? Payload
    {
        get
        {
            var phones = new CheckoutPhones(Shipping?["Phone"]?.GetValue<string>(),
                Billing?["Phone"]?.GetValue<string>(), root["Phone"]?.GetValue<string>());
            return phones is { Shipping: null, Billing: null, Contact: null } ? null : JsonSerializer.Serialize(phones);
        }
    }

    internal string WithoutPhone()
    {
        if (Payload == null) return json;
        if (Shipping?["Phone"] != null) Shipping["Phone"] = null;
        if (Billing?["Phone"] != null) Billing["Phone"] = null;
        if (root["Phone"] != null) root["Phone"] = null;
        return root.ToJsonString();
    }
}
