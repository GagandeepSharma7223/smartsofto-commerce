using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SmartSofto.Commerce.Api.Controllers;
using SmartSofto.Commerce.Api.Services;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Identity;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Api.Tests;

public class CustomerInvoiceDownloadTests
{
    [Theory]
    [InlineData(1, "buyer", 10, 101)] // Root invoice, even with a legacy payment row.
    [InlineData(1, "buyer", 20, 201)] // Own consolidated invoice.
    [InlineData(1, "buyer", 11, null)] // Same tenant, different customer.
    [InlineData(2, "buyer", 10, null)] // Same user claim, wrong tenant.
    [InlineData(1, "buyer", 12, null)] // Only a hidden payment record.
    [InlineData(1, "buyer", 13, null)] // Root is explicitly a payment source.
    [InlineData(1, "buyer", 21, null)] // Consolidated invoice includes another customer's order.
    [InlineData(1, "buyer", 999, null)]
    [InlineData(null, "buyer", 10, null)]
    [InlineData(1, null, 10, null)]
    public async Task DownloadsOnlyTheEligibleInvoiceForTheSignedInCustomer(int? tenantId, string? userId, int orderId, int? invoiceId)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options);
        await context.Database.EnsureCreatedAsync();
        await SeedAsync(context);

        var claims = new List<Claim>();
        if (orderId == 11) claims.Add(new Claim(ClaimTypes.Role, "Admin"));
        if (tenantId.HasValue) claims.Add(new Claim("tenant_id", tenantId.Value.ToString()));
        if (userId != null) claims.Add(new Claim(ClaimTypes.NameIdentifier, userId));
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")) };
        var accessor = new HttpContextAccessor { HttpContext = http };
        var controller = new OrdersController(
            new OrderService(context, new InventoryService(context), new OrderPricingService(context), new ClientAccountService(context)),
            new CurrentTenantService(accessor), new CurrentUserService(accessor),
            new ContactVerificationPolicy(context, Options.Create(new ContactVerificationSettings())));
        var pdf = new RecordingPdfService();

        var result = await controller.DownloadInvoicePdf(orderId, pdf);
        if (invoiceId.HasValue)
        {
            var file = Assert.IsType<FileContentResult>(result);
            Assert.Equal("application/pdf", file.ContentType);
            Assert.Equal("invoice.pdf", file.FileDownloadName);
            Assert.Equal((tenantId!.Value, invoiceId.Value), Assert.Single(pdf.Calls));
        }
        else
        {
            if (!tenantId.HasValue || userId == null) Assert.IsType<UnauthorizedResult>(result);
            else Assert.IsType<NotFoundResult>(result);
            Assert.Empty(pdf.Calls);
        }
    }

    [Fact]
    public async Task FieldbookPdfRecovery()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        await SeedAsync(db);
        var previous = await db.Invoices.AsNoTracking().OrderBy(i => i.Id).Select(i => i.Id).ToArrayAsync();
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] {
            new Claim("tenant_id", "1"), new Claim(ClaimTypes.NameIdentifier, "buyer")
        }, "Test")) };
        var accessor = new HttpContextAccessor { HttpContext = http };
        var controller = new OrdersController(
            new OrderService(db, new InventoryService(db), new OrderPricingService(db), new ClientAccountService(db)),
            new CurrentTenantService(accessor), new CurrentUserService(accessor),
            new ContactVerificationPolicy(db, Options.Create(new ContactVerificationSettings())));
        var pdf = new RecordingPdfService { Unavailable = true };
        Assert.IsType<ConflictObjectResult>(await controller.DownloadInvoicePdf(10, pdf));
        pdf.Unavailable = false;
        var retry = Assert.IsType<FileContentResult>(await controller.DownloadInvoicePdf(10, pdf));
        Assert.Equal("application/pdf", retry.ContentType);
        Assert.Equal(new[] { (1, 101), (1, 101) }, pdf.Calls);
        Assert.Equal(previous, await db.Invoices.AsNoTracking().OrderBy(i => i.Id).Select(i => i.Id).ToArrayAsync());
    }

    [Fact]
    public void DownloadRouteRequiresAuthentication()
    {
        Assert.NotEmpty(typeof(OrdersController).GetCustomAttributes(typeof(AuthorizeAttribute), true));
        Assert.Empty(typeof(OrdersController).GetMethod(nameof(OrdersController.DownloadInvoicePdf))!
            .GetCustomAttributes(typeof(AllowAnonymousAttribute), true));
    }

    internal static async Task SeedAsync(ApplicationDbContext context)
    {
        var now = DateTime.UtcNow;
        context.Tenants.Add(new Tenant { Id = 2, Code = "other", Name = "Other tenant" });
        context.Users.Add(new ApplicationUser { Id = "buyer", TenantId = 1 });
        context.Clients.AddRange(
            new Client { Id = 1, TenantId = 1, UserId = "buyer", Name = "Buyer", ReferenceName = "Buyer" },
            new Client { Id = 2, TenantId = 1, Name = "Other customer", ReferenceName = "Other" });
        context.Products.Add(new Product { Id = 1, TenantId = 1, Name = "Product", SKU = "SKU1" });
        var orders = new[] { (10, 1), (11, 2), (12, 1), (13, 1), (20, 1), (21, 1), (22, 2) };
        context.Orders.AddRange(orders.Select(pair => new Order
        {
            Id = pair.Item1, ClientId = pair.Item2, TenantId = 1, ProductId = 1, OrderNumber = $"ORD{pair.Item1}",
            Quantity = 1, UnitPrice = 100, TotalAmount = 100, OrderDate = now.Date, CreatedAt = now
        }));
        Invoice Invoice(int id, int orderId, bool billing = true, int minute = 0) => new()
        {
            Id = id, OrderId = orderId, TenantId = 1, InvoiceNumber = $"INV{id}", Amount = 100,
            IsBillingDocument = billing, InvoiceDate = now.Date, CreatedAt = now.AddMinutes(minute), CreatedUtc = now.AddMinutes(minute)
        };
        context.Invoices.AddRange(
            Invoice(101, 10), Invoice(102, 10, minute: 1), Invoice(111, 11),
            Invoice(121, 12, billing: false), Invoice(131, 13), Invoice(132, 13, minute: 1),
            new Invoice { Id = 201, ClientId = 1, TenantId = 1, InvoiceNumber = "CON201", IsConsolidated = true, Amount = 100 },
            new Invoice { Id = 211, ClientId = 1, TenantId = 1, InvoiceNumber = "CON211", IsConsolidated = true, Amount = 200 });
        context.InvoicePaymentAllocations.Add(new InvoicePaymentAllocation
        {
            TenantId = 1, ClientId = 1, TargetInvoiceId = 132, SourcePaymentInvoiceId = 131,
            Amount = 100, EffectiveDate = now.Date, CreatedUtc = now
        });
        context.ConsolidatedInvoiceOrders.AddRange(
            new ConsolidatedInvoiceOrder { TenantId = 1, OrderId = 20, InvoiceId = 201 },
            new ConsolidatedInvoiceOrder { TenantId = 1, OrderId = 21, InvoiceId = 211 },
            new ConsolidatedInvoiceOrder { TenantId = 1, OrderId = 22, InvoiceId = 211 });
        await context.SaveChangesAsync();
    }

    private sealed class RecordingPdfService : IInvoicePdfService
    {
        public bool Unavailable { get; set; }
        public List<(int Tenant, int Invoice)> Calls { get; } = [];

        public Task<InvoicePdfResult?> GenerateInvoicePdfAsync(int tenantId, int invoiceId)
        {
            Calls.Add((tenantId, invoiceId));
            if (Unavailable) throw new InvalidOperationException("Fixture PDF renderer unavailable.");
            return Task.FromResult<InvoicePdfResult?>(new InvoicePdfResult
            {
                Content = "%PDF-test"u8.ToArray(), InvoiceNumber = "INV", SellerBusinessName = "FreshMooz", FileName = "invoice.pdf"
            });
        }
    }
}
