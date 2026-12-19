using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Infrastructure.Tests
{
    public class AdminServiceConsolidatedInvoiceTests
    {
        [Fact]
        public async Task PreviewAndCreate_CombineOrdersUsingStoredSnapshotValuesAndGstTotals()
        {
            var (context, service, from, to) = await BuildServiceAsync();
            await using (context)
            {
                var product = await context.Products.SingleAsync();
                product.Name = "Changed product";
                product.Price = 9999m;
                product.GstRate = 28m;
                product.HsnCode = "CHANGED";
                await context.SaveChangesAsync();

                var preview = await service.PreviewConsolidatedInvoiceAsync(1, 1, from, to);
                var created = await service.CreateConsolidatedInvoiceAsync(1, 1, new ConsolidatedInvoiceRequest
                {
                    FromDate = from,
                    ToDate = to
                }, null);

                Assert.Equal(2, preview.Lines.Count);
                Assert.Equal(new[] { "Paneer snapshot", "Curd snapshot" }, preview.Lines.Select(line => line.ProductName));
                Assert.Equal(new[] { "ORD-1", "ORD-2" }, preview.Lines.Select(line => line.OrderNumber));
                Assert.Equal(300m, preview.TaxableAmount);
                Assert.Equal(9m, preview.CgstAmount);
                Assert.Equal(9m, preview.SgstAmount);
                Assert.Equal(18m, preview.IgstAmount);
                Assert.Equal(336m, preview.TotalAmount);
                Assert.Equal(preview.TotalAmount, created.TotalAmount);
                Assert.Equal(2, await context.ConsolidatedInvoiceOrders.CountAsync());
                Assert.True((await context.Invoices.SingleAsync(i => i.IsConsolidated)).OrderId is null);
            }
        }

        [Fact]
        public async Task Create_DoesNotAllowTheSameOrderToBeBilledTwice()
        {
            var (context, service, from, to) = await BuildServiceAsync();
            await using (context)
            {
                var request = new ConsolidatedInvoiceRequest { FromDate = from, ToDate = to };
                await service.CreateConsolidatedInvoiceAsync(1, 1, request, null);

                var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    service.CreateConsolidatedInvoiceAsync(1, 1, request, null));

                Assert.Contains("No eligible unbilled orders", error.Message);
                Assert.Single(await context.Invoices.Where(i => i.IsConsolidated).ToListAsync());
            }
        }

        [Fact]
        public async Task EarlierOrderAllocationCountsOnceInConsolidatedInvoiceAndPdf()
        {
            var (context, service, from, to) = await BuildServiceAsync();
            await using (context)
            {
                context.Invoices.Add(new Invoice { TenantId = 1, OrderId = 1, InvoiceNumber = "ROOT-1",
                    Amount = 112m, IsBillingDocument = false, InvoiceDate = from });
                await context.SaveChangesAsync();
                await service.RecordAdvancePaymentAsync(1, 1, new AdminCreateAdvancePaymentRequest
                    { Amount = 40, PaymentMethod = PaymentMethod.Cash, EffectiveDate = DateTime.Today });
                var result = await service.CreateConsolidatedInvoiceAsync(1, 1, new ConsolidatedInvoiceRequest
                    { FromDate = from, ToDate = to }, null);
                var summary = Assert.Single(await service.GetInvoicesAsync(1, null));
                Assert.Equal(40m, summary.PresentationCreditApplied);
                Assert.Equal(0m, summary.PresentationPaymentReceived);
                Assert.Equal(InvoiceStatus.PartiallyPaid, summary.Status);
                var pdf = await new InvoicePdfService(context).GetConsolidatedPresentationSettlementAsync(1,
                    await context.Invoices.SingleAsync(i => i.IsConsolidated));
                Assert.Equal(result.BalanceDue, pdf.BalanceDue);
                Assert.Equal(296m, pdf.BalanceDue);
            }
        }

        [Fact]
        public async Task Create_WithoutSettlement_IsUnpaid()
        {
            var (context, service, from, to) = await BuildServiceAsync();
            await using (context)
            {
                await service.CreateConsolidatedInvoiceAsync(1, 1, new ConsolidatedInvoiceRequest
                {
                    FromDate = from,
                    ToDate = to
                }, null);

                var invoice = Assert.Single(await service.GetInvoicesAsync(1, null));

                Assert.Equal(InvoiceStatus.Unpaid, invoice.Status);
                Assert.Equal(InvoiceStatus.Unpaid, invoice.OrderInvoiceStatus);
                Assert.Equal(0m, invoice.OrderSettledAmount);
            }
        }

        [Theory]
        [InlineData(100, 100, 236, 0, 100, 0, InvoiceStatus.PartiallyPaid)]
        [InlineData(400, 336, 0, 64, 112, 224, InvoiceStatus.Paid)]
        public async Task AdvanceSettlesConsolidatedInvoiceAsCreditWithoutDoubleCounting(
            decimal advanceAmount,
            decimal expectedAllocation,
            decimal expectedOutstanding,
            decimal expectedCredit,
            decimal firstOrderPaid,
            decimal secondOrderPaid,
            InvoiceStatus expectedStatus)
        {
            var (context, service, from, to) = await BuildServiceAsync();
            await using (context)
            {
                var created = await service.CreateConsolidatedInvoiceAsync(1, 1, new ConsolidatedInvoiceRequest
                {
                    FromDate = from,
                    ToDate = to
                }, null);

                await service.RecordAdvancePaymentAsync(1, 1, new AdminCreateAdvancePaymentRequest
                {
                    Amount = advanceAmount,
                    PaymentMethod = PaymentMethod.Cash,
                    EffectiveDate = DateTime.Today
                });

                var allocation = await context.InvoicePaymentAllocations
                    .SingleAsync(a => a.TargetInvoiceId == created.InvoiceId);
                var balance = await service.GetClientCreditBalanceAsync(1, 1);
                var orders = await context.Orders.OrderBy(o => o.Id).ToListAsync();

                Assert.Equal(expectedAllocation, allocation.Amount);
                Assert.NotNull(allocation.SourceClientAccountTransactionId);
                Assert.Null(allocation.SourcePaymentInvoiceId);
                Assert.Equal(new[] { firstOrderPaid, secondOrderPaid }, orders.Select(o => o.AmountPaid));
                Assert.Equal(expectedOutstanding, balance.OutstandingAmount);
                Assert.Equal(expectedCredit, balance.AvailableCredit);
                Assert.Equal(expectedStatus, (await context.Invoices.SingleAsync(i => i.IsConsolidated)).Status);
            }
        }

        [Fact]
        public async Task DirectOrderPaymentAllocatesToTheConsolidatedInvoice()
        {
            var (context, service, from, to) = await BuildServiceAsync();
            await using (context)
            {
                var created = await service.CreateConsolidatedInvoiceAsync(1, 1, new ConsolidatedInvoiceRequest
                {
                    FromDate = from,
                    ToDate = to
                }, null);

                var payment = await service.CreateInvoiceAsync(1, new AdminCreateInvoiceRequest
                {
                    OrderId = 1,
                    Amount = 50m,
                    PaymentMethod = PaymentMethod.UPI,
                    ReferenceNumber = "PAY-1"
                }, null);

                var allocation = await context.InvoicePaymentAllocations.SingleAsync();
                Assert.Equal(created.InvoiceId, allocation.TargetInvoiceId);
                Assert.Equal(payment.Id, allocation.SourcePaymentInvoiceId);
                Assert.Null(allocation.SourceClientAccountTransactionId);
                Assert.Equal(50m, allocation.Amount);
                Assert.Equal(InvoiceStatus.PartiallyPaid, (await context.Invoices.SingleAsync(i => i.IsConsolidated)).Status);
            }
        }

        private static async Task<(ApplicationDbContext Context, AdminService Service, DateTime From, DateTime To)> BuildServiceAsync()
        {
            var connection = new SqliteConnection("DataSource=:memory:");
            await connection.OpenAsync();
            var context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlite(connection)
                .Options);
            await context.Database.EnsureCreatedAsync();
            var from = DateTime.Today.AddDays(-10);
            var to = DateTime.Today;

            context.Clients.Add(new Client
            {
                Id = 1,
                Name = "Consolidated Client",
                ReferenceName = "Consolidated Client",
                ClientType = "Regular",
                BillingMode = ClientBillingMode.Consolidated,
                BillingFrequency = ClientBillingFrequency.Monthly,
                PaymentTermsDays = 15,
                TenantId = 1,
                IsActive = true,
                CreatedAt = from
            });
            context.Products.Add(new Product
            {
                Id = 1,
                Name = "Current product",
                SKU = "CON-1",
                Price = 1m,
                CostPrice = 1m,
                Quantity = 10m,
                GstRate = 5m,
                HsnCode = "CURRENT",
                TenantId = 1,
                CreatedAt = from
            });
            context.Orders.AddRange(
                CreateOrder(1, "ORD-1", from.AddDays(1), "Paneer snapshot", Unit.Kilogram, 100m, 6m, 6m, 0m, 112m),
                CreateOrder(2, "ORD-2", from.AddDays(2), "Curd snapshot", Unit.Liter, 200m, 3m, 3m, 18m, 224m));
            await context.SaveChangesAsync();

            var clientAccountService = new ClientAccountService(context);
            return (context, new AdminService(context, null!, clientAccountService), from, to);
        }

        private static Order CreateOrder(
            int id,
            string number,
            DateTime date,
            string productName,
            Unit unit,
            decimal taxable,
            decimal cgst,
            decimal sgst,
            decimal igst,
            decimal total)
        {
            return new Order
            {
                Id = id,
                OrderNumber = number,
                OrderDate = date,
                ClientId = 1,
                ProductId = 1,
                Quantity = 1m,
                UnitPrice = taxable,
                TotalAmount = total,
                Status = OrderStatus.Delivered,
                PaymentMethod = PaymentMethod.Cash,
                InvoiceStatus = InvoiceStatus.Unpaid,
                TenantId = 1,
                CreatedAt = date,
                Items = new List<OrderItem>
                {
                    new()
                    {
                        ProductId = 1,
                        ProductName = productName,
                        Unit = unit,
                        Quantity = 1m,
                        UnitPrice = taxable,
                        HsnCode = $"HSN-{id}",
                        GstRate = 12m,
                        TaxableAmount = taxable,
                        CgstAmount = cgst,
                        SgstAmount = sgst,
                        IgstAmount = igst,
                        LineTotal = total,
                        TenantId = 1
                    }
                }
            };
        }
    }
}
