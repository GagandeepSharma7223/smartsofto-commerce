using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure;

namespace SmartSofto.Commerce.Api.Services;

public sealed record ProductImageView(Guid Id, string Url, int SortOrder, bool IsPrimary);
public sealed record ProductImageOrder(Guid[] OrderedImageIds, Guid PrimaryImageId);

// Keep legacy product fields flat. The stored ImageFileName is never overwritten by gallery operations.
public sealed record ProductRead(
    int Id, string Name, string? Description, string SKU, decimal Price, decimal CostPrice,
    decimal GstRate, string? HsnCode, decimal Quantity, ProductType Type, Unit Unit,
    DateTime CreatedAt, string? ImageFileName, bool IsLooseQuantity, bool IsActive, DateTime? UpdatedAt,
    int TenantId, string? LegacyImageFileName, string? PrimaryImageUrl, IReadOnlyList<ProductImageView>? Images,
    bool IsOnlineApproved, int? StorefrontProductGroupId, string? PackLabel);

public sealed class ProductImageGallery(ApplicationDbContext db, ProductMediaStorage media)
{
    public async Task<ProductRead[]> ReadListAsync(IEnumerable<Product> products, CancellationToken ct)
    {
        var list = products.ToArray();
        var productIds = list.Select(x => x.Id).ToArray();
        var primary = await db.ProductImages.AsNoTracking()
            .Where(x => productIds.Contains(x.ProductId) && x.IsPrimary)
            .ToDictionaryAsync(x => x.ProductId, x => x.Id, ct);
        return list.Select(product => ToRead(product,
            primary.TryGetValue(product.Id, out var id) ? media.Url(product.Id, id) : null, null)).ToArray();
    }

    public async Task<ProductRead> ReadDetailAsync(Product product, CancellationToken ct)
    {
        var images = ToViews(await ListAsync(product.Id, ct));
        return ToRead(product, images.FirstOrDefault(x => x.IsPrimary)?.Url, images);
    }

    public async Task PreserveLegacyReferenceAsync(int tenantId, Product product, CancellationToken ct)
    {
        if (media.IsManagedUrl(product.Id, product.ImageFileName))
            product.ImageFileName = await db.Products.AsNoTracking()
                .Where(x => x.Id == product.Id && x.TenantId == tenantId).Select(x => x.ImageFileName).SingleOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyList<ProductImageView>> UploadAsync(int tenantId, int productId, IReadOnlyList<IFormFile> files, CancellationToken ct)
    {
        if (!await db.Products.AnyAsync(p => p.Id == productId && p.TenantId == tenantId, ct))
            throw NotFound();
        if (files.Count is < 1 or > ProductMediaStorage.MaxImages
            || files.Any(x => x.Length is <= 0 or > ProductMediaStorage.MaxFileBytes)
            || files.Sum(x => x.Length) > ProductMediaStorage.MaxBatchBytes)
            throw new ProductMediaException(400, "Choose 1–8 images, up to 6 MiB each and 24 MiB per upload.");

        media.EnsureConfigured();
        var staged = new List<Guid>();
        var published = new List<Guid>();
        var commitStarted = false;
        try
        {
            foreach (var file in files)
            {
                var id = Guid.NewGuid();
                staged.Add(id);
                await media.EncodeAsync(file, id, ct);
            }

            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await RequireOwnedProductAsync(tenantId, productId, ct);
            var images = await ListAsync(productId, ct);
            if (images.Count + files.Count > ProductMediaStorage.MaxImages)
                throw new ProductMediaException(400, "Each product can have at most 8 uploaded images.");

            var order = images.Count == 0 ? 0 : images.Max(x => x.SortOrder) + 1;
            foreach (var id in staged)
            {
                media.Publish(productId, id);
                published.Add(id);
                var image = new ProductImage { Id = id, ProductId = productId, SortOrder = order++, IsPrimary = images.Count == 0 };
                db.ProductImages.Add(image);
                images.Add(image);
            }

            await db.SaveChangesAsync(ct);
            // If the connection drops during commit, leave the files for reconciliation rather than delete a potentially committed image.
            commitStarted = true;
            await transaction.CommitAsync(CancellationToken.None);
            return ToViews(images);
        }
        finally
        {
            if (!commitStarted)
                foreach (var id in published) media.Remove(productId, id, published: true);
            foreach (var id in staged) media.Remove(productId, id, published: false);
        }
    }

    public async Task<IReadOnlyList<ProductImageView>> ReorderAsync(int tenantId, int productId, ProductImageOrder request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await RequireOwnedProductAsync(tenantId, productId, ct);
        var images = await ListAsync(productId, ct);
        var submitted = request.OrderedImageIds;
        var byId = images.ToDictionary(x => x.Id);
        if (submitted is null || submitted.Length != images.Count || submitted.Distinct().Count() != submitted.Length
            || submitted.Any(id => !byId.ContainsKey(id)) || !byId.TryGetValue(request.PrimaryImageId, out var primary))
            throw new ProductMediaException(409, "The gallery changed or the image selection is invalid. Reload and try again.");

        var previousPrimary = images.FirstOrDefault(x => x.IsPrimary);
        if (previousPrimary is not null && previousPrimary.Id != primary.Id)
        {
            previousPrimary.IsPrimary = false;
            await db.SaveChangesAsync(ct);
        }
        for (var i = 0; i < submitted.Length; i++) byId[submitted[i]].SortOrder = i;
        primary.IsPrimary = true;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(CancellationToken.None);
        return ToViews(images);
    }

    public async Task<IReadOnlyList<ProductImageView>> RemoveAsync(int tenantId, int productId, Guid imageId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await RequireOwnedProductAsync(tenantId, productId, ct);
        var images = await ListAsync(productId, ct);
        var image = images.FirstOrDefault(x => x.Id == imageId)
            ?? throw new ProductMediaException(404, "Image not found.");
        media.EnsureConfigured();
        images.Remove(image);
        db.ProductImages.Remove(image);
        await db.SaveChangesAsync(ct);
        if (images.Count != 0 && image.IsPrimary)
        {
            images[0].IsPrimary = true;
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(CancellationToken.None);
        media.Remove(productId, imageId, published: true);
        return ToViews(images);
    }

    private async Task RequireOwnedProductAsync(int tenantId, int productId, CancellationToken ct)
    {
        // Lock the parent while mutating its gallery so concurrent uploads/order changes cannot race.
        var product = db.Database.IsNpgsql()
            ? await db.Products.FromSqlInterpolated($"""
                SELECT * FROM "Products" WHERE "Id" = {productId} AND "TenantId" = {tenantId} FOR UPDATE
                """).AsNoTracking().SingleOrDefaultAsync(ct)
            : await db.Products.AsNoTracking().SingleOrDefaultAsync(p => p.Id == productId && p.TenantId == tenantId, ct);
        if (product is null) throw NotFound();
    }

    private Task<List<ProductImage>> ListAsync(int productId, CancellationToken ct) => db.ProductImages
        .Where(x => x.ProductId == productId).OrderBy(x => x.SortOrder).ThenBy(x => x.Id).ToListAsync(ct);

    private ProductImageView[] ToViews(IEnumerable<ProductImage> images) => images
        .OrderBy(x => x.SortOrder).ThenBy(x => x.Id)
        .Select(image => media.Url(image.ProductId, image.Id) is { } url
            ? new ProductImageView(image.Id, url, image.SortOrder, image.IsPrimary) : null)
        .OfType<ProductImageView>()
        .ToArray();

    private static ProductRead ToRead(Product product, string? primary, IReadOnlyList<ProductImageView>? images) =>
        new(product.Id, product.Name, product.Description, product.SKU, product.Price, product.CostPrice, product.GstRate,
            product.HsnCode, product.Quantity, product.Type, product.Unit, product.CreatedAt, primary ?? product.ImageFileName,
            product.IsLooseQuantity, product.IsActive, product.UpdatedAt, product.TenantId, product.ImageFileName, primary, images,
            product.IsOnlineApproved, product.StorefrontProductGroupId, product.PackLabel);

    private static ProductMediaException NotFound() => new(404, "Product not found.");
}
