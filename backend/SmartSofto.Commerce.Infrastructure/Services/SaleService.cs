using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Application.Exceptions;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Infrastructure.Services
{
    public class SaleService : ISaleService
    {
        private int GetTenantIdOrThrow()
        {
            return _tenantService.TenantId ?? throw new InvalidOperationException("Tenant claim missing.");
        }

        private readonly ApplicationDbContext _context;
        private readonly ICurrentTenantService _tenantService;
        private readonly IInventoryService _inventoryService;

        public SaleService(ApplicationDbContext context, ICurrentTenantService tenantService, IInventoryService inventoryService)
        {
            _context = context;
            _tenantService = tenantService;
            _inventoryService = inventoryService;
        }

        public async Task<Sale> CreateSaleAsync(Sale sale)
        {
            var tenantId = GetTenantIdOrThrow();
            if (sale.PaidAmount != 0 || !string.Equals(sale.PaymentStatus, "Unpaid", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Record payments after creating the sale.");
            FinancialWrite.ValidateAmount(sale.SubTotal, "Subtotal", allowZero: true);
            FinancialWrite.ValidateAmount(sale.TaxAmount, "Tax", allowZero: true);
            FinancialWrite.ValidateAmount(sale.DiscountAmount, "Discount", allowZero: true);
            FinancialWrite.ValidateAmount(sale.TotalAmount, "Sale total", allowZero: true);

            var items = sale.SaleItems.Select(item => new SaleItem
            {
                ProductId = item.ProductId, Quantity = item.Quantity,
                UnitPrice = item.UnitPrice, TotalPrice = item.TotalPrice
            }).ToArray();
            if (items.Length == 0) throw new InvalidOperationException("At least one sale item is required.");
            foreach (var item in items)
            {
                FinancialWrite.ValidateAmount(item.Quantity, "Sale quantity");
                FinancialWrite.ValidateAmount(item.UnitPrice, "Sale unit price", allowZero: true);
                FinancialWrite.ValidateAmount(item.TotalPrice, "Sale line total", allowZero: true);
            }

            await using var transaction = await FinancialWrite.BeginAsync(_context);
            await FinancialWrite.LockClientAsync(_context, tenantId, sale.ClientId);
            var client = await _context.Clients.FirstOrDefaultAsync(c => c.Id == sale.ClientId && c.TenantId == tenantId)
                ?? throw new InvalidOperationException("Client not found for tenant.");
            if (_context.Database.IsNpgsql()) await _context.Entry(client).ReloadAsync();
            var productIds = items.Select(item => item.ProductId).Distinct().ToArray();
            if (await _context.Products.CountAsync(p => productIds.Contains(p.Id) && p.TenantId == tenantId && p.IsActive) != productIds.Length)
                throw new InvalidOperationException("One or more sale products are unavailable for this tenant.");

            sale = new Sale
            {
                ClientId = client.Id, SubTotal = sale.SubTotal, TaxAmount = sale.TaxAmount,
                DiscountAmount = sale.DiscountAmount, TotalAmount = sale.TotalAmount, Notes = sale.Notes,
                DueDate = sale.DueDate, PaymentMethod = ValidatePaymentMethod(sale.PaymentMethod), SaleItems = items.ToList()
            };
            sale.CreatedAt = DateTime.UtcNow;
            sale.SaleDate = DateTime.UtcNow;
            sale.PaymentStatus = "Unpaid";
            sale.RemainingAmount = sale.TotalAmount;

            sale.InvoiceNumber = $"INV-{DateTime.UtcNow:yyyyMMdd}-{await GetNextInvoiceNumberAsync():D4}";

            sale.TenantId = tenantId;
            _context.Sales.Add(sale);
            await _context.SaveChangesAsync();

            foreach (var item in sale.SaleItems.OrderBy(item => item.ProductId))
            {
                await _inventoryService.AdjustStock(
                    tenantId,
                    item.ProductId,
                    -item.Quantity,
                    "Sale",
                    "Sale created",
                    null,
                    "Sale",
                    sale.Id.ToString());
            }

            client.TotalPurchases += sale.TotalAmount;
            await _context.SaveChangesAsync();
            if (transaction != null) await transaction.CommitAsync();
            return sale;
        }

        public async Task<Sale?> GetSaleByIdAsync(int id)
        {
            var tenantId = GetTenantIdOrThrow();
            return await _context.Sales
                .Where(s => s.TenantId == tenantId)
                .Include(s => s.Client)
                .Include(s => s.SaleItems)
                    .ThenInclude(si => si.Product)
                .FirstOrDefaultAsync(s => s.Id == id);
        }

        public async Task<Sale?> GetSaleByInvoiceNumberAsync(string invoiceNumber)
        {
            var tenantId = GetTenantIdOrThrow();
            return await _context.Sales
                .Include(s => s.Client)
                .Include(s => s.SaleItems)
                    .ThenInclude(si => si.Product)
                .FirstOrDefaultAsync(s => s.InvoiceNumber == invoiceNumber && s.TenantId == tenantId);
        }

        public async Task<IEnumerable<Sale>> GetAllSalesAsync()
        {
            var tenantId = GetTenantIdOrThrow();
            return await _context.Sales
                .Include(s => s.Client)
                .Where(s => s.TenantId == tenantId)
                .OrderByDescending(s => s.CreatedAt)
                .ToListAsync();
        }

        public async Task<IEnumerable<Sale>> GetClientSalesAsync(int clientId)
        {
            var tenantId = GetTenantIdOrThrow();
            return await _context.Sales
                .Include(s => s.SaleItems)
                .Where(s => s.ClientId == clientId && s.TenantId == tenantId)
                .OrderByDescending(s => s.CreatedAt)
                .ToListAsync();
        }

        public async Task<IEnumerable<Sale>> GetSalesByDateRangeAsync(DateTime startDate, DateTime endDate)
        {
            var tenantId = GetTenantIdOrThrow();
            return await _context.Sales
                .Include(s => s.Client)
                .Where(s => s.TenantId == tenantId && s.SaleDate >= startDate && s.SaleDate <= endDate)
                .OrderByDescending(s => s.SaleDate)
                .ToListAsync();
        }

        public async Task<bool> UpdateSaleAsync(int tenantId, int id, UpdateSaleRequest request)
        {
            var sale = await _context.Sales.SingleOrDefaultAsync(s => s.Id == id && s.TenantId == tenantId);
            if (sale == null) return false;
            sale.Notes = request.Notes;
            sale.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return true;
        }

        public async Task<bool> DeleteSaleAsync(int id)
        {
            var tenantId = GetTenantIdOrThrow();
            await using var transaction = await FinancialWrite.BeginAsync(_context);
            var sale = await LockSaleAsync(tenantId, id);
            if (sale == null)
                return false;

            if (sale.TotalAmount != 0 || sale.PaidAmount != 0 || sale.PaymentDate.HasValue
                || !string.Equals(sale.PaymentStatus, "Unpaid", StringComparison.OrdinalIgnoreCase)
                || await _context.SaleItems.AnyAsync(i => i.SaleId == id)
                || await _context.InventoryTransactions.AnyAsync(i => i.TenantId == tenantId && i.ReferenceType == "Sale" && i.ReferenceId == id.ToString()))
            {
                throw new BusinessConflictException(
                    "Sales with stock or financial history require inventory and financial reversal before deletion.");
            }

            _context.Sales.Remove(sale);
            await _context.SaveChangesAsync();
            if (transaction != null) await transaction.CommitAsync();
            return true;
        }

        public async Task<Sale> ProcessPaymentAsync(int saleId, decimal amount, string paymentMethod, string? transactionReference)
        {
            var tenantId = GetTenantIdOrThrow();
            FinancialWrite.ValidateAmount(amount, "Payment amount");
            paymentMethod = ValidatePaymentMethod(paymentMethod);
            await using var transaction = await FinancialWrite.BeginAsync(_context);
            var sale = await LockSaleAsync(tenantId, saleId);
            if (sale == null)
                throw new KeyNotFoundException("Sale not found");

            if (!string.Equals(sale.PaymentStatus, "Unpaid", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(sale.PaymentStatus, "PartiallyPaid", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Sale cannot accept payments in its current status.");
            if (amount > sale.TotalAmount - sale.PaidAmount || sale.PaidAmount < 0)
                throw new InvalidOperationException("Payment amount exceeds the remaining sale balance or the balance requires reconciliation.");
            var reference = string.IsNullOrWhiteSpace(transactionReference) ? null : transactionReference.Trim();
            if (reference?.Length > 100) throw new InvalidOperationException("The sale payment reference cannot exceed 100 characters.");
            if (reference != null && string.Equals(sale.TransactionReference, reference, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("This sale payment reference was already recorded.");

            sale.PaidAmount += amount;
            sale.RemainingAmount = sale.TotalAmount - sale.PaidAmount;
            sale.PaymentMethod = paymentMethod;
            sale.TransactionReference = reference;
            sale.PaymentDate = DateTime.UtcNow;
            sale.UpdatedAt = DateTime.UtcNow;

            if (sale.RemainingAmount <= 0)
            {
                sale.PaymentStatus = "Paid";
            }
            else if (sale.PaidAmount > 0)
            {
                sale.PaymentStatus = "PartiallyPaid";
            }

            await _context.SaveChangesAsync();
            if (transaction != null) await transaction.CommitAsync();
            return sale;
        }

        public async Task<Sale> UpdatePaymentStatusAsync(int saleId, string status)
        {
            var tenantId = GetTenantIdOrThrow();
            await using var transaction = await FinancialWrite.BeginAsync(_context);
            var sale = await LockSaleAsync(tenantId, saleId);
            if (sale == null)
                throw new KeyNotFoundException("Sale not found");

            var derived = sale.PaidAmount <= 0 ? "Unpaid" : sale.PaidAmount >= sale.TotalAmount ? "Paid" : "PartiallyPaid";
            if (!string.Equals(status, derived, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Sale payment status must match the recorded balance. Record a payment to change it.");
            sale.PaymentStatus = derived;
            sale.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            if (transaction != null) await transaction.CommitAsync();
            return sale;
        }

        private async Task<Sale?> LockSaleAsync(int tenantId, int id)
        {
            if (_context.Database.IsNpgsql())
                await _context.Database.ExecuteSqlInterpolatedAsync($"""
                    SELECT "Id" FROM "Sales" WHERE "Id" = {id} AND "TenantId" = {tenantId} FOR NO KEY UPDATE
                    """);
            var tracked = _context.Sales.Local.FirstOrDefault(s => s.Id == id && s.TenantId == tenantId);
            if (tracked != null) await _context.Entry(tracked).ReloadAsync();
            return await _context.Sales.FirstOrDefaultAsync(s => s.Id == id && s.TenantId == tenantId);
        }

        private static string ValidatePaymentMethod(string? method) => method?.Trim().ToUpperInvariant() switch
        {
            "CASH" => "Cash",
            "UPI" => "UPI",
            "CHEQUE" => "Cheque",
            "BANKTRANSFER" or "BANK TRANSFER" => "BankTransfer",
            _ => throw new InvalidOperationException("Unsupported sale payment method.")
        };

        public async Task<IEnumerable<Sale>> GetOverdueSalesAsync()
        {
            var today = DateTime.UtcNow.Date;
            var tenantId = GetTenantIdOrThrow();
            return await _context.Sales
                .Include(s => s.Client)
                .Where(s => s.TenantId == tenantId && s.DueDate < today && s.PaymentStatus != "Paid")
                .OrderBy(s => s.DueDate)
                .ToListAsync();
        }

        public async Task<decimal> GetTotalSalesForPeriodAsync(DateTime startDate, DateTime endDate)
        {
            var tenantId = GetTenantIdOrThrow();
            return await _context.Sales
                .Where(s => s.TenantId == tenantId && s.SaleDate >= startDate && s.SaleDate <= endDate)
                .SumAsync(s => s.TotalAmount);
        }

        public async Task<decimal> GetClientTotalPurchasesAsync(int clientId)
        {
            var tenantId = GetTenantIdOrThrow();
            return await _context.Sales
                .Where(s => s.ClientId == clientId && s.TenantId == tenantId)
                .SumAsync(s => s.TotalAmount);
        }

        public async Task<Dictionary<string, decimal>> GetMonthlySalesAsync(int year)
        {
            var tenantId = GetTenantIdOrThrow();
            var sales = await _context.Sales
                .Where(s => s.TenantId == tenantId && s.SaleDate.Year == year)
                .ToListAsync();

            var months = Enumerable.Range(1, 12)
                .Select(m => new DateTime(year, m, 1).ToString("MMM"))
                .ToList();

            var monthlySales = months.ToDictionary(m => m, m => 0m);

            foreach (var sale in sales)
            {
                var month = new DateTime(sale.SaleDate.Year, sale.SaleDate.Month, 1).ToString("MMM");
                monthlySales[month] += sale.TotalAmount;
            }

            return monthlySales;
        }

        public async Task<Dictionary<string, Dictionary<string, decimal>>> GetMonthlySalesByProductAsync(int year)
        {
            var tenantId = GetTenantIdOrThrow();
            var sales = await _context.Sales
                .Include(s => s.SaleItems)
                    .ThenInclude(si => si.Product)
                .Where(s => s.TenantId == tenantId && s.SaleDate.Year == year)
                .ToListAsync();

            var months = Enumerable.Range(1, 12)
                .Select(m => new DateTime(year, m, 1).ToString("MMM"))
                .ToList();

            var productNames = sales
                .SelectMany(s => s.SaleItems.Select(si => si.Product?.Name ?? "Unknown"))
                .Distinct()
                .ToList();

            var monthlySalesByProduct = productNames
                .ToDictionary(
                    product => product,
                    product => months.ToDictionary(month => month, month => 0m)
                );

            foreach (var sale in sales)
            {
                var monthName = new DateTime(sale.SaleDate.Year, sale.SaleDate.Month, 1).ToString("MMM");
                foreach (var item in sale.SaleItems)
                {
                    var productName = item.Product?.Name ?? "Unknown";
                    monthlySalesByProduct[productName][monthName] += item.TotalPrice;
                }
            }

            return monthlySalesByProduct;
        }

        public async Task<Dictionary<string, Dictionary<string, decimal>>> GetMonthlySalesByClientAsync(int year)
        {
            var tenantId = GetTenantIdOrThrow();
            var sales = await _context.Sales
                .Include(s => s.Client)
                .Where(s => s.TenantId == tenantId && s.SaleDate.Year == year)
                .ToListAsync();

            var months = Enumerable.Range(1, 12)
                .Select(m => new DateTime(year, m, 1).ToString("MMM"))
                .ToList();

            var clientNames = sales
                .Select(s => s.Client?.Name ?? "Unknown")
                .Distinct()
                .ToList();

            var monthlySalesByClient = clientNames
                .ToDictionary(
                    client => client,
                    client => months.ToDictionary(month => month, month => 0m)
                );

            foreach (var sale in sales)
            {
                var monthName = new DateTime(sale.SaleDate.Year, sale.SaleDate.Month, 1).ToString("MMM");
                var clientName = sale.Client?.Name ?? "Unknown";

                if (!monthlySalesByClient.ContainsKey(clientName))
                {
                    monthlySalesByClient[clientName] = months.ToDictionary(month => month, month => 0m);
                }
                monthlySalesByClient[clientName][monthName] += sale.TotalAmount;
            }

            return monthlySalesByClient;
        }

        public async Task<SalesAnalysis> GetSalesAnalysisAsync(int year)
        {
            var analysis = new SalesAnalysis { Year = year };

            var tenantId = GetTenantIdOrThrow();
            var sales = await _context.Sales
                .Include(s => s.Client)
                .Include(s => s.SaleItems)
                    .ThenInclude(si => si.Product)
                .Where(s => s.TenantId == tenantId && s.SaleDate.Year == year)
                .ToListAsync();

            analysis.MonthlyTotals = await GetMonthlySalesAsync(year);
            analysis.TotalSales = analysis.MonthlyTotals.Values.Sum();
            analysis.AverageMonthlySales = analysis.TotalSales / 12;

            var bestMonth = analysis.MonthlyTotals.MaxBy(kvp => kvp.Value);
            analysis.BestSellingMonth = bestMonth.Key;
            analysis.BestSellingMonthAmount = bestMonth.Value;

            analysis.ProductSales = await GetMonthlySalesByProductAsync(year);

            var productTotals = analysis.ProductSales.ToDictionary(
                kvp => kvp.Key,
                kvp => kvp.Value.Values.Sum()
            );
            var bestProduct = productTotals.MaxBy(kvp => kvp.Value);
            analysis.BestSellingProduct = bestProduct.Key;
            analysis.BestSellingProductAmount = bestProduct.Value;

            analysis.ClientSales = await GetMonthlySalesByClientAsync(year);

            var clientTotals = analysis.ClientSales.ToDictionary(
                kvp => kvp.Key,
                kvp => kvp.Value.Values.Sum()
            );
            var topClient = clientTotals.MaxBy(kvp => kvp.Value);
            analysis.TopClient = topClient.Key;
            analysis.TopClientAmount = topClient.Value;

            var products = await _context.Products.Where(p => p.TenantId == tenantId).ToListAsync();
            foreach (var product in products)
            {
                var typeName = product.Type.ToString();
                if (!analysis.ProductCategorySales.ContainsKey(typeName))
                {
                    analysis.ProductCategorySales[typeName] = 0;
                }
                var productSales = analysis.ProductSales.GetValueOrDefault(product.Name, new Dictionary<string, decimal>());
                analysis.ProductCategorySales[typeName] += productSales.Values.Sum();
            }

            var clients = await _context.Clients.Where(c => c.TenantId == tenantId).ToListAsync();
            foreach (var client in clients)
            {
                if (!string.IsNullOrEmpty(client.ClientType))
                {
                    if (!analysis.ClientTypeSales.ContainsKey(client.ClientType))
                    {
                        analysis.ClientTypeSales[client.ClientType] = 0;
                    }
                    var clientSales = analysis.ClientSales.GetValueOrDefault(client.Name, new Dictionary<string, decimal>());
                    analysis.ClientTypeSales[client.ClientType] += clientSales.Values.Sum();
                }
            }

            foreach (var sale in sales)
            {
                if (!analysis.PaymentMethodDistribution.ContainsKey(sale.PaymentMethod))
                {
                    analysis.PaymentMethodDistribution[sale.PaymentMethod] = 0;
                }
                analysis.PaymentMethodDistribution[sale.PaymentMethod] += sale.TotalAmount;
            }

            return analysis;
        }

        private async Task<int> GetNextInvoiceNumberAsync()
        {
            var tenantId = GetTenantIdOrThrow();
            var lastInvoice = await _context.Sales
                .Where(s => s.InvoiceNumber != null && s.TenantId == tenantId)
                .OrderByDescending(s => s.Id)
                .FirstOrDefaultAsync();

            if (lastInvoice?.InvoiceNumber == null)
                return 1;

            var parts = lastInvoice.InvoiceNumber.Split('-');
            if (parts.Length != 3)
                return 1;

            if (int.TryParse(parts[2], out int lastNumber))
                return lastNumber + 1;

            return 1;
        }
    }
}
