using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure.Services;
using Xunit;

namespace SmartSofto.Commerce.Infrastructure.Tests
{
    public class AdminServiceClientLedgerTests
    {
        [Fact]
        public async Task Ledger_ReconciledAdvance_DoesNotEmitGeneratedPaymentRowTwice()
        {
            var (context, service) = await BuildServiceAsync(500m, DateTime.Today.AddDays(-1));
            await using (context)
            {
                await service.RecordAdvancePaymentAsync(1, 1, Advance(300m));

                var ledger = await service.GetClientLedgerAsync(1, 1, null, null);

                Assert.NotNull(ledger);
                Assert.DoesNotContain(ledger.Entries, e => e.Type == "Payment Received");
                Assert.Single(ledger.Entries, e => e.Type == "Credit Applied" && e.Credit == 300m);
                Assert.Single(ledger.Entries, e => e.Type == "Credit Applied" && e.Debit == 300m);
                Assert.Equal(200m, ledger.Entries.Last().Balance);
                Assert.Equal(ledger.Outstanding - ledger.AvailableCredit, ledger.NetBalance);
                Assert.True(await context.Invoices.AnyAsync(i => i.Status == InvoiceStatus.Paid && i.Amount == 300m));
            }
        }

        [Fact]
        public async Task Ledger_AllocationSources_ClassifyCreditAndPayment()
        {
            var (context, service) = await BuildServiceAsync(500m, DateTime.Today.AddDays(-2));
            await using (context)
            {
                await service.RecordAdvancePaymentAsync(1, 1, Advance(100m));
                await service.CreateInvoiceAsync(1, new AdminCreateInvoiceRequest
                {
                    OrderId = 1,
                    Amount = 200m,
                    PaymentMethod = PaymentMethod.UPI,
                    ReferenceNumber = "PAY-200"
                }, null);

                var ledger = await service.GetClientLedgerAsync(1, 1, null, null);

                Assert.NotNull(ledger);
                Assert.Contains(ledger.Entries, e => e.Type == "Credit Applied" && e.Credit == 100m);
                Assert.Contains(ledger.Entries, e => e.Type == "Payment Received" && e.Credit == 200m && e.Reference != null);
                Assert.Equal(200m, ledger.NetBalance);
            }
        }

        [Fact]
        public async Task Ledger_DateFilter_IsInclusiveAndKeepsGlobalRunningBalance()
        {
            var businessDate = new DateTime(2026, 1, 10);
            var (context, service) = await BuildServiceAsync(500m, businessDate.AddDays(-1));
            await using (context)
            {
                context.ClientAccountTransactions.AddRange(
                    new ClientAccountTransaction
                    {
                        TenantId = 1,
                        ClientId = 1,
                        Type = ClientAccountTransactionType.AdvanceReceived,
                        Amount = 100m,
                        ReferenceType = "FilterTest",
                        EffectiveDate = businessDate,
                        CreatedUtc = businessDate.AddHours(9)
                    },
                    new ClientAccountTransaction
                    {
                        TenantId = 1,
                        ClientId = 1,
                        Type = ClientAccountTransactionType.AdvanceReceived,
                        Amount = 50m,
                        ReferenceType = "FilterTest",
                        EffectiveDate = businessDate.AddDays(1),
                        CreatedUtc = businessDate.AddDays(1).AddHours(9)
                    });
                await context.SaveChangesAsync();

                var ledger = await service.GetClientLedgerAsync(1, 1, businessDate, businessDate);

                Assert.NotNull(ledger);
                var entry = Assert.Single(ledger.Entries);
                Assert.Equal(businessDate, entry.Date);
                Assert.Equal(100m, entry.Credit);
                Assert.Equal(400m, entry.Balance);
            }
        }

        [Fact]
        public async Task Ledger_TenantScopeAndMissingClient_ReturnNull()
        {
            var (context, service) = await BuildServiceAsync(500m, DateTime.Today);
            await using (context)
            {
                context.Tenants.Add(new Tenant { Id = 2, Code = "other", Name = "Other", IsActive = true });
                context.Clients.Add(new Client
                {
                    Id = 2,
                    Name = "Other Client",
                    ReferenceName = "Other Client",
                    ClientType = "Regular",
                    TenantId = 2,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                });
                await context.SaveChangesAsync();

                Assert.Null(await service.GetClientLedgerAsync(2, 1, null, null));
                Assert.Null(await service.GetClientLedgerAsync(1, 999, null, null));
                Assert.NotNull(await service.GetClientLedgerAsync(2, 2, null, null));
            }
        }

        [Fact]
        public async Task Ledger_AdjustmentGeneratedCredit_AppearsOnlyOnce()
        {
            var (context, service) = await BuildServiceAsync(500m, DateTime.Today.AddDays(-2));
            await using (context)
            {
                await RecordPaymentAsync(service, 500m);
                await SeedAdjustmentCreditAsync(context, 100m, 100m);

                var ledger = await service.GetClientLedgerAsync(1, 1, null, null);

                Assert.NotNull(ledger);
                Assert.Single(ledger.Entries, e => e.Type == "Adjustment" && e.Credit == 100m);
                Assert.DoesNotContain(ledger.Entries, e => e.Type == "Credit Adjustment" && e.Credit == 100m);
                Assert.Equal(100m, ledger.AvailableCredit);
            }
        }

        [Fact]
        public async Task Ledger_OverpaymentCredit_ReconcilesWithAdjustedInvoice()
        {
            var (context, service) = await BuildServiceAsync(500m, DateTime.Today.AddDays(-2));
            await using (context)
            {
                await RecordPaymentAsync(service, 400m);
                await SeedAdjustmentCreditAsync(context, 200m, 100m);

                var ledger = await service.GetClientLedgerAsync(1, 1, null, null);

                Assert.NotNull(ledger);
                Assert.Equal(0m, ledger.Outstanding);
                Assert.Equal(100m, ledger.AvailableCredit);
                Assert.Equal(-100m, ledger.NetBalance);
                Assert.Single(await context.ClientAccountTransactions
                    .Where(t => t.ReferenceType == "OrderAdjustmentOverpayment" && t.Amount == 100m)
                    .ToListAsync());
            }
        }

        [Fact]
        public async Task Ledger_FinalRunningBalance_EqualsReturnedNetBalance()
        {
            var (context, service) = await BuildServiceAsync(500m, DateTime.Today.AddDays(-2));
            await using (context)
            {
                await RecordPaymentAsync(service, 400m);
                await SeedAdjustmentCreditAsync(context, 200m, 100m);

                var ledger = await service.GetClientLedgerAsync(1, 1, null, null);

                Assert.NotNull(ledger);
                Assert.NotEmpty(ledger.Entries);
                Assert.Equal(ledger.NetBalance, ledger.Entries.Last().Balance);
            }
        }

        private static async Task RecordPaymentAsync(AdminService service, decimal amount)
        {
            await service.CreateInvoiceAsync(1, new AdminCreateInvoiceRequest
            {
                OrderId = 1,
                Amount = amount,
                PaymentMethod = PaymentMethod.Cash,
                ReferenceNumber = $"PAY-{amount:0}"
            }, null);
        }

        private static async Task SeedAdjustmentCreditAsync(
            ApplicationDbContext context,
            decimal adjustmentAmount,
            decimal generatedCredit)
        {
            var now = DateTime.UtcNow;
            context.OrderAdjustments.Add(new OrderAdjustment
            {
                OrderId = 1,
                InvoiceId = 1,
                TenantId = 1,
                Type = OrderAdjustmentType.Discount,
                Amount = adjustmentAmount,
                Reason = "Ledger reconciliation test",
                CreatedUtc = now
            });
            context.ClientAccountTransactions.Add(new ClientAccountTransaction
            {
                TenantId = 1,
                ClientId = 1,
                Type = ClientAccountTransactionType.Adjustment,
                Amount = generatedCredit,
                ReferenceType = "OrderAdjustmentOverpayment",
                ReferenceId = "1",
                ReferenceNumber = "ORD-LEDGER-1",
                EffectiveDate = now.Date,
                CreatedUtc = now
            });
            await context.SaveChangesAsync();
        }

        private static AdminCreateAdvancePaymentRequest Advance(decimal amount)
        {
            return new AdminCreateAdvancePaymentRequest
            {
                Amount = amount,
                PaymentMethod = PaymentMethod.Cash,
                EffectiveDate = DateTime.Today
            };
        }

        private static async Task<(ApplicationDbContext Context, AdminService Service)> BuildServiceAsync(decimal total, DateTime orderDate)
        {
            var connection = new SqliteConnection("DataSource=:memory:");
            await connection.OpenAsync();
            var context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options);
            await context.Database.EnsureCreatedAsync();

            context.Clients.Add(new Client
            {
                Id = 1,
                Name = "Ledger Client",
                ReferenceName = "Ledger Client",
                ClientType = "Regular",
                TenantId = 1,
                IsActive = true,
                CreatedAt = orderDate
            });
            context.Products.Add(new Product
            {
                Id = 1,
                Name = "Ledger Product",
                SKU = "LEDGER-1",
                Price = total,
                CostPrice = total,
                Quantity = 10m,
                TenantId = 1,
                CreatedAt = orderDate
            });
            context.Orders.Add(new Order
            {
                Id = 1,
                OrderNumber = "ORD-LEDGER-1",
                OrderDate = orderDate,
                ClientId = 1,
                ProductId = 1,
                Quantity = 1m,
                UnitPrice = total,
                TotalAmount = total,
                Status = OrderStatus.Delivered,
                PaymentMethod = PaymentMethod.Cash,
                InvoiceStatus = InvoiceStatus.Unpaid,
                TenantId = 1,
                CreatedAt = orderDate.AddHours(8)
            });
            await context.SaveChangesAsync();
            context.Invoices.Add(new Invoice
            {
                Id = 1,
                OrderId = 1,
                InvoiceNumber = "INV-LEDGER-1",
                Amount = total,
                PaymentMethod = PaymentMethod.Cash,
                Status = InvoiceStatus.Unpaid,
                InvoiceDate = orderDate,
                CreatedAt = orderDate.AddHours(8),
                CreatedUtc = orderDate.AddHours(8),
                TenantId = 1
            });
            await context.SaveChangesAsync();

            var clientAccountService = new ClientAccountService(context);
            return (context, new AdminService(context, null!, clientAccountService));
        }
    }
}
