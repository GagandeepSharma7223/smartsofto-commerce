using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Infrastructure.Services;

public enum DeliveryPhoneOperation { Copy, Verify, Scrub, VerifyClean, Rotate }

public sealed class DeliveryPhoneMaintenance(ApplicationDbContext db)
{
    public async Task RegisterKeysAsync(CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var fingerprints = db.DeliveryPhones.Keys.Fingerprints().OrderBy(pair => pair.Key, StringComparer.Ordinal).ToList();
        foreach (var (id, fingerprint) in fingerprints)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "DeliveryPhoneKeyRegistrations" ("KeyId", "Fingerprint") VALUES ({id}, {fingerprint})
                ON CONFLICT ("KeyId") DO NOTHING
                """, ct);
            var registered = await db.DeliveryPhoneKeyRegistrations.AsNoTracking()
                .Where(key => key.KeyId == id).Select(key => key.Fingerprint).SingleAsync(ct);
            if (fingerprint != registered)
                throw new CryptographicException("Delivery phone key material does not match its registered identifier.");
        }
        // Only live ciphertext requires an online key. Retired keys may be held off-server for backup recovery.
        var prefixes = fingerprints.Select(pair => $"v1.{pair.Key}.").ToArray();
        var envelopes = db.ClientAddresses.Select(row => row.PhoneCiphertext)
            .Concat(db.Orders.Select(row => row.ShippingPhoneCiphertext))
            .Concat(db.RazorpayCheckouts.Select(row => row.ShippingPhoneCiphertext))
            .Where(value => value != null);
        foreach (var prefix in prefixes) envelopes = envelopes.Where(value => !value!.StartsWith(prefix));
        if (await envelopes.AnyAsync(ct))
            throw new CryptographicException("A retained delivery phone uses an unavailable or unknown key.");
        await transaction.CommitAsync(ct);
    }

    public async Task<int> RunAsync(DeliveryPhoneOperation operation, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(operation)) throw new ArgumentOutOfRangeException(nameof(operation));
        _ = db.DeliveryPhones.Keys;
        // Always authenticate and compare the entire legacy copy before any cleanup starts.
        if (operation is DeliveryPhoneOperation.Scrub or DeliveryPhoneOperation.Rotate)
            await ScanAsync(operation == DeliveryPhoneOperation.Scrub ? DeliveryPhoneOperation.Verify : DeliveryPhoneOperation.VerifyClean, ct);
        var count = await ScanAsync(operation, ct);
        if (operation is DeliveryPhoneOperation.Scrub or DeliveryPhoneOperation.Rotate)
            await ScanAsync(DeliveryPhoneOperation.VerifyClean, ct,
                requireActive: operation == DeliveryPhoneOperation.Rotate);
        if (operation == DeliveryPhoneOperation.Scrub) await SealAsync(ct);
        return count;
    }

    private async Task SealAsync(CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Validation and adding the guards are atomic. A late legacy writer makes the command fail.
        await db.Database.ExecuteSqlRawAsync("""
            LOCK TABLE "ClientAddresses", "Orders", "RazorpayCheckouts" IN ACCESS EXCLUSIVE MODE;
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = '"ClientAddresses"'::regclass
                    AND conname = 'CK_ClientAddresses_DeliveryPhoneProtected') THEN
                    ALTER TABLE "ClientAddresses" ADD CONSTRAINT "CK_ClientAddresses_DeliveryPhoneProtected"
                       CHECK (COALESCE("Phone", '') = '');
                END IF;
                IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = '"Orders"'::regclass
                    AND conname = 'CK_Orders_DeliveryPhoneProtected') THEN
                    ALTER TABLE "Orders" ADD CONSTRAINT "CK_Orders_DeliveryPhoneProtected"
                       CHECK (COALESCE("ShippingPhone", '') = '');
                END IF;
                IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = '"RazorpayCheckouts"'::regclass
                    AND conname = 'CK_RazorpayCheckouts_DeliveryPhoneProtected') THEN
                    ALTER TABLE "RazorpayCheckouts" ADD CONSTRAINT "CK_RazorpayCheckouts_DeliveryPhoneProtected"
                       CHECK ("RequestJson"::jsonb ->> 'Phone' IS NULL
                          AND ("RequestJson"::jsonb -> 'ShippingAddress') ->> 'Phone' IS NULL
                          AND ("RequestJson"::jsonb -> 'BillingAddress') ->> 'Phone' IS NULL);
                END IF;
            END $$;
            """, ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<int> ScanAsync(DeliveryPhoneOperation operation, CancellationToken ct, bool requireActive = false)
    {
        var changed = 0;
        long handoverId = 0;
        while (true)
        {
            var batch = await db.OrderHandovers.Where(h => h.Id > handoverId && h.DetailsCiphertext != null)
                .OrderBy(h => h.Id).Take(200).ToListAsync(ct);
            if (batch.Count == 0) break;
            foreach (var h in batch)
            {
                var next = Inspect(null, h.DetailsCiphertext, DeliveryPhoneStorage.Context(h), operation, requireActive);
                if (next == h.DetailsCiphertext) continue;
                h.DetailsCiphertext = next;
                changed++;
            }
            handoverId = batch[^1].Id;
            await SaveBatchAsync(ct);
        }
        long ticketId = 0;
        while (true)
        {
            var tickets = await db.SupportTickets.Where(t => t.Id > ticketId && t.PhoneCiphertext != null)
                .OrderBy(t => t.Id).Take(200).ToListAsync(ct);
            if (tickets.Count == 0) break;
            foreach (var ticket in tickets)
            {
                var next = Inspect(null, ticket.PhoneCiphertext, DeliveryPhoneStorage.Context(ticket), operation, requireActive);
                if (next == ticket.PhoneCiphertext) continue;
                ticket.PhoneCiphertext = next;
                changed++;
            }
            ticketId = tickets[^1].Id;
            await SaveBatchAsync(ct);
        }
        var addressId = 0;
        while (true)
        {
            var rows = await db.ClientAddresses.Where(row => row.Id > addressId).OrderBy(row => row.Id).Take(200).ToListAsync(ct);
            if (rows.Count == 0) break;
            foreach (var row in rows)
            {
                var next = Inspect(row.Phone, row.PhoneCiphertext, DeliveryPhoneStorage.Context(row), operation, requireActive);
                if (next == row.PhoneCiphertext && (operation != DeliveryPhoneOperation.Scrub || row.Phone.Length == 0)) continue;
                row.PhoneCiphertext = next;
                if (operation == DeliveryPhoneOperation.Scrub) row.Phone = string.Empty;
                row.UpdatedAt = DateTime.UtcNow;
                changed++;
            }
            addressId = rows[^1].Id;
            await SaveBatchAsync(ct);
        }

        var orderId = 0;
        while (true)
        {
            var rows = await db.Orders.Where(row => row.Id > orderId).OrderBy(row => row.Id).Take(200).ToListAsync(ct);
            if (rows.Count == 0) break;
            foreach (var row in rows)
            {
                var next = Inspect(row.ShippingPhone, row.ShippingPhoneCiphertext, DeliveryPhoneStorage.Context(row), operation, requireActive);
                if (next == row.ShippingPhoneCiphertext && (operation != DeliveryPhoneOperation.Scrub || row.ShippingPhone == null)) continue;
                row.ShippingPhoneCiphertext = next;
                if (operation == DeliveryPhoneOperation.Scrub) row.ShippingPhone = null;
                changed++;
            }
            orderId = rows[^1].Id;
            await SaveBatchAsync(ct);
        }

        Guid? checkoutId = null;
        while (true)
        {
            var query = db.RazorpayCheckouts.AsQueryable();
            if (checkoutId is Guid after) query = query.Where(row => row.Id.CompareTo(after) > 0);
            var rows = await query.OrderBy(row => row.Id).Take(200).ToListAsync(ct);
            if (rows.Count == 0) break;
            foreach (var row in rows)
            {
                var snapshot = new CheckoutPhoneSnapshot(row.RequestJson);
                var legacy = snapshot.Payload;
                var next = Inspect(legacy, row.ShippingPhoneCiphertext, DeliveryPhoneStorage.Context(row), operation, requireActive);
                if (next == row.ShippingPhoneCiphertext && (operation != DeliveryPhoneOperation.Scrub || legacy == null)) continue;
                row.ShippingPhoneCiphertext = next;
                if (operation == DeliveryPhoneOperation.Scrub) row.RequestJson = snapshot.WithoutPhone();
                row.Version = Guid.NewGuid();
                changed++;
            }
            checkoutId = rows[^1].Id;
            await SaveBatchAsync(ct);
        }
        return changed;
    }

    private string? Inspect(string? legacy, string? ciphertext, string context, DeliveryPhoneOperation operation, bool requireActive)
    {
        if (ciphertext == null)
        {
            if (string.IsNullOrEmpty(legacy)) return null;
            if (operation == DeliveryPhoneOperation.Copy) return db.DeliveryPhones.Protect(legacy, context);
            throw new CryptographicException("An encrypted delivery phone is missing.");
        }
        var keys = db.DeliveryPhones.Keys;
        var (value, keyId) = keys.Unprotect(ciphertext, context);
        if (!string.IsNullOrEmpty(legacy) && (operation == DeliveryPhoneOperation.VerifyClean || value != legacy))
            throw new CryptographicException("Delivery phone verification failed.");
        if (requireActive && keyId != keys.ActiveKeyId)
            throw new CryptographicException("Delivery phone rotation verification failed.");
        if (operation == DeliveryPhoneOperation.Rotate && keyId != keys.ActiveKeyId)
            return db.DeliveryPhones.Protect(value, context);
        return ciphertext;
    }

    private async Task SaveBatchAsync(CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }
}
