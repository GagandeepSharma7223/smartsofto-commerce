using System.Data;
using System.Globalization;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Identity;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Api.Services;

public sealed class ContactVerificationException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;

    public static bool IsWriteConflict(Exception exception)
    {
        for (Exception? cause = exception; cause is not null; cause = cause.InnerException)
        {
            if (cause is DbUpdateConcurrencyException || cause is PostgresException
                { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.UniqueViolation })
                return true;
        }
        return false;
    }
}

public sealed class CustomerContactVerification(
    ApplicationDbContext db, UserManager<ApplicationUser> users, IEmailSender emailSender, ISmsSender smsSender,
    IOptions<ContactVerificationSettings> options, TimeProvider clock)
{
    private const string Email = "email";
    private const string Mobile = "mobile";
    private const int MaxGuesses = 5;
    private const int MaxRecentGuesses = 10;
    private const int MaxSendsPerHour = 5;
    private const int ResendSeconds = 60;
    private const string InvalidCode = "That code is invalid or expired.";

    public sealed record ContactStatus(bool Required, bool Available, string? Destination, DateTimeOffset? VerifiedAtUtc,
        ChallengeResponse? Challenge = null);
    public sealed record VerificationStatus(ContactStatus Email, ContactStatus Mobile);
    public sealed record ChallengeResponse(Guid Id, DateTime ExpiresAt, int ResendAfterSeconds);

    public async Task<VerificationStatus> GetStatusAsync(int tenantId, string userId, CancellationToken ct)
    {
        var user = await GetCustomerAsync(tenantId, userId, ct, tracking: false);
        var status = Status(user);
        if (!status.Email.Available || status.Email.VerifiedAtUtc != null) return status;
        var now = clock.GetUtcNow().UtcDateTime;
        var active = await db.CustomerContactChallenges.AsNoTracking().SingleOrDefaultAsync(x =>
            x.TenantId == tenantId && x.UserId == userId && x.Channel == Email && x.ClosedAt == null
            && x.ExpiresAt > now && x.SecurityStamp == user.SecurityStamp
            && x.NormalizedDestination == user.NormalizedEmail, ct);
        if (active == null) return status;
        var resend = Math.Max(0, (int)Math.Ceiling((active.CreatedAt.AddSeconds(ResendSeconds) - now).TotalSeconds));
        return status with { Email = status.Email with { Challenge = new(active.Id, active.ExpiresAt, resend) } };
    }

    public async Task<ChallengeResponse> IssueAsync(int tenantId, string userId, string channel, string? destination,
        string? password, CancellationToken ct)
    {
        CheckChannel(channel);
        var key = GetHashKey();
        if (key is null || !CanSend(channel))
            throw new ContactVerificationException(503, "This verification channel is currently unavailable.");

        var now = clock.GetUtcNow().UtcDateTime;
        var hourAgo = now.AddHours(-1);
        var guessWindow = now.AddMinutes(-15);
        var user = await GetCustomerAsync(tenantId, userId, ct);
        var candidate = NormalizeDestination(channel, destination ?? (channel == Email ? user.Email : user.PhoneNumber));
        var normalized = channel == Email ? users.NormalizeEmail(candidate)! : candidate;
        var current = channel == Email ? user.NormalizedEmail : user.PhoneNumber;
        if (current is not null && normalized != current &&
            (string.IsNullOrEmpty(password) || user.PasswordHash is null ||
             users.PasswordHasher.VerifyHashedPassword(user, user.PasswordHash, password) == PasswordVerificationResult.Failed))
            throw new ContactVerificationException(400, "Confirm your account password to change this contact.");

        var code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        var challenge = new CustomerContactChallenge
        {
            Id = Guid.NewGuid(), TenantId = tenantId, UserId = userId, Channel = channel,
            Destination = candidate, NormalizedDestination = normalized, SecurityStamp = user.SecurityStamp,
            CreatedAt = now, ExpiresAt = now.AddMinutes(5), Version = Guid.NewGuid(),
        };
        challenge.CodeHash = Hash(key, challenge, code);

        // Serializable predicates also protect the destination budget when separate accounts request
        // the same recipient simultaneously. The active-slot index protects the per-user slot.
        await using (var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct))
        {
            var own = db.CustomerContactChallenges.Where(x => x.TenantId == tenantId && x.UserId == userId && x.Channel == channel);
            if (await own.AnyAsync(x => x.CreatedAt > now.AddSeconds(-ResendSeconds), ct) ||
                await own.CountAsync(x => x.CreatedAt > hourAgo, ct) >= MaxSendsPerHour ||
                await own.Where(x => x.CreatedAt > guessWindow).SumAsync(x => x.FailedAttempts, ct) >= MaxRecentGuesses ||
                await db.CustomerContactChallenges.CountAsync(x => x.TenantId == tenantId && x.Channel == channel &&
                    x.NormalizedDestination == normalized && x.CreatedAt > hourAgo, ct) >= MaxSendsPerHour)
                throw new ContactVerificationException(429, "Too many verification requests. Try again later.");

            var previous = await own.SingleOrDefaultAsync(x => x.ClosedAt == null, ct);
            if (previous is not null)
            {
                previous.ClosedAt = now;
                previous.Version = Guid.NewGuid();
                await db.SaveChangesAsync(ct);
            }
            db.CustomerContactChallenges.Add(challenge);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        var message = $"Your FreshMooz verification code is {code}. It expires in five minutes.";
        try
        {
            if (channel == Email)
            {
                var template = await TransactionalEmail.ForTenantAsync(db, tenantId, ct);
                var changingEmail = current is not null && normalized != current;
                var subject = changingEmail ? "Confirm your new email address" : "Your email verification code";
                await emailSender.SendAsync(candidate, subject,
                    template.Verification(code, (int)(challenge.ExpiresAt - challenge.CreatedAt).TotalMinutes, changingEmail));
            }
            else await smsSender.SendAsync(candidate, message, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Provider errors can contain the destination or message body.
            throw new ContactVerificationException(503, "Could not send the verification code. Try again shortly.");
        }
        return new(challenge.Id, challenge.ExpiresAt, ResendSeconds);
    }

    public async Task<VerificationStatus> ConfirmAsync(int tenantId, string userId, Guid challengeId, string? code, CancellationToken ct)
    {
        var key = GetHashKey() ?? throw new ContactVerificationException(503, "Verification is currently unavailable.");
        var now = clock.GetUtcNow();
        var guessWindow = now.UtcDateTime.AddMinutes(-15);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var user = await GetCustomerAsync(tenantId, userId, ct);
        var challenge = await db.CustomerContactChallenges.SingleOrDefaultAsync(x => x.Id == challengeId &&
            x.TenantId == tenantId && x.UserId == userId, ct);
        if (challenge is null || challenge.ClosedAt.HasValue || challenge.ExpiresAt <= now.UtcDateTime ||
            challenge.FailedAttempts >= MaxGuesses || challenge.SecurityStamp != user.SecurityStamp)
            throw new ContactVerificationException(400, InvalidCode);

        var recentGuesses = await db.CustomerContactChallenges.Where(x => x.TenantId == tenantId &&
            x.UserId == userId && x.Channel == challenge.Channel && x.CreatedAt > guessWindow).SumAsync(x => x.FailedAttempts, ct);
        if (recentGuesses >= MaxRecentGuesses)
            throw new ContactVerificationException(429, "Too many verification attempts. Try again later.");

        challenge.Version = Guid.NewGuid();
        if (code is not { Length: 6 } || code.Any(c => c is < '0' or > '9') ||
            !CryptographicOperations.FixedTimeEquals(challenge.CodeHash, Hash(key, challenge, code)))
        {
            challenge.FailedAttempts++;
            if (challenge.FailedAttempts >= MaxGuesses) challenge.ClosedAt = now.UtcDateTime;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            throw new ContactVerificationException(400, InvalidCode);
        }

        challenge.ClosedAt = now.UtcDateTime;
        if (challenge.Channel == Email)
        {
            if (await db.Users.AnyAsync(x => x.Id != userId && x.NormalizedEmail == challenge.NormalizedDestination, ct))
                throw new ContactVerificationException(409, "This contact cannot be verified for this account.");
            // Changing the recovery address invalidates outstanding Identity password-reset tokens.
            if (user.EmailVerifiedAtUtc == null && await db.Tenants.AnyAsync(x => x.Id == tenantId && x.Code == "freshmooz", ct))
            {
                var id = $"welcome:{user.Id}";
                if (!await db.CustomerEmails.AnyAsync(x => x.Id == id, ct))
                    db.CustomerEmails.Add(new() { Id = id, TenantId = tenantId, UserId = user.Id });
            }
            if (user.NormalizedEmail != challenge.NormalizedDestination) user.SecurityStamp = Guid.NewGuid().ToString();
            user.Email = challenge.Destination;
            user.EmailConfirmed = true;
            user.EmailVerifiedAtUtc = now;
        }
        else
        {
            if (await db.Users.AnyAsync(x => x.Id != userId && x.TenantId == tenantId &&
                x.MobileVerifiedAtUtc != null && x.PhoneNumber == challenge.NormalizedDestination, ct))
                throw new ContactVerificationException(409, "This contact cannot be verified for this account.");
            user.PhoneNumber = challenge.NormalizedDestination;
            user.PhoneNumberConfirmed = true;
            user.MobileVerifiedAtUtc = now;
        }

        if (!(await users.UpdateAsync(user)).Succeeded)
            throw new ContactVerificationException(409, "Could not verify this contact. Request a new code.");
        await transaction.CommitAsync(ct);
        return Status(user);
    }

    private async Task<ApplicationUser> GetCustomerAsync(int tenantId, string userId, CancellationToken ct, bool tracking = true)
    {
        var query = tracking ? db.Users : db.Users.AsNoTracking();
        var user = await query.SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Id == userId && x.IsActive, ct);
        if (user is null || await users.IsInRoleAsync(user, "Admin"))
            throw new ContactVerificationException(403, "An active customer account is required.");
        return user;
    }

    private VerificationStatus Status(ApplicationUser user)
    {
        var configured = GetHashKey() is not null;
        var email = user.Email is { } value && value.IndexOf('@') > 0 ? value[..1] + "•••" + value[value.IndexOf('@')..] : null;
        var mobile = user.PhoneNumber is { Length: >= 4 } number
            ? "+91 ••••••" + number[^4..] : null;
        return new(
            new(options.Value.RequireEmail, configured && CanSend(Email), email, user.EmailConfirmed ? user.EmailVerifiedAtUtc : null),
            new(options.Value.RequireMobile, configured && CanSend(Mobile), mobile, user.PhoneNumberConfirmed ? user.MobileVerifiedAtUtc : null));
    }

    private bool CanSend(string channel) => channel == Email ? emailSender is not NoOpEmailSender : smsSender.IsConfigured;

    private byte[]? GetHashKey()
    {
        if (options.Value.HashKeyBase64 is not { Length: > 0 } raw) return null;
        try
        {
            var key = Convert.FromBase64String(raw);
            return key.Length >= 32 ? key : null;
        }
        catch (FormatException) { return null; }
    }

    private static void CheckChannel(string channel)
    {
        if (channel is not (Email or Mobile))
            throw new ContactVerificationException(400, "Choose email or mobile.");
    }

    private static string NormalizeDestination(string channel, string? destination)
    {
        if (channel == Email)
        {
            var address = destination?.Trim();
            if (address is { Length: <= 256 } && MailAddress.TryCreate(address, out var parsed) && parsed.Address == address)
                return address;
            throw new ContactVerificationException(400, "Enter a valid email address.");
        }
        return NormalizeIndianMobile(destination) ??
            throw new ContactVerificationException(400, "Enter a valid Indian mobile number.");
    }

    public static string? NormalizeIndianMobile(string? value)
    {
        if (value is null or { Length: > 32 }) return null;
        var digits = string.Concat(value.Where(c => !char.IsWhiteSpace(c) && c is not ('(' or ')' or '-')));
        if (digits.StartsWith("+91", StringComparison.Ordinal)) digits = digits[3..];
        else if (digits.Length == 12 && digits.StartsWith("91", StringComparison.Ordinal)) digits = digits[2..];
        else if (digits.Length == 11 && digits[0] == '0') digits = digits[1..];
        return digits.Length == 10 && digits[0] is >= '6' and <= '9' && digits.All(c => c is >= '0' and <= '9')
            ? "+91" + digits : null;
    }

    private static byte[] Hash(byte[] key, CustomerContactChallenge challenge, string code) =>
        HMACSHA256.HashData(key, JsonSerializer.SerializeToUtf8Bytes(new
        {
            challenge.Id, challenge.TenantId, challenge.UserId, challenge.Channel, challenge.NormalizedDestination, code
        }));
}
