using System.Data;
using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Application.Exceptions;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Infrastructure.Services
{
    public class AdminService : IAdminService
    {
        private readonly ApplicationDbContext _context;
        private readonly IOrderService _orderService;
        private readonly IClientAccountService _clientAccountService;

        public AdminService(ApplicationDbContext context, IOrderService orderService, IClientAccountService clientAccountService)
        {
            _context = context;
            _orderService = orderService;
            _clientAccountService = clientAccountService;
        }

        public async Task<AdminDashboardSummaryDto> GetDashboardSummaryAsync(int tenantId)
        {
            var now = DateTime.UtcNow;
            var sevenDays = now.AddDays(-7);
            var thirtyDays = now.AddDays(-30);

            var orders = await _context.Orders
                .AsNoTracking()
                .Where(o => o.TenantId == tenantId)
                .Select(o => new
                {
                    o.Id,
                    o.Status,
                    o.TotalAmount,
                    o.AmountPaid,
                    o.AppliedCreditAmount
                })
                .ToListAsync();

            var adjustmentMap = await GetOrderAdjustmentMapAsync(tenantId, orders.Select(o => o.Id).ToList());

            var unpaid = 0;
            var partial = 0;
            foreach (var order in orders.Where(o => o.Status != OrderStatus.Cancelled))
            {
                var adjustedTotal = GetAdjustedTotal(order.TotalAmount, adjustmentMap.GetValueOrDefault(order.Id, 0m));
                var settled = order.AmountPaid + order.AppliedCreditAmount;
                if (adjustedTotal > 0m && settled <= 0m)
                {
                    unpaid++;
                }
                else if (settled > 0m && settled < adjustedTotal)
                {
                    partial++;
                }
            }

            return new AdminDashboardSummaryDto
            {
                ProductsCount = await _context.Products.Where(p => p.TenantId == tenantId).CountAsync(),
                OrdersCount = orders.Count,
                Revenue7d = (await GetTotalForRangeAsync(tenantId, sevenDays, now)).Total,
                Revenue30d = (await GetTotalForRangeAsync(tenantId, thirtyDays, now)).Total,
                UnpaidInvoices = unpaid,
                PartiallyPaidInvoices = partial
            };
        }

        public async Task<IReadOnlyList<AdminOrderSummaryDto>> GetOrdersAsync(int tenantId, OrderStatus? status, bool cancellationsOnly = false)
        {
            var query = _context.Orders
                .Where(o => o.TenantId == tenantId)
                .Include(o => o.Client)
                .Include(o => o.Product)
                .AsQueryable();

            if (status.HasValue)
            {
                query = query.Where(o => o.Status == status.Value);
            }
            var activeCancellations = _context.OrderCancellations.Where(c => c.TenantId == tenantId
                && (c.State == CancellationState.Requested || c.State == CancellationState.Approved));
            if (cancellationsOnly) query = query.Where(o => activeCancellations.Any(c => c.OrderId == o.Id));
            else if (status.HasValue) query = query.Where(o => !activeCancellations.Any(c => c.OrderId == o.Id));

            var orders = await query
                .OrderByDescending(o => o.CreatedAt)
                .Select(o => new AdminOrderSummaryDto
                {
                    Id = o.Id,
                    OrderNumber = o.OrderNumber,
                    DeliveryMethod = DeliveryPinSettings.OrderDeliveryMethod(o.DeliveryPricingJson),
                    HasDeliveryIssue = o.Status == OrderStatus.OutForDelivery && _context.OrderOperations
                        .Where(e => e.TenantId == tenantId && e.OrderId == o.Id).OrderByDescending(e => e.Id)
                        .Select(e => (OperationType?)e.Kind).FirstOrDefault() == OperationType.DeliveryIssue,
                    HasActiveCancellation = activeCancellations.Any(c => c.OrderId == o.Id),
                    ActiveCancellationState = activeCancellations.Where(c => c.OrderId == o.Id)
                        .OrderByDescending(c => c.RequestedAtUtc).Select(c => (CancellationState?)c.State).FirstOrDefault(),
                    LatestRefundIntentState = _context.RazorpayRefundIntents.Where(r => r.TenantId == tenantId && r.OrderId == o.Id)
                        .OrderByDescending(r => r.CreatedUtc).ThenByDescending(r => r.Id).Select(r => (RefundIntentState?)r.State).FirstOrDefault(),
                    LatestProviderRefundStatus = _context.RazorpayRefunds.Where(r => r.Checkout.TenantId == tenantId
                        && r.Checkout.ClientId == o.ClientId && r.Checkout.OrderId == o.Id)
                        .OrderByDescending(r => r.ObservedUtc).ThenByDescending(r => r.Id).Select(r => (RazorpayRefundStatus?)r.Status).FirstOrDefault(),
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
                    SettledAmount = o.AmountPaid + o.AppliedCreditAmount,
                    OrderDate = o.OrderDate,
                    CreatedAt = o.CreatedAt,
                    UpdatedAt = o.UpdatedAt
                })
                .ToListAsync();

            var adjustmentMap = await GetOrderAdjustmentMapAsync(tenantId, orders.Select(o => o.Id).ToList());
            var adjustmentCountMap = await GetOrderAdjustmentCountMapAsync(tenantId, orders.Select(o => o.Id).ToList());

            foreach (var order in orders)
            {
                order.AdjustmentTotal = adjustmentMap.GetValueOrDefault(order.Id, 0m);
                order.AdjustedTotalAmount = GetAdjustedTotal(order.TotalAmount, order.AdjustmentTotal);
                order.AdjustmentCount = adjustmentCountMap.GetValueOrDefault(order.Id, 0);
                order.RemainingAmount = order.Status == OrderStatus.Cancelled ? 0m : Math.Max(order.AdjustedTotalAmount - order.SettledAmount, 0m);
            }

            return orders;
        }

        public async Task<OrderStatusResult?> UpdateOrderStatusAsync(int tenantId, int id, OrderStatus newStatus, string? userId)
        {
            return await _orderService.UpdateOrderStatusAsync(tenantId, id, newStatus, userId);
        }

        public async Task<IReadOnlyList<AdminInvoiceSummaryDto>> GetInvoicesAsync(int tenantId, int? orderId, string? orderNumber = null)
        {
            var query = FinancialWrite.BillingDocuments(_context, tenantId)
                .Include(i => i.Order)
                    .ThenInclude(o => o!.Client)
                .Include(i => i.Client)
                .AsQueryable();

            if (orderId.HasValue)
            {
                query = query.Where(i => i.OrderId == orderId.Value);
            }
            else if (!string.IsNullOrWhiteSpace(orderNumber))
            {
                var normalizedOrderNumber = orderNumber.Trim();
                query = query.Where(i => i.Order != null && i.Order.OrderNumber == normalizedOrderNumber);
            }

            var invoices = await query
                .OrderByDescending(i => i.CreatedAt)
                .Select(i => new AdminInvoiceSummaryDto
                {
                    Id = i.Id,
                    InvoiceNumber = i.InvoiceNumber,
                    IsConsolidated = i.IsConsolidated,
                    OrderId = i.OrderId,
                    OrderNumber = i.Order != null ? i.Order.OrderNumber : null,
                    ClientName = i.Order != null
                        ? i.Order.Client != null ? i.Order.Client.Name : null
                        : i.Client != null ? i.Client.Name : null,
                    Amount = i.Amount,
                    PaymentMethod = i.PaymentMethod,
                    ReferenceNumber = i.ReferenceNumber,
                    Status = i.Status,
                    Notes = i.Notes,
                    InvoiceDate = i.InvoiceDate,
                    CreatedAt = i.CreatedAt,
                    UpdatedAt = i.UpdatedAt,
                    OrderTotalAmount = i.Order != null ? i.Order.TotalAmount : null,
                    OrderAmountPaid = i.Order != null ? i.Order.AmountPaid : null,
                    OrderAppliedCreditAmount = i.Order != null ? i.Order.AppliedCreditAmount : null,
                    OrderSettledAmount = i.Order != null ? i.Order.AmountPaid + i.Order.AppliedCreditAmount : null,
                    OrderInvoiceStatus = i.Order != null ? i.Order.InvoiceStatus : null,
                    IsCancelled = i.Order != null && i.Order.Status == OrderStatus.Cancelled
                })
                .ToListAsync();

            var adjustmentMap = await GetOrderAdjustmentMapAsync(tenantId, invoices.Where(i => i.OrderId.HasValue).Select(i => i.OrderId!.Value).Distinct().ToList());
            var adjustmentCountMap = await GetOrderAdjustmentCountMapAsync(tenantId, invoices.Where(i => i.OrderId.HasValue).Select(i => i.OrderId!.Value).Distinct().ToList());
            var invoiceOrderIds = invoices.Where(i => i.OrderId.HasValue).Select(i => i.OrderId!.Value).Distinct().ToList();
            var allocations = await _context.InvoicePaymentAllocations
                .AsNoTracking()
                .Where(a => a.TenantId == tenantId
                    && a.TargetInvoice != null
                    && a.TargetInvoice.OrderId.HasValue
                    && invoiceOrderIds.Contains(a.TargetInvoice.OrderId.Value))
                .Select(a => new
                {
                    OrderId = a.TargetInvoice!.OrderId!.Value,
                    a.Id,
                    a.Amount,
                    a.SourceClientAccountTransactionId,
                    a.SourcePaymentInvoiceId,
                    PaymentMethod = a.SourcePaymentInvoice != null ? (PaymentMethod?)a.SourcePaymentInvoice.PaymentMethod : null,
                    a.EffectiveDate,
                    a.CreatedUtc
                })
                .ToListAsync();
            var allocationMap = allocations.GroupBy(a => a.OrderId).ToDictionary(g => g.Key, g => g.ToList());

            foreach (var invoice in invoices)
            {
                if (invoice.IsConsolidated)
                {
                    continue;
                }

                var orderKey = invoice.OrderId!.Value;
                var adjustmentTotal = adjustmentMap.GetValueOrDefault(orderKey, 0m);
                invoice.OrderAdjustmentTotal = adjustmentTotal;
                invoice.OrderAdjustmentCount = adjustmentCountMap.GetValueOrDefault(orderKey, 0);
                invoice.OrderAdjustedTotalAmount = invoice.OrderTotalAmount.HasValue
                    ? GetAdjustedTotal(invoice.OrderTotalAmount.Value, adjustmentTotal)
                    : null;

                var orderAllocations = allocationMap.GetValueOrDefault(orderKey, []);
                var creditApplied = orderAllocations
                    .Where(a => a.SourceClientAccountTransactionId.HasValue)
                    .Sum(a => a.Amount);
                var paymentReceived = orderAllocations
                    .Where(a => a.SourcePaymentInvoiceId.HasValue)
                    .Sum(a => a.Amount);
                var authoritativeSettlement = (invoice.OrderAmountPaid ?? 0m) + (invoice.OrderAppliedCreditAmount ?? 0m);
                var allocationCoverageMatches = AmountsEqualAtTwoDecimals(
                    creditApplied + paymentReceived,
                    authoritativeSettlement);
                var latestExplicitPaymentMethod = orderAllocations
                    .Where(a => a.SourcePaymentInvoiceId.HasValue)
                    .OrderByDescending(a => a.EffectiveDate)
                    .ThenByDescending(a => a.CreatedUtc)
                    .ThenByDescending(a => a.Id)
                    .Select(a => a.PaymentMethod)
                    .FirstOrDefault();

                invoice.ExplicitPaymentAllocationCount = orderAllocations.Count(a => a.SourcePaymentInvoiceId.HasValue);
                invoice.PresentationPaymentMethod = latestExplicitPaymentMethod;
                if (allocationCoverageMatches)
                {
                    invoice.PresentationCreditApplied = creditApplied;
                    invoice.PresentationPaymentReceived = paymentReceived;
                }
                else
                {
                    invoice.PresentationCreditApplied = invoice.OrderAppliedCreditAmount ?? 0m;
                    invoice.PresentationPaymentReceived = invoice.OrderAmountPaid ?? 0m;
                }

                if (invoice.PresentationPaymentReceived <= 0m)
                {
                    invoice.PresentationPaymentMethod = null;
                }
            }

            var consolidatedInvoices = invoices.Where(i => i.IsConsolidated).ToList();
            if (consolidatedInvoices.Count > 0)
            {
                var consolidatedInvoiceIds = consolidatedInvoices.Select(i => i.Id).ToArray();
                var consolidatedAllocations = await FinancialWrite.ConsolidatedAllocations(_context, tenantId, consolidatedInvoiceIds)
                    .Select(row => new
                    {
                        TargetInvoiceId = row.InvoiceId,
                        row.Allocation.Id,
                        row.Allocation.Amount,
                        row.Allocation.SourceClientAccountTransactionId,
                        row.Allocation.SourcePaymentInvoiceId,
                        PaymentMethod = row.Allocation.SourcePaymentInvoice != null ? (PaymentMethod?)row.Allocation.SourcePaymentInvoice.PaymentMethod : null,
                        row.Allocation.EffectiveDate,
                        row.Allocation.CreatedUtc
                    })
                    .ToListAsync();
                var consolidatedAllocationMap = consolidatedAllocations
                    .GroupBy(a => a.TargetInvoiceId)
                    .ToDictionary(group => group.Key, group => group.ToList());

                foreach (var invoice in consolidatedInvoices)
                {
                    var invoiceAllocations = consolidatedAllocationMap.GetValueOrDefault(invoice.Id, []);
                    invoice.PresentationCreditApplied = invoiceAllocations
                        .Where(a => a.SourceClientAccountTransactionId.HasValue)
                        .Sum(a => a.Amount);
                    invoice.PresentationPaymentReceived = invoiceAllocations
                        .Where(a => a.SourcePaymentInvoiceId.HasValue)
                        .Sum(a => a.Amount);
                    invoice.ExplicitPaymentAllocationCount = invoiceAllocations.Count(a => a.SourcePaymentInvoiceId.HasValue);
                    invoice.PresentationPaymentMethod = invoice.PresentationPaymentReceived > 0m
                        ? invoiceAllocations
                            .Where(a => a.SourcePaymentInvoiceId.HasValue)
                            .OrderByDescending(a => a.EffectiveDate)
                            .ThenByDescending(a => a.CreatedUtc)
                            .ThenByDescending(a => a.Id)
                            .Select(a => a.PaymentMethod)
                            .FirstOrDefault()
                        : null;
                    invoice.OrderTotalAmount = invoice.Amount;
                    invoice.OrderAdjustedTotalAmount = invoice.Amount;
                    invoice.OrderSettledAmount = invoice.PresentationPaymentReceived + invoice.PresentationCreditApplied;
                    invoice.Status = ResolveInvoiceStatus(invoice.Amount, invoice.OrderSettledAmount.Value);
                    invoice.OrderInvoiceStatus = invoice.Status;
                }
            }

            return invoices;
        }

        public async Task<AdminInvoiceCreateResultDto> CreateInvoiceAsync(int tenantId, AdminCreateInvoiceRequest request, string? userId)
        {
            FinancialWrite.ValidateManualMethod(request.PaymentMethod);
            FinancialWrite.ValidateAmount(request.Amount, "Payment amount");
            await using var tx = await FinancialWrite.BeginAsync(_context);
            await FinancialWrite.LockOrderClientAsync(_context, tenantId, request.OrderId);
            await FinancialWrite.EnsureNoApprovedCancellationAsync(_context, tenantId, request.OrderId);

            var order = await _context.Orders
                .Include(o => o.Client)
                .FirstOrDefaultAsync(o => o.Id == request.OrderId && o.TenantId == tenantId);
            if (order == null || order.Client?.TenantId != tenantId || order.Status == OrderStatus.Cancelled)
            {
                throw new InvalidOperationException("Payable order not found.");
            }

            var adjustedTotal = await GetAdjustedOrderTotalAsync(tenantId, order);
            var remaining = adjustedTotal - (order.AmountPaid + order.AppliedCreditAmount);
            if (request.Amount > remaining)
            {
                throw new InvalidOperationException($"Amount exceeds remaining balance ({remaining})");
            }

            Invoice invoice;
            try
            {
                var targetInvoice = await GetRootInvoiceAsync(tenantId, order);
                invoice = await AddOrderPaymentAsync(tenantId, order, adjustedTotal, request, userId);
                invoice.IssuedPartiesJson = targetInvoice.IssuedPartiesJson;
                await _context.SaveChangesAsync();
                AddPaymentInvoiceAllocation(tenantId, order, targetInvoice, invoice, request.Amount, invoice.InvoiceDate);
                await _context.SaveChangesAsync();
                if (targetInvoice.IsConsolidated)
                {
                    await UpdateConsolidatedInvoiceStatusesAsync(tenantId, order.ClientId);
                    await _context.SaveChangesAsync();
                }
                if (tx != null) await tx.CommitAsync();
            }
            catch
            {
                if (tx != null) await tx.RollbackAsync();
                throw;
            }

            return new AdminInvoiceCreateResultDto
            {
                Id = invoice.Id,
                InvoiceNumber = invoice.InvoiceNumber,
                OrderId = invoice.OrderId!.Value,
                Amount = invoice.Amount,
                PaymentMethod = invoice.PaymentMethod,
                Status = invoice.Status,
                ReferenceNumber = invoice.ReferenceNumber,
                Notes = invoice.Notes,
                CreatedAt = invoice.CreatedAt,
                InvoiceDate = invoice.InvoiceDate
            };
        }

        public async Task<ConsolidatedInvoiceDto> PreviewConsolidatedInvoiceAsync(
            int tenantId,
            int clientId,
            DateTime fromDate,
            DateTime toDate)
        {
            var client = await GetConsolidatedBillingClientAsync(tenantId, clientId);
            var orders = await GetEligibleConsolidatedOrdersAsync(tenantId, clientId, fromDate, toDate);
            return BuildConsolidatedInvoiceDto(client, orders, fromDate.Date, toDate.Date);
        }

        public async Task<ConsolidatedInvoiceDto> CreateConsolidatedInvoiceAsync(
            int tenantId,
            int clientId,
            ConsolidatedInvoiceRequest request,
            string? userId)
        {
            ValidateBillingPeriod(request.FromDate, request.ToDate);

            await using var tx = await FinancialWrite.BeginAsync(_context);
            await FinancialWrite.LockClientAsync(_context, tenantId, clientId);
            try
            {
                var client = await GetConsolidatedBillingClientAsync(tenantId, clientId);
                var orders = await GetEligibleConsolidatedOrdersAsync(tenantId, clientId, request.FromDate, request.ToDate);
                if (orders.Count == 0)
                {
                    throw new InvalidOperationException("No eligible unbilled orders were found for the billing period.");
                }

                var result = BuildConsolidatedInvoiceDto(client, orders, request.FromDate.Date, request.ToDate.Date);
                var now = DateTime.UtcNow;
                var invoice = new Invoice
                {
                    OrderId = null,
                    ClientId = client.Id,
                    IsConsolidated = true,
                    IsBillingDocument = true,
                    BillingPeriodStart = request.FromDate.Date,
                    BillingPeriodEnd = request.ToDate.Date,
                    DueDate = client.PaymentTermsDays.HasValue ? request.ToDate.Date.AddDays(client.PaymentTermsDays.Value) : null,
                    InvoiceNumber = await FinancialWrite.NextInvoiceNumberAsync(_context),
                    Amount = result.TotalAmount,
                    PaymentMethod = PaymentMethod.Cash,
                    Status = result.Status,
                    InvoiceDate = request.ToDate.Date,
                    CreatedAt = now,
                    CreatedUtc = now,
                    BuyerBusinessName = SnapshotBuyerBusinessName(client),
                    BuyerGstin = SnapshotBuyerGstin(client),
                    SellerProfileId = await GetDefaultSellerProfileIdAsync(tenantId, userId),
                    TenantId = tenantId
                };
                _context.Invoices.Add(invoice);
                await _context.SaveChangesAsync();

                _context.ConsolidatedInvoiceOrders.AddRange(orders.Select(order => new ConsolidatedInvoiceOrder
                {
                    TenantId = tenantId,
                    InvoiceId = invoice.Id,
                    OrderId = order.Id
                }));
                var orderIds = orders.Select(order => order.Id).ToList();
                var razorpayAllocations = await _context.InvoicePaymentAllocations
                    .Where(a => a.TenantId == tenantId && a.ClientId == client.Id
                        && a.TargetInvoice != null && a.TargetInvoice.TenantId == tenantId
                        && a.TargetInvoice.OrderId.HasValue && orderIds.Contains(a.TargetInvoice.OrderId.Value)
                        && a.SourcePaymentInvoice != null && a.SourcePaymentInvoice.TenantId == tenantId
                        && a.SourcePaymentInvoice.OrderId == a.TargetInvoice.OrderId
                        && a.SourcePaymentInvoice.PaymentMethod == PaymentMethod.Razorpay)
                    .ToListAsync();
                // Carry forward the same settlement link rather than allocating the payment twice.
                foreach (var allocation in razorpayAllocations)
                {
                    allocation.TargetInvoiceId = invoice.Id;
                }
                await _context.SaveChangesAsync();
                if (tx != null) await tx.CommitAsync();

                result.InvoiceId = invoice.Id;
                result.InvoiceNumber = invoice.InvoiceNumber;
                result.DueDate = invoice.DueDate;
                return result;
            }
            catch
            {
                if (tx != null) await tx.RollbackAsync();
                throw;
            }
        }

        private async Task<Client> GetConsolidatedBillingClientAsync(int tenantId, int clientId)
        {
            var client = await _context.Clients
                .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Id == clientId)
                ?? throw new InvalidOperationException("Client not found.");
            if (client.BillingMode != ClientBillingMode.Consolidated)
            {
                throw new InvalidOperationException("Client is not configured for consolidated billing.");
            }
            return client;
        }

        private async Task<List<Order>> GetEligibleConsolidatedOrdersAsync(
            int tenantId,
            int clientId,
            DateTime fromDate,
            DateTime toDate)
        {
            ValidateBillingPeriod(fromDate, toDate);
            var start = fromDate.Date;
            var end = toDate.Date;
            return await _context.Orders
                .Include(o => o.Items)
                .Where(o => o.TenantId == tenantId
                    && o.ClientId == clientId
                    && o.Status != OrderStatus.Cancelled
                    && o.OrderDate >= start
                    && o.OrderDate <= end
                    && !_context.Invoices.Any(invoice => invoice.TenantId == tenantId
                        && invoice.OrderId == o.Id
                        && invoice.IsBillingDocument)
                    && !_context.ConsolidatedInvoiceOrders.Any(link =>
                        link.TenantId == tenantId && link.OrderId == o.Id))
                .OrderBy(o => o.OrderDate)
                .ThenBy(o => o.CreatedAt)
                .ThenBy(o => o.Id)
                .ToListAsync();
        }

        private static void ValidateBillingPeriod(DateTime fromDate, DateTime toDate)
        {
            if (fromDate == default || toDate == default || fromDate.Date > toDate.Date)
            {
                throw new InvalidOperationException("A valid billing period is required.");
            }
        }

        private static ConsolidatedInvoiceDto BuildConsolidatedInvoiceDto(
            Client client,
            IReadOnlyList<Order> orders,
            DateTime fromDate,
            DateTime toDate)
        {
            var lines = orders.SelectMany(order => order.Items.Select(item => new ConsolidatedInvoiceLineDto
            {
                OrderId = order.Id,
                OrderNumber = order.OrderNumber,
                OrderDate = order.OrderDate,
                ProductName = item.ProductName,
                Unit = item.Unit,
                Quantity = item.Quantity,
                UnitPrice = item.UnitPrice,
                HsnCode = item.HsnCode,
                GstRate = item.GstRate,
                TaxableAmount = item.TaxableAmount,
                CgstAmount = item.CgstAmount,
                SgstAmount = item.SgstAmount,
                IgstAmount = item.IgstAmount,
                LineTotal = item.LineTotal
            }).Concat((DeliveryPinSettings.FromOrder(order)?.TaxLines ?? []).Select(line => new ConsolidatedInvoiceLineDto
            {
                OrderId = order.Id, OrderNumber = order.OrderNumber, OrderDate = order.OrderDate,
                ProductName = "Delivery", Unit = Unit.Other, Quantity = 1m, UnitPrice = line.Amount,
                HsnCode = line.SacCode, GstRate = line.GstRate, TaxableAmount = line.TaxableAmount,
                CgstAmount = line.CgstAmount, SgstAmount = line.SgstAmount, IgstAmount = line.IgstAmount,
                LineTotal = line.Amount
            }))).ToList();
            var total = lines.Sum(line => line.LineTotal);
            var settled = Math.Min(orders.Sum(order => order.AmountPaid + order.AppliedCreditAmount), total);
            return new ConsolidatedInvoiceDto
            {
                ClientId = client.Id,
                ClientName = client.Name,
                FromDate = fromDate,
                ToDate = toDate,
                DueDate = client.PaymentTermsDays.HasValue ? toDate.AddDays(client.PaymentTermsDays.Value) : null,
                TaxableAmount = lines.Sum(line => line.TaxableAmount),
                CgstAmount = lines.Sum(line => line.CgstAmount),
                SgstAmount = lines.Sum(line => line.SgstAmount),
                IgstAmount = lines.Sum(line => line.IgstAmount),
                TotalAmount = total,
                SettledAmount = settled,
                BalanceDue = Math.Max(total - settled, 0m),
                Status = ResolveInvoiceStatus(total, settled),
                Lines = lines
            };
        }

        private static string? SnapshotBuyerBusinessName(Client? client)
        {
            return string.IsNullOrWhiteSpace(client?.CompanyName) ? null : client.CompanyName.Trim();
        }

        private static string? SnapshotBuyerGstin(Client? client)
        {
            return string.IsNullOrWhiteSpace(client?.Gstin) ? null : client.Gstin.Trim();
        }

        public async Task<IReadOnlyList<OrderAdjustmentDto>> GetOrderAdjustmentsAsync(int tenantId, int orderId)
        {
            return await _context.OrderAdjustments
                .AsNoTracking()
                .Where(a => a.TenantId == tenantId && a.OrderId == orderId)
                .Include(a => a.Invoice)
                .OrderByDescending(a => a.CreatedUtc)
                .Select(a => new OrderAdjustmentDto
                {
                    Id = a.Id,
                    OrderId = a.OrderId,
                    InvoiceId = a.InvoiceId,
                    InvoiceNumber = a.Invoice != null ? a.Invoice.InvoiceNumber : null,
                    TenantId = a.TenantId,
                    Type = a.Type,
                    Amount = a.Amount,
                    Reason = a.Reason,
                    Note = a.Note,
                    CreatedUtc = a.CreatedUtc
                })
                .ToListAsync();
        }

        public async Task<OrderAdjustmentDto> CreateOrderAdjustmentAsync(int tenantId, int orderId, AdminCreateOrderAdjustmentRequest request)
        {
            FinancialWrite.ValidateAmount(request.Amount, "Adjustment amount");
            await using var tx = await FinancialWrite.BeginAsync(_context);
            await FinancialWrite.LockOrderClientAsync(_context, tenantId, orderId);
            var order = await _context.Orders
                .Include(o => o.Client)
                .FirstOrDefaultAsync(o => o.Id == orderId && o.TenantId == tenantId);
            if (order == null || order.Client?.TenantId != tenantId)
            {
                throw new InvalidOperationException("Order not found");
            }

            if (order.Status != OrderStatus.Delivered)
            {
                throw new InvalidOperationException("Discount adjustments are only allowed for delivered orders.");
            }

            if (!Enum.IsDefined(typeof(OrderAdjustmentType), request.Type))
            {
                throw new InvalidOperationException("Invalid adjustment type.");
            }

            if (string.IsNullOrWhiteSpace(request.Reason))
            {
                throw new InvalidOperationException("Reason is required.");
            }

            var currentAdjustmentTotal = await GetOrderAdjustmentTotalAsync(tenantId, orderId);
            var currentAdjustedTotal = GetAdjustedTotal(order.TotalAmount, currentAdjustmentTotal);
            if (request.Amount > currentAdjustedTotal)
            {
                throw new InvalidOperationException($"Adjustment amount cannot exceed current adjusted total of {currentAdjustedTotal:0.00}.");
            }

            if (await _context.RazorpayRefunds.AnyAsync(r => r.Checkout.TenantId == tenantId
                    && r.Checkout.OrderId == orderId && r.Status != RazorpayRefundStatus.Failed)
                || await _context.RazorpayRefundIntents.AnyAsync(r => r.TenantId == tenantId && r.OrderId == orderId
                    && r.State <= RefundIntentState.Review))
                throw new BusinessConflictException("Reconcile the Razorpay refund before recording a commercial adjustment or customer credit.");

            var rootInvoice = await _context.Invoices
                .Where(i => i.TenantId == tenantId && i.OrderId == orderId)
                .OrderBy(i => i.CreatedAt)
                .ThenBy(i => i.Id)
                .FirstOrDefaultAsync();

            var adjustment = new OrderAdjustment
            {
                OrderId = orderId,
                InvoiceId = rootInvoice?.Id,
                TenantId = tenantId,
                Type = request.Type,
                Amount = request.Amount,
                Reason = request.Reason.Trim(),
                Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
                CreatedUtc = DateTime.UtcNow
            };

            try
            {
                _context.OrderAdjustments.Add(adjustment);
                await _context.SaveChangesAsync();

                var adjustmentTotal = currentAdjustmentTotal + request.Amount;
                var adjustedTotal = GetAdjustedTotal(order.TotalAmount, adjustmentTotal);
                var settledAmount = order.AmountPaid + order.AppliedCreditAmount;
                order.InvoiceStatus = ResolveInvoiceStatus(adjustedTotal, settledAmount);
                order.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();

                var existingOverpaymentCredits = await _context.ClientAccountTransactions
                    .Where(t => t.TenantId == tenantId && t.ClientId == order.ClientId && t.ReferenceType == "OrderAdjustmentOverpayment" && t.ReferenceId == order.Id.ToString())
                    .SumAsync(t => (decimal?)t.Amount) ?? 0m;

                var overpayment = Math.Max(settledAmount - adjustedTotal, 0m);
                var creditToGenerate = overpayment - existingOverpaymentCredits;
                if (creditToGenerate > 0m)
                {
                    await _clientAccountService.RecordAdjustmentCreditAsync(
                        tenantId,
                        order.ClientId,
                        creditToGenerate,
                        "OrderAdjustmentOverpayment",
                        order.Id.ToString(),
                        order.OrderNumber,
                        $"Overpayment moved to client credit after order discount adjustment. {adjustment.Reason}",
                        DateTime.UtcNow.Date);
                }

                if (tx != null) await tx.CommitAsync();
            }
            catch
            {
                if (tx != null) await tx.RollbackAsync();
                throw;
            }

            return new OrderAdjustmentDto
            {
                Id = adjustment.Id,
                OrderId = adjustment.OrderId,
                InvoiceId = adjustment.InvoiceId,
                InvoiceNumber = rootInvoice?.InvoiceNumber,
                TenantId = adjustment.TenantId,
                Type = adjustment.Type,
                Amount = adjustment.Amount,
                Reason = adjustment.Reason,
                Note = adjustment.Note,
                CreatedUtc = adjustment.CreatedUtc
            };
        }

        public async Task<IReadOnlyList<AdminMonthlyRevenueDto>> GetMonthlyRevenueAsync(int tenantId, int year)
        {
            var from = new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var before = from.AddYears(1);
            var monthly = await OrderCollectionEvents(tenantId)
                .Where(e => e.Timestamp >= from && e.Timestamp < before)
                .GroupBy(e => e.Timestamp.Month)
                .Select(g => new { Month = g.Key, Total = g.Sum(e => e.Amount) })
                .ToListAsync();

            return Enumerable.Range(1, 12)
                .Select(m => new AdminMonthlyRevenueDto
                {
                    Month = m,
                    Total = monthly.FirstOrDefault(x => x.Month == m)?.Total ?? 0m
                })
                .ToList();
        }

        public async Task<AdminTotalRevenueDto> GetTotalForRangeAsync(int tenantId, DateTime startDate, DateTime endDate)
        {
            if (endDate < startDate)
            {
                throw new InvalidOperationException("endDate must be after startDate");
            }

            var from = AsUtc(startDate);
            var through = AsUtc(endDate);
            var total = await OrderCollectionEvents(tenantId)
                .Where(e => e.Timestamp >= from && e.Timestamp <= through).SumAsync(e => e.Amount);

            return new AdminTotalRevenueDto { Total = total };
        }

        private static DateTime AsUtc(DateTime date) => date.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(date, DateTimeKind.Utc)
            : date.ToUniversalTime();

        // Count source receipts once, including when their allocations also appear on a consolidated invoice.
        private IQueryable<CollectionEvent> OrderCollectionEvents(int tenantId)
        {
            var receipts = _context.Invoices.Where(i => i.TenantId == tenantId && i.Status == InvoiceStatus.Paid
                && i.Order != null && i.Order.TenantId == tenantId && _context.InvoicePaymentAllocations.Any(a =>
                    a.TenantId == tenantId && a.SourcePaymentInvoiceId == i.Id && a.TargetInvoice!.TenantId == tenantId));
            var received = receipts.Select(i => new { Timestamp = i.CreatedUtc, i.Amount });
            var refunded = _context.RazorpayRefunds.Where(r => r.Checkout.TenantId == tenantId
                && r.Status == RazorpayRefundStatus.Processed && receipts.Any(i => i.Id == r.PaymentInvoiceId
                    && i.OrderId == r.Checkout.OrderId && i.ReferenceNumber == r.PaymentId))
                .Select(r => new { Timestamp = r.ObservedUtc, Amount = -r.AmountPaise / 100m });
            var manual = _context.ManualRefunds.Where(r => r.TenantId == tenantId &&
                    receipts.Any(i => i.Id == r.PaymentInvoiceId && i.OrderId == r.OrderId))
                .Select(r => new { Timestamp = r.ConfirmedUtc, Amount = -r.Amount });
            return received.Concat(refunded).Concat(manual).Select(e => new CollectionEvent { Timestamp = e.Timestamp, Amount = e.Amount });
        }

        private sealed class CollectionEvent
        {
            public DateTime Timestamp { get; init; }
            public decimal Amount { get; init; }
        }

        public async Task<IReadOnlyList<ClientCreditBalanceDto>> GetClientCreditBalancesAsync(int tenantId)
        {
            return await _clientAccountService.GetClientBalancesAsync(tenantId);
        }

        public async Task<ClientCreditBalanceDto> GetClientCreditBalanceAsync(int tenantId, int clientId)
        {
            return await _clientAccountService.GetClientBalanceAsync(tenantId, clientId);
        }

        public async Task<IReadOnlyList<ClientAccountTransactionDto>> GetClientCreditLedgerAsync(int tenantId, int clientId)
        {
            return await _clientAccountService.GetClientLedgerAsync(tenantId, clientId);
        }

        public async Task<ClientLedgerDto?> GetClientLedgerAsync(int tenantId, int clientId, DateTime? fromDate, DateTime? toDate)
        {
            var client = await _context.Clients
                .AsNoTracking()
                .Where(c => c.TenantId == tenantId && c.Id == clientId)
                .Select(c => new { c.Id, c.Name })
                .FirstOrDefaultAsync();
            if (client == null)
            {
                return null;
            }

            var orders = await _context.Orders
                .AsNoTracking()
                .Where(o => o.TenantId == tenantId && o.ClientId == clientId && o.Status != OrderStatus.Cancelled)
                .Select(o => new
                {
                    o.Id,
                    o.OrderNumber,
                    o.OrderDate,
                    o.CreatedAt,
                    o.TotalAmount,
                    o.AmountPaid,
                    o.AppliedCreditAmount
                })
                .ToListAsync();
            var orderIds = orders.Select(o => o.Id).ToList();
            var invoices = await _context.Invoices
                .AsNoTracking()
                .Where(i => i.TenantId == tenantId && i.OrderId.HasValue && orderIds.Contains(i.OrderId.Value))
                .Select(i => new
                {
                    i.Id,
                    OrderId = i.OrderId!.Value,
                    i.InvoiceNumber,
                    i.InvoiceDate,
                    i.CreatedAt,
                    i.CreatedUtc,
                    i.Status
                })
                .ToListAsync();
            var rootInvoiceByOrder = invoices
                .GroupBy(i => i.OrderId)
                .ToDictionary(g => g.Key, g => g.OrderBy(i => i.Id).First());
            var latestPaymentByOrder = invoices
                .Where(i => i.Status == InvoiceStatus.Paid)
                .GroupBy(i => i.OrderId)
                .ToDictionary(g => g.Key, g => g
                    .OrderByDescending(i => i.InvoiceDate)
                    .ThenByDescending(i => i.CreatedUtc)
                    .ThenByDescending(i => i.Id)
                    .First());

            var adjustments = await _context.OrderAdjustments
                .AsNoTracking()
                .Where(a => a.TenantId == tenantId && orderIds.Contains(a.OrderId))
                .Select(a => new
                {
                    a.Id,
                    a.OrderId,
                    a.Amount,
                    a.Reason,
                    a.CreatedUtc,
                    InvoiceNumber = a.Invoice != null ? a.Invoice.InvoiceNumber : null
                })
                .ToListAsync();
            var transactions = await _context.ClientAccountTransactions
                .AsNoTracking()
                .Where(t => t.TenantId == tenantId && t.ClientId == clientId)
                .ToListAsync();
            var allocations = await _context.InvoicePaymentAllocations
                .AsNoTracking()
                .Where(a => a.TenantId == tenantId
                    && a.ClientId == clientId
                    && a.TargetInvoice != null
                    && ((a.TargetInvoice.OrderId.HasValue && orderIds.Contains(a.TargetInvoice.OrderId.Value))
                        || (a.TargetInvoice.IsConsolidated && a.SourcePaymentInvoice != null
                            && a.SourcePaymentInvoice.PaymentMethod == PaymentMethod.Razorpay
                            && a.SourcePaymentInvoice.OrderId.HasValue
                            && orderIds.Contains(a.SourcePaymentInvoice.OrderId.Value))))
                .Select(a => new
                {
                    a.Id,
                    OrderId = (a.TargetInvoice!.OrderId ?? a.SourcePaymentInvoice!.OrderId)!.Value,
                    TargetInvoiceNumber = a.TargetInvoice.InvoiceNumber,
                    a.Amount,
                    a.EffectiveDate,
                    a.CreatedUtc,
                    a.SourceClientAccountTransactionId,
                    SourceTransactionReference = a.SourceClientAccountTransaction != null
                        ? a.SourceClientAccountTransaction.ReferenceNumber ?? a.SourceClientAccountTransaction.ReferenceId
                        : null,
                    a.SourcePaymentInvoiceId,
                    SourcePaymentInvoiceNumber = a.SourcePaymentInvoice != null ? a.SourcePaymentInvoice.InvoiceNumber : null
                })
                .ToListAsync();
            var allocationsByOrder = allocations.GroupBy(a => a.OrderId).ToDictionary(g => g.Key, g => g.ToList());

            var events = new List<ClientLedgerEvent>();
            foreach (var order in orders)
            {
                var rootReference = rootInvoiceByOrder.TryGetValue(order.Id, out var rootInvoice)
                    ? rootInvoice.InvoiceNumber
                    : order.OrderNumber;
                events.Add(new ClientLedgerEvent(
                    order.OrderDate.Date,
                    "Invoice",
                    rootReference,
                    $"Order {order.OrderNumber}",
                    order.TotalAmount,
                    0m,
                    order.CreatedAt,
                    10,
                    order.Id));

                foreach (var adjustment in adjustments.Where(a => a.OrderId == order.Id))
                {
                    events.Add(new ClientLedgerEvent(
                        adjustment.CreatedUtc.Date,
                        "Adjustment",
                        adjustment.InvoiceNumber ?? rootReference,
                        adjustment.Reason,
                        0m,
                        adjustment.Amount,
                        adjustment.CreatedUtc,
                        20,
                        adjustment.Id));
                }

                var orderAllocations = allocationsByOrder.GetValueOrDefault(order.Id, []);
                var allocatedTotal = orderAllocations.Sum(a => a.Amount);
                var authoritativeSettlement = order.AmountPaid + order.AppliedCreditAmount;
                if (AmountsEqualAtTwoDecimals(allocatedTotal, authoritativeSettlement))
                {
                    foreach (var allocation in orderAllocations)
                    {
                        var isCreditApplied = allocation.SourceClientAccountTransactionId.HasValue;
                        events.Add(new ClientLedgerEvent(
                            allocation.EffectiveDate.Date,
                            isCreditApplied ? "Credit Applied" : "Payment Received",
                            isCreditApplied
                                ? allocation.SourceTransactionReference ?? allocation.TargetInvoiceNumber
                                : allocation.SourcePaymentInvoiceNumber ?? allocation.TargetInvoiceNumber,
                            isCreditApplied ? "Client credit applied to invoice" : "Payment received for invoice",
                            0m,
                            allocation.Amount,
                            allocation.CreatedUtc,
                            40,
                            allocation.Id));
                    }
                }
                else
                {
                    if (order.AppliedCreditAmount > 0m)
                    {
                        events.Add(new ClientLedgerEvent(
                            order.OrderDate.Date,
                            "Credit Applied",
                            rootReference,
                            "Legacy applied credit",
                            0m,
                            order.AppliedCreditAmount,
                            order.CreatedAt,
                            40,
                            order.Id));
                    }

                    if (order.AmountPaid > 0m)
                    {
                        var paymentDate = latestPaymentByOrder.TryGetValue(order.Id, out var payment)
                            ? payment.InvoiceDate.Date
                            : order.OrderDate.Date;
                        var paymentCreated = latestPaymentByOrder.TryGetValue(order.Id, out payment)
                            ? payment.CreatedUtc
                            : order.CreatedAt;
                        events.Add(new ClientLedgerEvent(
                            paymentDate,
                            "Payment Received",
                            payment?.InvoiceNumber ?? rootReference,
                            "Legacy payment received",
                            0m,
                            order.AmountPaid,
                            paymentCreated,
                            40,
                            order.Id));
                    }
                }
            }

            foreach (var transaction in transactions)
            {
                if (transaction.ReferenceType == "OrderAdjustmentOverpayment")
                {
                    continue;
                }

                var isDebit = transaction.Type is ClientAccountTransactionType.CreditApplied or ClientAccountTransactionType.Refund;
                events.Add(new ClientLedgerEvent(
                    transaction.EffectiveDate.Date,
                    GetClientAccountEntryType(transaction.Type),
                    transaction.ReferenceNumber ?? transaction.ReferenceId,
                    transaction.Note ?? GetClientAccountEntryDescription(transaction.Type),
                    isDebit ? transaction.Amount : 0m,
                    isDebit ? 0m : transaction.Amount,
                    transaction.CreatedUtc,
                    30,
                    transaction.Id));
            }

            // Source refunds are cash reversals, so they must not change outstanding debt or spendable credit.
            var refunds = await _context.RazorpayRefunds.AsNoTracking()
                .Where(r => r.Checkout.TenantId == tenantId && r.Checkout.ClientId == clientId
                    && r.Status == RazorpayRefundStatus.Processed)
                .Select(r => new { r.Id, r.AmountPaise, r.ObservedUtc })
                .ToListAsync();
            foreach (var refund in refunds.OrderBy(r => r.Id, StringComparer.Ordinal))
            {
                var amount = refund.AmountPaise / 100m;
                events.Add(new ClientLedgerEvent(refund.ObservedUtc.Date, "Razorpay Refund", refund.Id,
                    $"Refunded via Razorpay (INR {amount:0.00})", 0m, 0m, refund.ObservedUtc, 50, 0));
            }

            var manualRefunds = await _context.ManualRefunds.AsNoTracking().Where(r => r.TenantId == tenantId &&
                _context.Orders.Any(o => o.Id == r.OrderId && o.TenantId == tenantId && o.ClientId == clientId)).ToListAsync();
            foreach (var refund in manualRefunds)
                events.Add(new ClientLedgerEvent(refund.RefundDate.ToDateTime(TimeOnly.MinValue), "Manual Refund", refund.Reference,
                    $"Order {refund.OrderId}, receipt {refund.PaymentInvoiceId}, {refund.Method} (INR {refund.Amount:0.00})",
                    0m, 0m, refund.ConfirmedUtc, 50, 0));

            var runningBalance = 0m;
            var allEntries = events
                .OrderBy(e => e.Date)
                .ThenBy(e => e.CreatedUtc)
                .ThenBy(e => e.Precedence)
                .ThenBy(e => e.SourceId)
                .Select(e =>
                {
                    runningBalance += e.Debit - e.Credit;
                    return new ClientLedgerEntryDto
                    {
                        Date = e.Date,
                        Type = e.Type,
                        Reference = e.Reference,
                        Description = e.Description,
                        Debit = e.Debit,
                        Credit = e.Credit,
                        Balance = runningBalance
                    };
                })
                .ToList();

            var filteredEntries = allEntries
                .Where(e => !fromDate.HasValue || e.Date.Date >= fromDate.Value.Date)
                .Where(e => !toDate.HasValue || e.Date.Date <= toDate.Value.Date)
                .ToList();
            var currentBalance = await _clientAccountService.GetClientBalanceAsync(tenantId, clientId);
            return new ClientLedgerDto
            {
                ClientId = client.Id,
                ClientName = client.Name,
                Outstanding = currentBalance.OutstandingAmount,
                AvailableCredit = currentBalance.AvailableCredit,
                NetBalance = currentBalance.OutstandingAmount - currentBalance.AvailableCredit,
                Entries = filteredEntries
            };
        }

        public async Task<ClientAccountTransactionDto> RecordAdvancePaymentAsync(int tenantId, int clientId, AdminCreateAdvancePaymentRequest request)
        {
            await using var tx = await FinancialWrite.BeginAsync(_context);
            await FinancialWrite.LockClientAsync(_context, tenantId, clientId);
            foreach (var tracked in _context.Orders.Local.Where(o => o.TenantId == tenantId && o.ClientId == clientId).ToArray())
                await _context.Entry(tracked).ReloadAsync();
            try
            {
                var advance = await _clientAccountService.RecordAdvancePaymentAsync(tenantId, clientId, request);
                if (advance.TenantId != tenantId || advance.ClientId != clientId || advance.Type != ClientAccountTransactionType.AdvanceReceived)
                {
                    throw new InvalidOperationException("Advance payment source does not match the requested tenant and client.");
                }

                var orders = await _context.Orders
                    .Include(o => o.Client)
                    .Where(o => o.TenantId == tenantId
                        && o.ClientId == clientId
                        && o.Status != OrderStatus.Cancelled && !_context.OrderCancellations.Any(c =>
                            c.TenantId == tenantId && c.OrderId == o.Id && c.State == CancellationState.Approved))
                    .OrderBy(o => o.OrderDate)
                    .ThenBy(o => o.CreatedAt)
                    .ThenBy(o => o.Id)
                    .ToListAsync();

                var remainingAdvance = request.Amount;
                foreach (var order in orders)
                {
                    var adjustedTotal = await GetAdjustedOrderTotalAsync(tenantId, order);
                    var outstanding = Math.Max(adjustedTotal - order.AmountPaid - order.AppliedCreditAmount, 0m);
                    var allocated = Math.Min(remainingAdvance, outstanding);
                    if (allocated <= 0m)
                    {
                        continue;
                    }

                    var targetInvoice = await GetRootInvoiceAsync(tenantId, order);
                    await AddOrderPaymentAsync(tenantId, order, adjustedTotal, new AdminCreateInvoiceRequest
                    {
                        OrderId = order.Id,
                        Amount = allocated,
                        PaymentMethod = request.PaymentMethod,
                        ReferenceNumber = request.ReferenceNumber,
                        Notes = request.Note
                    }, userId: null, invoiceDate: advance.EffectiveDate);

                    await _clientAccountService.ApplyCreditAsync(
                        tenantId,
                        clientId,
                        allocated,
                        "AdvanceSettlement",
                        order.Id.ToString(),
                        request.Note,
                        advance.EffectiveDate);

                    AddAccountTransactionAllocation(
                        tenantId,
                        order,
                        targetInvoice,
                        advance.Id,
                        allocated,
                        advance.EffectiveDate);

                    remainingAdvance -= allocated;
                    if (remainingAdvance <= 0m)
                    {
                        break;
                    }
                }

                await _context.SaveChangesAsync();
                await UpdateConsolidatedInvoiceStatusesAsync(tenantId, clientId);
                await _context.SaveChangesAsync();
                if (tx != null) await tx.CommitAsync();
                return advance;
            }
            catch
            {
                if (tx != null) await tx.RollbackAsync();
                throw;
            }
        }

        private async Task UpdateConsolidatedInvoiceStatusesAsync(int tenantId, int clientId)
        {
            var invoices = await _context.Invoices
                .Where(invoice => invoice.TenantId == tenantId
                    && invoice.ClientId == clientId
                    && invoice.IsConsolidated)
                .ToListAsync();
            if (invoices.Count == 0)
            {
                return;
            }

            var invoiceIds = invoices.Select(invoice => invoice.Id).ToArray();
            var settlements = await FinancialWrite.ConsolidatedAllocations(_context, tenantId, invoiceIds)
                .Select(row => new { row.InvoiceId, row.Allocation.Amount })
                .ToListAsync();
            foreach (var invoice in invoices)
            {
                invoice.Status = ResolveInvoiceStatus(
                    invoice.Amount,
                    settlements.Where(value => value.InvoiceId == invoice.Id).Sum(value => value.Amount));
                invoice.UpdatedAt = DateTime.UtcNow;
            }
        }

        private async Task<Invoice> AddOrderPaymentAsync(
            int tenantId,
            Order order,
            decimal adjustedTotal,
            AdminCreateInvoiceRequest request,
            string? userId,
            DateTime? invoiceDate = null)
        {
            var now = DateTime.UtcNow;
            var invoice = new Invoice
            {
                OrderId = order.Id,
                Amount = request.Amount,
                PaymentMethod = request.PaymentMethod,
                ReferenceNumber = request.ReferenceNumber,
                Notes = request.Notes,
                Status = InvoiceStatus.Paid,
                InvoiceDate = invoiceDate?.Date ?? now.Date,
                CreatedAt = now,
                CreatedUtc = now,
                TenantId = tenantId,
                SellerProfileId = await GetDefaultSellerProfileIdAsync(tenantId, userId),
                IsBillingDocument = false,
                BuyerBusinessName = SnapshotBuyerBusinessName(order.Client),
                BuyerGstin = SnapshotBuyerGstin(order.Client),
                InvoiceNumber = await FinancialWrite.NextInvoiceNumberAsync(_context)
            };

            _context.Invoices.Add(invoice);
            order.AmountPaid += request.Amount;
            order.InvoiceStatus = ResolveInvoiceStatus(adjustedTotal, order.AmountPaid + order.AppliedCreditAmount);
            order.UpdatedAt = now;
            return invoice;
        }

        private async Task<Invoice> GetRootInvoiceAsync(int tenantId, Order order)
        {
            var consolidatedTarget = await _context.ConsolidatedInvoiceOrders
                .Where(link => link.TenantId == tenantId && link.OrderId == order.Id)
                .Select(link => link.Invoice!)
                .SingleOrDefaultAsync();
            if (consolidatedTarget != null)
            {
                return consolidatedTarget;
            }

            var knownTarget = await _context.InvoicePaymentAllocations
                .Where(a => a.TenantId == tenantId
                    && a.TargetInvoice != null
                    && a.TargetInvoice.OrderId == order.Id)
                .Select(a => a.TargetInvoice!)
                .OrderBy(i => i.Id)
                .FirstOrDefaultAsync();
            if (knownTarget != null)
            {
                return knownTarget;
            }

            return await _context.Invoices
                .Where(i => i.TenantId == tenantId && i.OrderId == order.Id)
                .OrderBy(i => i.Id)
                .FirstOrDefaultAsync()
                ?? throw new InvalidOperationException("Root invoice not found.");
        }

        private void AddPaymentInvoiceAllocation(
            int tenantId,
            Order order,
            Invoice targetInvoice,
            Invoice sourceInvoice,
            decimal amount,
            DateTime effectiveDate)
        {
            var targetMatchesOrder = targetInvoice.OrderId == order.Id
                || _context.ConsolidatedInvoiceOrders.Any(link =>
                    link.TenantId == tenantId && link.InvoiceId == targetInvoice.Id && link.OrderId == order.Id);
            if (targetInvoice.TenantId != tenantId || sourceInvoice.TenantId != tenantId
                || !targetMatchesOrder || sourceInvoice.OrderId != order.Id
                || order.TenantId != tenantId || targetInvoice.Id == sourceInvoice.Id)
            {
                throw new InvalidOperationException("Invoice payment allocation tenant, client, or invoice does not match.");
            }

            _context.InvoicePaymentAllocations.Add(new InvoicePaymentAllocation
            {
                TenantId = tenantId,
                ClientId = order.ClientId,
                TargetInvoiceId = targetInvoice.Id,
                SourcePaymentInvoiceId = sourceInvoice.Id,
                Amount = amount,
                EffectiveDate = effectiveDate.Date,
                CreatedUtc = DateTime.UtcNow
            });
        }

        private void AddAccountTransactionAllocation(
            int tenantId,
            Order order,
            Invoice targetInvoice,
            long sourceTransactionId,
            decimal amount,
            DateTime effectiveDate)
        {
            var targetMatchesOrder = targetInvoice.OrderId == order.Id
                || _context.ConsolidatedInvoiceOrders.Any(link =>
                    link.TenantId == tenantId && link.InvoiceId == targetInvoice.Id && link.OrderId == order.Id);
            if (targetInvoice.TenantId != tenantId || !targetMatchesOrder || order.TenantId != tenantId)
            {
                throw new InvalidOperationException("Credit allocation tenant, client, or invoice does not match.");
            }

            var tracked = _context.InvoicePaymentAllocations.Local.FirstOrDefault(a =>
                a.TargetInvoiceId == targetInvoice.Id && a.SourceClientAccountTransactionId == sourceTransactionId);
            if (tracked != null)
            {
                tracked.Amount += amount;
            }
            else
            {
                _context.InvoicePaymentAllocations.Add(new InvoicePaymentAllocation
                {
                    TenantId = tenantId,
                    ClientId = order.ClientId,
                    TargetInvoiceId = targetInvoice.Id,
                    SourceClientAccountTransactionId = sourceTransactionId,
                    Amount = amount,
                    EffectiveDate = effectiveDate.Date,
                    CreatedUtc = DateTime.UtcNow
                });
            }
        }

        private async Task<Dictionary<int, decimal>> GetOrderAdjustmentMapAsync(int tenantId, List<int> orderIds)
        {
            if (orderIds.Count == 0)
            {
                return new Dictionary<int, decimal>();
            }

            var adjustments = await _context.OrderAdjustments
                .AsNoTracking()
                .Where(a => a.TenantId == tenantId && orderIds.Contains(a.OrderId))
                .Select(a => new { a.OrderId, a.Amount })
                .ToListAsync();
            return adjustments
                .GroupBy(a => a.OrderId)
                .ToDictionary(g => g.Key, g => g.Sum(a => a.Amount));
        }

        private async Task<Dictionary<int, int>> GetOrderAdjustmentCountMapAsync(int tenantId, List<int> orderIds)
        {
            if (orderIds.Count == 0)
            {
                return new Dictionary<int, int>();
            }

            return await _context.OrderAdjustments
                .AsNoTracking()
                .Where(a => a.TenantId == tenantId && orderIds.Contains(a.OrderId))
                .GroupBy(a => a.OrderId)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.Count);
        }

        private async Task<decimal> GetOrderAdjustmentTotalAsync(int tenantId, int orderId)
        {
            var amounts = await _context.OrderAdjustments
                .Where(a => a.TenantId == tenantId && a.OrderId == orderId)
                .Select(a => a.Amount)
                .ToListAsync();
            return amounts.Sum();
        }

        private async Task<decimal> GetAdjustedOrderTotalAsync(int tenantId, Order order)
        {
            var adjustmentTotal = await GetOrderAdjustmentTotalAsync(tenantId, order.Id);
            return GetAdjustedTotal(order.TotalAmount, adjustmentTotal);
        }

        private static decimal GetAdjustedTotal(decimal originalTotal, decimal adjustmentTotal)
        {
            return Math.Max(originalTotal - adjustmentTotal, 0m);
        }

        private static InvoiceStatus ResolveInvoiceStatus(decimal effectiveTotal, decimal settledAmount)
        {
            if (settledAmount <= 0m)
            {
                return InvoiceStatus.Unpaid;
            }

            return settledAmount >= effectiveTotal ? InvoiceStatus.Paid : InvoiceStatus.PartiallyPaid;
        }

        private static bool AmountsEqualAtTwoDecimals(decimal left, decimal right)
        {
            return decimal.Round(left, 2, MidpointRounding.AwayFromZero)
                == decimal.Round(right, 2, MidpointRounding.AwayFromZero);
        }

        private static string GetClientAccountEntryType(ClientAccountTransactionType type)
        {
            return type switch
            {
                ClientAccountTransactionType.AdvanceReceived => "Advance Received",
                ClientAccountTransactionType.CreditApplied => "Credit Applied",
                ClientAccountTransactionType.Refund => "Refund",
                ClientAccountTransactionType.Adjustment => "Credit Adjustment",
                ClientAccountTransactionType.CreditRestored => "Credit Restored",
                ClientAccountTransactionType.RefundToCredit => "Refund to Credit",
                _ => "Client Account"
            };
        }

        private static string GetClientAccountEntryDescription(ClientAccountTransactionType type)
        {
            return type switch
            {
                ClientAccountTransactionType.AdvanceReceived => "Advance added to client account",
                ClientAccountTransactionType.CreditApplied => "Credit moved from client account",
                ClientAccountTransactionType.Refund => "Refund issued from client account",
                ClientAccountTransactionType.Adjustment => "Client account credit adjustment",
                ClientAccountTransactionType.CreditRestored => "Credit restored to client account",
                ClientAccountTransactionType.RefundToCredit => "Refund added to client credit",
                _ => "Client account transaction"
            };
        }

        private async Task<int?> GetDefaultSellerProfileIdAsync(int tenantId, string? userId)
        {
            var query = _context.SellerProfiles.Where(profile => profile.TenantId == tenantId);
            if (!string.IsNullOrWhiteSpace(userId))
            {
                var userProfileId = await query
                    .Where(profile => profile.AdminUserId == userId)
                    .Select(profile => (int?)profile.Id)
                    .FirstOrDefaultAsync();

                if (userProfileId.HasValue)
                {
                    return userProfileId;
                }
            }

            return await query
                .OrderBy(profile => profile.Id)
                .Select(profile => (int?)profile.Id)
                .FirstOrDefaultAsync();
        }

        private sealed record ClientLedgerEvent(
            DateTime Date,
            string Type,
            string? Reference,
            string Description,
            decimal Debit,
            decimal Credit,
            DateTime CreatedUtc,
            int Precedence,
            long SourceId);
    }
}
