using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Application.Exceptions;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Api.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = "Admin")]
    public class SalesController : ControllerBase
    {
        private readonly ISaleService _saleService;

        public SalesController(ISaleService saleService)
        {
            _saleService = saleService;
        }

        // GET: api/Sales
        [HttpGet]
        public async Task<ActionResult<IEnumerable<Sale>>> GetSales()
        {
            var sales = await _saleService.GetAllSalesAsync();
            return Ok(sales);
        }

        // GET: api/Sales/5
        [HttpGet("{id}")]
        public async Task<ActionResult<Sale>> GetSale(int id)
        {
            var sale = await _saleService.GetSaleByIdAsync(id);
            if (sale == null)
                return NotFound();

            return Ok(sale);
        }

        // GET: api/Sales/invoice/INV-20240422-0001
        [HttpGet("invoice/{invoiceNumber}")]
        public async Task<ActionResult<Sale>> GetSaleByInvoiceNumber(string invoiceNumber)
        {
            var sale = await _saleService.GetSaleByInvoiceNumberAsync(invoiceNumber);
            if (sale == null)
                return NotFound();

            return Ok(sale);
        }

        // GET: api/Sales/client/5
        [HttpGet("client/{clientId}")]
        public async Task<ActionResult<IEnumerable<Sale>>> GetClientSales(int clientId)
        {
            var sales = await _saleService.GetClientSalesAsync(clientId);
            return Ok(sales);
        }

        // GET: api/Sales/daterange?startDate=2024-04-01&endDate=2024-04-30
        [HttpGet("daterange")]
        public async Task<ActionResult<IEnumerable<Sale>>> GetSalesByDateRange(
            [FromQuery] DateTime startDate,
            [FromQuery] DateTime endDate)
        {
            var sales = await _saleService.GetSalesByDateRangeAsync(startDate, endDate);
            return Ok(sales);
        }

        // POST: api/Sales
        [HttpPost]
        [SmartSofto.Commerce.Api.Services.RequireFinancialOperation]
        public async Task<ActionResult<Sale>> CreateSale(CreateSaleRequest request)
        {
            if (request.SaleItems?.Any(item => item is null) != false)
                return BadRequest("Valid sale items are required.");
            try
            {
                var createdSale = await _saleService.CreateSaleAsync(new Sale
                {
                    ClientId = request.ClientId, SubTotal = request.SubTotal, TaxAmount = request.TaxAmount,
                    DiscountAmount = request.DiscountAmount, TotalAmount = request.TotalAmount,
                    PaidAmount = request.PaidAmount, PaymentStatus = request.PaymentStatus, PaymentMethod = request.PaymentMethod,
                    DueDate = request.DueDate, Notes = request.Notes,
                    SaleItems = request.SaleItems.Select(item => new SaleItem
                    {
                        ProductId = item.ProductId, Quantity = item.Quantity,
                        UnitPrice = item.UnitPrice, TotalPrice = item.TotalPrice
                    }).ToList()
                });
                return CreatedAtAction(nameof(GetSale), new { id = createdSale.Id }, new
                {
                    createdSale.Id, createdSale.TenantId, createdSale.ClientId, createdSale.SaleDate,
                    createdSale.InvoiceNumber, createdSale.SubTotal, createdSale.TaxAmount, createdSale.DiscountAmount,
                    createdSale.TotalAmount, createdSale.AmountWithoutTax, createdSale.PaymentStatus, createdSale.PaymentMethod,
                    createdSale.PaidAmount, createdSale.RemainingAmount, createdSale.TransactionReference, createdSale.PaymentDate,
                    createdSale.DueDate, createdSale.CreatedAt, createdSale.UpdatedAt, createdSale.Notes,
                    SaleItems = createdSale.SaleItems.Select(item => new
                    {
                        item.Id, item.SaleId, item.ProductId, item.Quantity, item.UnitPrice, item.TotalPrice
                    })
                });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
        }

        // PUT: api/Sales/5
        [HttpPut("{id}")]
        public async Task<IActionResult> UpdateSale(int id, UpdateSaleRequest request, [FromServices] ICurrentTenantService tenant)
        {
            if (tenant.TenantId is not int tenantId) return Unauthorized("Tenant claim missing.");
            return await _saleService.UpdateSaleAsync(tenantId, id, request) ? NoContent() : NotFound();
        }

        // DELETE: api/Sales/5
        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteSale(int id)
        {
            try
            {
                var result = await _saleService.DeleteSaleAsync(id);
                if (!result)
                    return NotFound();

                return NoContent();
            }
            catch (BusinessConflictException ex)
            {
                return Conflict(ex.Message);
            }
        }

        // POST: api/Sales/5/payment
        [HttpPost("{id}/payment")]
        [SmartSofto.Commerce.Api.Services.RequireFinancialOperation]
        public async Task<ActionResult<Sale>> ProcessPayment(
            int id,
            [FromBody] PaymentRequest payment)
        {
            try
            {
                var updatedSale = await _saleService.ProcessPaymentAsync(
                    id,
                    payment.Amount,
                    payment.PaymentMethod,
                    payment.TransactionReference);

                return Ok(updatedSale);
            }
            catch (KeyNotFoundException)
            {
                return NotFound();
            }
            catch (Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }

        // PUT: api/Sales/5/status
        [HttpPut("{id}/status")]
        public async Task<ActionResult<Sale>> UpdatePaymentStatus(
            int id,
            [FromBody] StatusUpdateRequest request)
        {
            try
            {
                var updatedSale = await _saleService.UpdatePaymentStatusAsync(id, request.Status);
                return Ok(updatedSale);
            }
            catch (KeyNotFoundException)
            {
                return NotFound();
            }
            catch (Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }

        // GET: api/Sales/overdue
        [HttpGet("overdue")]
        public async Task<ActionResult<IEnumerable<Sale>>> GetOverdueSales()
        {
            var sales = await _saleService.GetOverdueSalesAsync();
            return Ok(sales);
        }

        // GET: api/Sales/total?startDate=2024-04-01&endDate=2024-04-30
        [HttpGet("total")]
        public async Task<ActionResult<decimal>> GetTotalSales(
            [FromQuery] DateTime startDate,
            [FromQuery] DateTime endDate)
        {
            var total = await _saleService.GetTotalSalesForPeriodAsync(startDate, endDate);
            return Ok(total);
        }

        // GET: api/Sales/client/5/total
        [HttpGet("client/{clientId}/total")]
        public async Task<ActionResult<decimal>> GetClientTotalPurchases(int clientId)
        {
            var total = await _saleService.GetClientTotalPurchasesAsync(clientId);
            return Ok(total);
        }

        [HttpGet("monthly/{year}")]
        public async Task<ActionResult<Dictionary<string, decimal>>> GetMonthlySales(int year)
        {
            var monthlySales = await _saleService.GetMonthlySalesAsync(year);
            return Ok(monthlySales);
        }

        [HttpGet("monthly/{year}/by-product")]
        public async Task<ActionResult<Dictionary<string, Dictionary<string, decimal>>>> GetMonthlySalesByProduct(int year)
        {
            var monthlySales = await _saleService.GetMonthlySalesByProductAsync(year);
            return Ok(monthlySales);
        }

        [HttpGet("monthly/{year}/by-client")]
        public async Task<ActionResult<Dictionary<string, Dictionary<string, decimal>>>> GetMonthlySalesByClient(int year)
        {
            var monthlySales = await _saleService.GetMonthlySalesByClientAsync(year);
            return Ok(monthlySales);
        }

        [HttpGet("analysis/{year}")]
        public async Task<ActionResult<SalesAnalysis>> GetSalesAnalysis(int year)
        {
            var analysis = await _saleService.GetSalesAnalysisAsync(year);
            return Ok(analysis);
        }
    }

    public sealed record CreateSaleRequest(int ClientId, decimal SubTotal, decimal TaxAmount,
        decimal DiscountAmount, decimal TotalAmount, List<CreateSaleLine> SaleItems,
        decimal PaidAmount = 0, string PaymentStatus = "Unpaid", string PaymentMethod = "Cash",
        DateTime? DueDate = null, [StringLength(500)] string? Notes = null);

    public sealed record CreateSaleLine(int ProductId, decimal Quantity, decimal UnitPrice, decimal TotalPrice);

    public class PaymentRequest
    {
        public decimal Amount { get; set; }
        public string PaymentMethod { get; set; } = "Cash";
        public string? TransactionReference { get; set; }
    }

    public class StatusUpdateRequest
    {
        public string Status { get; set; } = string.Empty;
    }
}
