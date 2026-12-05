using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace SmartSofto.Commerce.Infrastructure.Services;

public sealed class ContactVerificationSettings
{
    public bool RequireEmail { get; set; }
    public bool RequireMobile { get; set; }
    public string? HashKeyBase64 { get; set; }
}

public sealed class ContactVerificationPolicy(ApplicationDbContext db, IOptions<ContactVerificationSettings> options)
{
    public bool IsEnforced => options.Value.RequireEmail || options.Value.RequireMobile;

    public async Task EnsureNewPurchaseAsync(int tenantId, string userId, CancellationToken ct = default)
    {
        if (!IsEnforced) return;
        var user = await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == userId && x.TenantId == tenantId && x.IsActive, ct)
            ?? throw new InvalidOperationException("An active customer account is required.");
        // Staff ordering remains outside customer verification.
        if (await db.UserRoles.AnyAsync(x => x.UserId == userId
            && db.Roles.Any(role => role.Id == x.RoleId && role.NormalizedName == "ADMIN"), ct)) return;
        if (options.Value.RequireEmail && (!user.EmailConfirmed || user.EmailVerifiedAtUtc is null || string.IsNullOrEmpty(user.NormalizedEmail)))
            throw new InvalidOperationException("Verify your account email before placing an order.");
        if (options.Value.RequireMobile && (!user.PhoneNumberConfirmed || user.MobileVerifiedAtUtc is null || string.IsNullOrEmpty(user.PhoneNumber)))
            throw new InvalidOperationException("Verify your account mobile number before placing an order.");
    }

    public async Task<int> GetOrderClientIdAsync(int tenantId, string userId, int? requestedId, CancellationToken ct)
    {
        var clientId = await db.Clients.AsNoTracking().Where(x => x.TenantId == tenantId && x.UserId == userId
            && x.IsActive && (!requestedId.HasValue || x.Id == requestedId.Value))
            .Select(x => (int?)x.Id).FirstOrDefaultAsync(ct);
        return clientId ?? throw new InvalidOperationException("An owned customer profile is required for checkout.");
    }
}
