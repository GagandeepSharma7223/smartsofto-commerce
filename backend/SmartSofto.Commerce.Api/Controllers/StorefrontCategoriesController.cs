using System.ComponentModel.DataAnnotations;
using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Api.Services;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Api.Controllers;

[ApiController]
public sealed class StorefrontCategoriesController(ApplicationDbContext db, ICurrentTenantService tenant, ProductImageGallery gallery) : ControllerBase
{
    public sealed record CategoryInput([Required, StringLength(120)] string Name,
        [Required, StringLength(80), RegularExpression("[a-z0-9]+(?:-[a-z0-9]+)*")] string Slug,
        [StringLength(1000)] string? Description, [Range(0, int.MaxValue)] int SortOrder,
        bool IsActive, bool ShowOnHomepage, [Range(1, int.MaxValue)] int? RepresentativeProductGroupId);

    private sealed record PublicCategory(int Id, string Name, string Slug, string? Description,
        int SortOrder, bool ShowOnHomepage, string? PrimaryImageUrl);

    [AllowAnonymous]
    [HttpGet("/api/storefront/categories")]
    public async Task<IActionResult> PublicList(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        var tenantId = tenant.GetTenantIdOrDefault(1);
        var products = await db.Products.AsNoTracking().Where(product => product.TenantId == tenantId).OnlineEligible(null)
            .Include(product => product.StorefrontProductGroup).ToListAsync(ct);
        var byCategory = products.ToLookup(product => product.StorefrontProductGroup!.StorefrontCategoryId);
        var categoryIds = byCategory.Select(items => items.Key).ToArray();
        var categories = await Sorted(tenantId).Where(category => category.IsActive && categoryIds.Contains(category.Id)).ToListAsync(ct);
        var photos = (await gallery.ReadListAsync(products, ct)).Where(product => product.PrimaryImageUrl is not null)
            .ToDictionary(product => product.Id, product => product.PrimaryImageUrl);
        return Ok(categories.Select(category => new PublicCategory(category.Id, category.Name, category.Slug, category.Description,
            category.SortOrder, category.ShowOnHomepage, byCategory[category.Id].Where(product => photos.ContainsKey(product.Id))
                .OrderByDescending(product => product.StorefrontProductGroupId == category.RepresentativeProductGroupId)
                .ThenByDescending(product => product.Quantity > 0).ThenBy(product => product.Id)
                .Select(product => photos[product.Id]).FirstOrDefault())).ToArray());
    }

    [Authorize(Roles = "Admin")]
    [HttpGet("/api/admin/storefront-categories")]
    public async Task<IActionResult> AdminList(CancellationToken ct)
    {
        if (tenant.TenantId is not int tenantId) return Unauthorized();
        return Ok(await Sorted(tenantId).ToListAsync(ct));
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("/api/admin/storefront-categories")]
    public async Task<IActionResult> Create(CategoryInput request, CancellationToken ct)
    {
        if (tenant.TenantId is not int tenantId) return Unauthorized();
        if (request.RepresentativeProductGroupId.HasValue) return BadRequest("Save the category and assign a group to it first.");
        if (await Sorted(tenantId).AnyAsync(category => category.Slug == request.Slug, ct)) return Conflict("That category slug is already in use.");
        var category = new StorefrontCategory { TenantId = tenantId };
        Apply(category, request);
        db.StorefrontCategories.Add(category);
        await db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, category);
    }

    [Authorize(Roles = "Admin")]
    [HttpPut("/api/admin/storefront-categories/{id:int}")]
    public async Task<IActionResult> Update(int id, CategoryInput request, CancellationToken ct)
    {
        if (tenant.TenantId is not int tenantId) return Unauthorized();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var category = await db.StorefrontCategories.SingleOrDefaultAsync(value => value.TenantId == tenantId && value.Id == id, ct);
        if (category is null) return NotFound();
        if (await Sorted(tenantId).AnyAsync(value => value.Slug == request.Slug && value.Id != id, ct)) return Conflict("That category slug is already in use.");
        if (request.RepresentativeProductGroupId is int groupId && !await db.StorefrontProductGroups.AnyAsync(group =>
                group.Id == groupId && group.TenantId == tenantId && group.StorefrontCategoryId == id, ct))
            return BadRequest("The representative group must belong to this category.");
        Apply(category, request);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return NoContent();
    }

    private IOrderedQueryable<StorefrontCategory> Sorted(int tenantId) => db.StorefrontCategories.AsNoTracking()
        .Where(category => category.TenantId == tenantId).OrderBy(category => category.SortOrder).ThenBy(category => category.Id);

    private static void Apply(StorefrontCategory category, CategoryInput input)
    {
        category.Name = input.Name.Trim();
        category.Slug = input.Slug;
        category.Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
        category.SortOrder = input.SortOrder;
        category.IsActive = input.IsActive;
        category.ShowOnHomepage = input.ShowOnHomepage;
        category.RepresentativeProductGroupId = input.RepresentativeProductGroupId;
    }
}
