using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using System.Security.Claims;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Application.Exceptions;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Api.Services;

namespace SmartSofto.Commerce.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class ProductsController : ControllerBase
    {
        private readonly IProductService _productService;
        private readonly ICurrentTenantService _tenantService;
        private readonly ProductImageGallery _images;

        public ProductsController(IProductService productService, ICurrentTenantService tenantService, ProductImageGallery images)
        {
            _productService = productService;
            _tenantService = tenantService;
            _images = images;
        }

        [HttpGet]
        public async Task<IActionResult> GetProducts([FromQuery] bool includeInactive = false, CancellationToken ct = default)
        {
            Response.Headers.CacheControl = "no-store";
            if (User.IsInRole("Admin") && !_tenantService.HasTenant) return Unauthorized();
            var tenantId = _tenantService.GetTenantIdOrDefault(1);
            var isAdmin = User.IsInRole("Admin");
            var products = isAdmin ? await _productService.GetProductsAsync(tenantId, includeInactive)
                : await _productService.GetOnlineProductsAsync(tenantId);
            var reads = await _images.ReadListAsync(products, ct);
            return isAdmin ? Ok(reads) : Ok(products.Zip(reads, ToPublic).ToArray());
        }

        [HttpGet("{id}")]
        public async Task<IActionResult> GetProduct(int id, CancellationToken ct)
        {
            Response.Headers.CacheControl = "no-store";
            if (User.IsInRole("Admin") && !_tenantService.HasTenant) return Unauthorized();
            var tenantId = _tenantService.GetTenantIdOrDefault(1);
            var isAdmin = User.IsInRole("Admin");
            var product = isAdmin ? await _productService.GetProductAsync(tenantId, id)
                : await _productService.GetOnlineProductAsync(tenantId, id);
            if (product == null)
            {
                return NotFound();
            }

            var read = await _images.ReadDetailAsync(product, ct);
            return isAdmin ? Ok(read) : Ok(ToPublic(product, read));
        }

        private static PublicProduct ToPublic(Product product, ProductRead media)
        {
            var group = product.StorefrontProductGroup;
            var category = group?.StorefrontCategory;
            return new PublicProduct(product.Id, group?.DisplayName ?? product.Name,
                group is null ? product.Description : group.Description, product.SKU, product.Price, product.GstRate,
                product.Quantity, product.PackLabel, group?.Id, category?.Id, category?.Slug, category?.Name, group?.FeaturedRank,
                group?.Ingredients, group?.Allergens, group?.Nutrition, group?.StorageInstructions,
                media.ImageFileName, media.LegacyImageFileName, media.PrimaryImageUrl, media.Images);
        }

        private sealed record PublicProduct(int Id, string Name, string? Description, string SKU, decimal Price,
            decimal GstRate, decimal Quantity, string? PackLabel, int? StorefrontProductGroupId, int? CategoryId, string? CategorySlug, string? CategoryName,
            int? FeaturedRank, string? Ingredients, string? Allergens, string? Nutrition, string? StorageInstructions, string? ImageFileName,
            string? LegacyImageFileName, string? PrimaryImageUrl, IReadOnlyList<ProductImageView>? Images);

        [Authorize(Roles = "Admin")]
        [HttpPut("{id}")]
        public async Task<IActionResult> PutProduct(int id, Product product, CancellationToken ct, [FromQuery] decimal? expectedQuantity = null)
        {
            if (!product.HasValidPricePrecision()) return BadRequest(Product.PricePrecisionMessage);
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");
            if (id != product.Id)
            {
                return BadRequest();
            }

            await _images.PreserveLegacyReferenceAsync(tenantId.Value, product, ct);
            try
            {
                return await _productService.UpdateProductAsync(tenantId.Value, product, expectedQuantity,
                    User.FindFirstValue(ClaimTypes.NameIdentifier)) ? NoContent() : NotFound();
            }
            catch (BusinessConflictException exception) { return Conflict(exception.Message); }
            catch (Exception exception) when (exception is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure }
                or DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.SerializationFailure } })
            {
                return Conflict("The product changed while you were editing it. Reload it and try again.");
            }
        }

        [Authorize(Roles = "Admin")]
        [HttpPost]
        public async Task<ActionResult<Product>> PostProduct(Product product)
        {
            if (!product.HasValidPricePrecision()) return BadRequest(Product.PricePrecisionMessage);
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");

            try
            {
                var created = await _productService.CreateProductAsync(tenantId.Value, product,
                    User.FindFirstValue(ClaimTypes.NameIdentifier));
                return CreatedAtAction(nameof(GetProduct), new { id = created.Id }, created);
            }
            catch (BusinessConflictException exception) { return Conflict(exception.Message); }
        }

        [Authorize(Roles = "Admin")]
        [HttpPost("{id:int}/images")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(ProductMediaStorage.MaxRequestBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = ProductMediaStorage.MaxRequestBytes)]
        public Task<IActionResult> UploadImages(int id, [FromForm] List<IFormFile> files, CancellationToken ct) =>
            ManageImagesAsync(tenant => _images.UploadAsync(tenant, id, files, ct));

        [Authorize(Roles = "Admin")]
        [HttpPut("{id:int}/images")]
        public Task<IActionResult> OrderImages(int id, ProductImageOrder request, CancellationToken ct) =>
            ManageImagesAsync(tenant => _images.ReorderAsync(tenant, id, request, ct));

        [Authorize(Roles = "Admin")]
        [HttpDelete("{id:int}/images/{imageId:guid}")]
        public Task<IActionResult> RemoveImage(int id, Guid imageId, CancellationToken ct) =>
            ManageImagesAsync(tenant => _images.RemoveAsync(tenant, id, imageId, ct));

        private async Task<IActionResult> ManageImagesAsync(Func<int, Task<IReadOnlyList<ProductImageView>>> operation)
        {
            if (_tenantService.TenantId is not int tenantId)
                return Unauthorized("Tenant claim missing.");
            try
            {
                return Ok(await operation(tenantId));
            }
            catch (ProductMediaException exception)
            {
                return Problem(detail: exception.Message, statusCode: exception.StatusCode);
            }
        }

        [Authorize(Roles = "Admin")]
        [HttpPut("{id}/archive")]
        public async Task<IActionResult> ArchiveProduct(int id)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");

            var archived = await _productService.ArchiveProductAsync(tenantId.Value, id);
            if (!archived)
            {
                return NotFound();
            }

            return NoContent();
        }

        [Authorize(Roles = "Admin")]
        [HttpPut("{id}/restore")]
        public async Task<IActionResult> RestoreProduct(int id)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");

            var restored = await _productService.RestoreProductAsync(tenantId.Value, id);
            if (!restored)
            {
                return NotFound();
            }

            return NoContent();
        }

        [Authorize(Roles = "Admin")]
        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteProduct(int id)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");

            try
            {
                var deleted = await _productService.DeleteProductAsync(tenantId.Value, id);
                if (!deleted)
                {
                    return NotFound();
                }

                return NoContent();
            }
            catch (BusinessConflictException ex)
            {
                return Conflict(ex.Message);
            }
        }
    }
}
