using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/admin/promotions")]
public sealed class PromotionsController(ApplicationDbContext db, ICurrentTenantService tenant,
    ICurrentUserService user, StorefrontPromotions promotions, TimeProvider clock) : ControllerBase
{
    public sealed record CampaignInput(string Code, CouponKind Kind, bool IsActive, bool FirstOrderOnly,
        bool RestrictHousehold, decimal Value, decimal MinimumOrder, decimal? MaximumDiscount,
        DateTimeOffset? StartsUtc, DateTimeOffset? EndsUtc, int? CampaignLimit, int? CustomerLimit,
        int? DeliveryZoneId, int? ProductGroupId, int? CategoryId, bool? RestrictDeliveryPhone = null);
    public sealed record ExceptionInput(int ClientId, string Reason, DateTimeOffset ExpiresUtc);

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        if (tenant.TenantId is not int id) return Unauthorized();
        var campaigns = await db.StorefrontCoupons.AsNoTracking().Where(x => x.TenantId == id)
            .OrderBy(x => x.Code).Select(x => new
            {
                Campaign = x,
                HasHistory = db.StorefrontPurchases.Any(p => p.TenantId == id && p.CouponId == x.Id) ||
                    db.StorefrontCouponExceptions.Any(e => e.TenantId == id && e.CouponId == x.Id),
                Reserved = db.StorefrontPurchases.Count(p => p.TenantId == id && p.CouponId == x.Id && p.State == PurchaseState.Reserved),
                Captured = db.StorefrontPurchases.Count(p => p.TenantId == id && p.CouponId == x.Id && p.State == PurchaseState.Captured),
                Completed = db.StorefrontPurchases.Count(p => p.TenantId == id && p.CouponId == x.Id && p.State == PurchaseState.Completed),
                Expenditure = db.StorefrontPurchases.Where(p => p.TenantId == id && p.CouponId == x.Id
                    && (p.State == PurchaseState.Completed || p.State == PurchaseState.Captured)).Sum(p => p.Discount),
                WaivedOrders = db.StorefrontPurchases.Count(p => p.TenantId == id && p.CouponId == x.Id
                    && p.FreeDelivery && (p.State == PurchaseState.Completed || p.State == PurchaseState.Captured))
            }).ToListAsync(ct);
        var zones = await db.DeliveryZones.Where(x => x.TenantId == id).Select(x => new { x.Id, x.Name }).ToListAsync(ct);
        var groups = await db.StorefrontProductGroups.Where(x => x.TenantId == id)
            .Select(x => new { x.Id, Name = x.DisplayName }).ToListAsync(ct);
        var categories = await db.StorefrontCategories.Where(x => x.TenantId == id)
            .Select(x => new { x.Id, x.Name }).ToListAsync(ct);
        return Ok(new { promotions.IntroductoryReady, promotions.DeliveryPhoneRestrictionReady, zones, groups, categories,
            campaigns = campaigns.Select(x => new { x.Campaign, x.HasHistory, x.Reserved, x.Captured, x.Completed, x.Expenditure,
                x.WaivedOrders, Available = x.Campaign.CampaignLimit is int max
                    ? (int?)Math.Max(0, max - x.Reserved - x.Captured - x.Completed) : null }) });
    }

    [HttpPost]
    public Task<IActionResult> Create(CampaignInput input, CancellationToken ct) => Save(null, input, ct);

    [HttpPut("{couponId:int}")]
    public Task<IActionResult> Update(int couponId, CampaignInput input, CancellationToken ct) => Save(couponId, input, ct);

    private async Task<IActionResult> Save(int? couponId, CampaignInput input, CancellationToken ct)
    {
        if (tenant.TenantId is not int id) return Unauthorized();
        var code = StorefrontPromotions.NormalizeCode(input.Code);
        if (code == null || !StorefrontPromotions.ValidCode(code) || !Enum.IsDefined(input.Kind)
            || !ValidAmount(input.Value) || !ValidAmount(input.MinimumOrder)
            || (input.MaximumDiscount.HasValue && (!ValidAmount(input.MaximumDiscount.Value) || input.MaximumDiscount == 0))
            || input.CampaignLimit is <= 0 || input.CustomerLimit is <= 0
            || (input.StartsUtc.HasValue && input.EndsUtc <= input.StartsUtc)
            || (input.RestrictHousehold && !input.FirstOrderOnly)
            || (input.Kind == CouponKind.FreeDelivery ? input.Value != 0 : input.Value <= 0)
            || (input.Kind == CouponKind.Percentage && input.Value > 100))
            return BadRequest("Check the coupon code, amount, dates and redemption limits.");
        if (input.FirstOrderOnly && input.IsActive && !promotions.IntroductoryReady)
            return BadRequest("Introductory campaigns require operational email and SMS verification and promotion identity configuration.");
        if (input.RestrictDeliveryPhone == true && !promotions.DeliveryPhoneRestrictionReady)
            return BadRequest("Delivery phone restrictions require promotion identity configuration.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await promotions.LockTenantAsync(id, ct);
        if (await db.StorefrontCoupons.AnyAsync(x => x.TenantId == id && x.Id != couponId && x.Code == code, ct))
            return Conflict("That coupon code is already in use.");
        if ((input.DeliveryZoneId is int zone && !await db.DeliveryZones.AnyAsync(x => x.TenantId == id && x.Id == zone, ct))
            || (input.CategoryId is int category && !await db.StorefrontCategories.AnyAsync(x => x.TenantId == id && x.Id == category, ct))
            || (input.ProductGroupId is int group && !await db.StorefrontProductGroups.AnyAsync(x => x.TenantId == id
                && x.Id == group && (!input.CategoryId.HasValue || x.StorefrontCategoryId == input.CategoryId), ct)))
            return BadRequest("Select restrictions from this tenant and use a group in the selected category.");
        var campaign = couponId == null ? new StorefrontCoupon { TenantId = id }
            : await db.StorefrontCoupons.SingleOrDefaultAsync(x => x.TenantId == id && x.Id == couponId, ct);
        if (campaign == null) return NotFound();
        if (campaign.ArchivedUtc.HasValue) return Conflict("Restore this campaign before editing it.");
        if (couponId.HasValue && await HasPending(id, campaign.Id, ct))
            return Conflict("Resolve pending promotion transactions before editing this campaign.");
        if (couponId.HasValue && input.CampaignLimit is int max && await db.StorefrontPurchases.CountAsync(
            x => x.TenantId == id && x.CouponId == couponId && x.State != PurchaseState.Released, ct) > max)
            return BadRequest("The limit cannot be lower than the number of reserved and redeemed coupons.");
        campaign.Code = code;
        campaign.Kind = input.Kind;
        campaign.IsActive = input.IsActive;
        campaign.FirstOrderOnly = input.FirstOrderOnly;
        campaign.RestrictHousehold = input.RestrictHousehold;
        if (input.RestrictDeliveryPhone.HasValue) campaign.RestrictDeliveryPhone = input.RestrictDeliveryPhone.Value;
        campaign.Value = input.Value;
        campaign.MinimumOrder = input.MinimumOrder;
        campaign.MaximumDiscount = input.MaximumDiscount;
        campaign.StartsUtc = input.StartsUtc?.UtcDateTime;
        campaign.EndsUtc = input.EndsUtc?.UtcDateTime;
        campaign.CampaignLimit = input.CampaignLimit;
        campaign.CustomerLimit = input.CustomerLimit;
        campaign.DeliveryZoneId = input.DeliveryZoneId;
        campaign.ProductGroupId = input.ProductGroupId;
        campaign.CategoryId = input.CategoryId;
        if (!couponId.HasValue) db.StorefrontCoupons.Add(campaign);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Ok(campaign);
    }

    [HttpPost("{couponId:int}/{transition:regex(^(activate|deactivate|archive|restore)$)}")]
    public Task<IActionResult> ChangeStatus(int couponId, string transition, CancellationToken ct) =>
        ChangeCampaign(couponId, transition, ct);

    [HttpDelete("{couponId:int}")]
    public Task<IActionResult> Delete(int couponId, CancellationToken ct) => ChangeCampaign(couponId, "delete", ct);

    private async Task<IActionResult> ChangeCampaign(int couponId, string action, CancellationToken ct)
    {
        if (tenant.TenantId is not int id || user.UserId is not { Length: > 0 }) return Unauthorized();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await promotions.LockTenantAsync(id, ct);
        var campaign = await db.StorefrontCoupons.SingleOrDefaultAsync(x => x.TenantId == id && x.Id == couponId, ct);
        if (campaign == null) return NotFound();
        if (action is "delete" or "archive" && await HasPending(id, couponId, ct))
            return Conflict("Resolve pending promotion transactions first.");

        switch (action)
        {
            case "activate":
                if (campaign.ArchivedUtc.HasValue) return Conflict("Restore this campaign before activating it.");
                if (campaign.FirstOrderOnly && !promotions.IntroductoryReady)
                    return Conflict("Introductory campaign verification is disabled.");
                if (campaign.EndsUtc <= clock.GetUtcNow().UtcDateTime) return Conflict("Update the expired end date first.");
                campaign.IsActive = true;
                break;
            case "deactivate":
                campaign.IsActive = false;
                break;
            case "restore":
                if (campaign.ArchivedUtc.HasValue)
                {
                    campaign.ArchivedUtc = null;
                    campaign.IsActive = false;
                }
                break;
            case "archive":
            case "delete":
                var hasHistory = await db.StorefrontPurchases.AnyAsync(x => x.TenantId == id && x.CouponId == couponId, ct)
                    || await db.StorefrontCouponExceptions.AnyAsync(x => x.TenantId == id && x.CouponId == couponId, ct);
                if (action == "delete")
                {
                    if (hasHistory) return Conflict("Campaigns with redemption or exception history must be archived.");
                    db.StorefrontCoupons.Remove(campaign);
                }
                else
                {
                    if (!hasHistory) return Conflict("Unused campaigns can be deleted.");
                    campaign.IsActive = false;
                    campaign.ArchivedUtc ??= clock.GetUtcNow().UtcDateTime;
                }
                break;
            default:
                return BadRequest("Choose a supported campaign action.");
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NoContent();
    }

    private Task<bool> HasPending(int tenantId, int couponId, CancellationToken ct) =>
        db.StorefrontPurchases.AnyAsync(x => x.TenantId == tenantId && x.CouponId == couponId &&
            (x.State == PurchaseState.Reserved || x.State == PurchaseState.Captured), ct);

    [HttpGet("{couponId:int}/history")]
    public async Task<IActionResult> History(int couponId, [FromQuery] long? before, [FromQuery] long? exceptionsBefore,
        CancellationToken ct)
    {
        if (tenant.TenantId is not int id) return Unauthorized();
        if (!await db.StorefrontCoupons.AnyAsync(x => x.TenantId == id && x.Id == couponId, ct))
            return NotFound();
        var redemptions = await db.StorefrontPurchases.AsNoTracking()
            .Where(x => x.TenantId == id && x.CouponId == couponId && (!before.HasValue || x.Id < before))
            .OrderByDescending(x => x.Id).Take(50).Select(x => new
            {
                x.Id, x.ClientId, x.CheckoutId, x.OrderId, x.State, x.CreatedUtc, x.ReleasedUtc,
                x.ReleasedByUserId, x.Discount, x.FreeDelivery, x.ExceptionId
            }).ToListAsync(ct);
        var exceptions = await db.StorefrontCouponExceptions.AsNoTracking()
            .Where(x => x.TenantId == id && x.CouponId == couponId && (!exceptionsBefore.HasValue || x.Id < exceptionsBefore))
            .OrderByDescending(x => x.Id).Take(50).ToListAsync(ct);
        return Ok(new { redemptions, exceptions });
    }

    [HttpPost("{couponId:int}/exceptions")]
    public async Task<IActionResult> ApproveException(int couponId, ExceptionInput input, CancellationToken ct)
    {
        if (tenant.TenantId is not int id || user.UserId is not { Length: > 0 } admin) return Unauthorized();
        if (input.Reason?.Trim() is not { Length: > 0 and <= 500 } reason || input.ExpiresUtc <= clock.GetUtcNow())
            return BadRequest("Provide a reason and a future expiry for the exception.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await promotions.LockTenantAsync(id, ct);
        if (!await db.StorefrontCoupons.AnyAsync(x => x.TenantId == id && x.Id == couponId && x.FirstOrderOnly && x.ArchivedUtc == null, ct)
            || !await db.Clients.AnyAsync(x => x.TenantId == id && x.Id == input.ClientId && x.UserId != null && x.IsActive, ct))
            return NotFound();
        if (await db.StorefrontCouponExceptions.AnyAsync(x => x.TenantId == id && x.CouponId == couponId
            && x.ClientId == input.ClientId && x.ExpiresUtc > clock.GetUtcNow().UtcDateTime
            && !db.StorefrontPurchases.Any(p => p.TenantId == id && p.ExceptionId == x.Id && p.State != PurchaseState.Released), ct))
            return Conflict("An unused exception already exists for this account.");
        db.StorefrontCouponExceptions.Add(new StorefrontCouponException
        {
            TenantId = id, ClientId = input.ClientId, CouponId = couponId, ApprovedByUserId = admin,
            Reason = reason, CreatedUtc = clock.GetUtcNow().UtcDateTime, ExpiresUtc = input.ExpiresUtc.UtcDateTime
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NoContent();
    }

    [HttpPost("reservations/{purchaseId:long}/release")]
    public async Task<IActionResult> Release(long purchaseId, CancellationToken ct)
    {
        if (tenant.TenantId is not int id || user.UserId is not { Length: > 0 } admin) return Unauthorized();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await promotions.LockTenantAsync(id, ct);
        var purchase = await db.StorefrontPurchases.SingleOrDefaultAsync(x => x.TenantId == id && x.Id == purchaseId, ct);
        if (purchase == null) return NotFound();
        if (!await promotions.ReleaseUnsentAsync(purchase, admin, ct))
            return Conflict("Only reservations confirmed never sent to Razorpay can be released here.");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NoContent();
    }

    private static bool ValidAmount(decimal amount) => amount >= 0 && amount < 10_000_000_000_000_000m
        && decimal.Round(amount, 2) == amount;
}
