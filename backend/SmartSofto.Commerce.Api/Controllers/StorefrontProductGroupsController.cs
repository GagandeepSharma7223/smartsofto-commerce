using System.ComponentModel.DataAnnotations;
using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure;

namespace SmartSofto.Commerce.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/admin/storefront-product-groups")]
public sealed class StorefrontProductGroupsController(ApplicationDbContext db, ICurrentTenantService tenant) : ControllerBase
{
    public sealed record GroupInput(
        [Required, StringLength(120)] string DisplayName,
        [Range(1, int.MaxValue)] int StorefrontCategoryId,
        [StringLength(4000)] string? Description,
        [StringLength(2000)] string? Ingredients,
        [StringLength(2000)] string? Nutrition,
        [StringLength(2000)] string? StorageInstructions,
        [Range(1, int.MaxValue)] int? FeaturedRank,
        [StringLength(2000)] string? Allergens = null);

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        if (tenant.TenantId is not int tenantId) return Unauthorized();
        return Ok(await db.StorefrontProductGroups.AsNoTracking().Where(group => group.TenantId == tenantId)
            .OrderBy(group => group.DisplayName).ThenBy(group => group.Id).ToListAsync(ct));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id, CancellationToken ct)
    {
        if (tenant.TenantId is not int tenantId) return Unauthorized();
        var group = await db.StorefrontProductGroups.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Id == id, ct);
        if (group is null) return NotFound();
        var variants = await db.Products.AsNoTracking().Where(product => product.TenantId == tenantId && product.StorefrontProductGroupId == id)
            .OrderBy(product => product.Name).Select(product => new { product.Id, product.Name, product.SKU,
                product.Description, product.PackLabel, product.IsOnlineApproved, product.IsActive }).ToListAsync(ct);
        return Ok(new { group, variants });
    }

    [HttpPost]
    public async Task<IActionResult> Create(GroupInput request, CancellationToken ct)
    {
        if (tenant.TenantId is not int tenantId) return Unauthorized();
        if (!await db.StorefrontCategories.AnyAsync(category => category.TenantId == tenantId && category.Id == request.StorefrontCategoryId, ct))
            return BadRequest("Choose a storefront category from this tenant.");
        var group = new StorefrontProductGroup { TenantId = tenantId };
        Apply(group, request);
        db.StorefrontProductGroups.Add(group);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(Get), new { id = group.Id }, group);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, GroupInput request, CancellationToken ct)
    {
        if (tenant.TenantId is not int tenantId) return Unauthorized();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var group = await db.StorefrontProductGroups.SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Id == id, ct);
        if (group is null) return NotFound();
        if (!await db.StorefrontCategories.AnyAsync(category => category.TenantId == tenantId && category.Id == request.StorefrontCategoryId, ct))
            return BadRequest("Choose a storefront category from this tenant.");
        if (group.StorefrontCategoryId != request.StorefrontCategoryId && await db.StorefrontCategories.AnyAsync(category =>
                category.TenantId == tenantId && category.RepresentativeProductGroupId == group.Id, ct))
            return Conflict("Clear this group as the category representative before moving it.");
        Apply(group, request);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return NoContent();
    }

    private static void Apply(StorefrontProductGroup group, GroupInput request)
    {
        group.DisplayName = request.DisplayName.Trim();
        group.StorefrontCategoryId = request.StorefrontCategoryId;
        group.Description = Clean(request.Description);
        group.Ingredients = Clean(request.Ingredients);
        group.Allergens = Clean(request.Allergens);
        group.Nutrition = Clean(request.Nutrition);
        group.StorageInstructions = Clean(request.StorageInstructions);
        group.FeaturedRank = request.FeaturedRank;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
