using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSofto.Commerce.Api.Controllers;
using SmartSofto.Commerce.Api.Services;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Application.Exceptions;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Api.Tests;

public class StorefrontProductTests
{
    [Fact]
    public async Task FieldbookPackPublication()
    {
        await using var f = await Fixture.CreateAsync();
        f.SignInAsAdmin();
        var service = new ProductService(f.Db);
        Assert.True(await service.ArchiveProductAsync(1, 2));
        var pack = await service.CreateProductAsync(1, new Product
        {
            Name = "Second pack", SKU = "SECOND", PackLabel = "750 g", Price = 220, Quantity = 3,
            StorefrontProductGroupId = 1, IsOnlineApproved = true
        });
        var body = new StorefrontProductGroupsController.GroupInput("Dairy fixture", 2, "Sample product",
            "Milk", null, "Chilled", null, "Contains milk");
        Assert.IsType<NoContentResult>(await f.GroupsController.Update(1, body, default));
        f.Db.ChangeTracker.Clear();
        var staff = (await service.GetProductAsync(1, pack.Id))!;
        Assert.Equal("750 g", staff.PackLabel);
        Assert.Equal(220m, staff.Price);
        Assert.Equal(3m, staff.Quantity);
        f.SignOut();
        var publicRows = Serialize(await f.ProductsController.GetProducts(includeInactive: false)).EnumerateArray().ToList();
        Assert.Equal(new[] { 1, pack.Id }, publicRows.Select(r => r.GetProperty("id").GetInt32()).Order().ToArray());
        Assert.All(publicRows, row =>
        {
            Assert.Equal("Dairy fixture", row.GetProperty("name").GetString());
            Assert.Equal(2, row.GetProperty("categoryId").GetInt32());
            Assert.Equal(1, row.GetProperty("storefrontProductGroupId").GetInt32());
        });
        var detail = Serialize(await f.ProductsController.GetProduct(pack.Id, default));
        var listing = publicRows.Single(r => r.GetProperty("id").GetInt32() == pack.Id);
        foreach (var row in new[] { detail, listing })
        {
            Assert.Equal(staff.SKU, row.GetProperty("sku").GetString());
            Assert.Equal(staff.PackLabel, row.GetProperty("packLabel").GetString());
            Assert.Equal(staff.Price, row.GetProperty("price").GetDecimal());
            Assert.Equal("Contains milk", row.GetProperty("allergens").GetString());
            Assert.Equal("Milk", row.GetProperty("ingredients").GetString());
            Assert.Equal("Chilled", row.GetProperty("storageInstructions").GetString());
            Assert.Equal(JsonValueKind.Null, row.GetProperty("featuredRank").ValueKind);
        }
        Assert.Equal(3, (await f.Db.StorefrontProductGroups.SingleAsync(g => g.Id == 2)).StorefrontCategoryId);
        f.SignInAsAdmin();
        Assert.IsType<NoContentResult>(await f.GroupsController.Update(1, body with { FeaturedRank = 1 }, default));
        f.Db.ChangeTracker.Clear();
        f.SignOut();
        var refreshed = Serialize(await f.ProductsController.GetProducts(includeInactive: false)).EnumerateArray().ToList();
        Assert.Equal(2, refreshed.Count);
        Assert.All(refreshed, r => Assert.Equal(1, r.GetProperty("featuredRank").GetInt32()));
    }

    [Fact]
    public async Task PublicCatalogueAndDirectDetail_ExposeOnlyApprovedActiveVariantsAndPublicFields()
    {
        await using var fixture = await Fixture.CreateAsync();
        var products = fixture.ProductsController;
        var rows = Serialize(await products.GetProducts(includeInactive: true));
        Assert.Equal(new[] { 1, 2 }, rows.EnumerateArray().Select(row => row.GetProperty("id").GetInt32()).Order().ToArray());
        Assert.IsType<NotFoundResult>(await products.GetProduct(3, default));
        Assert.IsType<NotFoundResult>(await products.GetProduct(4, default));
        Assert.IsType<NotFoundResult>(await products.GetProduct(5, default));

        var small = Serialize(await products.GetProduct(1, default));
        var large = Serialize(await products.GetProduct(2, default));
        Assert.Equal(small.GetProperty("storefrontProductGroupId").GetInt32(), large.GetProperty("storefrontProductGroupId").GetInt32());
        Assert.Equal("Public paneer", small.GetProperty("name").GetString());
        Assert.Equal("Shared copy", large.GetProperty("description").GetString());
        Assert.Equal("200 g", small.GetProperty("packLabel").GetString());
        Assert.Equal("1 kg", large.GetProperty("packLabel").GetString());
        Assert.Equal(200m, large.GetProperty("price").GetDecimal());
        Assert.Equal("large.webp", large.GetProperty("imageFileName").GetString());
        Assert.Equal("P2", large.GetProperty("sku").GetString());
        Assert.Equal("paneer", large.GetProperty("categorySlug").GetString());
        Assert.Equal("Paneer", large.GetProperty("categoryName").GetString());
        foreach (var key in new[] { "costPrice", "tenantId", "hsnCode", "isOnlineApproved" })
            Assert.False(large.TryGetProperty(key, out _));

        fixture.SignInAsAdmin();
        Assert.True(Serialize(await products.GetProduct(3, default)).TryGetProperty("costPrice", out _));
        Assert.IsType<NotFoundResult>(await fixture.GroupsController.Get(2, default));
        var group = Serialize(await fixture.GroupsController.Get(1, default));
        Assert.Equal(3, group.GetProperty("variants").GetArrayLength());
    }

    [Fact]
    public async Task CategoriesPreferApprovedRepresentativeImages_AndHideInactiveOrEmptyCategories()
    {
        await using var fixture = await Fixture.CreateAsync();
        var db = fixture.Db;
        var fallbackGroup = new StorefrontProductGroup { Id = 5, TenantId = 1, StorefrontCategoryId = 1, DisplayName = "Other paneer" };
        db.StorefrontProductGroups.Add(fallbackGroup);
        db.Products.Add(new Product { Id = 8, TenantId = 1, StorefrontProductGroupId = 5, Name = "Backup", SKU = "P8", IsOnlineApproved = true, Quantity = 3 });
        var representativeImage = Guid.NewGuid();
        var fallbackImage = Guid.NewGuid();
        db.ProductImages.AddRange(new ProductImage { Id = representativeImage, ProductId = 1, IsPrimary = true },
            new ProductImage { Id = fallbackImage, ProductId = 8, IsPrimary = true },
            new ProductImage { Id = Guid.NewGuid(), ProductId = 5, IsPrimary = true });
        await db.SaveChangesAsync();

        fixture.SignInAsAdmin();
        var controller = fixture.CategoriesController;
        var settings = new StorefrontCategoriesController.CategoryInput("Paneer", "paneer", null, 10, true, true, 2);
        Assert.IsType<BadRequestObjectResult>(await controller.Update(1, settings, default));
        Assert.IsType<NotFoundResult>(await controller.Update(3, settings, default));
        Assert.IsType<NoContentResult>(await controller.Update(1, settings with { RepresentativeProductGroupId = 1 }, default));
        Assert.IsType<ConflictObjectResult>(await fixture.GroupsController.Update(1,
            new StorefrontProductGroupsController.GroupInput("Public paneer", 2, null, null, null, null, null), default));
        fixture.SignOut();

        var category = Assert.Single(Serialize(await controller.PublicList(default)).EnumerateArray());
        Assert.Equal("paneer", category.GetProperty("slug").GetString());
        Assert.EndsWith($"/1/{representativeImage:N}.webp", category.GetProperty("primaryImageUrl").GetString()!);
        (await db.Products.SingleAsync(product => product.Id == 1)).IsOnlineApproved = false;
        await db.SaveChangesAsync();
        category = Assert.Single(Serialize(await controller.PublicList(default)).EnumerateArray());
        Assert.EndsWith($"/8/{fallbackImage:N}.webp", category.GetProperty("primaryImageUrl").GetString()!);

        (await db.StorefrontCategories.SingleAsync(value => value.Id == 1)).IsActive = false;
        await db.SaveChangesAsync();
        Assert.Empty(Serialize(await controller.PublicList(default)).EnumerateArray());
        Assert.IsType<NotFoundResult>(await fixture.ProductsController.GetProduct(2, default));
        var pricing = new OrderPricingService(db);
        await Assert.ThrowsAsync<InvalidOperationException>(() => pricing.EnsureOnlineEligibilityAsync(1, [2], default));
        Assert.Equal(200m, (await pricing.PriceAsync(1, [new PricingLineInput { ProductId = 2, Quantity = 1 }], true)).Total);
    }

    [Fact]
    public async Task ValidateApproval_DistinctLabelsAndSameTenant_AreRequired()
    {
        await using var fixture = await Fixture.CreateAsync();
        var db = fixture.Db;
        var service = new ProductService(db);
        var candidate = new Product { Name = "Draft", SKU = "P7", IsOnlineApproved = true };
        await Assert.ThrowsAsync<BusinessConflictException>(() => service.CreateProductAsync(1, candidate));
        candidate.StorefrontProductGroupId = 2;
        await Assert.ThrowsAsync<BusinessConflictException>(() => service.CreateProductAsync(1, candidate));
        candidate.StorefrontProductGroupId = 1;
        await Assert.ThrowsAsync<BusinessConflictException>(() => service.CreateProductAsync(1, candidate));
        candidate.PackLabel = " 200G ";
        await Assert.ThrowsAsync<BusinessConflictException>(() => service.CreateProductAsync(1, candidate));
        candidate.PackLabel = " 750 g ";
        Assert.Equal("750 g", (await service.CreateProductAsync(1, candidate)).PackLabel);
        Assert.False((await service.CreateProductAsync(1, new Product { Name = "New wholesale SKU", SKU = "WH" })).IsOnlineApproved);
    }

    [Fact]
    public async Task StorefrontPricing_EnforcesApproval_WithoutRestrictingAdminOrdersOrLegacySetupCutoff()
    {
        await using var fixture = await Fixture.CreateAsync();
        var db = fixture.Db;
        var pricing = new OrderPricingService(db);
        var orders = new OrderService(db, new InventoryService(db), pricing, new ClientAccountService(db));
        foreach (var id in new[] { 3, 4, 5 })
            await Assert.ThrowsAsync<InvalidOperationException>(() => pricing.PriceAsync(1, [new PricingLineInput { ProductId = id, Quantity = 1 }], true, onlineOnly: true));
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.CreateOrderAsync(1, new MultiOrderRequest
        {
            CustomerName = "Anonymous draft", Items = [new OrderLineRequest { ProductId = 3, Quantity = 1 }]
        }, false, onlineOnly: true));
        Assert.Empty(db.Clients);
        var internalQuote = await pricing.PriceAsync(1, [new PricingLineInput { ProductId = 3, Quantity = 1, UnitPrice = 42 }], true);
        Assert.Equal(42m, internalQuote.Total);

        var legacy = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Storefront:LegacyCatalogueBeforeUtc"] = "2026-01-02T00:00:00Z"
        }).Build();
        var legacyIds = (await new ProductService(db, legacy).GetOnlineProductsAsync(1)).Select(product => product.Id).Order().ToArray();
        Assert.Equal(new[] { 1, 2, 3 }, legacyIds);
        await new OrderPricingService(db, legacy).EnsureOnlineEligibilityAsync(1, [3], default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => new OrderPricingService(db, legacy).EnsureOnlineEligibilityAsync(1, [6], default));
    }

    private static JsonElement Serialize(IActionResult result) => JsonSerializer.SerializeToElement(
        Assert.IsType<OkObjectResult>(result).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private sealed class Fixture(SqliteConnection connection, ApplicationDbContext db, DefaultHttpContext http, ProductImageGallery gallery) : IAsyncDisposable
    {
        public ApplicationDbContext Db => db;
        private CurrentTenantService Tenant => new(new HttpContextAccessor { HttpContext = http });
        public ProductsController ProductsController => new(new ProductService(db), Tenant, gallery) { ControllerContext = new() { HttpContext = http } };
        public StorefrontProductGroupsController GroupsController => new(db, Tenant) { ControllerContext = new() { HttpContext = http } };
        public StorefrontCategoriesController CategoriesController => new(db, Tenant, gallery) { ControllerContext = new() { HttpContext = http } };

        public void SignInAsAdmin() => http.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Role, "Admin"), new Claim("tenant_id", "1")], "test"));
        public void SignOut() => http.User = new ClaimsPrincipal(new ClaimsIdentity());

        public static async Task<Fixture> CreateAsync()
        {
            var connection = new SqliteConnection("DataSource=:memory:");
            await connection.OpenAsync();
            var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options);
            await db.Database.EnsureCreatedAsync();
            db.Tenants.Add(new Tenant { Id = 2, Code = "other", Name = "Other" });
            db.StorefrontCategories.AddRange(
                new StorefrontCategory { Id = 1, TenantId = 1, Name = "Paneer", Slug = "paneer", IsActive = true },
                new StorefrontCategory { Id = 2, TenantId = 1, Name = "Empty", Slug = "empty", IsActive = true },
                new StorefrontCategory { Id = 3, TenantId = 2, Name = "Other tenant", Slug = "paneer", IsActive = true });
            db.StorefrontProductGroups.AddRange(
                new StorefrontProductGroup { Id = 1, TenantId = 1, DisplayName = "Public paneer", StorefrontCategoryId = 1, Description = "Shared copy", FeaturedRank = 2 },
                new StorefrontProductGroup { Id = 2, TenantId = 2, DisplayName = "Other group", StorefrontCategoryId = 3 });
            db.Products.AddRange(Sku(1, 1, 1, "200 g"), Sku(2, 1, 1, "1 kg"), Sku(3, 1, null, null),
                Sku(4, 1, 1, "500 g", active: false), Sku(5, 2, 2, null), Sku(6, 1, null, null));
            await db.SaveChangesAsync();
            var env = WebApplication.CreateBuilder().Environment;
            var media = new ProductMediaStorage(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["ProductMedia:PublicBaseUrl"] = "https://images.example.test/products" }).Build(), env, NullLogger<ProductMediaStorage>.Instance);
            return new Fixture(connection, db, new DefaultHttpContext(), new ProductImageGallery(db, media));
        }

        private static Product Sku(int id, int tenantId, int? groupId, string? label, bool active = true) => new()
        {
            Id = id, TenantId = tenantId, StorefrontProductGroupId = groupId, PackLabel = label, IsActive = active,
            IsOnlineApproved = groupId.HasValue, Name = $"Internal {id}", SKU = $"P{id}", Price = id * 100m,
            CostPrice = 25, Quantity = 7, ImageFileName = id == 2 ? "large.webp" : "small.webp",
            CreatedAt = new DateTime(2026, 1, id == 6 ? 3 : 1, 0, 0, 0, DateTimeKind.Utc)
        };

        public async ValueTask DisposeAsync() { await db.DisposeAsync(); await connection.DisposeAsync(); }
    }
}
