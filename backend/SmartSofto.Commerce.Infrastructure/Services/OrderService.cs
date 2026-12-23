using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Application.Exceptions;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Shared;

namespace SmartSofto.Commerce.Infrastructure.Services
{
    public partial class OrderService : IOrderService
    {
        private readonly ApplicationDbContext _context;
        private readonly IInventoryService _inventoryService;
        private readonly IOrderPricingService _pricingService;
        private readonly IClientAccountService _clientAccountService;
        private readonly StorefrontPromotions? _promotions;

        public OrderService(ApplicationDbContext context, IInventoryService inventoryService, IOrderPricingService pricingService,
            IClientAccountService clientAccountService, StorefrontPromotions? promotions = null)
        {
            _context = context;
            _inventoryService = inventoryService;
            _pricingService = pricingService;
            _clientAccountService = clientAccountService;
            _promotions = promotions;
        }

        public async Task<IReadOnlyList<OrderViewModel>> GetOrdersAsync(int tenantId, string? userId, bool isAdmin)
        {
            var query = _context.Orders.Where(o => o.TenantId == tenantId);

            if (!isAdmin)
            {
                if (string.IsNullOrWhiteSpace(userId))
                {
                    return Array.Empty<OrderViewModel>();
                }

                var client = await _context.Clients.FirstOrDefaultAsync(c => c.UserId == userId && c.TenantId == tenantId);
                if (client == null)
                {
                    return Array.Empty<OrderViewModel>();
                }

                query = query.Where(o => o.ClientId == client.Id);
            }

            return await query
                .AsNoTracking()
                .Select(o => new OrderViewModel
                {
                    Id = o.Id,
                    OrderNumber = o.OrderNumber,
                    OrderDate = o.OrderDate,
                    ClientId = o.ClientId,
                    ClientName = o.Client != null ? o.Client.Name : null,
                    ProductId = o.ProductId,
                    ProductName = o.Product != null ? o.Product.Name : null,
                    Quantity = o.Quantity,
                    UnitPrice = o.UnitPrice,
                    TotalAmount = o.TotalAmount,
                    Status = o.Status,
                    PaymentMethod = o.PaymentMethod,
                    InvoiceStatus = o.InvoiceStatus,
                    AmountPaid = o.AmountPaid,
                    AppliedCreditAmount = o.AppliedCreditAmount,
                    Notes = o.Notes,
                    ShippingAddress = o.ShippingAddressLine1 == null ? null : new AddressSnapshotDto
                    {
                        Name = o.ShippingName,
                        Line1 = o.ShippingAddressLine1,
                        Line2 = o.ShippingAddressLine2,
                        City = o.ShippingCity,
                        State = o.ShippingState,
                        PostalCode = o.ShippingPostalCode,
                        Country = o.ShippingCountry
                    },
                    BillingAddress = o.ShippingAddressLine1 == null ? null : new AddressSnapshotDto
                    {
                        Name = o.ShippingName,
                        Line1 = o.ShippingAddressLine1,
                        Line2 = o.ShippingAddressLine2,
                        City = o.ShippingCity,
                        State = o.ShippingState,
                        PostalCode = o.ShippingPostalCode,
                        Country = o.ShippingCountry
                    },
                    CreatedAt = o.CreatedAt,
                    UpdatedAt = o.UpdatedAt,
                    Items = o.Items.Select(i => new OrderItemViewModel
                    {
                        Id = i.Id,
                        ProductId = i.ProductId,
                        ProductName = i.ProductName ?? (i.Product != null ? i.Product.Name : null),
                        Sku = i.Product != null ? i.Product.SKU : null,
                        Quantity = i.Quantity,
                        UnitPrice = i.UnitPrice,
                        DiscountAmount = i.DiscountAmount ?? 0m,
                        LineTotal = i.LineTotal > 0 ? i.LineTotal : Math.Max(i.UnitPrice * i.Quantity - (i.DiscountAmount ?? 0m), 0m)
                    }).ToList()
                })
                .ToListAsync();
        }

        public async Task<OrderViewModel?> GetOrderAsync(int tenantId, int id, string? userId, bool isAdmin, bool includeDeliveryPhone = true)
        {
            var query = _context.Orders
                .AsNoTracking()
                .Include(o => o.Client)
                .Include(o => o.Product)
                .Include(o => o.Items)
                    .ThenInclude(i => i.Product)
                .Where(o => o.TenantId == tenantId);

            if (!isAdmin)
            {
                if (string.IsNullOrWhiteSpace(userId))
                {
                    return null;
                }

                var client = await _context.Clients.AsNoTracking().FirstOrDefaultAsync(c => c.UserId == userId && c.TenantId == tenantId);
                if (client == null)
                {
                    return null;
                }

                query = query.Where(o => o.ClientId == client.Id);
            }

            var order = await query.FirstOrDefaultAsync(o => o.Id == id);
            if (order == null)
            {
                return null;
            }

            var invoices = await _context.Invoices
                .AsNoTracking()
                .Where(i => i.TenantId == tenantId && i.OrderId == order.Id)
                .OrderBy(i => i.Id)
                .ToListAsync();

            var adjustments = await _context.OrderAdjustments
                .AsNoTracking()
                .Where(a => a.TenantId == tenantId && a.OrderId == order.Id)
                .OrderByDescending(a => a.CreatedUtc)
                .ToListAsync();

            var primaryInvoice = invoices.FirstOrDefault();
            var receiptIds = await _context.InvoicePaymentAllocations.AsNoTracking()
                .Where(a => a.TenantId == tenantId && a.ClientId == order.ClientId &&
                    a.SourcePaymentInvoice!.TenantId == tenantId && a.SourcePaymentInvoice.OrderId == order.Id &&
                    a.TargetInvoice!.TenantId == tenantId && (a.TargetInvoice.OrderId == order.Id ||
                    a.TargetInvoice.IsConsolidated && a.TargetInvoice.ClientId == order.ClientId &&
                    _context.ConsolidatedInvoiceOrders.Any(l => l.TenantId == tenantId && l.InvoiceId == a.TargetInvoiceId && l.OrderId == order.Id)))
                .Select(a => a.SourcePaymentInvoiceId).ToListAsync();
            var downloadableInvoiceId = await GetDownloadableInvoiceIdAsync(tenantId, order, primaryInvoice);
            var paymentRows = invoices.Where(i => !i.IsBillingDocument && i.Status == InvoiceStatus.Paid &&
                (i.Id != primaryInvoice?.Id || (i.PaymentMethod == PaymentMethod.Razorpay && receiptIds.Contains(i.Id)))).ToList();
            var capturedInstrument = isAdmin && paymentRows.Any(i => i.PaymentMethod == PaymentMethod.Razorpay)
                ? await (from checkout in _context.RazorpayCheckouts.AsNoTracking()
                    join entry in _context.CheckoutRecoveryEvents.AsNoTracking() on checkout.Id equals entry.CheckoutId
                    where checkout.TenantId == tenantId && checkout.ClientId == order.ClientId && checkout.OrderId == order.Id
                        && checkout.GatewayPaymentId != null && entry.Action == "paymentInstrument"
                    orderby entry.Id descending
                    select new { checkout.GatewayPaymentId, Label = entry.Outcome }).FirstOrDefaultAsync()
                : null;

            var paymentHistory = paymentRows
                .Select(i => new OrderPaymentViewModel
                {
                    InvoiceId = i.Id,
                    IsReceipt = receiptIds.Contains(i.Id),
                    InvoiceNumber = i.InvoiceNumber,
                    Amount = i.Amount,
                    PaymentMethod = i.PaymentMethod,
                    PaymentInstrument = i.PaymentMethod == PaymentMethod.Razorpay && capturedInstrument?.GatewayPaymentId == i.ReferenceNumber
                        ? capturedInstrument?.Label : null,
                    Status = i.Status,
                    ReferenceNumber = i.ReferenceNumber,
                    Note = isAdmin ? i.Notes : null,
                    IsRecordedPayment = true,
                    InvoiceDate = i.InvoiceDate,
                    CreatedAt = i.CreatedUtc == default ? i.CreatedAt : i.CreatedUtc
                })
                .ToList();

            var recordedPaymentTotal = paymentRows.Sum(i => i.Amount);
            if (order.AmountPaid > recordedPaymentTotal)
            {
                paymentHistory.Add(new OrderPaymentViewModel
                {
                    InvoiceId = primaryInvoice?.Id ?? 0,
                    InvoiceNumber = primaryInvoice?.InvoiceNumber ?? string.Empty,
                    Amount = order.AmountPaid - recordedPaymentTotal,
                    PaymentMethod = order.PaymentMethod,
                    Status = InvoiceStatus.Paid,
                    IsRecordedPayment = false,
                    Note = paymentRows.Count == 0
                        ? "Captured at order creation."
                        : "Captured at order creation or migrated from legacy payment data.",
                    InvoiceDate = order.OrderDate,
                    CreatedAt = order.CreatedAt
                });
            }

            paymentHistory = paymentHistory
                .OrderByDescending(p => p.CreatedAt)
                .ThenByDescending(p => p.InvoiceId)
                .ToList();

            var adjustmentTotal = adjustments.Sum(a => a.Amount);
            var adjustedTotal = Math.Max(order.TotalAmount - adjustmentTotal, 0m);
            var settledAmount = order.AmountPaid + order.AppliedCreditAmount;
            var balanceDue = order.Status == OrderStatus.Cancelled ? 0m : Math.Max(adjustedTotal - settledAmount, 0m);
            var refunds = await _context.RazorpayRefunds.AsNoTracking()
                .Where(r => r.Checkout.TenantId == tenantId && r.Checkout.ClientId == order.ClientId && r.Checkout.OrderId == order.Id)
                .OrderByDescending(r => r.ObservedUtc)
                .Select(r => new { r.Id, r.AmountPaise, r.Status, r.ObservedUtc })
                .ToListAsync();

            var changes = await _context.OrderStatusChanges.AsNoTracking()
                .Where(change => change.TenantId == tenantId && change.OrderId == id)
                .OrderBy(change => change.Id)
                .ToListAsync();
            var staff = isAdmin ? await StaffDisplayNamesAsync(tenantId, changes.Select(c => c.ChangedByUserId)) : new();
            var statusHistory = changes.Select(change => new OrderStatusChangeViewModel(change.PreviousStatus, change.NewStatus,
                change.ChangedAtUtc, isAdmin ? change.ChangedByUserId : null,
                change.ChangedByUserId is { } actor ? staff.GetValueOrDefault(actor) : null)).ToList();
            var couponCode = await _context.StorefrontPurchases.AsNoTracking()
                .Where(p => p.TenantId == tenantId && p.ClientId == order.ClientId && p.OrderId == id && p.State == PurchaseState.Completed)
                .Select(p => p.CouponCode).FirstOrDefaultAsync();
            var phone = includeDeliveryPhone ? _context.DeliveryPhones.Read(order) : null;
            if (!isAdmin)
                phone = IndianMobile.DeliveryDigits(phone) is { } digits ? $"+91 •••••• {digits[^4..]}" : null;

            return new OrderViewModel
            {
                Id = order.Id,
                OrderNumber = order.OrderNumber,
                OrderDate = order.OrderDate,
                ClientId = order.ClientId,
                ClientName = order.Client?.Name,
                ClientEmail = order.Client?.Email,
                ClientPhone = isAdmin ? order.Client?.PhoneNumber : null,
                ProductId = order.ProductId,
                ProductName = order.Product?.Name,
                Quantity = order.Quantity,
                UnitPrice = order.UnitPrice,
                TotalAmount = order.TotalAmount,
                Delivery = DeliveryPinSettings.FromOrder(order),
                MerchandiseSubtotal = order.Items.Count == 0 ? null : RoundMoney(order.Items.Sum(i => i.Quantity * i.UnitPrice)),
                MerchandiseDiscount = order.Items.Count == 0 ? null : order.Items.Sum(i => i.DiscountAmount ?? 0m),
                CouponCode = couponCode,
                MerchandiseCgst = order.Items.Sum(i => i.CgstAmount),
                MerchandiseSgst = order.Items.Sum(i => i.SgstAmount),
                MerchandiseIgst = order.Items.Sum(i => i.IgstAmount),
                BillingSameAsShipping = order.PaymentMethod == PaymentMethod.Razorpay && MapAddress(order) != null,
                AdjustmentTotal = adjustmentTotal,
                AdjustedTotalAmount = adjustedTotal,
                SettledAmount = settledAmount,
                BalanceDue = balanceDue,
                Status = order.Status,
                PaymentMethod = order.PaymentMethod,
                InvoiceStatus = order.InvoiceStatus,
                AmountPaid = order.AmountPaid,
                AppliedCreditAmount = order.AppliedCreditAmount,
                Notes = order.Notes,
                InvoiceId = primaryInvoice?.Id,
                InvoiceNumber = primaryInvoice?.InvoiceNumber,
                InvoiceDate = primaryInvoice?.InvoiceDate,
                DownloadableInvoiceId = downloadableInvoiceId,
                ShippingAddress = MapAddress(order, phone),
                BillingAddress = MapAddress(order),
                CreatedAt = order.CreatedAt,
                UpdatedAt = order.UpdatedAt,
                StatusHistory = statusHistory,
                DeliveryBooking = isAdmin && order.DeliveryBookingReference is string reference && order.DeliveryBookedAtUtc is DateTimeOffset booked
                    ? new DeliveryBookingResult(reference, booked) : null,
                Items = order.Items
                    .OrderBy(i => i.Id)
                    .Select(i => new OrderItemViewModel
                    {
                        Id = i.Id,
                        ProductId = i.ProductId,
                        ProductName = i.ProductName ?? i.Product?.Name,
                        Sku = i.Product?.SKU,
                        Quantity = i.Quantity,
                        UnitPrice = i.UnitPrice,
                        DiscountAmount = i.DiscountAmount ?? 0m,
                        LineTotal = i.LineTotal > 0 ? i.LineTotal : RoundMoney(Math.Max(i.UnitPrice * i.Quantity - (i.DiscountAmount ?? 0m), 0m))
                    })
                    .ToList(),
                Payments = paymentHistory,
                ManualRefunded = isAdmin ? (await _context.ManualRefunds.AsNoTracking()
                    .Where(r => r.TenantId == tenantId && r.OrderId == order.Id).Select(r => r.Amount).ToListAsync()).Sum() : 0m,
                Refunds = refunds.Select(r => new OrderRefundViewModel(r.Id, r.AmountPaise / 100m,
                    r.Status.ToString().ToLowerInvariant(), r.ObservedUtc)).ToList(),
                Adjustments = isAdmin ? adjustments.Select(a => new OrderAdjustmentViewModel
                {
                    Id = a.Id,
                    InvoiceId = a.InvoiceId,
                    InvoiceNumber = invoices.FirstOrDefault(i => i.Id == a.InvoiceId)?.InvoiceNumber,
                    Type = a.Type.ToString(),
                    Amount = a.Amount,
                    Reason = a.Reason,
                    Note = a.Note,
                    CreatedUtc = a.CreatedUtc
                }).ToList() : []
            };
        }

        private async Task<int?> GetDownloadableInvoiceIdAsync(int tenantId, Order order, Invoice? primaryInvoice)
        {
            // Older per-order payment rows can have IsBillingDocument set. Only the root invoice is eligible.
            if (primaryInvoice is { IsBillingDocument: true, IsConsolidated: false }
                && !await _context.InvoicePaymentAllocations.AnyAsync(a =>
                    a.TenantId == tenantId && a.SourcePaymentInvoiceId == primaryInvoice.Id))
            {
                return primaryInvoice.Id;
            }

            return await _context.Invoices.AsNoTracking()
                .Where(invoice => invoice.TenantId == tenantId && invoice.IsBillingDocument
                    && invoice.IsConsolidated && invoice.OrderId == null && invoice.ClientId == order.ClientId
                    && _context.ConsolidatedInvoiceOrders.Any(link => link.InvoiceId == invoice.Id
                        && link.TenantId == tenantId && link.OrderId == order.Id)
                    && !_context.ConsolidatedInvoiceOrders.Any(link => link.InvoiceId == invoice.Id
                        && (link.TenantId != tenantId || link.Order == null
                            || link.Order.TenantId != tenantId || link.Order.ClientId != order.ClientId))
                    && !_context.InvoicePaymentAllocations.Any(a =>
                        a.TenantId == tenantId && a.SourcePaymentInvoiceId == invoice.Id))
                .OrderBy(invoice => invoice.Id)
                .Select(invoice => (int?)invoice.Id)
                .FirstOrDefaultAsync();
        }

        public async Task<CartPriceViewModel> PriceCartAsync(int tenantId, PriceCartRequest request, bool onlineOnly = false, string? userId = null)
        {
            if (request == null || request.Items == null || request.Items.Count == 0)
            {
                throw new InvalidOperationException("Cart items are required");
            }

            var lines = request.Items.Select(item => new PricingLineInput
            {
                ProductId = item.ProductId,
                Quantity = item.Quantity,
                UnitPrice = onlineOnly ? null : item.UnitPrice,
                DiscountAmount = onlineOnly ? null : item.DiscountAmount
            }).ToList();

            PromotionQuote? welcome = null;
            var pricing = await _pricingService.PriceAsync(tenantId, lines, true, onlineOnly);
            if (onlineOnly)
            {
                var shipping = request.ShippingAddress;
                ClientAddress? saved = null;
                var pin = shipping?.Pincode ?? request.DeliveryPin;
                if (request.ShippingAddressId is int addressId)
                {
                    if (string.IsNullOrWhiteSpace(userId)) throw new InvalidOperationException("Shipping address not found.");
                    var address = await _context.ClientAddresses.AsNoTracking().SingleOrDefaultAsync(address =>
                        address.TenantId == tenantId && address.Id == addressId &&
                        _context.Clients.Any(client => client.Id == address.ClientId && client.TenantId == tenantId && client.UserId == userId && client.IsActive))
                        ?? throw new InvalidOperationException("Shipping address not found.");
                    pin = address.PostalCode;
                    shipping = PromotionAddress(address);
                    saved = address;
                }
                var completeAddress = shipping != null && !string.IsNullOrWhiteSpace(shipping.Line1) &&
                    !string.IsNullOrWhiteSpace(shipping.City) && !string.IsNullOrWhiteSpace(shipping.State);
                if (completeAddress) DeliveryPinSettings.ValidateRetailArea(shipping!);
                if (_promotions != null && (userId != null || !string.IsNullOrWhiteSpace(request.CouponCode)))
                {
                    var clientId = userId == null ? 0 : await _context.Clients.AsNoTracking()
                        .Where(x => x.TenantId == tenantId && x.UserId == userId && x.IsActive)
                        .Select(x => x.Id).FirstOrDefaultAsync();
                    if (shipping != null && userId != null && _promotions.DeliveryPhoneRestrictionReady
                        && (!string.IsNullOrWhiteSpace(request.CouponCode) || _promotions.IntroductoryReady))
                    {
                        shipping.Phone = request.ShippingPhone ?? shipping.Phone;
                        if (saved != null && string.IsNullOrWhiteSpace(shipping.Phone))
                            shipping.Phone = IndianMobile.DeliveryDigits(_context.DeliveryPhones.Read(saved)) ?? await _context.Clients.AsNoTracking()
                                .Where(x => x.TenantId == tenantId && x.Id == clientId)
                                .Select(x => x.PhoneNumber).FirstOrDefaultAsync();
                    }
                    if (StorefrontPromotions.NormalizeCode(request.CouponCode) is { } code)
                        await _promotions.EvaluateAsync(tenantId, userId, clientId, code, pin, shipping, pricing,
                            false, CancellationToken.None, request.DeliveryMethod);
                    else if (userId != null && shipping != null && completeAddress)
                        welcome = await _promotions.WelcomeAsync(tenantId, userId, clientId, shipping, pricing, CancellationToken.None, request.DeliveryMethod);
                }
                await DeliveryPinSettings.ApplyToQuoteAsync(_context, tenantId, pin, pricing, method: request.DeliveryMethod);
                if (pricing.Delivery?.DeliveryCharge > 0 && !string.IsNullOrWhiteSpace(shipping?.State))
                {
                    var seller = await ResolveSellerProfileAsync(tenantId);
                    ApplyDeliveryJurisdiction(pricing, RetailSellerState(seller),
                        DeliveryPinSettings.IsHaryana(shipping.State) ? "Haryana" : shipping.State);
                }
            }
            var productIds = pricing.Lines.Select(line => line.ProductId).Distinct().ToArray();
            var onlineNames = onlineOnly
                ? await _context.Products.AsNoTracking().Where(product => product.TenantId == tenantId && productIds.Contains(product.Id))
                    .ToDictionaryAsync(product => product.Id, product => product.StorefrontProductGroup != null
                        ? product.StorefrontProductGroup.DisplayName : product.Name)
                : null;

            return new CartPriceViewModel
            {
                TotalItems = pricing.TotalItems,
                Subtotal = pricing.Subtotal,
                DiscountTotal = pricing.DiscountTotal,
                Total = pricing.Total,
                Taxes = (pricing.Delivery?.IncludedGst ?? 0m) + pricing.Lines.Sum(line =>
                {
                    var total = RoundMoney(line.LineNet);
                    return total - TaxableAmountFromInclusivePrice(total, line.GstRate);
                }),
                Delivery = pricing.Delivery,
                Promotion = pricing.Promotion,
                WelcomeOffer = welcome,
                Items = pricing.Lines.Select(line => new CartPriceItemViewModel
                {
                    ProductId = line.ProductId,
                    ProductName = onlineNames?.GetValueOrDefault(line.ProductId) ?? line.ProductName,
                    Quantity = line.Quantity,
                    UnitPrice = line.UnitPrice,
                    DiscountAmount = line.DiscountAmount,
                    LineTotal = line.LineNet
                }).ToList()
            };
        }


        private static AddressSnapshotDto? MapAddress(Order order, string? phone = null)
        {
            if (string.IsNullOrWhiteSpace(order.ShippingAddressLine1) && string.IsNullOrWhiteSpace(phone))
            {
                return null;
            }

            return new AddressSnapshotDto
            {
                Name = order.ShippingName,
                Phone = phone,
                Line1 = order.ShippingAddressLine1,
                Line2 = order.ShippingAddressLine2,
                City = order.ShippingCity,
                State = order.ShippingState,
                PostalCode = order.ShippingPostalCode,
                Country = order.ShippingCountry
            };
        }

        private async Task<(ClientAddress Address, string? Phone)> ResolveShippingAddressAsync(int tenantId, Client client, MultiOrderRequest request,
            bool enforceDelivery, bool useAcceptedAddress = false, OrderPricingResult? deliveryPricing = null)
        {
            async Task CheckDeliveryAsync(string? pin)
            {
                if (deliveryPricing is not null)
                {
                    await DeliveryPinSettings.ApplyToQuoteAsync(_context, tenantId, pin, deliveryPricing);
                    DeliveryPinSettings.EnsureCheckoutAllowed(deliveryPricing.Delivery);
                }
                else if (enforceDelivery)
                {
                    await DeliveryPinSettings.EnsureServiceableAsync(_context, tenantId, pin);
                }
            }

            if (!useAcceptedAddress && request.ShippingAddressId is > 0)
            {
                var existing = await _context.ClientAddresses.FirstOrDefaultAsync(a => a.Id == request.ShippingAddressId.Value && a.TenantId == tenantId && a.ClientId == client.Id);
                if (existing == null)
                {
                    throw new InvalidOperationException("Shipping address not found");
                }
                await CheckDeliveryAsync(existing.PostalCode);
                return (existing, _context.DeliveryPhones.Read(existing));
            }

            if (request.ShippingAddress == null)
            {
                throw new InvalidOperationException("Shipping address is required");
            }

            await CheckDeliveryAsync(request.ShippingAddress.Pincode);
            var isSavedSnapshot = useAcceptedAddress && request.ShippingAddressId is > 0;
            var hasAny = isSavedSnapshot || await _context.ClientAddresses.AnyAsync(a => a.ClientId == client.Id && a.TenantId == tenantId);
            var address = new ClientAddress
            {
                ClientId = client.Id,
                UserId = client.UserId,
                TenantId = tenantId,
                Label = string.IsNullOrWhiteSpace(request.ShippingAddress.Label) ? "Shipping" : request.ShippingAddress.Label,
                IsDefault = !hasAny,
                Name = request.ShippingAddress.Name ?? client.Name,
                AddressLine1 = request.ShippingAddress.Line1 ?? string.Empty,
                AddressLine2 = request.ShippingAddress.Line2,
                City = request.ShippingAddress.City ?? string.Empty,
                State = request.ShippingAddress.State ?? string.Empty,
                PostalCode = request.ShippingAddress.Pincode ?? string.Empty,
                Country = request.ShippingAddress.Country ?? "India"
            };

            var phone = request.ShippingAddress.Phone ?? client.PhoneNumber;
            if (!isSavedSnapshot && request.SaveShippingAddress != false)
            {
                await using var transaction = await FinancialWrite.BeginAsync(_context);
                await _context.SaveAddressAsync(address, phone);
                if (transaction != null) await transaction.CommitAsync();
            }
            return (address, phone);
        }

        public async Task<OrderCreateResult> CreateOrderAsync(int tenantId, MultiOrderRequest request, bool allowBackdating, bool onlineOnly = false)
        {
            if (onlineOnly && request.ShippingAddress is { } address && !string.IsNullOrWhiteSpace(address.Phone))
                address.Phone = IndianMobile.DeliveryDigits(address.Phone) ?? throw new InvalidOperationException(IndianMobile.DeliveryError);

            if (onlineOnly && (request.PaymentAmount.HasValue || request.PaymentDate.HasValue || request.ApplyCreditAmount.HasValue
                || request.PaymentMethod is not (null or PaymentMethod.Cash)))
                throw new InvalidOperationException("Customer orders cannot include payment or credit settlement. Use verified checkout to pay online.");

            if (onlineOnly && StorefrontPromotions.NormalizeCode(request.CouponCode) != null)
                throw new InvalidOperationException("Use Razorpay checkout to redeem a coupon.");
            if (request.PaymentMethod == PaymentMethod.Razorpay)
            {
                throw new InvalidOperationException("Use verified Razorpay checkout to record Razorpay payments.");
            }
            if (request.PaymentMethod is PaymentMethod manualMethod) FinancialWrite.ValidateManualMethod(manualMethod);
            FinancialWrite.ValidateAmount(request.PaymentAmount ?? 0m, "Initial payment amount", allowZero: true);
            FinancialWrite.ValidateAmount(request.ApplyCreditAmount ?? 0m, "Applied credit amount", allowZero: true);

            var lines = request.Items ?? request.Lines;
            if (lines != null && lines.Any())
            {
                return await CreateMultipleOrdersAsync(tenantId, request, lines, allowBackdating, onlineOnly: onlineOnly);
            }

            if (!request.ProductId.HasValue || request.ProductId.Value == 0)
            {
                throw new InvalidOperationException("ProductId is required");
            }

            if (!request.ClientId.HasValue || request.ClientId.Value == 0)
            {
                throw new InvalidOperationException("ClientId is required");
            }

            var client = await _context.Clients.FirstOrDefaultAsync(c => c.Id == request.ClientId.Value && c.TenantId == tenantId);
            if (client == null)
            {
                throw new InvalidOperationException("Client not found");
            }

            var quantity = request.Quantity > 0 ? request.Quantity : 1m;
            var pricing = await _pricingService.PriceAsync(tenantId, new List<PricingLineInput>
            {
                new PricingLineInput
                {
                    ProductId = request.ProductId.Value,
                    Quantity = quantity
                }
            }, true, onlineOnly);

            var line = pricing.Lines.First();

            if (!Enum.IsDefined(typeof(PaymentMethod), request.PaymentMethod ?? PaymentMethod.Cash))
            {
                throw new InvalidOperationException("Invalid payment method. Must be one of: Cash, UPI, Cheque");
            }

            ValidateCreditRequest(request);
            if (!onlineOnly) await ValidateAvailableCreditAsync(tenantId, client.Id, request.ApplyCreditAmount, pricing.Total);
            var (shippingAddress, shippingPhone) = await ResolveShippingAddressAsync(tenantId, client, request,
                enforceDelivery: !allowBackdating, deliveryPricing: onlineOnly ? pricing : null);
            if (onlineOnly) await ValidateAvailableCreditAsync(tenantId, client.Id, request.ApplyCreditAmount, pricing.Total);
            var sellerProfile = await ResolveSellerProfileAsync(tenantId);
            var businessOrderDate = ResolveBusinessOrderDate(request.OrderDate, request.Notes, allowBackdating);
            var orderStatus = ResolveRequestedOrderStatus(request.InitialOrderStatus, allowBackdating);
            var orderItem = CreateOrderItemSnapshot(line, sellerProfile.State, shippingAddress.State, client.TenantId);
            ApplyDeliveryJurisdiction(pricing, sellerProfile.State, shippingAddress.State);

            var order = new Order
            {
                CancellationHistoryKnown = onlineOnly,
                OrderDate = businessOrderDate,
                ClientId = client.Id,
                ProductId = line.ProductId,
                Quantity = line.Quantity,
                PaymentMethod = request.PaymentMethod ?? PaymentMethod.Cash,
                Notes = request.Notes,
                OrderNumber = await GenerateOrderNumberAsync(),
                TenantId = client.TenantId,
                CreatedAt = DateTime.UtcNow,
                Status = orderStatus,
                InvoiceStatus = InvoiceStatus.Unpaid,
                AppliedCreditAmount = 0,
                UnitPrice = line.UnitPrice,
                TotalAmount = pricing.Total,
                DeliveryPricingJson = pricing.Delivery is null ? null : JsonSerializer.Serialize(pricing.Delivery with { Options = null }),
                ShippingName = shippingAddress.Name,
                ShippingAddressLine1 = shippingAddress.AddressLine1,
                ShippingAddressLine2 = shippingAddress.AddressLine2,
                ShippingCity = shippingAddress.City,
                ShippingState = shippingAddress.State,
                ShippingPostalCode = shippingAddress.PostalCode,
                ShippingCountry = shippingAddress.Country,
                Items = new List<OrderItem>
                {
                    orderItem
                }
            };

            await using var transaction = await FinancialWrite.BeginAsync(_context);
            try
            {
                await FinancialWrite.LockClientAsync(_context, tenantId, client.Id);
                var purchase = onlineOnly ? await RecordDirectPurchaseAsync(client, shippingAddress, pricing) : null;
                _context.Orders.Add(order);
                await _context.SaveChangesAsync();
                _context.DeliveryPhones.Set(order, shippingPhone);

                await _inventoryService.AdjustStock(
                    order.TenantId,
                    order.ProductId,
                    -order.Quantity,
                    "OrderPlaced",
                    "Order placed",
                    null,
                    "Order",
                    order.Id.ToString(),
                    false,
                    businessOrderDate,
                    allowBackdating);

                var invoice = new Invoice
                {
                    OrderId = order.Id,
                    InvoiceNumber = await FinancialWrite.NextInvoiceNumberAsync(_context),
                    Amount = order.TotalAmount,
                    PaymentMethod = order.PaymentMethod,
                    Status = InvoiceStatus.Unpaid,
                    InvoiceDate = businessOrderDate,
                    CreatedAt = DateTime.UtcNow,
                    CreatedUtc = DateTime.UtcNow,
                    BuyerBusinessName = SnapshotBuyerBusinessName(client),
                    BuyerGstin = SnapshotBuyerGstin(client),
                    SellerProfileId = sellerProfile.Id,
                    IssuedPartiesJson = InvoicePdfService.SnapshotParties(sellerProfile, client),
                    TenantId = order.TenantId,
                    IsBillingDocument = client.BillingMode != ClientBillingMode.Consolidated
                };
                _context.Invoices.Add(invoice);
                await _context.SaveChangesAsync();

                await ApplyInitialPaymentAsync(order, invoice, request, allowBackdating);
                await ApplyInitialCreditAsync(order, invoice, request);
                await CompleteDirectPurchaseAsync(purchase, order.Id);

                if (transaction != null) await transaction.CommitAsync();

                return new OrderCreateResult
                {
                    Id = order.Id,
                    OrderNumber = order.OrderNumber,
                    ClientId = order.ClientId,
                    ClientName = client.Name,
                    ProductId = order.ProductId,
                    ProductName = line.ProductName,
                    Quantity = order.Quantity,
                    UnitPrice = order.UnitPrice,
                    TotalAmount = order.TotalAmount,
                    Status = order.Status,
                    Notes = order.Notes,
                    PaymentMethod = order.PaymentMethod,
                    InvoiceId = invoice.Id,
                    InvoiceNumber = invoice.InvoiceNumber,
                    InvoiceStatus = order.InvoiceStatus,
                    CreatedAt = order.CreatedAt,
                    AmountPaid = order.AmountPaid,
                    AppliedCreditAmount = order.AppliedCreditAmount
                };
            }
            catch
            {
                if (transaction != null) await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task<bool> UpdateOrderAsync(int tenantId, int id, UpdateOrderRequest request)
        {
            var order = await _context.Orders.SingleOrDefaultAsync(o => o.Id == id && o.TenantId == tenantId);
            if (order == null) return false;
            order.Notes = request.Notes;
            order.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return true;
        }

        public Task<OrderStatusResult?> UpdateOrderStatusAsync(int tenantId, int id, OrderStatus newStatus, string? userId) =>
            UpdateOrderStatusAsync(tenantId, id, newStatus, userId, null);

        public async Task<OrderStatusResult?> UpdateOrderStatusAsync(int tenantId, int id, OrderStatus newStatus, string? userId, HandoverRequest? handover)
        {
            if (!Enum.IsDefined(newStatus)) throw new InvalidOperationException("Invalid order status.");

            await using var transaction = await _context.Database.BeginTransactionAsync();
            await LockOrderAsync(tenantId, id);

            var order = await _context.Orders
                .Include(o => o.Items)
                .FirstOrDefaultAsync(o => o.Id == id && o.TenantId == tenantId);

            if (order == null)
            {
                return null;
            }

            if (order.Status == newStatus)
            {
                if (newStatus == OrderStatus.OutForDelivery && handover != null)
                {
                    if (await FulfillmentHoldAsync(order) is string reason) throw new InvalidOperationException(reason);
                    await RecordHandoverAsync(order, userId, handover);
                    await _context.SaveChangesAsync();
                    await transaction.CommitAsync();
                }
                return new OrderStatusResult
                {
                    Id = order.Id,
                    OrderNumber = order.OrderNumber,
                    Status = order.Status,
                    UpdatedAt = order.UpdatedAt
                };
            }

            var validTransition = (order.Status, newStatus) is
                (OrderStatus.Pending, OrderStatus.Preparing or OrderStatus.Cancelled) or
                (OrderStatus.Preparing, OrderStatus.OutForDelivery) or
                (OrderStatus.OutForDelivery, OrderStatus.Delivered);
            if (!validTransition)
                throw new InvalidOperationException($"Cannot change order status from {StatusLabel(order.Status)} to {StatusLabel(newStatus)}. Refresh the order and use its next available action.");

            try
            {
                if (await LineHoldAsync(tenantId, id) || await HasActiveCancellationAsync(tenantId, id))
                    throw new InvalidOperationException("Resolve the active cancellation before changing fulfillment.");
                if (newStatus == OrderStatus.Cancelled)
                {
                    var payment = await ReadCancellationPaymentAsync(order);
                    if (HasDeliveryBooking(order) || !payment.CanComplete || await HasActiveRefundAsync(tenantId, id))
                        throw new InvalidOperationException("Use the cancellation panel to review booking and reconcile payment or refunds before cancelling.");
                    if (userId != null)
                    {
                        var cancellation = NewCancellation(order, userId, new(Guid.NewGuid(), CancellationReason.Other));
                        _context.OrderCancellations.Add(cancellation);
                        ApproveCancellation(cancellation, userId, false, null);
                        CompleteCancellation(cancellation, userId);
                    }
                }
                else if (await FulfillmentHoldAsync(order) is string hold)
                    throw new InvalidOperationException(hold);
                if (newStatus == OrderStatus.OutForDelivery)
                    await RecordHandoverAsync(order, userId, handover);
                await ApplyOrderStatusAsync(order, newStatus, userId);
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return new OrderStatusResult
                {
                    Id = order.Id,
                    OrderNumber = order.OrderNumber,
                    Status = order.Status,
                    UpdatedAt = order.UpdatedAt
                };
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        private async Task ApplyOrderStatusAsync(Order order, OrderStatus newStatus, string? userId)
        {
            if (newStatus == OrderStatus.Cancelled)
            {
                // Preparation starts the inspection requirement. The original order already deducted these units.
                if (order.Status == OrderStatus.Pending)
                {
                    var removed = await RemovedAsync(order);
                    foreach (var line in GetOrderLines(order).Where(l => !removed.Contains(l.ProductId)).OrderBy(line => line.ProductId))
                        await _inventoryService.AdjustStock(order.TenantId, line.ProductId, line.Quantity, "OrderCancelled",
                            "Order cancelled", userId, "Order", order.Id.ToString(), allowNegative: true, useHistoricalQuantity: true);
                }

                if (order.AppliedCreditAmount > 0)
                    await _clientAccountService.RestoreCreditAsync(order.TenantId, order.ClientId, order.AppliedCreditAmount, "Order",
                        order.Id.ToString(), order.OrderNumber, "Client credit restored after order cancellation.", GetBusinessToday());
            }

            var changedAt = DateTime.UtcNow;
            _context.OrderStatusChanges.Add(new()
            {
                TenantId = order.TenantId, OrderId = order.Id, PreviousStatus = order.Status, NewStatus = newStatus,
                ChangedByUserId = userId, ChangedAtUtc = changedAt
            });
            order.Status = newStatus;
            order.UpdatedAt = changedAt;
            if (newStatus is OrderStatus.Delivered or OrderStatus.Cancelled)
            {
                await SuppressPendingOrderEmailsAsync(order, CustomerEmailKind.Dispatched, CustomerEmailKind.CancellationRequested,
                    CustomerEmailKind.CancellationRefundRequired);
            }
            var kind = newStatus switch
            {
                OrderStatus.OutForDelivery => CustomerEmailKind.Dispatched,
                OrderStatus.Delivered => CustomerEmailKind.Delivered,
                OrderStatus.Cancelled => CustomerEmailKind.Cancelled,
                _ => (CustomerEmailKind?)null
            };
            if (kind is { } emailKind) await QueueOrderEmailAsync(order, emailKind);
        }

        private async Task QueueOrderEmailAsync(Order order, CustomerEmailKind kind, Guid? cancellationId = null)
        {
            var customer = await _context.Clients.Where(c => c.TenantId == order.TenantId && c.Id == order.ClientId && c.IsActive)
                .Select(c => c.UserId).SingleOrDefaultAsync();
            if (customer == null) return;
            _context.CustomerEmails.Add(new()
            {
                Id = cancellationId is Guid id ? CustomerEmail.CancellationKey(order.Id, kind, id) : CustomerEmail.OrderKey(order.Id, kind),
                Kind = kind, TenantId = order.TenantId, OrderId = order.Id, UserId = customer
            });
        }

        private Task<int> SuppressPendingOrderEmailsAsync(Order order, params CustomerEmailKind[] kinds) =>
            _context.CustomerEmails.Where(e => e.TenantId == order.TenantId && e.OrderId == order.Id
                && e.State == CustomerEmailState.Pending && kinds.Contains(e.Kind))
                .ExecuteUpdateAsync(update => update.SetProperty(e => e.State, CustomerEmailState.Suppressed));

        private static string StatusLabel(OrderStatus status) => status == OrderStatus.OutForDelivery ? "Out for Delivery" : status.ToString();

        private async Task LockOrderAsync(int tenantId, int id)
        {
            await FinancialWrite.LockOrderClientAsync(_context, tenantId, id);
            if (!_context.Database.IsNpgsql()) return;
            await _context.Database.ExecuteSqlInterpolatedAsync($"""SELECT "Id" FROM "Orders" WHERE "Id" = {id} AND "TenantId" = {tenantId} FOR NO KEY UPDATE""");
            var tracked = _context.Orders.Local.FirstOrDefault(o => o.Id == id && o.TenantId == tenantId);
            if (tracked != null) await _context.Entry(tracked).ReloadAsync();
        }

        public async Task<DeliveryBookingResult?> RecordDeliveryBookingAsync(int tenantId, int id, DeliveryBookingRequest request)
        {
            var reference = request.Reference?.Trim();
            if (string.IsNullOrEmpty(reference) || reference.Length > 100 || reference.Any(char.IsControl))
                throw new InvalidOperationException("Enter a booking reference of up to 100 characters.");

            await using var transaction = await _context.Database.BeginTransactionAsync();
            await LockOrderAsync(tenantId, id);
            var order = await _context.Orders.SingleOrDefaultAsync(o => o.Id == id && o.TenantId == tenantId);
            if (order == null) return null;
            if (order.DeliveryBookingReference is string current && order.DeliveryBookedAtUtc is DateTimeOffset recorded)
            {
                if (current == reference)
                    return new DeliveryBookingResult(current, recorded);
                throw new InvalidOperationException("A delivery booking is already recorded for this order.");
            }
            if (order.Status is not (OrderStatus.Pending or OrderStatus.Preparing))
                throw new InvalidOperationException("Delivery booking can only be recorded before handover.");
            if (await FulfillmentHoldAsync(order) is string hold) throw new InvalidOperationException(hold);

            var now = DateTimeOffset.UtcNow;
            var bookedAt = request.BookedAt?.ToUniversalTime() ?? now;
            if (bookedAt > now) throw new InvalidOperationException("The booking time cannot be in the future.");
            // PostgreSQL stores timestamps at microsecond precision.
            bookedAt = bookedAt.AddTicks(-(bookedAt.Ticks % 10));
            order.DeliveryBookingReference = reference;
            order.DeliveryBookedAtUtc = bookedAt;
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            return new DeliveryBookingResult(reference, bookedAt);
        }

        public async Task<bool> DeleteOrderAsync(int tenantId, int id, string? userId)
        {
            var order = await _context.Orders
                .Include(o => o.Items)
                .FirstOrDefaultAsync(o => o.Id == id && o.TenantId == tenantId);

            if (order == null)
            {
                return false;
            }

            throw new BusinessConflictException(
                "This order cannot be deleted because it affects inventory and invoicing. Please cancel it instead.");
        }

        internal async Task<string> ValidateRazorpayShippingAsync(int tenantId, Client client, MultiOrderRequest request, CancellationToken ct)
        {
            if (request.ShippingAddress is null && request.ShippingAddressId is int addressId)
            {
                var saved = await _context.ClientAddresses.AsNoTracking().SingleOrDefaultAsync(a =>
                    a.Id == addressId && a.TenantId == tenantId && a.ClientId == client.Id, ct)
                    ?? throw new InvalidOperationException("Shipping address not found");
                var name = string.IsNullOrWhiteSpace(saved.Name) ? client.Name : saved.Name;
                if (string.IsNullOrWhiteSpace(name) || name.StartsWith("customer-", StringComparison.Ordinal))
                {
                    var account = await _context.Users.AsNoTracking().SingleOrDefaultAsync(
                        u => u.Id == client.UserId && u.TenantId == tenantId, ct);
                    name = account?.ResolveCustomerName(name) ?? name;
                }
                request.ShippingAddress = new AddressRequest
                {
                    Label = saved.Label, Name = name, Phone = _context.DeliveryPhones.Read(saved),
                    Line1 = saved.AddressLine1, Line2 = saved.AddressLine2, City = saved.City,
                    State = saved.State, Pincode = saved.PostalCode, Country = saved.Country
                };
            }
            if (string.IsNullOrWhiteSpace(request.ShippingAddress?.State))
            {
                throw new InvalidOperationException("An owned shipping address with a state is required.");
            }
            return RetailSellerState(await ResolveSellerProfileAsync(tenantId));
        }

        private static string RetailSellerState(SellerProfile seller)
        {
            var code = seller.GstStateCode.Trim();
            if (code.Length != 2 || !code.All(char.IsAsciiDigit) || (code == "06") != DeliveryPinSettings.IsHaryana(seller.State))
                throw new InvalidOperationException("The seller GST state and jurisdiction need review.");
            return code == "06" ? "Haryana" : seller.State;
        }

        internal Task<OrderCreateResult> CreateRazorpayOrderAsync(
            int tenantId, MultiOrderRequest request, OrderPricingResult pricing, string paymentId)
        {
            if (_context.Database.CurrentTransaction == null)
            {
                throw new InvalidOperationException("Razorpay order creation requires an active checkout transaction.");
            }

            request.PaymentMethod = PaymentMethod.Razorpay;
            request.PaymentAmount = pricing.Total;
            return CreateMultipleOrdersAsync(tenantId, request, request.Items!, false, pricing, paymentId);
        }

        private async Task<OrderCreateResult> CreateMultipleOrdersAsync(
            int tenantId, MultiOrderRequest request, List<OrderLineRequest> lines, bool allowBackdating,
            OrderPricingResult? verifiedPricing = null, string? verifiedPaymentId = null, bool onlineOnly = false)
        {
            await using var transaction = await FinancialWrite.BeginAsync(_context);
            if (onlineOnly) await _pricingService.EnsureOnlineEligibilityAsync(tenantId, lines.Select(line => line.ProductId), CancellationToken.None);
            Client? client = null;
            if (request.ClientId.HasValue && request.ClientId.Value > 0)
            {
                client = await _context.Clients.FirstOrDefaultAsync(c => c.Id == request.ClientId.Value && c.TenantId == tenantId);
            }
            else if (!string.IsNullOrWhiteSpace(request.Email))
            {
                client = await _context.Clients.FirstOrDefaultAsync(c => c.Email == request.Email && c.TenantId == tenantId);
            }

            if (client == null)
            {
                if (string.IsNullOrWhiteSpace(request.CustomerName))
                {
                    throw new InvalidOperationException("Client not found and no customer name provided");
                }

                client = new Client
                {
                    Name = request.CustomerName,
                    Email = request.Email,
                    PhoneNumber = request.Phone,
                    CreatedAt = DateTime.UtcNow,
                    TenantId = tenantId
                };
                _context.Clients.Add(client);
                await _context.SaveChangesAsync();
            }

            var paymentMethod = request.PaymentMethod ?? PaymentMethod.Cash;
            var now = DateTime.UtcNow;
            var businessOrderDate = ResolveBusinessOrderDate(request.OrderDate, request.Notes, allowBackdating);
            ValidateCreditRequest(request);
            var orderStatus = ResolveRequestedOrderStatus(request.InitialOrderStatus, allowBackdating);

            var pricingInputs = lines.Select(l => new PricingLineInput
            {
                ProductId = l.ProductId,
                Quantity = l.Quantity,
                UnitPrice = onlineOnly ? null : l.UnitPrice,
                DiscountAmount = onlineOnly ? null : l.DiscountAmount
            }).ToList();

            var pricing = verifiedPricing ?? await _pricingService.PriceAsync(tenantId, pricingInputs, true, onlineOnly);
            var needsDeliveryQuote = onlineOnly && verifiedPricing is null;
            if (!needsDeliveryQuote) await ValidateAvailableCreditAsync(tenantId, client.Id, request.ApplyCreditAmount, pricing.Total);
            try
            {
                await FinancialWrite.LockClientAsync(_context, tenantId, client.Id);
                var firstLine = pricing.Lines.First();

                var (shippingAddress, shippingPhone) = await ResolveShippingAddressAsync(tenantId, client, request,
                    enforceDelivery: !allowBackdating && verifiedPaymentId == null,
                    useAcceptedAddress: verifiedPaymentId != null && request.ShippingAddress != null,
                    deliveryPricing: needsDeliveryQuote ? pricing : null);
                if (needsDeliveryQuote) await ValidateAvailableCreditAsync(tenantId, client.Id, request.ApplyCreditAmount, pricing.Total);
                var purchase = needsDeliveryQuote ? await RecordDirectPurchaseAsync(client, shippingAddress, pricing) : null;
                var sellerProfile = await ResolveSellerProfileAsync(tenantId);
                if (verifiedPricing == null) ApplyDeliveryJurisdiction(pricing, sellerProfile.State, shippingAddress.State);
                var orderItems = pricing.Lines
                    .Select(line => CreateOrderItemSnapshot(line, pricing.SellerState ?? sellerProfile.State, shippingAddress.State, client.TenantId))
                    .ToList();

                var order = new Order
                {
                    CancellationHistoryKnown = onlineOnly || verifiedPaymentId != null,
                    OrderNumber = await GenerateOrderNumberAsync(),
                    OrderDate = businessOrderDate,
                    ClientId = client.Id,
                    Client = client,
                    ProductId = firstLine.ProductId,
                    Quantity = firstLine.Quantity,
                    UnitPrice = firstLine.UnitPrice,
                    TotalAmount = pricing.Total,
                    DeliveryPricingJson = pricing.Delivery is null ? null : JsonSerializer.Serialize(pricing.Delivery with { Options = null }),
                    Status = orderStatus,
                    PaymentMethod = paymentMethod,
                    InvoiceStatus = InvoiceStatus.Unpaid,
                    AmountPaid = 0,
                    AppliedCreditAmount = 0,
                    Notes = request.Notes,
                    CreatedAt = now,
                    ShippingName = shippingAddress.Name,
                    ShippingAddressLine1 = shippingAddress.AddressLine1,
                    ShippingAddressLine2 = shippingAddress.AddressLine2,
                    ShippingCity = shippingAddress.City,
                    ShippingState = shippingAddress.State,
                    ShippingPostalCode = shippingAddress.PostalCode,
                    ShippingCountry = shippingAddress.Country,
                    Items = orderItems,
                    TenantId = client.TenantId
                };

                _context.Orders.Add(order);
                await _context.SaveChangesAsync();
                _context.DeliveryPhones.Set(order, shippingPhone);

                foreach (var line in pricing.Lines.OrderBy(line => line.ProductId))
                {
                    await _inventoryService.AdjustStock(
                        order.TenantId,
                        line.ProductId,
                        -line.Quantity,
                        "OrderPlaced",
                        "Order placed",
                        null,
                        "Order",
                        order.Id.ToString(),
                        false,
                        businessOrderDate,
                        allowBackdating);
                }

                var invoice = new Invoice
                {
                    OrderId = order.Id,
                    InvoiceNumber = await FinancialWrite.NextInvoiceNumberAsync(_context),
                    Amount = order.TotalAmount,
                    PaymentMethod = order.PaymentMethod,
                    Status = InvoiceStatus.Unpaid,
                    InvoiceDate = businessOrderDate,
                    CreatedAt = DateTime.UtcNow,
                    CreatedUtc = DateTime.UtcNow,
                    BuyerBusinessName = SnapshotBuyerBusinessName(client),
                    BuyerGstin = SnapshotBuyerGstin(client),
                    SellerProfileId = sellerProfile.Id,
                    IssuedPartiesJson = InvoicePdfService.SnapshotParties(sellerProfile, client),
                    TenantId = order.TenantId,
                    IsBillingDocument = client.BillingMode != ClientBillingMode.Consolidated
                };
                _context.Invoices.Add(invoice);
                await _context.SaveChangesAsync();

                await ApplyInitialPaymentAsync(order, invoice, request, allowBackdating, verifiedPaymentId);
                await ApplyInitialCreditAsync(order, invoice, request);
                await CompleteDirectPurchaseAsync(purchase, order.Id);

                if (transaction != null) await transaction.CommitAsync();

                return new OrderCreateResult
                {
                    Id = order.Id,
                    OrderNumber = order.OrderNumber,
                    ClientId = order.ClientId,
                    ClientName = client.Name,
                    TotalAmount = order.TotalAmount,
                    Status = order.Status,
                    PaymentMethod = order.PaymentMethod,
                    AmountPaid = order.AmountPaid,
                    AppliedCreditAmount = order.AppliedCreditAmount,
                    InvoiceId = invoice.Id,
                    InvoiceNumber = invoice.InvoiceNumber,
                    InvoiceStatus = order.InvoiceStatus,
                    CreatedAt = order.CreatedAt,
                    Items = pricing.Lines.Select(line => new OrderCreateItemResult
                    {
                        ProductId = line.ProductId,
                        ProductName = line.ProductName,
                        Quantity = line.Quantity,
                        UnitPrice = line.UnitPrice,
                        DiscountAmount = line.DiscountAmount,
                        LineTotal = line.LineNet
                    }).ToList()
                };
            }
            catch
            {
                if (transaction != null) await transaction.RollbackAsync();
                throw;
            }
        }

        private static OrderStatus ResolveRequestedOrderStatus(OrderStatus? requestedOrderStatus, bool isAdmin)
        {
            if (!isAdmin || requestedOrderStatus == null)
            {
                return OrderStatus.Pending;
            }

            if (!Enum.IsDefined(typeof(OrderStatus), requestedOrderStatus.Value))
            {
                throw new InvalidOperationException("Invalid order status.");
            }

            if (requestedOrderStatus.Value == OrderStatus.Cancelled)
            {
                throw new InvalidOperationException("Cancelled status is not allowed when creating a new order.");
            }
            if (requestedOrderStatus.Value is OrderStatus.Preparing or OrderStatus.OutForDelivery)
                throw new InvalidOperationException("Use the fulfillment actions after creating the order.");

            return requestedOrderStatus.Value;
        }

        private async Task<SellerProfile> ResolveSellerProfileAsync(int tenantId)
        {
            var sellerProfile = await _context.SellerProfiles
                .AsNoTracking()
                .Where(profile => profile.TenantId == tenantId)
                .OrderBy(profile => profile.Id)
                .FirstOrDefaultAsync();

            if (sellerProfile == null || string.IsNullOrWhiteSpace(sellerProfile.State) || string.IsNullOrWhiteSpace(sellerProfile.GstStateCode))
            {
                throw new InvalidOperationException("Seller GST state configuration is required before creating an order.");
            }

            return sellerProfile;
        }

        private async Task<StorefrontPurchase?> RecordDirectPurchaseAsync(Client client, ClientAddress address, OrderPricingResult pricing)
        {
            if (_promotions == null || client.UserId == null) return null;
            await _promotions.LockTenantAsync(client.TenantId, CancellationToken.None);
            return await _promotions.EvaluateAsync(client.TenantId, client.UserId, client.Id, null,
                address.PostalCode, PromotionAddress(address), pricing, true, CancellationToken.None);
        }

        private async Task CompleteDirectPurchaseAsync(StorefrontPurchase? purchase, int orderId)
        {
            if (purchase == null) return;
            purchase.OrderId = orderId;
            purchase.State = PurchaseState.Completed;
            _context.StorefrontPurchases.Add(purchase);
            await _context.SaveChangesAsync();
        }

        private static AddressRequest PromotionAddress(ClientAddress address) => new()
        {
            Line1 = address.AddressLine1, Line2 = address.AddressLine2, City = address.City,
            State = address.State, Pincode = address.PostalCode, Country = address.Country
        };

        internal static OrderItem CreateOrderItemSnapshot(PricingLineResult line, string sellerState, string shippingState, int tenantId)
        {
            if (string.IsNullOrWhiteSpace(sellerState) || string.IsNullOrWhiteSpace(shippingState))
            {
                throw new InvalidOperationException("Seller state and shipping state are required for GST jurisdiction.");
            }

            var lineTotal = RoundMoney(line.LineNet);
            var gstRate = line.GstRate;
            var taxableAmount = TaxableAmountFromInclusivePrice(lineTotal, gstRate);
            var (cgstAmount, sgstAmount, igstAmount) = SplitGst(lineTotal - taxableAmount, sellerState, shippingState);
            return new OrderItem
            {
                ProductId = line.ProductId,
                ProductName = line.ProductName ?? $"Product #{line.ProductId}",
                Unit = line.Unit,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                DiscountAmount = line.DiscountAmount,
                HsnCode = string.IsNullOrWhiteSpace(line.HsnCode) ? null : line.HsnCode.Trim(),
                GstRate = gstRate,
                TaxableAmount = taxableAmount,
                CgstAmount = cgstAmount,
                SgstAmount = sgstAmount,
                IgstAmount = igstAmount,
                LineTotal = lineTotal,
                TenantId = tenantId
            };
        }

        internal static void ApplyDeliveryJurisdiction(OrderPricingResult pricing, string sellerState, string shippingState)
        {
            pricing.SellerState = sellerState;
            if (pricing.Delivery is not { DeliveryCharge: > 0 } delivery) return;
            pricing.Delivery = delivery with
            {
                TaxLines = delivery.TaxLines.Select(line =>
                {
                    var (cgst, sgst, igst) = SplitGst(line.Amount - line.TaxableAmount, sellerState, shippingState);
                    return line with { CgstAmount = cgst, SgstAmount = sgst, IgstAmount = igst };
                }).ToList()
            };
        }

        private static (decimal Cgst, decimal Sgst, decimal Igst) SplitGst(decimal totalGst, string sellerState, string shippingState)
        {
            if (!string.Equals(NormalizeState(sellerState), NormalizeState(shippingState), StringComparison.Ordinal))
                return (0m, 0m, totalGst);
            var cgst = RoundMoney(totalGst / 2m);
            return (cgst, totalGst - cgst, 0m);
        }

        internal static decimal TaxableAmountFromInclusivePrice(decimal total, decimal gstRate) =>
            gstRate > 0 ? RoundMoney(total / (1m + gstRate / 100m)) : total;

        internal static string NormalizeState(string state)
        {
            return string.Join(' ', state.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToUpperInvariant();
        }

        private static decimal RoundMoney(decimal value)
        {
            return Math.Round(value, 2, MidpointRounding.AwayFromZero);
        }

        private async Task ApplyInitialPaymentAsync(Order order, Invoice targetInvoice, MultiOrderRequest request, bool isAdmin, string? verifiedPaymentId = null)
        {
            var paymentAmount = request.PaymentAmount ?? 0m;
            if (paymentAmount <= 0)
            {
                order.AmountPaid = 0;
                order.InvoiceStatus = ResolveInvoiceStatus(order.TotalAmount, order.AmountPaid, order.AppliedCreditAmount);
                return;
            }

            if (!request.PaymentMethod.HasValue || !Enum.IsDefined(typeof(PaymentMethod), request.PaymentMethod.Value))
            {
                throw new InvalidOperationException("Payment method is required when recording an initial payment.");
            }

            var requestedCredit = request.ApplyCreditAmount ?? 0m;
            if (paymentAmount + requestedCredit > order.TotalAmount)
            {
                throw new InvalidOperationException($"Combined payment and applied credit cannot exceed order total of {order.TotalAmount}.");
            }

            var paymentDate = ResolvePaymentDate(request.PaymentDate, order.OrderDate, request.Notes, isAdmin);
            var payment = new Invoice
            {
                OrderId = order.Id,
                InvoiceNumber = await FinancialWrite.NextInvoiceNumberAsync(_context),
                Amount = paymentAmount,
                PaymentMethod = request.PaymentMethod.Value,
                ReferenceNumber = verifiedPaymentId,
                Status = InvoiceStatus.Paid,
                InvoiceDate = paymentDate,
                Notes = request.Notes,
                CreatedAt = DateTime.UtcNow,
                CreatedUtc = DateTime.UtcNow,
                BuyerBusinessName = SnapshotBuyerBusinessName(order.Client ?? await _context.Clients.FirstOrDefaultAsync(c => c.Id == order.ClientId && c.TenantId == order.TenantId)),
                BuyerGstin = SnapshotBuyerGstin(order.Client ?? await _context.Clients.FirstOrDefaultAsync(c => c.Id == order.ClientId && c.TenantId == order.TenantId)),
                TenantId = order.TenantId,
                IssuedPartiesJson = targetInvoice.IssuedPartiesJson,
                IsBillingDocument = false
            };

            _context.Invoices.Add(payment);
            order.AmountPaid = paymentAmount;
            order.InvoiceStatus = ResolveInvoiceStatus(order.TotalAmount, order.AmountPaid, order.AppliedCreditAmount);
            if (verifiedPaymentId != null) targetInvoice.Status = order.InvoiceStatus;
            order.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            await AddPaymentInvoiceAllocationAsync(order, targetInvoice, payment, paymentAmount, paymentDate);
            await _context.SaveChangesAsync();
        }

        private static string? SnapshotBuyerBusinessName(Client? client)
        {
            return string.IsNullOrWhiteSpace(client?.CompanyName) ? null : client.CompanyName.Trim();
        }

        private static string? SnapshotBuyerGstin(Client? client)
        {
            return string.IsNullOrWhiteSpace(client?.Gstin) ? null : client.Gstin.Trim();
        }

        private async Task ApplyInitialCreditAsync(Order order, Invoice targetInvoice, MultiOrderRequest request)
        {
            var creditAmount = request.ApplyCreditAmount ?? 0m;
            if (creditAmount <= 0)
            {
                order.AppliedCreditAmount = 0;
                order.InvoiceStatus = ResolveInvoiceStatus(order.TotalAmount, order.AmountPaid, order.AppliedCreditAmount);
                return;
            }

            var sourceTransaction = await _clientAccountService.ApplyCreditAsync(
                order.TenantId,
                order.ClientId,
                creditAmount,
                "Order",
                order.Id.ToString(),
                request.Notes,
                order.OrderDate);
            if (sourceTransaction.TenantId != order.TenantId || sourceTransaction.ClientId != order.ClientId)
            {
                throw new InvalidOperationException("Credit allocation source does not match the order tenant and client.");
            }
            var targetMatchesOrder = targetInvoice.OrderId == order.Id
                || await _context.ConsolidatedInvoiceOrders.AnyAsync(link =>
                    link.TenantId == order.TenantId && link.InvoiceId == targetInvoice.Id && link.OrderId == order.Id);
            if (targetInvoice.TenantId != order.TenantId || !targetMatchesOrder)
            {
                throw new InvalidOperationException("Credit allocation target does not match the order tenant and client.");
            }

            order.AppliedCreditAmount = creditAmount;
            order.InvoiceStatus = ResolveInvoiceStatus(order.TotalAmount, order.AmountPaid, order.AppliedCreditAmount);
            order.UpdatedAt = DateTime.UtcNow;
            _context.InvoicePaymentAllocations.Add(new InvoicePaymentAllocation
            {
                TenantId = order.TenantId,
                ClientId = order.ClientId,
                TargetInvoiceId = targetInvoice.Id,
                SourceClientAccountTransactionId = sourceTransaction.Id,
                Amount = creditAmount,
                EffectiveDate = order.OrderDate.Date,
                CreatedUtc = DateTime.UtcNow
            });
            await _context.SaveChangesAsync();
        }

        private async Task AddPaymentInvoiceAllocationAsync(
            Order order,
            Invoice targetInvoice,
            Invoice sourceInvoice,
            decimal amount,
            DateTime effectiveDate)
        {
            var targetMatchesOrder = targetInvoice.OrderId == order.Id
                || await _context.ConsolidatedInvoiceOrders.AnyAsync(link =>
                    link.TenantId == order.TenantId && link.InvoiceId == targetInvoice.Id && link.OrderId == order.Id);
            if (targetInvoice.TenantId != order.TenantId || sourceInvoice.TenantId != order.TenantId
                || !targetMatchesOrder || sourceInvoice.OrderId != order.Id
                || targetInvoice.Id == sourceInvoice.Id)
            {
                throw new InvalidOperationException("Invoice payment allocation tenant, client, or invoice does not match.");
            }

            _context.InvoicePaymentAllocations.Add(new InvoicePaymentAllocation
            {
                TenantId = order.TenantId,
                ClientId = order.ClientId,
                TargetInvoiceId = targetInvoice.Id,
                SourcePaymentInvoiceId = sourceInvoice.Id,
                Amount = amount,
                EffectiveDate = effectiveDate.Date,
                CreatedUtc = DateTime.UtcNow
            });
        }

        private async Task ValidateAvailableCreditAsync(int tenantId, int clientId, decimal? requestedCredit, decimal orderTotal)
        {
            var creditAmount = requestedCredit ?? 0m;
            if (creditAmount < 0)
            {
                throw new InvalidOperationException("Applied credit cannot be negative.");
            }

            if (creditAmount == 0)
            {
                return;
            }

            if (creditAmount > orderTotal)
            {
                throw new InvalidOperationException($"Applied credit cannot exceed order total of {orderTotal}.");
            }

            var availableCredit = await _clientAccountService.GetAvailableCreditAsync(tenantId, clientId);
            if (creditAmount > availableCredit)
            {
                throw new InvalidOperationException($"Applied credit cannot exceed available client credit of {availableCredit:0.00}.");
            }
        }

        private static void ValidateCreditRequest(MultiOrderRequest request)
        {
            if ((request.ApplyCreditAmount ?? 0m) < 0)
            {
                throw new InvalidOperationException("Applied credit cannot be negative.");
            }
        }

        private static InvoiceStatus ResolveInvoiceStatus(decimal totalAmount, decimal amountPaid, decimal appliedCreditAmount)
        {
            var settledAmount = amountPaid + appliedCreditAmount;
            if (settledAmount <= 0)
            {
                return InvoiceStatus.Unpaid;
            }

            return settledAmount >= totalAmount ? InvoiceStatus.Paid : InvoiceStatus.PartiallyPaid;
        }

        private static DateTime ResolvePaymentDate(DateTime? requestedPaymentDate, DateTime orderDate, string? notes, bool isAdmin)
        {
            var today = GetBusinessToday();
            var paymentDate = requestedPaymentDate?.Date ?? orderDate.Date;

            if (paymentDate > today)
            {
                throw new InvalidOperationException("Future-dated payments are not allowed.");
            }

            var daysBack = (today - paymentDate).Days;
            if (daysBack > 7)
            {
                throw new InvalidOperationException("Backdated payments older than 7 days are not allowed.");
            }

            if (paymentDate < orderDate.Date)
            {
                throw new InvalidOperationException("Payment date cannot be earlier than the order date.");
            }

            if (daysBack > 0)
            {
                if (!isAdmin)
                {
                    throw new InvalidOperationException("Backdated payments are only allowed for admin users.");
                }

                if (string.IsNullOrWhiteSpace(notes))
                {
                    throw new InvalidOperationException("Backdated payments require a note.");
                }
            }

            return paymentDate;
        }

        private static DateTime ResolveBusinessOrderDate(DateTime? requestedOrderDate, string? notes, bool allowBackdating)
        {
            var today = GetBusinessToday();
            var orderDate = requestedOrderDate?.Date ?? today;

            if (orderDate > today)
            {
                throw new InvalidOperationException("Future-dated orders are not allowed.");
            }

            var daysBack = (today - orderDate).Days;
            if (daysBack > 7)
            {
                throw new InvalidOperationException("Backdated orders older than 7 days are not allowed.");
            }

            if (daysBack > 0)
            {
                if (!allowBackdating)
                {
                    throw new InvalidOperationException("Backdated orders are only allowed for admin users.");
                }

                if (string.IsNullOrWhiteSpace(notes))
                {
                    throw new InvalidOperationException("Backdated orders require a note.");
                }
            }

            return orderDate;
        }

        private static DateTime GetBusinessToday()
        {
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.Local).Date;
        }

        private async Task<string> GenerateOrderNumberAsync()
        {
            var lastOrder = await _context.Orders
                .OrderByDescending(o => o.OrderNumber)
                .FirstOrDefaultAsync();

            var nextNumber = 1;
            if (lastOrder != null && lastOrder.OrderNumber.StartsWith("O"))
            {
                if (int.TryParse(lastOrder.OrderNumber.Substring(1), out var lastNumber))
                {
                    nextNumber = lastNumber + 1;
                }
            }

            return $"O{nextNumber:D4}";
        }

        private static List<(int ProductId, decimal Quantity)> GetOrderLines(Order order)
        {
            var lines = new List<(int ProductId, decimal Quantity)>();
            if (order.Items != null && order.Items.Count > 0)
            {
                foreach (var item in order.Items)
                {
                    if (item.Quantity > 0)
                    {
                        lines.Add((item.ProductId, item.Quantity));
                    }
                }
            }
            else if (order.Quantity > 0)
            {
                lines.Add((order.ProductId, order.Quantity));
            }

            return lines;
        }
    }
}








