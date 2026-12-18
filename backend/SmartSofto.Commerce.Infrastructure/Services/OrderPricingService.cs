using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Application.Interfaces;

namespace SmartSofto.Commerce.Infrastructure.Services
{
    public class OrderPricingService : IOrderPricingService
    {
        private readonly ApplicationDbContext _context;

        private readonly IConfiguration? _configuration;

        public OrderPricingService(ApplicationDbContext context, IConfiguration? configuration = null)
        {
            _context = context;
            _configuration = configuration;
        }

        public async Task EnsureOnlineEligibilityAsync(int tenantId, IEnumerable<int> productIds, CancellationToken cancellationToken)
        {
            var ids = productIds.Distinct().ToArray();
            var count = await _context.Products.Where(product => product.TenantId == tenantId && ids.Contains(product.Id))
                .OnlineEligible(_configuration).CountAsync(cancellationToken);
            if (count != ids.Length) throw new InvalidOperationException(StorefrontEligibility.UnavailableMessage);
        }

        public async Task<OrderPricingResult> PriceAsync(int tenantId, IReadOnlyList<PricingLineInput> lines, bool validateStock, bool onlineOnly = false)
        {
            if (lines == null || lines.Count == 0)
            {
                throw new InvalidOperationException("Cart items are required");
            }

            var productIds = lines.Select(l => l.ProductId).Distinct().ToList();
            var query = _context.Products
                .AsNoTracking()
                .Where(p => productIds.Contains(p.Id) && p.TenantId == tenantId);
            if (onlineOnly) query = query.OnlineEligible(_configuration);
            var products = await query.ToDictionaryAsync(p => p.Id);
            if (onlineOnly && products.Count != productIds.Count)
                throw new InvalidOperationException(StorefrontEligibility.UnavailableMessage);

            var result = new OrderPricingResult();

            foreach (var line in lines)
            {
                if (!products.TryGetValue(line.ProductId, out var product))
                {
                    throw new InvalidOperationException($"Product not found: {line.ProductId}");
                }

                ValidateQuantity(product.Name, line.Quantity, product.IsLooseQuantity);

                var unitPrice = line.UnitPrice ?? product.Price;
                if (unitPrice < 0)
                {
                    throw new InvalidOperationException($"Unit price must be >= 0 for product {line.ProductId}");
                }

                FinancialWrite.ValidateAmount(unitPrice, "Unit price", allowZero: true);
                var gross = decimal.Round(unitPrice * line.Quantity, 2, MidpointRounding.AwayFromZero);
                var discount = line.DiscountAmount ?? 0m;
                if (discount < 0)
                {
                    throw new InvalidOperationException($"Discount must be >= 0 for product {line.ProductId}");
                }
                if (discount > gross)
                {
                    throw new InvalidOperationException($"Discount cannot exceed line total for product {line.ProductId}");
                }
                FinancialWrite.ValidateAmount(discount, "Discount", allowZero: true);

                if (validateStock && product.Quantity < line.Quantity)
                {
                    throw new InvalidOperationException($"Insufficient stock for product {line.ProductId}. Available: {product.Quantity:0.###}");
                }

                var net = gross - discount;

                result.Lines.Add(new PricingLineResult
                {
                    ProductId = product.Id,
                    ProductName = product.Name,
                    Unit = product.Unit,
                    Quantity = line.Quantity,
                    UnitPrice = unitPrice,
                    DiscountAmount = discount,
                    LineGross = gross,
                    LineNet = net,
                    AvailableQuantity = product.Quantity,
                    HsnCode = product.HsnCode,
                    GstRate = product.GstRate
                });

                result.TotalItems += line.Quantity;
                result.Subtotal += net;
                result.DiscountTotal += discount;
            }

            result.Total = result.Subtotal;
            return result;
        }

        private static void ValidateQuantity(string productName, decimal quantity, bool isLooseQuantity)
        {
            if (quantity <= 0)
            {
                throw new InvalidOperationException($"Quantity must be greater than 0 for product {productName}");
            }

            if (!isLooseQuantity && decimal.Truncate(quantity) != quantity)
            {
                throw new InvalidOperationException($"Product {productName} only allows whole-number quantities.");
            }
        }
    }
}
