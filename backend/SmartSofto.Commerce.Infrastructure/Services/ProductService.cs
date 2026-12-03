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

        public ProductService(ApplicationDbContext context, IConfiguration? configuration = null)
        {
            _context = context;
            _configuration = configuration;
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

        public async Task<Product> CreateProductAsync(int tenantId, Product product)
        {
            ValidateProductQuantity(product);
            await using var transaction = product.IsOnlineApproved
                ? await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable) : null;
            await ValidateStorefrontAsync(tenantId, product, null);

            product.TenantId = tenantId;
            if (product.CreatedAt == default)
            {
                product.CreatedAt = DateTime.UtcNow;
            }

            product.IsActive = true;
            _context.Products.Add(product);
            await _context.SaveChangesAsync();
            if (transaction is not null) await transaction.CommitAsync();
            return product;
        }

        public async Task<bool> UpdateProductAsync(int tenantId, Product product)
        {
            await using var transaction = product.IsOnlineApproved
                ? await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable) : null;
            var existing = await _context.Products.FirstOrDefaultAsync(p => p.Id == product.Id && p.TenantId == tenantId);
            if (existing == null)
            {
                return false;
            }

            ValidateProductQuantity(product);
            await ValidateStorefrontAsync(tenantId, product, product.Id);

            product.TenantId = tenantId;
            product.UpdatedAt = DateTime.UtcNow;
            _context.Entry(existing).CurrentValues.SetValues(product);
            await _context.SaveChangesAsync();
            if (transaction is not null) await transaction.CommitAsync();
            return true;
        }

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

            if (!product.IsLooseQuantity && decimal.Truncate(product.Quantity) != product.Quantity)
            {
                throw new InvalidOperationException("Whole-number products must use whole quantities.");
            }
        }
    }
}
