using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SmartSofto.Commerce.Application.Exceptions;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Infrastructure.Services;

public static class FinancialWrite
{
    // Older payment rows also carried the billing flag. Only list original documents.
    internal static IQueryable<Invoice> BillingDocuments(ApplicationDbContext db, int tenantId) =>
        db.Invoices
            .Where(i => i.TenantId == tenantId && i.IsBillingDocument &&
                (i.IsConsolidated || i.OrderId != null &&
                    !db.Invoices.Any(root => root.TenantId == tenantId && root.OrderId == i.OrderId && root.Id < i.Id) &&
                    !db.InvoicePaymentAllocations.Any(a => a.TenantId == tenantId && a.SourcePaymentInvoiceId == i.Id)));

    public static async Task<T> ExecuteAsync<T>(ApplicationDbContext db, int tenantId, string? key, Func<Task<T>> write,
        Func<T, bool>? succeeded = null)
    {
        if (!Guid.TryParseExact(key, "D", out var operationId) || operationId == Guid.Empty)
            throw new InvalidOperationException("A valid Idempotency-Key UUID is required for this financial operation.");

        await using var transaction = await db.Database.BeginTransactionAsync();
        var claimed = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "FinancialOperations" ("TenantId", "Id", "CreatedUtc")
            VALUES ({tenantId}, {operationId}, {DateTime.UtcNow})
            ON CONFLICT ("TenantId", "Id") DO NOTHING
            """);
        if (claimed == 0)
            throw new BusinessConflictException("This financial operation was already recorded. Refresh the record before submitting another operation.");

        var result = await write();
        if (succeeded == null || succeeded(result)) await transaction.CommitAsync();
        return result;
    }

    internal static async Task<IDbContextTransaction?> BeginAsync(ApplicationDbContext db) =>
        db.Database.CurrentTransaction == null ? await db.Database.BeginTransactionAsync() : null;

    internal static async Task<string> NextInvoiceNumberAsync(ApplicationDbContext db)
    {
        if (db.Database.CurrentTransaction == null)
            throw new InvalidOperationException("Invoice numbering requires an active financial transaction.");

        if (db.Database.IsNpgsql())
        {
            // A sequence allocates distinct numbers even when capture recovery uses an older snapshot.
            var next = await db.Database.SqlQueryRaw<long>("""
                SELECT nextval('"InvoiceNumberSequence"') AS "Value"
                """).SingleAsync();
            return FormattableString.Invariant($"INV{next:D4}");
        }

        var numbers = await db.Invoices.Where(i => i.InvoiceNumber.StartsWith("INV"))
            .Select(i => i.InvoiceNumber).ToListAsync();
        var last = numbers.Where(n => n.Length is >= 4 and <= 16 && n[3..].All(char.IsAsciiDigit))
            .Select(n => long.Parse(n.AsSpan(3), System.Globalization.CultureInfo.InvariantCulture))
            .DefaultIfEmpty().Max();
        if (last >= 9_999_999_999_999L)
            throw new InvalidOperationException("The invoice series is exhausted. Configure an approved new series before issuing invoices.");
        return FormattableString.Invariant($"INV{last + 1:D4}");
    }

    // Acquire the client before existing orders, invoice rows and product stock.
    internal static async Task LockClientAsync(ApplicationDbContext db, int tenantId, int clientId)
    {
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                SELECT "Id" FROM "Clients"
                WHERE "TenantId" = {tenantId} AND "Id" = {clientId}
                FOR NO KEY UPDATE
                """);
    }

    public static async Task LockOrderClientAsync(ApplicationDbContext db, int tenantId, int orderId)
    {
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                SELECT c."Id" FROM "Clients" c JOIN "Orders" o ON o."ClientId" = c."Id"
                WHERE o."Id" = {orderId} AND o."TenantId" = {tenantId} AND c."TenantId" = {tenantId}
                FOR NO KEY UPDATE OF c
                """);
        var tracked = db.Orders.Local.FirstOrDefault(o => o.Id == orderId && o.TenantId == tenantId);
        if (tracked != null) await db.Entry(tracked).ReloadAsync();
    }

    internal static async Task EnsureNoApprovedCancellationAsync(ApplicationDbContext db, int tenantId, int orderId)
    {
        if (await db.OrderCancellations.AnyAsync(c => c.TenantId == tenantId && c.OrderId == orderId && c.State == CancellationState.Approved))
            throw new InvalidOperationException("Payment is blocked while an approved cancellation is being reconciled.");
    }

    internal static void ValidateAmount(decimal amount, string label, bool allowZero = false)
    {
        if (amount < 0 || (!allowZero && amount == 0) || amount > 9999999999999999.99m || decimal.Round(amount, 2) != amount)
            throw new InvalidOperationException($"{label} must be {(allowZero ? "non-negative" : "positive")} with at most two decimal places and within the supported range.");
    }

    internal static void ValidateManualMethod(PaymentMethod method)
    {
        if (method is not (PaymentMethod.Cash or PaymentMethod.UPI or PaymentMethod.Cheque))
            throw new InvalidOperationException("Choose a supported manual payment method. Razorpay must be verified through checkout.");
    }

    internal sealed record ConsolidatedAllocation(int InvoiceId, InvoicePaymentAllocation Allocation);

    internal static IQueryable<ConsolidatedAllocation> ConsolidatedAllocations(ApplicationDbContext db, int tenantId, int[] invoiceIds) =>
        from invoice in db.Invoices.AsNoTracking()
        where invoice.TenantId == tenantId && invoice.IsConsolidated && invoiceIds.Contains(invoice.Id)
        from allocation in db.InvoicePaymentAllocations.AsNoTracking()
        where allocation.TenantId == tenantId && (invoice.ClientId == null || allocation.ClientId == invoice.ClientId)
            && (allocation.TargetInvoiceId == invoice.Id || db.ConsolidatedInvoiceOrders.Any(link =>
                link.TenantId == tenantId && link.InvoiceId == invoice.Id
                && allocation.TargetInvoice != null && allocation.TargetInvoice.TenantId == tenantId
                && allocation.TargetInvoice.OrderId == link.OrderId))
        select new ConsolidatedAllocation(invoice.Id, allocation);
}
