using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Api.Controllers
{
    [ApiController]
    [Route("api/admin")]
    [Authorize(Roles = "Admin")]
    public class AdminController : ControllerBase
    {
        private readonly IAdminService _adminService;
        private readonly IInvoicePdfService _invoicePdfService;
        private readonly ICurrentTenantService _tenantService;
        private readonly ICurrentUserService _currentUser;

        public AdminController(IAdminService adminService, IInvoicePdfService invoicePdfService, ICurrentTenantService tenantService, ICurrentUserService currentUser)
        {
            _adminService = adminService;
            _invoicePdfService = invoicePdfService;
            _tenantService = tenantService;
            _currentUser = currentUser;
        }

        [HttpGet("orders/{id:int}/handover")]
        [ResponseCache(NoStore = true)]
        public async Task<IActionResult> Handovers(int id, [FromServices] OrderService orders)
        {
            if (_tenantService.TenantId is not int tenant) return Unauthorized();
            var rows = await orders.HandoverHistoryAsync(tenant, id);
            return rows == null ? NotFound() : Ok(rows);
        }

        [HttpPut("orders/{id:int}/handover")]
        public async Task<IActionResult> Handover(int id, HandoverRequest input, [FromServices] OrderService orders)
        {
            if (_tenantService.TenantId is not int tenant || _currentUser.UserId is not string actor) return Unauthorized();
            try
            {
                var result = await orders.UpdateOrderStatusAsync(tenant, id, OrderStatus.OutForDelivery, actor, input);
                return result == null ? NotFound() : Ok(result);
            }
            catch (InvalidOperationException ex) { return BadRequest(ex.Message); }
        }

        [HttpGet("orders/packing")]
        [ResponseCache(NoStore = true)]
        public async Task<IActionResult> Packing([FromQuery] DateOnly? day, [FromServices] OrderService orders) =>
            _tenantService.TenantId is int tenant ? Ok(await orders.PackingAsync(tenant, day)) : Unauthorized();

        [HttpGet("orders/{id:int}/operations")]
        [ResponseCache(NoStore = true)]
        public async Task<IActionResult> Operations(int id, [FromServices] OrderService orders)
        {
            if (_tenantService.TenantId is not int tenant) return Unauthorized();
            var result = await orders.OperationsAsync(tenant, id);
            return result == null ? NotFound() : Ok(result);
        }

        [HttpPost("orders/{id:int}/operations")]
        public async Task<IActionResult> Operation(int id, RecordOperation input, [FromServices] OrderService orders)
        {
            if (_tenantService.TenantId is not int tenant || _currentUser.UserId is not string actor) return Unauthorized();
            try { return await orders.RecordOperationAsync(tenant, id, actor, input) ? NoContent() : NotFound(); }
            catch (InvalidOperationException ex) { return BadRequest(ex.Message); }
        }

        // Summary metrics for dashboard
        [HttpGet("dashboard")]
        public async Task<IActionResult> GetDashboardSummary()
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");
            var summary = await _adminService.GetDashboardSummaryAsync(tenantId.Value);
            return Ok(summary);
        }

        // List orders for admin with optional status filter
        [HttpGet("orders")]
        public async Task<IActionResult> GetOrders([FromQuery] string? status = null, [FromQuery] bool cancellationsOnly = false)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");

            OrderStatus? parsedStatus = null;
            if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<OrderStatus>(status, true, out var parsed))
            {
                parsedStatus = parsed;
            }

            var orders = await _adminService.GetOrdersAsync(tenantId.Value, parsedStatus, cancellationsOnly);
            return Ok(orders);
        }

        [HttpPost("orders/{id:int}/cancellation")]
        public async Task<IActionResult> StartCancellation(int id, RequestCancellation request, [FromServices] IOrderService orders)
        {
            if (_tenantService.TenantId is not int tenantId || _currentUser.UserId is not string userId) return Unauthorized();
            try
            {
                var result = await orders.RequestCancellationAsync(tenantId, id, userId, true, request);
                return result == null ? NotFound() : Ok(result);
            }
            catch (InvalidOperationException ex) { return BadRequest(ex.Message); }
        }

        [HttpPut("orders/{id:int}/cancellation/{requestId:guid}")]
        public async Task<IActionResult> DecideCancellation(int id, Guid requestId, DecideCancellation decision, [FromServices] IOrderService orders)
        {
            if (_tenantService.TenantId is not int tenantId || _currentUser.UserId is not string userId) return Unauthorized();
            try
            {
                var result = await orders.DecideCancellationAsync(tenantId, id, userId, requestId, decision);
                return result == null ? NotFound() : Ok(result);
            }
            catch (InvalidOperationException ex) { return BadRequest(ex.Message); }
        }

        [HttpPost("orders/{id:int}/manual-refunds")]
        public async Task<IActionResult> RecordManualRefund(int id, RecordManualRefund request, [FromServices] OrderService orders)
        {
            if (_tenantService.TenantId is not int tenantId || _currentUser.UserId is not string actor) return Unauthorized();
            try
            {
                var result = await orders.RecordManualRefundAsync(tenantId, id, actor, request);
                return result == null ? NotFound() : Ok(result);
            }
            catch (InvalidOperationException ex) { return BadRequest(ex.Message); }
            catch (Microsoft.EntityFrameworkCore.DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException
                { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
            { return Conflict("This refund request or reference is already recorded. Refresh the cancellation history."); }
        }

        [HttpGet("orders/{id:int}/refunds")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> GetRefunds(int id, [FromServices] IOrderService orders, [FromServices] IOptions<RazorpaySettings> settings)
        {
            if (_tenantService.TenantId is not int tenantId || _currentUser.UserId == null) return Unauthorized();
            var result = await orders.GetRefundsAsync(tenantId, id);
            return result == null ? NotFound() : Ok(result with { SubmissionEnabled = settings.Value.RefundSubmissionEnabled });
        }

        [HttpPost("orders/{id:int}/refunds")]
        public async Task<IActionResult> RequestRefund(int id, RequestOrderRefund request, [FromServices] IOrderService orders,
            [FromServices] IOptions<RazorpaySettings> settings)
        {
            if (_tenantService.TenantId is not int tenantId || _currentUser.UserId is not string userId) return Unauthorized();
            try
            {
                var result = await orders.RequestRefundAsync(tenantId, id, userId, request);
                return result == null ? NotFound() : Ok(result with { SubmissionEnabled = settings.Value.RefundSubmissionEnabled });
            }
            catch (InvalidOperationException ex) { return BadRequest(ex.Message); }
        }

        [HttpPut("orders/{id:int}/refunds/{refundId:guid}/recheck")]
        public async Task<IActionResult> RecheckRefund(int id, Guid refundId, [FromServices] IOrderService orders)
        {
            if (_tenantService.TenantId is not int tenantId || _currentUser.UserId == null) return Unauthorized();
            return await orders.RecheckRefundAsync(tenantId, id, refundId) ? NoContent() : NotFound();
        }

        [HttpPut("orders/{id:int}/delivery-booking")]
        public async Task<IActionResult> RecordDeliveryBooking(int id, DeliveryBookingRequest request, [FromServices] IOrderService orders)
        {
            if (_tenantService.TenantId is not int tenantId) return Unauthorized("Tenant claim missing.");
            try
            {
                var result = await orders.RecordDeliveryBookingAsync(tenantId, id, request);
                return result == null ? NotFound() : Ok(result);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
        }

        // Update order status (admin)
        [HttpPut("orders/{id}/status")]
        public async Task<IActionResult> UpdateOrderStatus(int id, [FromBody] OrderStatus newStatus)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue)
            {
                return Unauthorized("Tenant claim missing.");
            }

            try
            {
                var result = await _adminService.UpdateOrderStatusAsync(tenantId.Value, id, newStatus, _currentUser.UserId);
                if (result == null) return NotFound();
                return Ok(result);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
        }


        [HttpGet("orders/{orderId}/adjustments")]
        public async Task<IActionResult> GetOrderAdjustments(int orderId)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");
            var adjustments = await _adminService.GetOrderAdjustmentsAsync(tenantId.Value, orderId);
            return Ok(adjustments);
        }

    [HttpPost("orders/{orderId}/adjustments")]
        [SmartSofto.Commerce.Api.Services.RequireFinancialOperation]
        public async Task<IActionResult> CreateOrderAdjustment(int orderId, [FromBody] AdminCreateOrderAdjustmentRequest request)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");
            try
            {
                var adjustment = await _adminService.CreateOrderAdjustmentAsync(tenantId.Value, orderId, request);
                return Ok(adjustment);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
        }

        // List invoices (optionally by order)
        [HttpGet("invoices")]
        public async Task<IActionResult> GetInvoices([FromQuery] int? orderId = null, [FromQuery] string? orderNumber = null)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");
            var invoices = await _adminService.GetInvoicesAsync(tenantId.Value, orderId, orderNumber);
            return Ok(invoices);
        }

        // Create invoice/payment record for an order
        [HttpPost("invoices")]
        [SmartSofto.Commerce.Api.Services.RequireFinancialOperation]
        public async Task<IActionResult> CreateInvoice([FromBody] AdminCreateInvoiceRequest request)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");

            try
            {
                var invoice = await _adminService.CreateInvoiceAsync(tenantId.Value, request, _currentUser.UserId);
                return CreatedAtAction(nameof(GetInvoices), new { id = invoice.Id }, invoice);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpGet("clients/{clientId}/consolidated-invoice/preview")]
        public async Task<IActionResult> PreviewConsolidatedInvoice(
            int clientId,
            [FromQuery] DateTime fromDate,
            [FromQuery] DateTime toDate)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");
            try
            {
                return Ok(await _adminService.PreviewConsolidatedInvoiceAsync(tenantId.Value, clientId, fromDate, toDate));
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpPost("clients/{clientId}/consolidated-invoice")]
        [SmartSofto.Commerce.Api.Services.RequireFinancialOperation]
        public async Task<IActionResult> CreateConsolidatedInvoice(int clientId, [FromBody] ConsolidatedInvoiceRequest request)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");
            try
            {
                var invoice = await _adminService.CreateConsolidatedInvoiceAsync(
                    tenantId.Value,
                    clientId,
                    request,
                    _currentUser.UserId);
                return CreatedAtAction(nameof(GetInvoices), new { id = invoice.InvoiceId }, invoice);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpGet("invoices/{invoiceId}/pdf")]
        public async Task<IActionResult> DownloadInvoicePdf(int invoiceId)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");

            try
            {
                var pdf = await _invoicePdfService.GenerateInvoicePdfAsync(tenantId.Value, invoiceId);
                if (pdf == null) return NotFound();

                return File(pdf.Content, pdf.ContentType, pdf.FileName);
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(ex.Message);
            }
        }

        [HttpGet("clients/credit-balances")]
        public async Task<IActionResult> GetClientCreditBalances()
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");
            var balances = await _adminService.GetClientCreditBalancesAsync(tenantId.Value);
            return Ok(balances);
        }

        [HttpGet("clients/{clientId}/credit-balance")]
        public async Task<IActionResult> GetClientCreditBalance(int clientId)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");
            try
            {
                var balance = await _adminService.GetClientCreditBalanceAsync(tenantId.Value, clientId);
                return Ok(balance);
            }
            catch (InvalidOperationException ex)
            {
                return NotFound(ex.Message);
            }
        }

        [HttpGet("clients/{clientId}/credit-ledger")]
        public async Task<IActionResult> GetClientCreditLedger(int clientId)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");
            try
            {
                var ledger = await _adminService.GetClientCreditLedgerAsync(tenantId.Value, clientId);
                return Ok(ledger);
            }
            catch (InvalidOperationException ex)
            {
                return NotFound(ex.Message);
            }
        }

        [HttpPost("clients/{clientId}/advance-payments")]
        [SmartSofto.Commerce.Api.Services.RequireFinancialOperation]
        public async Task<IActionResult> RecordAdvancePayment(int clientId, [FromBody] AdminCreateAdvancePaymentRequest request)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");
            try
            {
                var transaction = await _adminService.RecordAdvancePaymentAsync(tenantId.Value, clientId, request);
                return Ok(transaction);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
        }

        // Monthly revenue series for charts
        [HttpGet("analytics/monthly/{year}")]
        public async Task<IActionResult> GetMonthlyRevenue(int year)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");
            var result = await _adminService.GetMonthlyRevenueAsync(tenantId.Value, year);
            return Ok(result);
        }

        // Total revenue for arbitrary date range
        [HttpGet("analytics/total")]
        public async Task<IActionResult> GetTotalForRange([FromQuery] DateTime startDate, [FromQuery] DateTime endDate)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");

            try
            {
                var total = await _adminService.GetTotalForRangeAsync(tenantId.Value, startDate, endDate);
                return Ok(total);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpGet("clients/{clientId}/ledger")]
        public async Task<IActionResult> GetClientLedger(int clientId, [FromQuery] DateTime? fromDate = null, [FromQuery] DateTime? toDate = null)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");
            if (fromDate.HasValue && toDate.HasValue && fromDate.Value.Date > toDate.Value.Date)
            {
                return BadRequest("fromDate must be on or before toDate.");
            }

            var ledger = await _adminService.GetClientLedgerAsync(tenantId.Value, clientId, fromDate, toDate);
            return ledger == null ? NotFound() : Ok(ledger);
        }

    }
}
