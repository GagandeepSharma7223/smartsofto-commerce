using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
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
        public async Task<ActionResult<IEnumerable<ProductRead>>> GetProducts([FromQuery] bool includeInactive = false, CancellationToken ct = default)
        {
            var tenantId = _tenantService.GetTenantIdOrDefault(1);
            var canSeeInactive = includeInactive && User.IsInRole("Admin");
            var products = await _productService.GetProductsAsync(tenantId, canSeeInactive);
            return Ok(await _images.ReadListAsync(products, ct));
        }

        [HttpGet("{id}")]
        public async Task<ActionResult<ProductRead>> GetProduct(int id, CancellationToken ct)
        {
            var tenantId = _tenantService.GetTenantIdOrDefault(1);
            var product = await _productService.GetProductAsync(tenantId, id);
            if (product == null)
            {
                return NotFound();
            }

            return Ok(await _images.ReadDetailAsync(product, ct));
        }

        [Authorize(Roles = "Admin")]
        [HttpPut("{id}")]
        public async Task<IActionResult> PutProduct(int id, Product product, CancellationToken ct)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");
            if (id != product.Id)
            {
                return BadRequest();
            }

            await _images.PreserveLegacyReferenceAsync(tenantId.Value, product, ct);
            var updated = await _productService.UpdateProductAsync(tenantId.Value, product);
            if (!updated)
            {
                return NotFound();
            }

            return NoContent();
        }

        [Authorize(Roles = "Admin")]
        [HttpPost]
        public async Task<ActionResult<Product>> PostProduct(Product product)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");

            var created = await _productService.CreateProductAsync(tenantId.Value, product);
            return CreatedAtAction(nameof(GetProduct), new { id = created.Id }, created);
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
