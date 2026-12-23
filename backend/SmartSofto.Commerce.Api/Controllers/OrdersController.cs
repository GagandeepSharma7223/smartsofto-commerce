using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Application.Exceptions;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Api.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class OrdersController : ControllerBase
    {
        private readonly IOrderService _orderService;
        private readonly ICurrentTenantService _tenantService;
        private readonly ICurrentUserService _currentUser;
        private readonly ContactVerificationPolicy _contactVerification;

        public OrdersController(IOrderService orderService, ICurrentTenantService tenantService, ICurrentUserService currentUser,
            ContactVerificationPolicy contactVerification)
        {
            _orderService = orderService;
            _tenantService = tenantService;
            _currentUser = currentUser;
            _contactVerification = contactVerification;
        }

        [HttpGet]
        public async Task<ActionResult<IEnumerable<OrderViewModel>>> GetOrders()
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");

            var isAdmin = _currentUser.IsInRole("Admin");
            var orders = await _orderService.GetOrdersAsync(tenantId.Value, _currentUser.UserId, isAdmin);
            return Ok(orders);
        }

        [HttpGet("{id}")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<ActionResult<OrderViewModel>> GetOrder(int id)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");

            var isAdmin = _currentUser.IsInRole("Admin");
            var order = await _orderService.GetOrderAsync(tenantId.Value, id, _currentUser.UserId, isAdmin);
            if (order == null) return NotFound();
            return Ok(order);
        }

        [HttpGet("{id:int}/items/cancellation")]
        [Authorize(Roles = "User,Admin")]
        [ResponseCache(NoStore = true)]
        public Task<IActionResult> Items(int id, [FromServices] OrderService service) => ChangeLine(id, null, service);

        [HttpPost("{id:int}/items/cancellation")]
        [Authorize(Roles = "User,Admin")]
        public Task<IActionResult> ChangeItem(int id, LineRequest input, [FromServices] OrderService service) =>
            ChangeLine(id, input, service);

        private async Task<IActionResult> ChangeLine(int id, LineRequest? input, OrderService service)
        {
            if (_tenantService.TenantId is not int tenant || _currentUser.UserId is not string actor) return Unauthorized();
            try
            {
                var result = await service.LineChangeAsync(tenant, id, actor, _currentUser.IsInRole("Admin"), input);
                return result == null ? NotFound() : Ok(result);
            }
            catch (InvalidOperationException ex) { return BadRequest(ex.Message); }
        }

        [HttpGet("{id:int}/cancellation")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> GetCancellation(int id)
        {
            if (_tenantService.TenantId is not int tenantId || _currentUser.UserId is not string userId) return Unauthorized();
            var result = await _orderService.GetCancellationAsync(tenantId, id, userId, _currentUser.IsInRole("Admin"));
            return result == null ? NotFound() : Ok(result);
        }

        [HttpPost("{id:int}/cancellation")]
        [Authorize(Roles = "User")]
        public async Task<IActionResult> RequestCancellation(int id, RequestCancellation request)
        {
            if (_tenantService.TenantId is not int tenantId || _currentUser.UserId is not string userId) return Unauthorized();
            try
            {
                var result = await _orderService.RequestCancellationAsync(tenantId, id, userId, false, request);
                return result == null ? NotFound() : Ok(result);
            }
            catch (InvalidOperationException ex) { return BadRequest(ex.Message); }
        }

        [HttpGet("{id:int}/invoice/pdf")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> DownloadInvoicePdf(int id, [FromServices] IInvoicePdfService invoicePdfService, [FromQuery] int? receiptId = null)
        {
            if (_tenantService.TenantId is not int tenantId || string.IsNullOrWhiteSpace(_currentUser.UserId))
                return Unauthorized();

            var order = await _orderService.GetOrderAsync(tenantId, id, _currentUser.UserId, isAdmin: false, includeDeliveryPhone: false);
            if (order == null) return NotFound();
            if (receiptId.HasValue && !order.Payments.Any(p => p.IsReceipt && p.InvoiceId == receiptId)) return NotFound();
            if ((receiptId ?? order.DownloadableInvoiceId) is not int invoiceId) return NotFound();

            try
            {
                var pdf = await invoicePdfService.GenerateInvoicePdfAsync(tenantId, invoiceId);
                return pdf == null ? NotFound() : File(pdf.Content, pdf.ContentType, pdf.FileName);
            }
            catch (InvalidOperationException)
            {
                return Conflict("Invoice PDF is currently unavailable.");
            }
        }

        [AllowAnonymous]
        [HttpPost("price")]
        [RequestSizeLimit(65536)]
        public async Task<ActionResult<CartPriceViewModel>> PriceCart([FromBody] PriceCartRequest request)
        {
            try
            {
                var tenantId = _tenantService.GetTenantIdOrDefault(1);
                if (request.ShippingAddressId.HasValue && !_tenantService.HasTenant) return Unauthorized();
                var onlineOnly = !_currentUser.IsInRole("Admin");
                if (onlineOnly) request.DeliveryMethod ??= DeliveryPinSettings.FlexibleOption.Method;
                var response = await _orderService.PriceCartAsync(tenantId, request, onlineOnly, _currentUser.UserId);
                return Ok(response);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        [SmartSofto.Commerce.Api.Services.RequireFinancialOperation]
        public async Task<ActionResult> CreateOrder([FromBody] MultiOrderRequest request)
        {
            try
            {
                if (_tenantService.TenantId is not int tenantId) return Unauthorized("Tenant claim missing.");
                if (!_currentUser.IsInRole("Admin")) return Forbid();
                var result = await _orderService.CreateOrderAsync(tenantId, request, allowBackdating: true);

                var isMulti = (request.Items != null && request.Items.Count > 0) || (request.Lines != null && request.Lines.Count > 0);
                if (isMulti)
                {
                    return CreatedAtAction(nameof(GetOrder), new { id = result.Id }, new
                    {
                        result.Id,
                        result.OrderNumber,
                        result.ClientId,
                        ClientName = result.ClientName,
                        result.TotalAmount,
                        result.Status,
                        result.PaymentMethod,
                        result.AmountPaid,
                        InvoiceId = result.InvoiceId,
                        InvoiceNumber = result.InvoiceNumber,
                        InvoiceStatus = result.InvoiceStatus,
                        result.CreatedAt,
                        Items = result.Items.Select(i => new
                        {
                            i.ProductId,
                            i.ProductName,
                            i.Quantity,
                            i.UnitPrice,
                            i.LineTotal
                        })
                    });
                }

                return CreatedAtAction(nameof(GetOrder), new { id = result.Id }, new
                {
                    result.Id,
                    result.OrderNumber,
                    result.ClientId,
                    ClientName = result.ClientName,
                    result.ProductId,
                    ProductName = result.ProductName,
                    result.Quantity,
                    result.UnitPrice,
                    result.TotalAmount,
                    result.Status,
                    result.Notes,
                    result.PaymentMethod,
                    InvoiceId = result.InvoiceId,
                    InvoiceNumber = result.InvoiceNumber,
                    InvoiceStatus = result.InvoiceStatus,
                    result.CreatedAt
                });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
            catch
            {
                return StatusCode(500, "An error occurred while creating the order");
            }
        }

        [Authorize(Roles = "Admin")]
        [HttpPut("{id}")]
        public async Task<IActionResult> UpdateOrder(int id, UpdateOrderRequest request)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");

            var updated = await _orderService.UpdateOrderAsync(tenantId.Value, id, request);
            return updated ? NoContent() : NotFound();
        }

        [Authorize(Roles = "Admin")]
        [HttpPut("{id}/status")]
        public async Task<IActionResult> UpdateOrderStatus(int id, [FromBody] OrderStatus newStatus)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue)
            {
                return Unauthorized("Tenant claim missing.");
            }

            try
            {
                var result = await _orderService.UpdateOrderStatusAsync(tenantId.Value, id, newStatus, _currentUser.UserId);
                if (result == null) return NotFound();
                return Ok(result);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteOrder(int id)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue)
            {
                return Unauthorized("Tenant claim missing.");
            }

            try
            {
                var deleted = await _orderService.DeleteOrderAsync(tenantId.Value, id, _currentUser.UserId);
                if (!deleted) return NotFound();
                return NoContent();
            }
            catch (BusinessConflictException ex)
            {
                return Conflict(ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
        }
    }
}
