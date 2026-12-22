using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SmartSofto.Commerce.Application.Exceptions;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Infrastructure.Services
{
    public class ProductService : IProductService
    {
        private readonly ApplicationDbContext _context;

        private readonly IConfiguration? _configuration;
        private readonly IInventoryService _inventory;

        public ProductService(ApplicationDbContext context, IConfiguration? configuration = null, IInventoryService? inventory = null)
        {
            _context = context;
            _configuration = configuration;
            _inventory = inventory ?? new InventoryService(context);
        }

        public async Task<IReadOnlyList<Product>> GetProductsAsync(int tenantId, bool includeInactive = false)
        {
            var query = _context.Products.Where(p => p.TenantId == tenantId);
            if (!includeInactive)
            {
                query = query.Where(p => p.IsActive);
            }

            return await query.ToListAsync();
        }

        public async Task<Product?> GetProductAsync(int tenantId, int id)
        {
            return await _context.Products
                .FirstOrDefaultAsync(p => p.Id == id && p.TenantId == tenantId);
        }

        public async Task<IReadOnlyList<Product>> GetOnlineProductsAsync(int tenantId) =>
            await OnlineProducts(tenantId).ToListAsync();

        public Task<Product?> GetOnlineProductAsync(int tenantId, int id) =>
            OnlineProducts(tenantId).SingleOrDefaultAsync(product => product.Id == id);

        private IQueryable<Product> OnlineProducts(int tenantId) => _context.Products.AsNoTracking()
            .Where(product => product.TenantId == tenantId).OnlineEligible(_configuration)
            .Include(product => product.StorefrontProductGroup).ThenInclude(group => group!.StorefrontCategory);

        private const string DuplicateSku = "This SKU is already assigned to another product variant. Please enter a different SKU.";

        private async Task ValidateSkuAsync(int tenantId, Product product)
        {
            var sku = product.SKU?.Trim();
            if (string.IsNullOrEmpty(sku)) sku = "FM-" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8));
            if (sku.Length > 50 || !System.Text.RegularExpressions.Regex.IsMatch(sku, @"^[A-Za-z0-9][A-Za-z0-9 ._+/#-]*$"))
                throw new BusinessConflictException("Use up to 50 letters, digits, spaces or . _ + / # - starting with a letter or digit.");
            product.SKU = sku;
            var key = sku.ToUpperInvariant();
            if (await _context.Products.AnyAsync(p => p.TenantId == tenantId && EF.Property<string>(p, "SkuKey") == key))
                throw new BusinessConflictException(DuplicateSku);
        }

        public async Task<Product> CreateProductAsync(int tenantId, Product product, string? userId = null)
        {
            if (!product.HasValidPricePrecision()) throw new ArgumentException(Product.PricePrecisionMessage);
            ValidateProductQuantity(product);
            await using var transaction = await _context.Database.BeginTransactionAsync(
                product.IsOnlineApproved ? IsolationLevel.Serializable : IsolationLevel.ReadCommitted);
            await ValidateSkuAsync(tenantId, product);
            await ValidateStorefrontAsync(tenantId, product, null);

            product.TenantId = tenantId;
            if (product.CreatedAt == default)
            {
                product.CreatedAt = DateTime.UtcNow;
            }

            product.IsActive = true;
            var openingQuantity = product.Quantity;
            product.Quantity = 0;
            _context.Products.Add(product);
            try { await _context.SaveChangesAsync(); }
            catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException
                { SqlState: "23505", ConstraintName: "IX_Products_TenantId_SkuKey" })
            {
                throw new BusinessConflictException(DuplicateSku);
            }
            if (openingQuantity != 0)
                await _inventory.AdjustStock(tenantId, product.Id, openingQuantity,
                    "OpeningStock", "Initial quantity on product creation", userId, "Product", product.Id.ToString());
            await transaction.CommitAsync();
            return product;
        }

        public async Task<bool> UpdateProductAsync(int tenantId, Product product, decimal? expectedQuantity = null, string? userId = null)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(
                product.IsOnlineApproved ? IsolationLevel.Serializable : IsolationLevel.ReadCommitted);
            var existing = await InventoryService.LockProductAsync(_context, tenantId, product.Id);
            if (existing == null)
            {
                return false;
            }

            if (!product.HasValidPricePrecision()) throw new ArgumentException(Product.PricePrecisionMessage);
            ValidateProductQuantity(product);
            if (!string.IsNullOrWhiteSpace(product.SKU) && !string.Equals(existing.SKU.Trim(), product.SKU.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new BusinessConflictException("The SKU is reserved for this variant. Keep its original SKU.");
            product.SKU = existing.SKU;
            var quantity = existing.Quantity;
            var delta = product.Quantity - quantity;
            if (delta != 0 && expectedQuantity != quantity)
                throw new BusinessConflictException("Stock has changed or its original quantity was not supplied. Reload the product or use Inventory to adjust stock.");

            await ValidateStorefrontAsync(tenantId, product, product.Id);

            // A conversion to whole units may need to remove a fractional remainder first.
            if (delta != 0 && existing.IsLooseQuantity && !product.IsLooseQuantity)
            {
                await RecordQuantityChangeAsync(tenantId, existing.Id, delta, userId);
                quantity = existing.Quantity;
                delta = 0;
            }

            product.TenantId = tenantId;
            product.UpdatedAt = DateTime.UtcNow;
            _context.Entry(existing).CurrentValues.SetValues(product);
            existing.Quantity = quantity;
            _context.Entry(existing).Property(p => p.Quantity).IsModified = false;
            await _context.SaveChangesAsync();
            if (delta != 0)
                await RecordQuantityChangeAsync(tenantId, existing.Id, delta, userId);
            await transaction.CommitAsync();
            return true;
        }

        private Task<InventoryTransaction> RecordQuantityChangeAsync(int tenantId, int productId, decimal delta, string? userId) =>
            _inventory.AdjustStock(tenantId, productId, delta,
                "ProductQuantityEdit", "Quantity updated in product editor", userId, "Product", productId.ToString());

        private async Task ValidateStorefrontAsync(int tenantId, Product product, int? existingId)
        {
            product.PackLabel = string.IsNullOrWhiteSpace(product.PackLabel) ? null : product.PackLabel.Trim();
            if (product.StorefrontProductGroupId is not int groupId)
            {
                if (product.IsOnlineApproved) throw new BusinessConflictException("Assign a storefront group before approving this product online.");
                if (product.PackLabel is not null) throw new BusinessConflictException("Assign a storefront group before setting a pack label.");
                return;
            }
            var group = await _context.StorefrontProductGroups.AsNoTracking()
                .FirstOrDefaultAsync(group => group.Id == groupId && group.TenantId == tenantId);
            if (group is null)
                throw new BusinessConflictException("Choose a storefront group from this tenant.");

            if (!product.IsOnlineApproved) return;
            if (group.StorefrontCategoryId is null)
                throw new BusinessConflictException("Assign a category to the storefront group before approving this product online.");
            var labels = await _context.Products.Where(other => other.TenantId == tenantId && other.StorefrontProductGroupId == groupId
                && other.IsOnlineApproved && other.Id != existingId).Select(other => other.PackLabel).ToListAsync();
            if (labels.Count > 0 && (product.PackLabel is null || labels.Any(string.IsNullOrWhiteSpace)))
                throw new BusinessConflictException("All approved variants in a multi-pack group need pack labels.");
            if (labels.Any(label => string.Equals(PackLabelKey(label), PackLabelKey(product.PackLabel), StringComparison.OrdinalIgnoreCase)))
                throw new BusinessConflictException("Each approved variant in a group needs a distinct pack label.");
        }

        private static string? PackLabelKey(string? value) => value is null ? null : string.Concat(value.Where(c => !char.IsWhiteSpace(c)));

        public async Task<bool> DeleteProductAsync(int tenantId, int id)
        {
            var product = await _context.Products.FirstOrDefaultAsync(p => p.Id == id && p.TenantId == tenantId);
            if (product == null)
            {
                return false;
            }

            var isReferenced =
                await _context.OrderItems.AnyAsync(oi => oi.TenantId == tenantId && oi.ProductId == id) ||
                await _context.Orders.AnyAsync(o => o.TenantId == tenantId && o.ProductId == id) ||
                await _context.InventoryTransactions.AnyAsync(it => it.TenantId == tenantId && it.ProductId == id) ||
                await _context.SaleItems.AnyAsync(si => si.ProductId == id && si.Sale.TenantId == tenantId);

            if (isReferenced)
            {
                throw new BusinessConflictException(
                    "This product cannot be deleted because it is already used in orders or inventory history. Archive it instead.");
            }

            if (await _context.ProductImages.AnyAsync(image => image.ProductId == id))
                throw new BusinessConflictException("Remove this product's uploaded images before deleting it.");

            _context.Products.Remove(product);
            await _context.SaveChangesAsync();
            return true;
        }

        public async Task<bool> ArchiveProductAsync(int tenantId, int id)
        {
            var product = await _context.Products.FirstOrDefaultAsync(p => p.Id == id && p.TenantId == tenantId);
            if (product == null)
            {
                return false;
            }

            if (product.IsActive)
            {
                product.IsActive = false;
                product.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
            }

            return true;
        }

        public async Task<bool> RestoreProductAsync(int tenantId, int id)
        {
            var product = await _context.Products.FirstOrDefaultAsync(p => p.Id == id && p.TenantId == tenantId);
            if (product == null)
            {
                return false;
            }

            if (!product.IsActive)
            {
                product.IsActive = true;
                product.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
            }

            return true;
        }

        private static void ValidateProductQuantity(Product product)
        {
            if (product.GstRate < 0)
            {
                throw new InvalidOperationException("GST rate must be 0 or greater.");
            }

            if (product.Quantity < 0)
            {
                throw new InvalidOperationException("Quantity must be 0 or greater.");
            }

            if (decimal.Round(product.Quantity, 3) != product.Quantity)
                throw new InvalidOperationException("Product quantity supports up to three decimal places.");

            if (!product.IsLooseQuantity && decimal.Truncate(product.Quantity) != product.Quantity)
            {
                throw new InvalidOperationException("Whole-number products must use whole quantities.");
            }
        }
    }
}
