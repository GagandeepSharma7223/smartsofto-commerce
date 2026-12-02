using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;
using SmartSofto.Commerce.Api.Controllers;
using SmartSofto.Commerce.Api.Services;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Api.Tests;

public sealed class ProductImageGalleryTests
{
    [Fact]
    public async Task InvalidImageRollsBackTheWholeBatchAndRejectsOversizedInputs()
    {
        await using var fixture = await Fixture.CreateAsync();
        var svg = FileOf("<svg xmlns='http://www.w3.org/2000/svg'></svg>"u8.ToArray(), "photo.png");
        var invalid = await Assert.ThrowsAsync<ProductMediaException>(() =>
            fixture.Gallery.UploadAsync(1, 1, [FileOf(Png()), svg], default));
        Assert.Equal(400, invalid.StatusCode);
        Assert.Empty(await fixture.Db.ProductImages.ToListAsync());
        Assert.Empty(Directory.GetFiles(fixture.Root, "*", SearchOption.AllDirectories));

        var large = new FormFile(new MemoryStream(), 0, ProductMediaStorage.MaxFileBytes + 1, "files", "large.png");
        Assert.Equal(400, (await Assert.ThrowsAsync<ProductMediaException>(() =>
            fixture.Gallery.UploadAsync(1, 1, [large], default))).StatusCode);
        var tooWide = await Assert.ThrowsAsync<ProductMediaException>(() =>
            fixture.Gallery.UploadAsync(1, 1, [FileOf(Png(8193, 1))], default));
        Assert.Contains("8192", tooWide.Message);
    }

    [Fact]
    public async Task GallerySupportsMultipleImagesReorderingPrimaryAndRemoval()
    {
        await using var fixture = await Fixture.CreateAsync();
        var initial = await fixture.Gallery.UploadAsync(1, 1, [FileOf(Png()), FileOf(Png(31, 10))], default);
        Assert.Equal(2, initial.Count);
        Assert.True(initial[0].IsPrimary);
        Assert.False(initial[1].IsPrimary);

        var switched = await fixture.Gallery.ReorderAsync(1, 1,
            new([initial[1].Id, initial[0].Id], initial[0].Id), default);
        Assert.Equal(initial[1].Id, switched[0].Id);
        Assert.True(switched[1].IsPrimary);
        var newPrimary = await fixture.Gallery.ReorderAsync(1, 1,
            new([initial[1].Id, initial[0].Id], initial[1].Id), default);
        Assert.True(newPrimary[0].IsPrimary);

        var removed = Assert.Single(await fixture.Gallery.RemoveAsync(1, 1, initial[1].Id, default));
        Assert.True(removed.IsPrimary);
        Assert.False(File.Exists(fixture.MediaPath(1, initial[1].Id)));
        Assert.True(File.Exists(fixture.MediaPath(1, initial[0].Id)));
        Assert.Empty(await fixture.Gallery.RemoveAsync(1, 1, initial[0].Id, default));
        var legacy = await fixture.Gallery.ReadDetailAsync(await fixture.Db.Products.SingleAsync(p => p.Id == 1), default);
        Assert.Equal("paneer.jpg", legacy.ImageFileName);
    }

    [Fact]
    public async Task ProductImagesCannotBeManagedAcrossTenantsOrAcrossProducts()
    {
        await using var fixture = await Fixture.CreateAsync();
        var own = Assert.Single(await fixture.Gallery.UploadAsync(1, 1, [FileOf(Png())], default));
        var other = Assert.Single(await fixture.Gallery.UploadAsync(2, 2, [FileOf(Png())], default));
        var operations = new Func<Task>[]
        {
            () => fixture.Gallery.UploadAsync(1, 2, [FileOf(Png())], default),
            () => fixture.Gallery.RemoveAsync(1, 2, other.Id, default),
            () => fixture.Gallery.RemoveAsync(1, 1, other.Id, default),
            () => fixture.Gallery.ReorderAsync(1, 2, new([other.Id], other.Id), default)
        };
        foreach (var operation in operations)
            Assert.Equal(404, (await Assert.ThrowsAsync<ProductMediaException>(operation)).StatusCode);
        Assert.Equal(409, (await Assert.ThrowsAsync<ProductMediaException>(() =>
            fixture.Gallery.ReorderAsync(1, 1, new([other.Id], other.Id), default))).StatusCode);
        Assert.True(File.Exists(fixture.MediaPath(1, own.Id)));
        Assert.True(File.Exists(fixture.MediaPath(2, other.Id)));

        var methods = new[] { nameof(ProductsController.UploadImages), nameof(ProductsController.OrderImages), nameof(ProductsController.RemoveImage) };
        foreach (var method in methods)
        {
            var authorization = Assert.Single(typeof(ProductsController).GetMethod(method)!.GetCustomAttributes(typeof(AuthorizeAttribute), false));
            Assert.Equal("Admin", ((AuthorizeAttribute)authorization).Roles);
        }
    }

    [Fact]
    public async Task EffectivePrimaryKeepsLegacyReferenceAndPreservesLabelPixelsOnDisk()
    {
        await using var fixture = await Fixture.CreateAsync();
        var products = await fixture.Db.Products.OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal("paneer.jpg", (await fixture.Gallery.ReadListAsync(products, default))[0].ImageFileName);

        var uploaded = Assert.Single(await fixture.Gallery.UploadAsync(1, 1, [FileOf(Png(), "../../not-a-storage-key.png")], default));
        var path = fixture.MediaPath(1, uploaded.Id);
        Assert.True(File.Exists(path));
        Assert.EndsWith($"/1/{uploaded.Id:N}.webp", uploaded.Url, StringComparison.Ordinal);
        using var image = SKBitmap.Decode(path);
        Assert.Equal(24, image.Width);
        Assert.Equal(12, image.Height);
        Assert.Equal(SKColors.Black, image.GetPixel(1, 1));
        Assert.Equal(SKColors.White, image.GetPixel(2, 1));
        using var codec = SKCodec.Create(path);
        Assert.Equal(SKEncodedImageFormat.Webp, codec.EncodedFormat);

        await using var reopened = new ApplicationDbContext(fixture.Options);
        var gallery = new ProductImageGallery(reopened, fixture.Media);
        var freshProducts = await reopened.Products.OrderBy(x => x.Id).ToArrayAsync();
        var list = await gallery.ReadListAsync(freshProducts, default);
        Assert.Equal(uploaded.Url, list[0].ImageFileName);
        Assert.Equal("https://example.test/legacy.png", list[1].ImageFileName);
        var detail = await gallery.ReadDetailAsync(freshProducts[0], default);
        Assert.Equal("paneer.jpg", detail.LegacyImageFileName);
        Assert.Equal(uploaded.Id, Assert.Single(detail.Images!).Id);

        var oldEditorPayload = new Product { Id = 1, ImageFileName = detail.ImageFileName, Name = "Renamed", SKU = "P1" };
        await gallery.PreserveLegacyReferenceAsync(1, oldEditorPayload, default);
        Assert.True(await new ProductService(reopened).UpdateProductAsync(1, oldEditorPayload));
        Assert.Equal("paneer.jpg", (await reopened.Products.SingleAsync(x => x.Id == 1)).ImageFileName);
    }

    private static IFormFile FileOf(byte[] data, string name = "product.png") =>
        new FormFile(new MemoryStream(data), 0, data.Length, "files", name);

    private static byte[] Png(int width = 24, int height = 12)
    {
        using var picture = new SKBitmap(width, height);
        picture.Erase(SKColors.White);
        picture.SetPixel(1, Math.Min(1, height - 1), SKColors.Black);
        using var encoded = picture.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    private sealed class Fixture(SqliteConnection connection, ApplicationDbContext db,
        DbContextOptions<ApplicationDbContext> options, ProductMediaStorage media, string root) : IAsyncDisposable
    {
        public ApplicationDbContext Db { get; } = db;
        public DbContextOptions<ApplicationDbContext> Options { get; } = options;
        public ProductMediaStorage Media { get; } = media;
        public string Root { get; } = root;
        public ProductImageGallery Gallery { get; } = new(db, media);
        public string MediaPath(int productId, Guid imageId) => Path.Combine(Root, "published", productId.ToString(), $"{imageId:N}.webp");

        public static async Task<Fixture> CreateAsync()
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options;
            var db = new ApplicationDbContext(options);
            await db.Database.EnsureCreatedAsync();
            db.Products.AddRange(
                new Product { Id = 1, TenantId = 1, Name = "Pack 250g", SKU = "P1", ImageFileName = "paneer.jpg" },
                new Product { Id = 2, TenantId = 2, Name = "Pack 500g", SKU = "P2", ImageFileName = "https://example.test/legacy.png" });
            await db.SaveChangesAsync();
            var root = Path.Combine(Path.GetTempPath(), $"freshmooz-test-product-media-{Guid.NewGuid():N}");
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ProductMedia:RootPath"] = root,
                ["ProductMedia:PublicBaseUrl"] = "https://example.test/product-media"
            }).Build();
            var env = WebApplication.CreateBuilder().Environment;
            var storage = new ProductMediaStorage(config, env, NullLogger<ProductMediaStorage>.Instance);
            return new Fixture(connection, db, options, storage, root);
        }

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await connection.DisposeAsync();
            if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
        }
    }
}
