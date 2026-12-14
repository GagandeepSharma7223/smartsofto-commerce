using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Application.Interfaces
{
    public interface IProductService
    {
        Task<IReadOnlyList<Product>> GetProductsAsync(int tenantId, bool includeInactive = false);
        Task<Product?> GetProductAsync(int tenantId, int id);
        Task<IReadOnlyList<Product>> GetOnlineProductsAsync(int tenantId);
        Task<Product?> GetOnlineProductAsync(int tenantId, int id);
        Task<Product> CreateProductAsync(int tenantId, Product product, string? userId = null);
        Task<bool> UpdateProductAsync(int tenantId, Product product, decimal? expectedQuantity = null, string? userId = null);
        Task<bool> DeleteProductAsync(int tenantId, int id);
        Task<bool> ArchiveProductAsync(int tenantId, int id);
        Task<bool> RestoreProductAsync(int tenantId, int id);
    }
}
