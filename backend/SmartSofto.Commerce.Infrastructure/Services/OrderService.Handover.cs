using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Domain.Models;
using System.Text.Json;

namespace SmartSofto.Commerce.Infrastructure.Services;

public record HandoverRequest(Guid RequestId, string Method, long? PreviousId = null, decimal? ActualCost = null,
    string? Name = null, string? Phone = null, string? Provider = null, string? Booking = null,
    string? Tracking = null, string? Notes = null);

public partial class OrderService
{
    private IQueryable<OrderHandover> Assignments(int tenant, int id) =>
        _context.OrderHandovers.AsNoTracking().Where(h => h.TenantId == tenant && h.OrderId == id);

    public async Task<object?> HandoverHistoryAsync(int tenant, int id)
    {
        if (!await _context.Orders.AnyAsync(o => o.TenantId == tenant && o.Id == id)) return null;
        var rows = await Assignments(tenant, id).OrderByDescending(h => h.Id).ToListAsync();
        var staff = await StaffDisplayNamesAsync(tenant, rows.Select(h => h.ActorId));
        return rows.Select(h => new {
            h.Id, h.Method, h.ActualCost, h.ActorId, h.CreatedUtc,
            actorName = staff.GetValueOrDefault(h.ActorId),
            details = h.DetailsCiphertext == null ? null : JsonSerializer.Deserialize<object>(
                _context.DeliveryPhones.Read(h.DetailsCiphertext, null, DeliveryPhoneStorage.Context(h))!)
        }).ToArray();
    }

    private async Task<Dictionary<string, string>> StaffDisplayNamesAsync(int tenant, IEnumerable<string?> actors)
    {
        var ids = actors.OfType<string>().Distinct().ToArray();
        if (ids.Length == 0) return new();
        var users = await _context.Users.AsNoTracking().Where(u => u.TenantId == tenant && ids.Contains(u.Id)).ToListAsync();
        return users.Where(u => !string.IsNullOrWhiteSpace(u.DisplayName)).ToDictionary(u => u.Id, u => u.DisplayName);
    }

    private async Task RecordHandoverAsync(Order order, string? actor, HandoverRequest? data)
    {
        if (data == null || data.RequestId == Guid.Empty || string.IsNullOrWhiteSpace(actor))
            throw new InvalidOperationException("Select a delivery method before dispatch.");
        var history = Assignments(order.TenantId, order.Id);
        var latest = await history.MaxAsync(h => (long?)h.Id) ?? 0;
        if (await history.AnyAsync(h => h.RequestId == data.RequestId)) return;
        if (order.Status == OrderStatus.OutForDelivery ? data.PreviousId != latest : data.PreviousId != null)
            throw new InvalidOperationException("Assignment changed. Refresh before reassigning.");
        static string? Clean(string? text, int limit = 100)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            if (text.Length > limit || text.Any(char.IsControl)) throw new InvalidOperationException("Check delivery field length and characters.");
            return text.Trim();
        }
        var name = Clean(data.Name);
        var phone = Clean(data.Phone, 10);
        var provider = Clean(data.Provider);
        var booking = Clean(data.Booking);
        var tracking = Clean(data.Tracking, 512);
        var notes = Clean(data.Notes, 500);
        if (data.Method is not ("Self" or "Staff" or "ThirdParty") ||
            data.Method == "Staff" && name == null || data.Method == "ThirdParty" && provider == null ||
            data.Method == "Self" && (name ?? phone) != null ||
            data.Method != "ThirdParty" && (provider ?? booking ?? tracking) != null)
            throw new InvalidOperationException("Select a method and supply the staff name or third-party provider as applicable.");
        if (phone != null && !System.Text.RegularExpressions.Regex.IsMatch(phone, @"^[6-9][0-9]{9}$"))
            throw new InvalidOperationException("Enter a valid 10-digit mobile number.");
        if (tracking != null && (!Uri.TryCreate(tracking, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length != 0 || uri.HostNameType != UriHostNameType.Dns || uri.IsLoopback || !uri.IsWellFormedOriginalString()))
            throw new InvalidOperationException("Use an HTTPS tracking URL without credentials.");
        if (data.ActualCost is decimal amount && (amount < 0 || amount >= 10000000000000000m || amount.Scale > 2))
            throw new InvalidOperationException("Enter a non-negative cost with up to two decimal places.");
        var row = new OrderHandover { TenantId = order.TenantId, OrderId = order.Id, RequestId = data.RequestId,
            Method = data.Method, ActorId = actor, ActualCost = data.ActualCost, CreatedUtc = DateTime.UtcNow };
        if (data.Method != "Self" || notes != null)
            row.DetailsCiphertext = _context.DeliveryPhones.Protect(
                JsonSerializer.Serialize(new { name, phone, provider, booking, tracking, notes }), DeliveryPhoneStorage.Context(row));
        _context.OrderHandovers.Add(row);
    }
}
