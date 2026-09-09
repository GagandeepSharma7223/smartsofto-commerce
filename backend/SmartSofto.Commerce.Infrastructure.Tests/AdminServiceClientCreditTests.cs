using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure.Services;
using Xunit;

namespace SmartSofto.Commerce.Infrastructure.Tests
{
    public class AdminServiceClientCreditTests
    {
        [Fact]
        public async Task RecordAdvancePayment_PartiallySettlesOutstandingInvoice()
        {
            var (context, service) = await BuildServiceAsync(500m);
            await using (context)
            {
                await service.RecordAdvancePaymentAsync(1, 1, Advance(300m));

                var order = await context.Orders.SingleAsync();
                var balance = await service.GetClientCreditBalanceAsync(1, 1);
                var paymentInvoice = await context.Invoices.SingleAsync(i => i.Status == InvoiceStatus.Paid);
                var allocation = await context.InvoicePaymentAllocations.SingleAsync();

                Assert.Equal(300m, order.AmountPaid);
                Assert.Equal(InvoiceStatus.PartiallyPaid, order.InvoiceStatus);
                Assert.Equal(300m, paymentInvoice.Amount);
                Assert.Null(allocation.SourcePaymentInvoiceId);
                Assert.NotNull(allocation.SourceClientAccountTransactionId);
                Assert.Equal(200m, balance.OutstandingAmount);
                Assert.Equal(0m, balance.AvailableCredit);
            }
        }

        [Fact]
        public async Task RecordAdvancePayment_FullySettlesInvoiceAndLeavesAvailableCredit()
        {
            var (context, service) = await BuildServiceAsync(500m);
            await using (context)
            {
                await service.RecordAdvancePaymentAsync(1, 1, Advance(700m));

                var order = await context.Orders.SingleAsync();
                var balance = await service.GetClientCreditBalanceAsync(1, 1);

                Assert.Equal(500m, order.AmountPaid);
                Assert.Equal(InvoiceStatus.Paid, order.InvoiceStatus);
                Assert.Equal(0m, balance.OutstandingAmount);
                Assert.Equal(200m, balance.AvailableCredit);
            }
        }

        [Fact]
        public async Task RecordAdvancePayment_SettlesMultipleInvoicesOldestFirst()
        {
            var (context, service) = await BuildServiceAsync(200m, 300m, 400m);
            await using (context)
            {
                var firstRoot = await context.Invoices.OrderBy(i => i.Id).FirstAsync();
                var competingPayment = new Invoice
                {
                    OrderId = firstRoot.OrderId,
                    InvoiceNumber = "INV-COMPETING",
                    Amount = firstRoot.Amount,
                    PaymentMethod = PaymentMethod.Cash,
                    Status = InvoiceStatus.Paid,
                    InvoiceDate = firstRoot.InvoiceDate,
                    CreatedAt = firstRoot.CreatedAt.AddYears(-1),
                    CreatedUtc = firstRoot.CreatedUtc.AddYears(-1),
                    TenantId = 1
                };
                context.Invoices.Add(competingPayment);
                await context.SaveChangesAsync();

                await service.RecordAdvancePaymentAsync(1, 1, Advance(450m));

                var orders = await context.Orders.OrderBy(o => o.OrderDate).ToListAsync();
                var allocations = await context.InvoicePaymentAllocations.OrderBy(a => a.Id).ToListAsync();
                var advanceSourceId = await context.ClientAccountTransactions
                    .Where(t => t.Type == ClientAccountTransactionType.AdvanceReceived)
                    .Select(t => t.Id)
                    .SingleAsync();

                Assert.Equal(new[] { 200m, 250m, 0m }, orders.Select(o => o.AmountPaid).ToArray());
                Assert.Equal(new[] { 200m, 250m }, allocations.Select(a => a.Amount).ToArray());
                Assert.All(allocations, a => Assert.Equal(advanceSourceId, a.SourceClientAccountTransactionId));
                Assert.All(allocations, a => Assert.Null(a.SourcePaymentInvoiceId));
                Assert.Equal(2, allocations.Select(a => a.TargetInvoiceId).Distinct().Count());
                Assert.Contains(firstRoot.Id, allocations.Select(a => a.TargetInvoiceId));
                Assert.DoesNotContain(competingPayment.Id, allocations.Select(a => a.TargetInvoiceId));
            }
        }

        [Fact]
        public async Task RecordAdvancePayment_OneInvoiceReceivesMultipleSources()
        {
            var (context, service) = await BuildServiceAsync(500m);
            await using (context)
            {
                await service.RecordAdvancePaymentAsync(1, 1, Advance(200m));
                await service.RecordAdvancePaymentAsync(1, 1, Advance(300m));

                var allocations = await context.InvoicePaymentAllocations.OrderBy(a => a.Id).ToListAsync();

                Assert.Equal(2, allocations.Count);
                Assert.Single(allocations.Select(a => a.TargetInvoiceId).Distinct());
                Assert.Equal(2, allocations.Select(a => a.SourceClientAccountTransactionId).Distinct().Count());
                Assert.Equal(new[] { 200m, 300m }, allocations.Select(a => a.Amount).ToArray());
            }
        }

        [Fact]
        public async Task RecordAdvancePayment_DoesNotDoubleCountSettledAmountAsCredit()
        {
            var (context, service) = await BuildServiceAsync(500m);
            await using (context)
            {
                await service.RecordAdvancePaymentAsync(1, 1, Advance(700m));

                var order = await context.Orders.SingleAsync();
                var transactions = await context.ClientAccountTransactions.ToListAsync();
                var availableCredit = (await service.GetClientCreditBalanceAsync(1, 1)).AvailableCredit;
                var received = transactions.Single(t => t.Type == ClientAccountTransactionType.AdvanceReceived);
                var applied = transactions.Single(t => t.Type == ClientAccountTransactionType.CreditApplied);

                Assert.Equal(700m, received.Amount);
                Assert.Equal(500m, applied.Amount);
                Assert.Equal(500m, order.AmountPaid);
                Assert.Equal(0m, order.AppliedCreditAmount);
                Assert.Equal(200m, availableCredit);
                Assert.Equal(received.Amount, order.AmountPaid + availableCredit);
                var allocatedAmounts = await context.InvoicePaymentAllocations.Select(a => a.Amount).ToListAsync();
                Assert.Equal(500m, allocatedAmounts.Sum());
            }
        }

        [Fact]
        public async Task InvoicePresentation_ClassifiesAdvanceSettlementAsCreditApplied()
        {
            var (context, service) = await BuildServiceAsync(10_500m);
            await using (context)
            {
                var order = await context.Orders.SingleAsync();
                var rootInvoice = await context.Invoices.SingleAsync();
                order.AppliedCreditAmount = 10_020m;
                order.InvoiceStatus = InvoiceStatus.PartiallyPaid;

                context.OrderAdjustments.Add(new OrderAdjustment
                {
                    OrderId = order.Id,
                    InvoiceId = rootInvoice.Id,
                    TenantId = 1,
                    Type = OrderAdjustmentType.Discount,
                    Amount = 90m,
                    Reason = "Presentation test adjustment",
                    CreatedUtc = DateTime.UtcNow
                });
                context.ClientAccountTransactions.Add(new ClientAccountTransaction
                {
                    TenantId = 1,
                    ClientId = 1,
                    Type = ClientAccountTransactionType.AdvanceReceived,
                    Amount = 10_020m,
                    PaymentMethod = PaymentMethod.Cash,
                    ReferenceType = "InitialCreditSource",
                    EffectiveDate = order.OrderDate,
                    CreatedUtc = DateTime.UtcNow.AddMinutes(-2)
                });
                var initialCreditTransaction = new ClientAccountTransaction
                {
                    TenantId = 1,
                    ClientId = 1,
                    Type = ClientAccountTransactionType.CreditApplied,
                    Amount = 10_020m,
                    ReferenceType = "Order",
                    ReferenceId = order.Id.ToString(),
                    EffectiveDate = order.OrderDate,
                    CreatedUtc = DateTime.UtcNow.AddMinutes(-1)
                };
                context.ClientAccountTransactions.Add(initialCreditTransaction);
                await context.SaveChangesAsync();

                context.InvoicePaymentAllocations.Add(Allocation(
                    rootInvoice.Id,
                    10_020m,
                    initialCreditTransaction.Id));
                await context.SaveChangesAsync();

                await service.RecordAdvancePaymentAsync(1, 1, Advance(3_000m));

                var refreshedOrder = await context.Orders.SingleAsync();
                var presentation = (await service.GetInvoicesAsync(1, order.Id))
                    .Single(i => i.Id == rootInvoice.Id);
                var allocations = await context.InvoicePaymentAllocations
                    .Where(a => a.TargetInvoiceId == rootInvoice.Id)
                    .ToListAsync();
                var accountAllocated = allocations
                    .Where(a => a.SourceClientAccountTransactionId.HasValue)
                    .Sum(a => a.Amount);
                var paymentAllocated = allocations
                    .Where(a => a.SourcePaymentInvoiceId.HasValue)
                    .Sum(a => a.Amount);
                var balance = presentation.OrderAdjustedTotalAmount
                    - presentation.PresentationCreditApplied
                    - presentation.PresentationPaymentReceived;
                var availableCredit = (await service.GetClientCreditBalanceAsync(1, 1)).AvailableCredit;
                var cashPaymentRow = await context.Invoices.SingleAsync(i =>
                    i.OrderId == order.Id
                    && i.Status == InvoiceStatus.Paid
                    && i.PaymentMethod == PaymentMethod.Cash
                    && i.Amount == 390m);

                Assert.Equal(10_410m, accountAllocated);
                Assert.Equal(0m, paymentAllocated);
                Assert.Equal(10_410m, presentation.PresentationCreditApplied);
                Assert.Equal(0m, presentation.PresentationPaymentReceived);
                Assert.Equal(0m, balance);
                Assert.Equal(InvoiceStatus.Paid, presentation.OrderInvoiceStatus);
                Assert.Null(presentation.PresentationPaymentMethod);
                Assert.Equal(10_020m, refreshedOrder.AppliedCreditAmount);
                Assert.Equal(390m, refreshedOrder.AmountPaid);
                Assert.Equal(2_610m, availableCredit);
                Assert.NotNull(cashPaymentRow);

                context.InvoicePaymentAllocations.Remove(allocations.Single(a => a.Amount == 10_020m));
                await context.SaveChangesAsync();

                var fallbackPresentation = (await service.GetInvoicesAsync(1, order.Id))
                    .Single(i => i.Id == rootInvoice.Id);
                var fallbackBalance = fallbackPresentation.OrderAdjustedTotalAmount
                    - fallbackPresentation.PresentationCreditApplied
                    - fallbackPresentation.PresentationPaymentReceived;

                Assert.Equal(10_020m, fallbackPresentation.PresentationCreditApplied);
                Assert.Equal(390m, fallbackPresentation.PresentationPaymentReceived);
                Assert.Equal(0m, fallbackBalance);
                Assert.Equal(InvoiceStatus.Paid, fallbackPresentation.OrderInvoiceStatus);
                Assert.Null(fallbackPresentation.PresentationPaymentMethod);
                Assert.Equal(0, fallbackPresentation.ExplicitPaymentAllocationCount);

                refreshedOrder.AmountPaid = 0m;
                refreshedOrder.InvoiceStatus = InvoiceStatus.PartiallyPaid;
                context.InvoicePaymentAllocations.Add(Allocation(
                    rootInvoice.Id,
                    1m,
                    sourcePaymentInvoiceId: cashPaymentRow.Id));
                await context.SaveChangesAsync();

                var zeroPaymentFallback = (await service.GetInvoicesAsync(1, order.Id))
                    .Single(i => i.Id == rootInvoice.Id);

                Assert.Equal(10_020m, zeroPaymentFallback.PresentationCreditApplied);
                Assert.Equal(0m, zeroPaymentFallback.PresentationPaymentReceived);
                Assert.Null(zeroPaymentFallback.PresentationPaymentMethod);
                Assert.Equal(1, zeroPaymentFallback.ExplicitPaymentAllocationCount);
            }
        }

        [Fact]
        public async Task InvoicePaymentAllocation_RequiresExactlyOneSource()
        {
            var (context, _) = await BuildServiceAsync(500m);
            await using (context)
            {
                var targetInvoice = await context.Invoices.SingleAsync();
                var sourceTransaction = new ClientAccountTransaction
                {
                    TenantId = 1,
                    ClientId = 1,
                    Type = ClientAccountTransactionType.AdvanceReceived,
                    Amount = 100m,
                    ReferenceType = "ConstraintTest",
                    EffectiveDate = DateTime.Today,
                    CreatedUtc = DateTime.UtcNow
                };
                var sourceInvoice = new Invoice
                {
                    OrderId = targetInvoice.OrderId,
                    InvoiceNumber = "INV-SOURCE",
                    Amount = 100m,
                    PaymentMethod = PaymentMethod.Cash,
                    Status = InvoiceStatus.Paid,
                    InvoiceDate = DateTime.Today,
                    CreatedAt = DateTime.UtcNow,
                    CreatedUtc = DateTime.UtcNow,
                    TenantId = 1
                };
                context.AddRange(sourceTransaction, sourceInvoice);
                await context.SaveChangesAsync();

                context.InvoicePaymentAllocations.Add(Allocation(targetInvoice.Id, 100m));
                await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
                context.ChangeTracker.Clear();

                context.InvoicePaymentAllocations.Add(Allocation(
                    targetInvoice.Id,
                    100m,
                    sourceTransaction.Id,
                    sourceInvoice.Id));
                await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
                context.ChangeTracker.Clear();

                context.InvoicePaymentAllocations.AddRange(
                    Allocation(targetInvoice.Id, 40m, sourceTransaction.Id),
                    Allocation(targetInvoice.Id, 60m, sourcePaymentInvoiceId: sourceInvoice.Id));
                await context.SaveChangesAsync();

                Assert.Equal(2, await context.InvoicePaymentAllocations.CountAsync());

                context.InvoicePaymentAllocations.Add(Allocation(targetInvoice.Id, 40m, sourceTransaction.Id));
                await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
                context.ChangeTracker.Clear();

                Assert.Equal(2, await context.InvoicePaymentAllocations.CountAsync());
            }
        }

        private static InvoicePaymentAllocation Allocation(
            int targetInvoiceId,
            decimal amount,
            long? sourceTransactionId = null,
            int? sourcePaymentInvoiceId = null)
        {
            return new InvoicePaymentAllocation
            {
                TenantId = 1,
                ClientId = 1,
                TargetInvoiceId = targetInvoiceId,
                SourceClientAccountTransactionId = sourceTransactionId,
                SourcePaymentInvoiceId = sourcePaymentInvoiceId,
                Amount = amount,
                EffectiveDate = DateTime.Today,
                CreatedUtc = DateTime.UtcNow
            };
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

        private static async Task<(ApplicationDbContext Context, AdminService Service)> BuildServiceAsync(params decimal[] orderTotals)
        {
            var connection = new SqliteConnection("DataSource=:memory:");
            await connection.OpenAsync();

            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlite(connection)
                .Options;
            var context = new ApplicationDbContext(options);
            await context.Database.EnsureCreatedAsync();

            context.Clients.Add(new Client
            {
                Id = 1,
                Name = "Credit Client",
                ReferenceName = "Credit Client",
                ClientType = "Regular",
                TenantId = 1,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });
            context.Products.Add(new Product
            {
                Id = 1,
                Name = "Test Product",
                SKU = "CREDIT-TEST",
                Price = 1m,
                CostPrice = 1m,
                Quantity = 1000m,
                TenantId = 1,
                CreatedAt = DateTime.UtcNow
            });

            var baseDate = DateTime.Today.AddDays(-orderTotals.Length);
            for (var index = 0; index < orderTotals.Length; index++)
            {
                context.Orders.Add(new Order
                {
                    Id = index + 1,
                    OrderNumber = $"ORD-{index + 1}",
                    OrderDate = baseDate.AddDays(index),
                    ClientId = 1,
                    ProductId = 1,
                    Quantity = 1m,
                    UnitPrice = orderTotals[index],
                    TotalAmount = orderTotals[index],
                    Status = OrderStatus.Delivered,
                    PaymentMethod = PaymentMethod.Cash,
                    InvoiceStatus = InvoiceStatus.Unpaid,
                    TenantId = 1,
                    CreatedAt = baseDate.AddDays(index).AddHours(index)
                });
            }

            await context.SaveChangesAsync();
            for (var index = 0; index < orderTotals.Length; index++)
            {
                context.Invoices.Add(new Invoice
                {
                    Id = index + 1,
                    OrderId = index + 1,
                    InvoiceNumber = $"INV{index + 1:D4}",
                    Amount = orderTotals[index],
                    PaymentMethod = PaymentMethod.Cash,
                    Status = InvoiceStatus.Unpaid,
                    InvoiceDate = baseDate.AddDays(index),
                    CreatedAt = baseDate.AddDays(index).AddHours(index),
                    CreatedUtc = baseDate.AddDays(index).AddHours(index),
                    TenantId = 1
                });
            }
            await context.SaveChangesAsync();
            var clientAccountService = new ClientAccountService(context);
            return (context, new AdminService(context, null!, clientAccountService));
        }
    }
}
