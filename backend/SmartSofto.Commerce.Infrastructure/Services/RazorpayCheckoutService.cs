using System.Data;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Infrastructure.Services;

public sealed class RazorpaySettings
{
    public string? KeyId { get; set; }
    public string? KeySecret { get; set; }
    public string? WebhookSecret { get; set; }
}

public sealed class RazorpayCheckoutService(
    ApplicationDbContext context, OrderService orders, IOrderPricingService pricing,
    HttpClient http, IOptions<RazorpaySettings> options, ContactVerificationPolicy? contactVerification = null)
{
    private const string Currency = "INR";
    private readonly RazorpaySettings _settings = options.Value;

    public sealed record Line(int ProductId, decimal Quantity);
    public sealed record StartRequest(List<Line> Items, int? ShippingAddressId, AddressRequest? ShippingAddress);
    public sealed record VerifyRequest(string RazorpayOrderId, string RazorpayPaymentId, string RazorpaySignature);
    public sealed record CheckoutResult(Guid CheckoutId, string? RazorpayOrderId, string KeyId,
        long AmountPaise, string Currency, string Status, int? OrderId, int? InvoiceId);

    public bool IsConfigured => _settings.KeyId is { } key && key.StartsWith("rzp_test_", StringComparison.Ordinal)
        && key.Length > "rzp_test_".Length && !string.IsNullOrWhiteSpace(_settings.KeySecret)
        && !string.IsNullOrWhiteSpace(_settings.WebhookSecret);

    public async Task<CheckoutResult> StartAsync(
        int tenantId, string userId, string key, StartRequest input, CancellationToken ct)
    {
        if (key.Length is < 1 or > 64 || !Regex.IsMatch(key, @"\A[A-Za-z0-9_-]+\z"))
            throw new InvalidOperationException("Supply an Idempotency-Key of 1–64 letters, digits, underscores or hyphens.");
        if (input.Items is not { Count: > 0 } || input.Items.Any(item => item == null
            || item.ProductId <= 0 || item.Quantity <= 0 || decimal.Round(item.Quantity, 3) != item.Quantity))
            throw new InvalidOperationException("Supply valid cart items with positive quantities of at most three decimal places.");
        if ((input.ShippingAddressId.HasValue && input.ShippingAddressId <= 0)
            || (input.ShippingAddressId.HasValue == (input.ShippingAddress != null)))
            throw new InvalidOperationException("Supply one shipping address or saved address ID.");

        var client = await context.Clients.AsNoTracking().FirstOrDefaultAsync(
            c => c.TenantId == tenantId && c.UserId == userId && c.IsActive, ct);
        if (client == null) throw new InvalidOperationException("An active client profile is required.");

        var request = new MultiOrderRequest
        {
            ClientId = client.Id,
            Items = input.Items.GroupBy(l => l.ProductId).OrderBy(g => g.Key)
                .Select(g => new OrderLineRequest { ProductId = g.Key, Quantity = g.Sum(l => l.Quantity) }).ToList(),
            ShippingAddressId = input.ShippingAddressId,
            ShippingAddress = input.ShippingAddress
        };
        var attempt = await context.RazorpayCheckouts.SingleOrDefaultAsync(
            x => x.TenantId == tenantId && x.UserId == userId && x.IdempotencyKey == key, ct);
        var isNew = attempt == null;
        if (attempt != null)
        {
            var accepted = JsonSerializer.Deserialize<MultiOrderRequest>(attempt.RequestJson)!;
            if (request.ShippingAddressId.HasValue)
                request.ShippingAddress = accepted.ShippingAddress;
            if (attempt.RequestJson != JsonSerializer.Serialize(request))
                throw new InvalidOperationException("This Idempotency-Key belongs to a different checkout.");

            if (attempt.GatewayPaymentId != null || attempt.OrderId != null)
                return Result(attempt);

            await pricing.EnsureOnlineEligibilityAsync(tenantId, request.Items.Select(item => item.ProductId), ct);
            await orders.ValidateRazorpayShippingAsync(tenantId, client, request);
            var acceptedQuote = JsonSerializer.Deserialize<OrderPricingResult>(attempt.PricingJson)!;
            await DeliveryPinSettings.ApplyToQuoteAsync(context, tenantId, request.ShippingAddress!.Pincode, acceptedQuote, ct);
            DeliveryPinSettings.EnsureCheckoutAllowed(acceptedQuote.Delivery);
            if (acceptedQuote.Total * 100m != attempt.AmountPaise)
                throw new InvalidOperationException("Delivery pricing changed. Start a new checkout.");
            var snapshot = JsonSerializer.Serialize(request);
            if (snapshot != attempt.RequestJson)
            {
                attempt.RequestJson = snapshot;
                await SaveAttemptAsync(attempt, ct);
            }
        }
        if (attempt == null)
        {
            if (contactVerification is not null) await contactVerification.EnsureNewPurchaseAsync(tenantId, userId, ct);
            await orders.ValidateRazorpayShippingAsync(tenantId, client, request);
            var quote = await pricing.PriceAsync(tenantId, request.Items.Select(item => new PricingLineInput
            {
                ProductId = item.ProductId,
                Quantity = item.Quantity
            }).ToList(), true, onlineOnly: true);
            await DeliveryPinSettings.ApplyToQuoteAsync(context, tenantId, request.ShippingAddress!.Pincode, quote, ct);
            DeliveryPinSettings.EnsureCheckoutAllowed(quote.Delivery);
            if (quote.Total < 1m || quote.Total > long.MaxValue / 100m)
                throw new InvalidOperationException("Checkout total must be at least ₹1 and supplied in INR.");

            attempt = new RazorpayCheckout
            {
                Id = Guid.NewGuid(), TenantId = tenantId, ClientId = client.Id, UserId = userId,
                IdempotencyKey = key, RequestJson = JsonSerializer.Serialize(request), PricingJson = JsonSerializer.Serialize(quote),
                AmountPaise = (long)(quote.Total * 100m), Version = Guid.NewGuid(), CreatedUtc = DateTime.UtcNow
            };
            context.RazorpayCheckouts.Add(attempt);
            await context.SaveChangesAsync(ct);
        }

        if (attempt.GatewayOrderId == null)
        {
            await using var transaction = await context.Database.BeginTransactionAsync(ct);
            await context.Entry(attempt).ReloadAsync(ct);
            if (attempt.GatewayOrderId != null) return Result(attempt);
            await SaveAttemptAsync(attempt, ct);

            var receipt = attempt.Id.ToString("N");
            GatewayOrder? remote = null;
            if (!isNew)
            {
                var matches = await SendAsync<GatewayOrders>(HttpMethod.Get, $"orders?receipt={receipt}", null, ct);
                var matchingOrders = matches.Items.Where(item => item.Receipt == receipt).ToList();
                if (matchingOrders.Count > 1)
                    throw new HttpRequestException("Multiple Razorpay orders matched the checkout receipt.");
                remote = matchingOrders.SingleOrDefault();
            }
            remote ??= await SendAsync<GatewayOrder>(HttpMethod.Post, "orders", new
            {
                amount = attempt.AmountPaise,
                currency = Currency,
                receipt,
                partial_payment = false
            }, ct);
            if (!IsGatewayId(remote.Id, "order") || remote.Currency != Currency
                || remote.Amount != attempt.AmountPaise || remote.Receipt != receipt)
                throw new HttpRequestException("Razorpay returned an unexpected checkout order.");

            attempt.GatewayOrderId = remote.Id;
            await SaveAttemptAsync(attempt, ct);
            await transaction.CommitAsync(ct);
        }
        return Result(attempt);
    }

    public async Task<CheckoutResult?> VerifyAsync(
        int tenantId, string userId, Guid id, VerifyRequest input, CancellationToken ct)
    {
        var attempt = await context.RazorpayCheckouts.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == id && x.TenantId == tenantId && x.UserId == userId, ct);
        if (attempt == null) return null;
        if (!IsGatewayId(input.RazorpayPaymentId, "pay") || attempt.GatewayOrderId == null
            || input.RazorpayOrderId != attempt.GatewayOrderId
            || !ValidateSignature(Encoding.UTF8.GetBytes($"{attempt.GatewayOrderId}|{input.RazorpayPaymentId}"),
                _settings.KeySecret!, input.RazorpaySignature))
            throw new UnauthorizedAccessException("Invalid Razorpay checkout signature.");
        return await VerifyGatewayPaymentAsync(attempt, input.RazorpayPaymentId, ct);
    }

    public async Task HandleWebhookAsync(byte[] rawBody, string signature, CancellationToken ct)
    {
        if (!ValidateSignature(rawBody, _settings.WebhookSecret!, signature))
            throw new UnauthorizedAccessException("Invalid Razorpay webhook signature.");
        using var document = JsonDocument.Parse(rawBody);
        var root = document.RootElement;
        if (!root.TryGetProperty("event", out var eventName)
            || eventName.GetString() is not ("payment.captured" or "payment.failed"))
            return;
        var payment = root.GetProperty("payload").GetProperty("payment").GetProperty("entity");
        var orderId = payment.GetProperty("order_id").GetString();
        var paymentId = payment.GetProperty("id").GetString();
        if (!IsGatewayId(orderId, "order") || !IsGatewayId(paymentId, "pay")) return;
        var attempt = await context.RazorpayCheckouts.AsNoTracking().SingleOrDefaultAsync(x => x.GatewayOrderId == orderId, ct);
        if (attempt != null) await VerifyGatewayPaymentAsync(attempt, paymentId!, ct);
    }

    private async Task<CheckoutResult> VerifyGatewayPaymentAsync(RazorpayCheckout snapshot, string paymentId, CancellationToken ct)
    {
        if (snapshot.OrderId != null && snapshot.GatewayPaymentId == paymentId) return Result(snapshot);
        var payment = await SendAsync<GatewayPayment>(HttpMethod.Get, $"payments/{paymentId}", null, ct);
        if (payment.Id != paymentId || payment.OrderId != snapshot.GatewayOrderId
            || payment.Currency != Currency || payment.Amount != snapshot.AmountPaise)
            throw new InvalidOperationException("Razorpay payment does not match this checkout.");
        var attempt = await context.RazorpayCheckouts.SingleAsync(x => x.Id == snapshot.Id, ct);
        if (payment.Status == "failed" && !payment.Captured)
        {
            if (attempt.GatewayPaymentId == null && attempt.LastFailedPaymentId != paymentId)
            {
                attempt.LastFailedPaymentId = paymentId;
                await SaveAttemptAsync(attempt, ct);
            }
            return Result(attempt);
        }
        if (!payment.Captured || payment.Status != "captured" || payment.AmountRefunded != 0)
            return Result(attempt);

        if (attempt.GatewayPaymentId != null && attempt.GatewayPaymentId != paymentId)
            throw new InvalidOperationException("This checkout already has a different captured payment.");
        if (attempt.GatewayPaymentId == null)
        {
            // Persist the capture before fulfillment so a stock or database failure is recoverable.
            attempt.GatewayPaymentId = paymentId;
            await SaveAttemptAsync(attempt, ct);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await context.Entry(attempt).ReloadAsync(ct);
        if (attempt.OrderId != null) return Result(attempt);
        await SaveAttemptAsync(attempt, ct); // Acquire the attempt row before creating the order.

        var request = JsonSerializer.Deserialize<MultiOrderRequest>(attempt.RequestJson)!;
        var quote = JsonSerializer.Deserialize<OrderPricingResult>(attempt.PricingJson)!;
        if (!await context.Clients.AnyAsync(c => c.Id == attempt.ClientId && c.UserId == attempt.UserId
            && c.TenantId == attempt.TenantId && c.IsActive, ct))
            throw new InvalidOperationException("Captured payment requires fulfillment review because the client account is no longer active.");
        var result = await orders.CreateRazorpayOrderAsync(attempt.TenantId, request, quote, paymentId);
        attempt.OrderId = result.Id;
        attempt.InvoiceId = result.InvoiceId;
        await SaveAttemptAsync(attempt, ct);
        await transaction.CommitAsync(ct);
        return Result(attempt);
    }

    private async Task SaveAttemptAsync(RazorpayCheckout attempt, CancellationToken ct)
    {
        attempt.Version = Guid.NewGuid();
        await context.SaveChangesAsync(ct);
    }

    private CheckoutResult Result(RazorpayCheckout x) => new(
        x.Id, x.GatewayOrderId, _settings.KeyId!, x.AmountPaise, Currency,
        x.OrderId != null ? "completed" : x.GatewayPaymentId != null ? "captured" :
        x.LastFailedPaymentId != null ? "failed" : "pending",
        x.OrderId, x.InvoiceId);

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? payload, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path);
        var credentials = Encoding.UTF8.GetBytes($"{_settings.KeyId}:{_settings.KeySecret}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(credentials));
        if (payload != null) request.Content = JsonContent.Create(payload);
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: ct)
            ?? throw new HttpRequestException("Razorpay returned an empty response.");
    }

    private static bool IsGatewayId(string? value, string prefix) =>
        value is { Length: <= 64 } && Regex.IsMatch(value, $@"\A{prefix}_[A-Za-z0-9]+\z");

    private static bool ValidateSignature(ReadOnlySpan<byte> data, string secret, string? signature)
    {
        if (signature?.Length != 64) return false;
        try
        {
            var actual = Convert.FromHexString(signature);
            var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), data);
            return CryptographicOperations.FixedTimeEquals(expected, actual);
        }
        catch (FormatException) { return false; }
    }

    private sealed record GatewayOrder(string Id, string Receipt, long Amount, string Currency);
    private sealed record GatewayOrders(List<GatewayOrder> Items);
    private sealed record GatewayPayment(string Id, [property: JsonPropertyName("order_id")] string OrderId,
        long Amount, string Currency, string Status, bool Captured,
        [property: JsonPropertyName("amount_refunded")] long AmountRefunded);
}
