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
using SmartSofto.Commerce.Shared;

namespace SmartSofto.Commerce.Infrastructure.Services;

public sealed class RazorpaySettings
{
    public string? KeyId { get; set; }
    public string? KeySecret { get; set; }
    public string? WebhookSecret { get; set; }
    public bool RefundSubmissionEnabled { get; set; }
}

public sealed partial class RazorpayCheckoutService(
    ApplicationDbContext context, OrderService orders, IOrderPricingService pricing,
    HttpClient http, IOptions<RazorpaySettings> options, ContactVerificationPolicy? contactVerification = null,
    StorefrontPromotions? promotions = null)
{
    private const string Currency = "INR";
    private const string PaymentReviewMessage = "Review your existing payment in checkout before starting a new payment.";
    internal const decimal MinimumAmount = 1m;
    private readonly RazorpaySettings _settings = options.Value;

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record Line(int ProductId, decimal Quantity);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record StartRequest(List<Line> Items, int? ShippingAddressId, AddressRequest? ShippingAddress,
        string? CouponCode = null, long? ExpectedAmountPaise = null, bool? SaveShippingAddress = null, string? ShippingPhone = null,
        bool ResumeExisting = false, string? DeliveryMethod = null, bool SaveDeliveryPhone = false);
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
        if (input.ShippingPhone != null && !input.ShippingAddressId.HasValue)
            throw new InvalidOperationException("Supply the delivery phone on the new address.");
        var overridePhone = IndianMobile.DeliveryDigits(input.ShippingPhone);
        if (input.ShippingPhone != null && overridePhone == null)
            throw new InvalidOperationException(IndianMobile.DeliveryError);
        if (input.SaveDeliveryPhone && overridePhone == null)
            throw new InvalidOperationException("Enter a new delivery phone to save it to this address.");

        var client = await context.Clients.AsNoTracking().FirstOrDefaultAsync(
            c => c.TenantId == tenantId && c.UserId == userId && c.IsActive, ct);
        if (client == null) throw new InvalidOperationException("An active client profile is required.");

        var request = new MultiOrderRequest
        {
            ClientId = client.Id,
            Items = input.Items.GroupBy(l => l.ProductId).OrderBy(g => g.Key)
                .Select(g => new OrderLineRequest { ProductId = g.Key, Quantity = g.Sum(l => l.Quantity) }).ToList(),
            ShippingAddressId = input.ShippingAddressId,
            ShippingAddress = input.ShippingAddress,
            SaveShippingAddress = input.SaveShippingAddress,
            DeliveryMethod = input.DeliveryMethod,
            CouponCode = StorefrontPromotions.NormalizeCode(input.CouponCode)
        };
        using var reservationTransaction = promotions == null ? null : await context.Database.BeginTransactionAsync(ct);
        if (promotions != null) await promotions.LockTenantAsync(tenantId, ct);
        var attempt = await context.RazorpayCheckouts.SingleOrDefaultAsync(
            x => x.TenantId == tenantId && x.UserId == userId && x.IdempotencyKey == key, ct);
        if (attempt == null && input.ResumeExisting)
            throw new InvalidOperationException("This checkout was not started. Start checkout again.");
        if (attempt != null)
        {
            if (attempt.ClientId != client.Id) throw new InvalidOperationException("This checkout belongs to another client.");
            if (promotions != null && await context.StorefrontPurchases.AnyAsync(x => x.TenantId == tenantId
                && x.CheckoutId == attempt.Id && x.State == PurchaseState.Released, ct))
                throw new InvalidOperationException("This checkout has been released. Start a new checkout.");
            var accepted = context.DeliveryPhones.ReadCheckout(attempt);
            // An omitted method on a replay means the method already accepted for this attempt.
            if (input.DeliveryMethod == null)
                request.DeliveryMethod = accepted.DeliveryMethod;
            if (request.ShippingAddress is { } retry && accepted.ShippingAddress is { City: "Gurugram", State: "Haryana", Country: "India" }
                && !string.IsNullOrWhiteSpace(retry.Line1))
                DeliveryPinSettings.ValidateRetailArea(retry);
            if (request.ShippingAddressId.HasValue)
            {
                if (overridePhone != null && overridePhone != IndianMobile.DeliveryDigits(accepted.ShippingAddress?.Phone))
                    throw new InvalidOperationException("This Idempotency-Key belongs to a different checkout.");
                request.ShippingAddress = accepted.ShippingAddress;
            }
            else if (request.ShippingAddress is { } address && accepted.ShippingAddress is { } previousAddress
                && ((input.ResumeExisting && address.Phone == null) ||
                    (IndianMobile.DeliveryDigits(address.Phone) is { } phone && phone == IndianMobile.DeliveryDigits(previousAddress.Phone))))
                address.Phone = previousAddress.Phone;
            if (JsonSerializer.Serialize(accepted) != JsonSerializer.Serialize(request))
                throw new InvalidOperationException("This Idempotency-Key belongs to a different checkout.");

            if (attempt.GatewayPaymentId != null || attempt.OrderId != null)
                return Result(attempt);

            await pricing.EnsureOnlineEligibilityAsync(tenantId, request.Items.Select(item => item.ProductId), ct);
            var sellerState = await orders.ValidateRazorpayShippingAsync(tenantId, client, request, ct);
            var acceptedQuote = JsonSerializer.Deserialize<OrderPricingResult>(attempt.PricingJson)!;
            if (acceptedQuote.SellerState is { } acceptedState
                && OrderService.NormalizeState(acceptedState) != OrderService.NormalizeState(sellerState))
                throw new InvalidOperationException("Supplier GST jurisdiction changed. Start a new checkout.");
            var acceptedDelivery = acceptedQuote.Delivery;
            await DeliveryPinSettings.ApplyToQuoteAsync(context, tenantId, request.ShippingAddress!.Pincode, acceptedQuote, ct, request.DeliveryMethod);
            DeliveryPinSettings.EnsureCheckoutAllowed(acceptedQuote.Delivery);
            if (acceptedDelivery?.Method != acceptedQuote.Delivery?.Method ||
                acceptedDelivery?.Window != acceptedQuote.Delivery?.Window ||
                acceptedQuote.Total * 100m != attempt.AmountPaise)
                throw new InvalidOperationException("Delivery pricing changed. Start a new checkout.");
            if (acceptedDelivery is { DeliveryCharge: > 0 })
            {
                OrderService.ApplyDeliveryJurisdiction(acceptedQuote, sellerState, request.ShippingAddress.State!);
                var currentDelivery = acceptedQuote.Delivery!;
                if (acceptedDelivery.GstTreatment != currentDelivery.GstTreatment
                    || !acceptedDelivery.TaxLines.SequenceEqual(currentDelivery.TaxLines))
                    throw new InvalidOperationException("Delivery tax changed. Start a new checkout.");
            }
        }
        if (attempt == null)
        {
            if (input.ExpectedAmountPaise is not > 0)
                throw new InvalidOperationException("The checkout total changed. Review the updated order summary before paying.");
            var open = await OpenCheckouts(tenantId).Where(x => x.UserId == userId).Take(2).ToListAsync(ct);
            if (open.Count > 1) throw new InvalidOperationException(PaymentReviewMessage);
            var prior = open.SingleOrDefault();
            StorefrontPurchase? reservation = null;
            if (prior != null)
            {
                if (promotions == null || prior.ClientId != client.Id || prior.GatewayPaymentId != null ||
                    prior.LastFailedPaymentId != null || (prior.GatewayOrderId == null && prior.GatewayCreationStartedUtc != null))
                    throw new InvalidOperationException(PaymentReviewMessage);
                reservation = await context.StorefrontPurchases.SingleOrDefaultAsync(p => p.TenantId == tenantId
                    && p.CheckoutId == prior.Id && p.UserId == userId && p.ClientId == client.Id && p.State == PurchaseState.Reserved, ct)
                    ?? throw new InvalidOperationException(PaymentReviewMessage);
            }

            request.DeliveryMethod ??= DeliveryPinSettings.FlexibleOption.Method;
            if (contactVerification is not null) await contactVerification.EnsureNewPurchaseAsync(tenantId, userId, ct);
            var sellerState = await orders.ValidateRazorpayShippingAsync(tenantId, client, request, ct);
            var shipping = request.ShippingAddress!;
            DeliveryPinSettings.ValidateRetailArea(shipping);
            if (request.ShippingAddressId.HasValue)
                shipping.Phone = overridePhone ?? IndianMobile.DeliveryDigits(shipping.Phone)
                    ?? IndianMobile.DeliveryDigits(client.PhoneNumber) ?? string.Empty;
            else if (!string.IsNullOrWhiteSpace(shipping.Phone))
                shipping.Phone = IndianMobile.DeliveryDigits(shipping.Phone) ?? throw new InvalidOperationException(IndianMobile.DeliveryError);
            if (string.IsNullOrWhiteSpace(shipping.Phone))
                throw new InvalidOperationException(IndianMobile.DeliveryError);
            var quote = await pricing.PriceAsync(tenantId, request.Items.Select(item => new PricingLineInput
            {
                ProductId = item.ProductId,
                Quantity = item.Quantity
            }).ToList(), true, onlineOnly: true);
            var purchase = promotions == null ? null : await promotions.EvaluateAsync(tenantId, userId, client.Id,
                request.CouponCode, request.ShippingAddress!.Pincode, request.ShippingAddress, quote, true, ct, request.DeliveryMethod, prior?.Id);
            await DeliveryPinSettings.ApplyToQuoteAsync(context, tenantId, request.ShippingAddress!.Pincode, quote, ct, request.DeliveryMethod);
            DeliveryPinSettings.EnsureCheckoutAllowed(quote.Delivery);
            OrderService.ApplyDeliveryJurisdiction(quote, sellerState, request.ShippingAddress.State!);
            if (quote.Total < MinimumAmount || quote.Total > long.MaxValue / 100m)
                throw new InvalidOperationException("Checkout total must be at least ₹1 and supplied in INR.");
            var amountPaise = (long)(quote.Total * 100m);
            if (input.ExpectedAmountPaise != amountPaise)
                throw new InvalidOperationException("The checkout total changed. Review the updated order summary before paying.");

            if (prior != null)
            {
                if (prior.GatewayOrderId != null)
                {
                    var (remote, payments) = await ReadOrderPaymentsAsync(prior, ct);
                    if (!IsUnattempted(remote, payments)) throw new InvalidOperationException(PaymentReviewMessage);
                }
                var locked = await context.RazorpayCheckouts.SingleAsync(x => x.Id == prior.Id && x.TenantId == tenantId, ct);
                await context.Entry(locked).ReloadAsync(ct);
                if (locked.Version != prior.Version) throw new InvalidOperationException(PaymentReviewMessage);

                var accepted = context.DeliveryPhones.ReadCheckout(locked);
                var acceptedQuote = JsonSerializer.Deserialize<OrderPricingResult>(locked.PricingJson)!;
                if (locked.AmountPaise == amountPaise && reservation!.CouponId == purchase!.CouponId &&
                    reservation.ExceptionId == purchase.ExceptionId &&
                    JsonSerializer.Serialize(accepted) == JsonSerializer.Serialize(request) &&
                    ComparablePricing(acceptedQuote) == ComparablePricing(quote))
                    attempt = locked;
                else
                {
                    // Keep the old gateway order and its evidence. Any later capture must enter financial review.
                    locked.Version = Guid.NewGuid();
                    promotions!.ReleaseReservation(reservation!, userId);
                    context.CheckoutRecoveryEvents.Add(new() { CheckoutId = locked.Id, ActorId = userId,
                        Action = "release", Outcome = Superseded, CreatedUtc = DateTime.UtcNow });
                }
            }

            if (input.SaveDeliveryPhone && request.ShippingAddressId is int savedAddressId)
            {
                var savedAddress = await context.ClientAddresses.SingleOrDefaultAsync(a =>
                    a.Id == savedAddressId && a.TenantId == tenantId && a.ClientId == client.Id, ct)
                    ?? throw new InvalidOperationException("Shipping address not found.");
                context.DeliveryPhones.Set(savedAddress, shipping.Phone);
            }

            if (attempt == null)
            {
                if (promotions != null)
                    await EnsureCheckoutStockAsync(tenantId, request.Items, prior?.Id, ct);
                attempt = new RazorpayCheckout
                {
                    Id = Guid.NewGuid(), TenantId = tenantId, ClientId = client.Id, UserId = userId,
                    IdempotencyKey = key, PricingJson = JsonSerializer.Serialize(quote),
                    AmountPaise = amountPaise, Version = Guid.NewGuid(), CreatedUtc = DateTime.UtcNow
                };
                context.DeliveryPhones.StoreCheckout(attempt, request);
                context.RazorpayCheckouts.Add(attempt);
                if (purchase != null)
                {
                    purchase.CheckoutId = attempt.Id;
                    context.StorefrontPurchases.Add(purchase);
                }
            }
            await context.SaveChangesAsync(ct);
        }
        if (reservationTransaction != null) await reservationTransaction.CommitAsync(ct);

        var ownsCreation = false;
        if (attempt.GatewayOrderId == null && attempt.GatewayCreationStartedUtc == null)
        {
            await using var fence = await context.Database.BeginTransactionAsync(ct);
            if (promotions != null) await promotions.LockTenantAsync(tenantId, ct);
            await context.Entry(attempt).ReloadAsync(ct);
            if (promotions != null && await context.StorefrontPurchases.AnyAsync(x => x.TenantId == tenantId
                && x.CheckoutId == attempt.Id && x.State == PurchaseState.Released, ct))
                throw new InvalidOperationException("This checkout has been released. Start a new checkout.");
            // Persist the fence before the first gateway call, including calls that time out.
            if (attempt.GatewayCreationStartedUtc == null)
            {
                ownsCreation = true;
                attempt.GatewayCreationStartedUtc = DateTime.UtcNow;
                await SaveAttemptAsync(attempt, ct);
            }
            await fence.CommitAsync(ct);
        }

        if (attempt.GatewayOrderId == null)
        {
            await using var transaction = await context.Database.BeginTransactionAsync(ct);
            await context.Entry(attempt).ReloadAsync(ct);
            if (attempt.GatewayOrderId != null) return Result(attempt);
            await SaveAttemptAsync(attempt, ct);

            var receipt = attempt.Id.ToString("N");
            var matches = await SendAsync<GatewayOrders>(HttpMethod.Get, $"orders?receipt={receipt}", null, ct);
            var matchingOrders = matches.Items.Where(item => item.Receipt == receipt).ToList();
            if (matchingOrders.Count > 1)
                throw new HttpRequestException("Multiple Razorpay orders matched the checkout receipt.");
            var remote = matchingOrders.SingleOrDefault();
            if (remote == null && !ownsCreation)
                throw new InvalidOperationException("Payment setup is being verified. Check the original payment in My Orders.");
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
        if (string.IsNullOrWhiteSpace(_settings.WebhookSecret) || !ValidateSignature(rawBody, _settings.WebhookSecret, signature))
            throw new UnauthorizedAccessException("Invalid Razorpay webhook signature.");
        using var document = JsonDocument.Parse(rawBody);
        var root = document.RootElement;
        if (!root.TryGetProperty("event", out var eventName) || eventName.ValueKind != JsonValueKind.String)
            return;
        var kind = eventName.GetString();
        if (kind is "refund.created" or "refund.processed" or "refund.failed" or "refund.speed_changed")
        {
            var notice = root.GetProperty("payload").GetProperty("refund").GetProperty("entity")
                .Deserialize<GatewayRefund>(JsonSerializerOptions.Web) ?? throw new JsonException("Missing refund entity.");
            await ReconcileRefundAsync(notice, kind, ct);
            return;
        }
        if (kind is not ("payment.captured" or "payment.failed"))
            return;
        var payment = root.GetProperty("payload").GetProperty("payment").GetProperty("entity");
        var orderId = payment.GetProperty("order_id").GetString();
        var paymentId = payment.GetProperty("id").GetString();
        if (!IsGatewayId(orderId, "order") || !IsGatewayId(paymentId, "pay")) return;
        var attempt = await context.RazorpayCheckouts.AsNoTracking().SingleOrDefaultAsync(x => x.GatewayOrderId == orderId, ct);
        if (attempt != null) await VerifyGatewayPaymentAsync(attempt, paymentId!, ct);
    }

    private async Task ReconcileRefundAsync(GatewayRefund notice, string kind, CancellationToken ct)
    {
        if (!IsGatewayId(notice.Id, "rfnd") || !IsGatewayId(notice.PaymentId, "pay")
            || notice.Currency != Currency || notice.Amount <= 0)
            throw new InvalidOperationException("Invalid Razorpay refund notification.");

        var payment = await SendAsync<GatewayPayment>(HttpMethod.Get, $"payments/{notice.PaymentId}", null, ct);
        if (payment.Id != notice.PaymentId || payment.Currency != notice.Currency)
            throw new InvalidOperationException("Razorpay refund payment identity or currency does not match.");
        if (!payment.Captured || !IsGatewayId(payment.OrderId, "order")) return;

        var snapshot = await context.RazorpayCheckouts.AsNoTracking()
            .SingleOrDefaultAsync(x => x.GatewayOrderId == payment.OrderId, ct);
        if (snapshot == null) return;
        if (payment.Amount != snapshot.AmountPaise || notice.Amount > payment.Amount
            || payment.AmountRefunded < 0 || payment.AmountRefunded > payment.Amount
            || payment.Status is not ("captured" or "refunded"))
            throw new InvalidOperationException("Razorpay refund does not match the accepted checkout.");

        var remote = await SendAsync<GatewayRefund>(HttpMethod.Get, $"payments/{notice.PaymentId}/refunds/{notice.Id}", null, ct);
        if (remote.Id != notice.Id || remote.PaymentId != notice.PaymentId
            || remote.Currency != notice.Currency || remote.Amount != notice.Amount)
            throw new InvalidOperationException("Razorpay refund details do not match the signed notification.");

        var status = remote.Status switch
        {
            "pending" => RazorpayRefundStatus.Pending,
            "failed" => RazorpayRefundStatus.Failed,
            "processed" => RazorpayRefundStatus.Processed,
            _ => throw new HttpRequestException("Razorpay returned an unknown refund status.")
        };
        if ((kind is "refund.processed" or "refund.failed") && status == RazorpayRefundStatus.Pending
            || kind == "refund.processed" && status != RazorpayRefundStatus.Processed
            || status == RazorpayRefundStatus.Processed && remote.Amount > payment.AmountRefunded)
            throw new HttpRequestException("Razorpay refund details have not caught up with the event.");

        await PersistRefundAsync(snapshot, payment, remote, status, ct);
    }

    private async Task PersistRefundAsync(RazorpayCheckout snapshot, GatewayPayment payment, GatewayRefund remote,
        RazorpayRefundStatus status, CancellationToken ct)
    {
        if (status == RazorpayRefundStatus.Processed && remote.Amount > payment.AmountRefunded)
            throw new HttpRequestException("Razorpay refund totals have not caught up with the refund.");
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        // Match capture fulfillment's checkout-before-client lock order.
        if (context.Database.IsNpgsql())
            await context.Database.ExecuteSqlInterpolatedAsync($"""
                SELECT "Id" FROM "RazorpayCheckouts" WHERE "Id" = {snapshot.Id} AND "TenantId" = {snapshot.TenantId} FOR NO KEY UPDATE
                """, ct);
        var attempt = await context.RazorpayCheckouts.SingleAsync(x => x.Id == snapshot.Id && x.TenantId == snapshot.TenantId, ct);
        await context.Entry(attempt).ReloadAsync(ct);
        if (attempt.GatewayOrderId != payment.OrderId || attempt.AmountPaise != payment.Amount
            || (attempt.GatewayPaymentId != null && attempt.GatewayPaymentId != payment.Id))
            throw new InvalidOperationException("Refund refers to a different captured payment.");
        await FinancialWrite.LockClientAsync(context, attempt.TenantId, attempt.ClientId);
        if (!await context.Clients.AnyAsync(c => c.Id == attempt.ClientId && c.TenantId == attempt.TenantId, ct))
            throw new InvalidOperationException("Refund client does not belong to the checkout tenant.");

        var trackedRefund = context.RazorpayRefunds.Local.FirstOrDefault(r => r.Id == remote.Id);
        if (trackedRefund != null) await context.Entry(trackedRefund).ReloadAsync(ct);
        var entry = await context.RazorpayRefunds.SingleOrDefaultAsync(r => r.Id == remote.Id, ct);
        if (entry != null)
        {
            if (entry.CheckoutId != attempt.Id || entry.PaymentId != payment.Id || entry.AmountPaise != remote.Amount)
                throw new InvalidOperationException("Razorpay refund conflicts with a previous reconciliation.");
            if (entry.Status >= status) return;
        }

        var fullyRefunded = false;
        if (status == RazorpayRefundStatus.Processed)
        {
            var processed = await context.RazorpayRefunds.Where(r => r.CheckoutId == attempt.Id
                && r.PaymentId == payment.Id && r.Status == RazorpayRefundStatus.Processed)
                .SumAsync(r => (long?)r.AmountPaise, ct) ?? 0;
            if (remote.Amount > attempt.AmountPaise - processed)
                throw new InvalidOperationException("Processed refunds would exceed the original capture.");
            if (processed + remote.Amount > payment.AmountRefunded)
                throw new HttpRequestException("Razorpay's payment total has not caught up with the verified refunds.");
            fullyRefunded = remote.Amount == attempt.AmountPaise - processed;
        }

        int? paymentInvoiceId = null;
        if (attempt.OrderId is int orderId)
            paymentInvoiceId = await ReconcilePaymentReceiptAsync(context, attempt, orderId, payment.Id, ct);

        if (attempt.GatewayPaymentId == null) await RecordCaptureAsync(attempt, payment.Id, payment.Method, ct);
        if (entry == null)
        {
            entry = new RazorpayRefund { Id = remote.Id, CheckoutId = attempt.Id, PaymentId = payment.Id, AmountPaise = remote.Amount };
            context.RazorpayRefunds.Add(entry);
        }
        entry.PaymentInvoiceId = paymentInvoiceId;
        entry.Status = status;
        entry.ObservedUtc = DateTime.UtcNow;
        if (status == RazorpayRefundStatus.Processed)
        {
            context.CustomerEmails.Add(new() { Id = $"refund:{entry.Id}", Kind = CustomerEmailKind.Refund,
                TenantId = attempt.TenantId, UserId = attempt.UserId, OrderId = attempt.OrderId, RefundId = entry.Id,
                FullyRefunded = fullyRefunded });
        }
        if (status != RazorpayRefundStatus.Pending)
        {
            var obsolete = CustomerEmail.RefundKey(entry.Id, CustomerEmailKind.RefundProcessing);
            var failure = CustomerEmail.RefundKey(entry.Id, CustomerEmailKind.RefundFailed);
            await context.CustomerEmails.Where(e => e.TenantId == attempt.TenantId && e.State == CustomerEmailState.Pending
                && (e.Id == obsolete || status == RazorpayRefundStatus.Processed && e.Id == failure))
                .ExecuteUpdateAsync(update => update.SetProperty(e => e.State, CustomerEmailState.Suppressed), ct);
        }
        if (attempt.OrderId is int refundOrderId && status != RazorpayRefundStatus.Processed)
        {
            var kind = status == RazorpayRefundStatus.Pending ? CustomerEmailKind.RefundProcessing : CustomerEmailKind.RefundFailed;
            // Only notify a failure tied to a refund intent the application can reconcile or retry.
            var actionable = status == RazorpayRefundStatus.Pending
                || await context.RazorpayRefundIntents.AnyAsync(i => i.TenantId == attempt.TenantId && i.OrderId == refundOrderId
                    && i.CheckoutId == attempt.Id && i.AmountPaise == entry.AmountPaise
                    && (i.ProviderRefundId == entry.Id || i.Receipt == remote.Receipt), ct);
            if (actionable)
            {
                var processed = await context.RazorpayRefunds.Where(r => r.CheckoutId == attempt.Id && r.PaymentId == payment.Id
                    && r.Status == RazorpayRefundStatus.Processed).SumAsync(r => (long?)r.AmountPaise, ct) ?? 0;
                if (processed < attempt.AmountPaise)
                    context.CustomerEmails.Add(new()
                    {
                        Id = CustomerEmail.RefundKey(entry.Id, kind), Kind = kind, TenantId = attempt.TenantId,
                        OrderId = refundOrderId, UserId = attempt.UserId, RefundId = entry.Id,
                        FullyRefunded = entry.AmountPaise == attempt.AmountPaise - processed
                    });
            }
        }
        // Advance the same version used by capture fulfillment so stale fulfillment retries see the refund.
        await SaveAttemptAsync(attempt, ct);
        await transaction.CommitAsync(ct);
    }

    internal static async Task<int> ReconcilePaymentReceiptAsync(ApplicationDbContext db, RazorpayCheckout attempt,
        int orderId, string paymentId, CancellationToken ct)
    {
        var receipt = await db.Invoices.AsNoTracking().SingleOrDefaultAsync(i => i.TenantId == attempt.TenantId
            && i.OrderId == orderId && i.ReferenceNumber == paymentId && i.PaymentMethod == PaymentMethod.Razorpay
            && i.Order != null && i.Order.TenantId == attempt.TenantId && i.Order.ClientId == attempt.ClientId, ct);
        if (receipt == null || receipt.Amount * 100 != attempt.AmountPaise)
            throw new InvalidOperationException("The captured payment receipt could not be reconciled.");
        var allocation = await db.InvoicePaymentAllocations.AsNoTracking().SingleOrDefaultAsync(a =>
            a.TenantId == attempt.TenantId && a.ClientId == attempt.ClientId && a.SourcePaymentInvoiceId == receipt.Id
            && a.TargetInvoice != null && a.TargetInvoice.TenantId == attempt.TenantId
            && (a.TargetInvoice.OrderId == orderId || db.ConsolidatedInvoiceOrders.Any(link =>
                link.TenantId == attempt.TenantId && link.OrderId == orderId && link.InvoiceId == a.TargetInvoiceId)), ct);
        if (allocation == null || allocation.Amount != receipt.Amount)
            throw new InvalidOperationException("The captured payment allocation could not be reconciled.");
        return receipt.Id;
    }

    private async Task<CheckoutResult> VerifyGatewayPaymentAsync(RazorpayCheckout snapshot, string paymentId, CancellationToken ct, bool fulfill = true)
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
        if (!payment.Captured || payment.Status is not ("captured" or "refunded"))
            return attempt.OrderId == null && attempt.GatewayPaymentId == null
                ? Result(attempt) with { Status = "verifying" } : Result(attempt);

        if (attempt.GatewayPaymentId != null && attempt.GatewayPaymentId != paymentId)
            throw new InvalidOperationException("This checkout already has a different captured payment.");
        if (attempt.GatewayPaymentId == null)
        {
            // Persist the capture before fulfillment so a stock or database failure is recoverable.
            await RecordCaptureAsync(attempt, paymentId, payment.Method, ct);
            await SaveAttemptAsync(attempt, ct);
        }
        if (!fulfill || payment.Status != "captured" || payment.AmountRefunded != 0) return Result(attempt);

        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await context.Entry(attempt).ReloadAsync(ct);
        if (attempt.OrderId != null) return Result(attempt);
        await SaveAttemptAsync(attempt, ct); // Acquire the attempt row before creating the order.
        if (await context.CheckoutRecoveryEvents.AnyAsync(e => e.CheckoutId == attempt.Id && e.Action == "financialReview", ct))
            return Result(attempt);
        var refundHistory = await context.RazorpayRefunds.Where(r => r.CheckoutId == attempt.Id
            && r.PaymentId == paymentId).ToListAsync(ct);
        if (refundHistory.Any(r => r.Status != RazorpayRefundStatus.Failed))
            return Result(attempt);

        var quote = JsonSerializer.Deserialize<OrderPricingResult>(attempt.PricingJson)!;
        if (!await context.Clients.AnyAsync(c => c.Id == attempt.ClientId && c.UserId == attempt.UserId
            && c.TenantId == attempt.TenantId && c.IsActive, ct))
            throw new InvalidOperationException("Captured payment requires fulfillment review because the client account is no longer active.");
        var request = context.DeliveryPhones.ReadCheckout(attempt);
        var result = await orders.CreateRazorpayOrderAsync(attempt.TenantId, request, quote, paymentId);
        attempt.OrderId = result.Id;
        attempt.InvoiceId = result.InvoiceId;
        foreach (var kind in new[] { CustomerEmailKind.OrderConfirmed, CustomerEmailKind.Invoice })
            context.CustomerEmails.Add(new() { Id = CustomerEmail.OrderKey(result.Id, kind), Kind = kind,
                TenantId = attempt.TenantId, OrderId = result.Id, UserId = attempt.UserId });
        if (refundHistory.Count > 0)
        {
            var paymentInvoiceId = await context.Invoices.Where(i => i.TenantId == attempt.TenantId
                && i.OrderId == result.Id && i.PaymentMethod == PaymentMethod.Razorpay && i.ReferenceNumber == paymentId)
                .Select(i => i.Id).SingleAsync(ct);
            foreach (var refund in refundHistory) refund.PaymentInvoiceId = paymentInvoiceId;
        }
        if (promotions != null)
        {
            var purchase = await context.StorefrontPurchases.SingleOrDefaultAsync(x => x.CheckoutId == attempt.Id, ct);
            if (purchase != null)
            {
                purchase.OrderId = result.Id;
                purchase.State = PurchaseState.Completed;
            }
        }
        await SaveAttemptAsync(attempt, ct);
        await transaction.CommitAsync(ct);
        return Result(attempt);
    }

    private async Task RecordCaptureAsync(RazorpayCheckout attempt, string paymentId, string? method, CancellationToken ct)
    {
        attempt.GatewayPaymentId = paymentId;
        var instrument = method switch
        {
            "upi" => "UPI", "card" => "Card", "netbanking" => "Net banking", "wallet" => "Wallet", "emi" => "EMI",
            "cardless_emi" => "Cardless EMI", "paylater" => "Pay later", "bank_transfer" => "Bank transfer", _ => null
        };
        if (instrument != null)
            context.CheckoutRecoveryEvents.Add(new() { CheckoutId = attempt.Id, ActorId = "system",
                Action = "paymentInstrument", Outcome = instrument, CreatedUtc = DateTime.UtcNow });
        if (promotions == null) return;
        var purchase = await context.StorefrontPurchases.SingleOrDefaultAsync(x => x.CheckoutId == attempt.Id, ct);
        // A late capture on a retired checkout is still recorded. Hold it for reconciliation
        // without reacquiring the coupon or creating a second order after a fresh checkout.
        if (purchase?.State == PurchaseState.Released && await context.CheckoutRecoveryEvents.AnyAsync(e =>
            e.CheckoutId == attempt.Id && e.Action == "release" && (e.Outcome == "failedReleased" || e.Outcome == Superseded), ct))
        {
            context.CheckoutRecoveryEvents.Add(new() { CheckoutId = attempt.Id, ActorId = "system",
                Action = "financialReview", Outcome = "lateCapture", CreatedUtc = DateTime.UtcNow });
            return;
        }
        if (purchase == null)
        {
            var accepted = JsonSerializer.Deserialize<MultiOrderRequest>(attempt.RequestJson)!;
            purchase = await promotions.EvaluateAsync(attempt.TenantId, attempt.UserId, attempt.ClientId,
                null, accepted.ShippingAddress?.Pincode, accepted.ShippingAddress, new OrderPricingResult(), false, ct);
            purchase.CheckoutId = attempt.Id;
            context.StorefrontPurchases.Add(purchase);
        }
        purchase.State = PurchaseState.Captured;
    }

    private async Task EnsureCheckoutStockAsync(int tenantId, List<OrderLineRequest> items, Guid? replacing, CancellationToken ct)
    {
        // Pay already holds the tenant lock. Read held quantities before physical stock so a
        // concurrent fulfillment can cause a conservative recheck, but cannot sell the unit twice.
        var snapshots = await OpenCheckouts(tenantId).Where(x => x.Id != replacing
            && !context.CheckoutRecoveryEvents.Any(e => e.CheckoutId == x.Id && e.Action == "financialReview"))
            .Select(x => x.PricingJson).ToListAsync(ct);
        var ids = items.Select(x => x.ProductId).ToArray();
        var held = snapshots.SelectMany(json => JsonSerializer.Deserialize<OrderPricingResult>(json)!.Lines)
            .Where(x => ids.Contains(x.ProductId)).GroupBy(x => x.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
        var quantities = await context.Products.AsNoTracking().Where(p => p.TenantId == tenantId && ids.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Quantity, ct);
        if (items.Any(x => quantities.GetValueOrDefault(x.ProductId) - held.GetValueOrDefault(x.ProductId) < x.Quantity))
            throw new InvalidOperationException("Some items are temporarily held by another checkout. Review your cart or try again shortly.");
    }

    private static string ComparablePricing(OrderPricingResult quote) => JsonSerializer.Serialize(new
    {
        quote.SellerState,
        quote.Total, quote.Subtotal, quote.DiscountTotal,
        quote.AcceptedZone, quote.AcceptedCoupon,
        Delivery = quote.Delivery is { } delivery ? delivery with { Options = null } : null,
        Lines = quote.Lines.Select(l => new
        {
            l.ProductId, l.ProductName, l.Unit, l.Quantity, l.UnitPrice, l.DiscountAmount,
            l.LineGross, l.LineNet, l.HsnCode, l.GstRate
        })
    });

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

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? payload, CancellationToken ct,
        string? refundIdempotency = null)
    {
        using var request = new HttpRequestMessage(method, path);
        var credentials = Encoding.UTF8.GetBytes($"{_settings.KeyId}:{_settings.KeySecret}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(credentials));
        if (refundIdempotency != null)
        {
            request.Headers.Add("X-Refund-Idempotency", refundIdempotency);
            request.Content = new StringContent((string)payload!, Encoding.UTF8, "application/json");
        }
        else if (payload != null) request.Content = JsonContent.Create(payload);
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
        [property: JsonPropertyName("amount_refunded")] long AmountRefunded,
        [property: JsonPropertyName("created_at")] long CreatedAt = 0, string? Method = null);
    private sealed record GatewayRefund(string Id, [property: JsonPropertyName("payment_id")] string PaymentId,
        long Amount, string Currency, string Status, string? Receipt = null);
}
