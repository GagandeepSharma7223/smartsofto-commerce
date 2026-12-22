using System.Net.Mail;
using SmartSofto.Commerce.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Identity;

namespace SmartSofto.Commerce.Api.Services;

public sealed class SupportSettings
{
    public string? Email { get; init; }
    public string? Phone { get; init; }
    public string? WhatsApp { get; init; }
    public string? Hours { get; init; }
    public string? GrievanceName { get; init; }
    public string? GrievanceDesignation { get; init; }
    public string? GrievanceEmail { get; init; }
    public string? GrievancePhone { get; init; }
    public string? BulkInbox { get; init; }
    internal string? Inbox(SupportCategory category) => Address(category == SupportCategory.Bulk ? BulkInbox : StaffInbox);
    public string? StaffInbox { get; init; }
    public string? AdminOrigin { get; init; }
    public int AcknowledgeHours { get; init; } = 48;
    public int? ResolveDays { get; init; }

    internal static string? Address(string? input) => input is { Length: <= 254 } && MailAddress.TryCreate(input, out var address)
        && address.Address == input ? input : null;
}

public sealed record BulkInquiry(string Contact, string? Business, string Phone, string Quantities, string Location);
public sealed record CreateSupport(Guid RequestId, SupportCategory Category, string? Description, int? OrderId,
    string? Email = null, string? Website = null, BulkInquiry? Bulk = null);
public sealed record ChangeSupport(Guid RequestId, int Version, SupportAction Action, string? Message, string? AssignedToId = null, int? OrderItemId = null, decimal? Quantity = null);
public sealed record SupportRow(long Id, SupportCategory Category, SupportStatus Status, int? OrderId, string? OrderNumber,
    string? Customer, DateTime CreatedUtc, DateTime UpdatedUtc, bool AcknowledgementOverdue, bool ResolutionOverdue);
public sealed record SupportDetail(SupportRow Ticket, int Version, string? GuestEmail, int? ClientId,
    DateTime AcknowledgeByUtc, DateTime ResolveByUtc, DateTime? StaffRespondedUtc, IReadOnlyList<SupportPost> Conversation, string? AssignedToId,
    string? ContactPhone, IReadOnlyList<SupportItem> Items);
public sealed record SupportItem(int Id, string Product, decimal Quantity);
public sealed record SupportPost(long Id, bool Staff, SupportAction Action, SupportStatus FromStatus, SupportStatus ToStatus,
    string? Body, DateTime CreatedUtc, string? ActorId, string? AssignedToId, int? OrderItemId, decimal? Quantity);
public sealed record SupportAssignee(string Id, string Name);
public sealed record SupportQueue(IReadOnlyList<SupportRow> Rows, int Open, int InProgress, int AwaitingCustomer, int Overdue, int RecentlyResolved);
public sealed class SupportConflictException() : Exception("This request changed. Refresh it and try again.");

public sealed class SupportService(ApplicationDbContext db, IOptions<SupportSettings> options, TimeProvider clock)
{
    public const int PageSize = 30;
    public const string TenantCode = "freshmooz";
    private SupportSettings Settings => options.Value;

    public Task<int> GetStoreTenantAsync(CancellationToken ct) => db.Tenants.Where(t => t.IsActive && t.Code == TenantCode)
        .Select(t => t.Id).SingleOrDefaultAsync(ct);

    public Task<bool> IsActiveAsync(int tenant, string actor, CancellationToken ct) =>
        db.Users.AnyAsync(u => u.TenantId == tenant && u.Id == actor && u.IsActive, ct);

    private IQueryable<ApplicationUser> Staff(int tenant) =>
        from user in db.Users
        join membership in db.UserRoles on user.Id equals membership.UserId
        join role in db.Roles on membership.RoleId equals role.Id
        where user.TenantId == tenant && user.IsActive && role.NormalizedName == "ADMIN"
        select user;

    public Task<List<SupportAssignee>> StaffAsync(int tenant, CancellationToken ct) =>
        Staff(tenant).OrderBy(s => s.FirstName).ThenBy(s => s.LastName).ThenBy(s => s.Id)
            .Select(s => new SupportAssignee(s.Id, ((s.FirstName ?? "") + " " + (s.LastName ?? "")).Trim())).ToListAsync(ct);

    public async Task<long?> CreateAsync(int tenant, string? user, CreateSupport input, CancellationToken ct)
    {
        var body = ValidateBody(input.Description);
        if (input.RequestId == Guid.Empty || !Enum.IsDefined(input.Category))
            throw new ArgumentException("Choose an issue category and submit a valid request.");
        var email = user == null ? SupportSettings.Address(input.Email?.Trim()) : null;
        string? phone = null;
        if (input.Category == SupportCategory.Bulk)
        {
            static bool Field(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 160 && !value.Any(char.IsControl);
            if (user != null || input.Bulk is not { } bulk || !Field(bulk.Contact) || !Field(bulk.Location)
                || !Field(bulk.Quantities) || !string.IsNullOrWhiteSpace(bulk.Business) && !Field(bulk.Business)
                || (phone = CustomerContactVerification.NormalizeIndianMobile(bulk.Phone)) == null)
                throw new ArgumentException("Check the contact name, Indian mobile, quantities and delivery location.");
            body = ValidateBody($"Contact: {bulk.Contact.Trim()}\nBusiness: {bulk.Business?.Trim()}\nQuantities: {bulk.Quantities.Trim()}\nLocation: {bulk.Location.Trim()}\nRequirements: {body}");
        }
        else if (input.Bulk != null) throw new ArgumentException("Use the bulk enquiry form.");
        if (user == null && (email == null || input.OrderId != null || input.Category is not (SupportCategory.General or SupportCategory.Account or SupportCategory.Bulk)))
            throw new ArgumentException("Enter a valid contact email for your general or account enquiry.");
        if (user != null && !await IsActiveAsync(tenant, user, ct)) return null;
        if (input.OrderId is int orderId && !await db.Orders.AnyAsync(o => o.TenantId == tenant && o.Id == orderId
            && o.Client != null && o.Client.TenantId == tenant && o.Client.UserId == user && o.Client.IsActive, ct)) return null;

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({tenant}, {input.RequestId.GetHashCode()})", ct);
        var existing = await db.SupportTickets.Include(t => t.Entries).SingleOrDefaultAsync(t => t.TenantId == tenant && t.RequestId == input.RequestId, ct);
        if (existing != null)
        {
            if (existing.OwnerId != user || db.DeliveryPhones.Read(existing) != phone || existing.GuestEmail != email || existing.OrderId != input.OrderId
                || existing.Category != input.Category || existing.Entries.Single(e => e.RequestId == input.RequestId).Body != body)
                throw new SupportConflictException();
            return existing.Id;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var month = now.AddMonths(1);
        var configuredDue = now.AddDays(Math.Clamp(Settings.ResolveDays ?? 31, 1, 31));
        var ticket = new SupportTicket
        {
            TenantId = tenant, RequestId = input.RequestId, OwnerId = user, OrderId = input.OrderId, GuestEmail = email,
            Category = input.Category, Status = SupportStatus.Open, CreatedUtc = now, UpdatedUtc = now,
            AcknowledgeByUtc = now.AddHours(Math.Clamp(Settings.AcknowledgeHours, 1, 48)),
            ResolveByUtc = configuredDue < month ? configuredDue : month,
            Entries = [new() { RequestId = input.RequestId, ActorId = user, Body = body, CreatedUtc = now }]
        };
        if (phone != null) db.DeliveryPhones.Set(ticket, phone);
        db.SupportTickets.Add(ticket);
        await db.SaveChangesAsync(ct);
        Notify(ticket, input.RequestId, CustomerEmailKind.SupportReceived, now);
        Notify(ticket, input.RequestId, CustomerEmailKind.SupportStaff, now);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ticket.Id;
    }

    public async Task<SupportDetail?> GetAsync(int tenant, long id, string actor, bool staff, CancellationToken ct)
    {
        var ticket = await Visible(tenant, actor, staff).AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, ct);
        if (ticket == null) return null;
        var posts = await db.SupportEntries.AsNoTracking().Where(e => e.TicketId == id && (staff
                || e.Action < SupportAction.InternalNote))
            .OrderBy(e => e.Id)
            .Select(e => new SupportPost(e.Id, e.Staff, e.Action, e.FromStatus, e.ToStatus, e.Body, e.CreatedUtc,
                staff ? e.ActorId : null, staff ? e.AssignedToId : null, e.OrderItemId, e.Quantity)).ToListAsync(ct);
        var row = (await Rows(Visible(tenant, actor, staff).Where(t => t.Id == id), staff, ct)).Single();
        var client = !staff || ticket.OwnerId == null ? null : await db.Clients.Where(c => c.TenantId == tenant && c.UserId == ticket.OwnerId)
            .Select(c => (int?)c.Id).FirstOrDefaultAsync(ct);
        var items = staff && ticket.OrderId != null ? await db.OrderItems.AsNoTracking().Where(i =>
                i.TenantId == tenant && i.OrderId == ticket.OrderId && i.Order!.TenantId == tenant &&
                i.Order.Client!.TenantId == tenant && i.Order.Client.UserId == ticket.OwnerId)
            .Select(i => new SupportItem(i.Id, i.ProductName, i.Quantity)).ToListAsync(ct) : [];
        return new(row, ticket.Version, staff ? ticket.GuestEmail : null, client,
            ticket.AcknowledgeByUtc, ticket.ResolveByUtc, ticket.StaffRespondedUtc, posts, staff ? ticket.AssignedToId : null, staff ? db.DeliveryPhones.Read(ticket) : null, items);
    }

    public async Task<SupportQueue> ListAsync(int tenant, string actor, bool staff, SupportStatus? status, SupportCategory? category,
        string? search, DateTime? from, DateTime? before, int page, CancellationToken ct)
    {
        var query = Visible(tenant, actor, staff);
        var now = clock.GetUtcNow().UtcDateTime;
        var recent = now.AddDays(-7);
        var counts = staff ? await query.GroupBy(_ => 1).Select(g => new
        {
            Open = g.Count(t => t.Status == SupportStatus.Open),
            Progress = g.Count(t => t.Status == SupportStatus.InProgress),
            Waiting = g.Count(t => t.Status == SupportStatus.AwaitingCustomer),
            Overdue = g.Count(t => t.Status != SupportStatus.Resolved && t.Status != SupportStatus.Closed
                && (t.ResolveByUtc <= now || t.StaffRespondedUtc == null && t.AcknowledgeByUtc <= now)),
            Resolved = g.Count(t => t.ResolvedUtc >= recent && (t.Status == SupportStatus.Resolved || t.Status == SupportStatus.Closed))
        }).SingleOrDefaultAsync(ct) : null;
        if (status.HasValue) query = query.Where(t => t.Status == status);
        if (category.HasValue) query = query.Where(t => t.Category == category);
        if (from.HasValue) query = query.Where(t => t.CreatedUtc >= from);
        if (before.HasValue) query = query.Where(t => t.CreatedUtc < before);
        if (staff && !string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToUpperInvariant();
            if (long.TryParse(term.StartsWith("FM-SUP-", StringComparison.Ordinal) ? term[7..] : term, out var reference))
                query = query.Where(t => t.Id == reference);
            else query = query.Where(t => db.Users.Any(u => u.TenantId == tenant && u.Id == t.OwnerId
                        && (((u.FirstName ?? "") + " " + (u.LastName ?? "")).ToUpper().Contains(term)))
                    || db.Orders.Any(o => o.TenantId == tenant && o.Id == t.OrderId && o.OrderNumber.ToUpper().Contains(term)));
        }
        var rows = await Rows(query.OrderBy(t => !staff ? 0 : t.Status == SupportStatus.Open || t.Status == SupportStatus.InProgress ? 0
                : t.Status == SupportStatus.AwaitingCustomer ? 1 : 2)
            .ThenBy(t => staff && t.Status != SupportStatus.Resolved && t.Status != SupportStatus.Closed
                && (t.ResolveByUtc <= now || t.StaffRespondedUtc == null && t.AcknowledgeByUtc <= now) ? 0 : 1)
            .ThenByDescending(t => t.UpdatedUtc).ThenByDescending(t => t.Id).Skip(Math.Clamp(page, 0, 10000) * PageSize).Take(PageSize), staff, ct);
        return new(rows, counts?.Open ?? 0, counts?.Progress ?? 0, counts?.Waiting ?? 0, counts?.Overdue ?? 0, counts?.Resolved ?? 0);
    }

    public async Task<bool> ChangeAsync(int tenant, long id, string actor, bool staff, ChangeSupport input, CancellationToken ct)
    {
        if (input.RequestId == Guid.Empty || !Enum.IsDefined(input.Action)) throw new ArgumentException("Choose a valid action.");
        if (!staff && input.Action is not (SupportAction.Reply or SupportAction.Reopen)
            || input.Action != SupportAction.Assign && input.AssignedToId != null
            || input.Action == SupportAction.Assign && (input.AssignedToId?.Length > 450 || input.Message != null))
            throw new ArgumentException("Choose a valid support action.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Lock only the caller's visible row before checking its latest version.
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                SELECT "Id" FROM "SupportTickets" WHERE "TenantId" = {tenant} AND "Id" = {id}
                    AND ({staff} OR "OwnerId" = {actor}) FOR UPDATE
                """, ct);
        var ticket = await Visible(tenant, actor, staff).SingleOrDefaultAsync(t => t.Id == id, ct);
        if (ticket == null) return false;
        var needsBody = input.Action >= SupportAction.AffectedItem || input.Action is SupportAction.Reply or SupportAction.RequestInformation or SupportAction.InternalNote;
        var body = needsBody || !string.IsNullOrWhiteSpace(input.Message) ? ValidateBody(input.Message) : null;
        var prior = await db.SupportEntries.SingleOrDefaultAsync(e => e.TicketId == id && e.RequestId == input.RequestId, ct);
        if (prior != null)
        {
            if (prior.ActorId != actor || prior.Staff != staff || prior.Action != input.Action || prior.Body != body
                || prior.AssignedToId != input.AssignedToId || prior.OrderItemId != input.OrderItemId || prior.Quantity != input.Quantity)
                throw new SupportConflictException();
            return true;
        }
        if (ticket.Version != input.Version) throw new SupportConflictException();
        var itemAction = input.Action is SupportAction.AffectedItem or SupportAction.AuthorizeReplacement
            or SupportAction.IssueReplacement or SupportAction.RefundReview;
        if (!itemAction && (input.OrderItemId.HasValue || input.Quantity.HasValue))
            throw new ArgumentException("Select an item action first.");
        if (input.Action >= SupportAction.AffectedItem && ticket.Status >= SupportStatus.Resolved)
            throw new ArgumentException("Reopen this request before adding a resolution.");
        if (itemAction) await RecordItemAsync(ticket, input, actor, ct);
        var state = ticket.Status;
        var next = (staff, input.Action, state) switch
        {
            (_, SupportAction.Reopen, SupportStatus.Resolved) => SupportStatus.InProgress,
            (true, SupportAction.Reopen, SupportStatus.Closed) => SupportStatus.InProgress,
            (true, SupportAction.Close, SupportStatus.Resolved) => SupportStatus.Closed,
            (true, >= SupportAction.AffectedItem, _) => SupportStatus.InProgress,
            (true, SupportAction.InternalNote or SupportAction.Assign, _) => state,
            (true, SupportAction.RequestInformation, SupportStatus.Open or SupportStatus.InProgress or SupportStatus.AwaitingCustomer) => SupportStatus.AwaitingCustomer,
            (true, SupportAction.Resolve, SupportStatus.Open or SupportStatus.InProgress or SupportStatus.AwaitingCustomer) => SupportStatus.Resolved,
            (_, SupportAction.Reply, SupportStatus.Open or SupportStatus.InProgress or SupportStatus.AwaitingCustomer) =>
                !staff && state == SupportStatus.Open ? SupportStatus.Open : SupportStatus.InProgress,
            _ => throw new ArgumentException("This action is unavailable for the current status.")
        };
        var now = clock.GetUtcNow().UtcDateTime;
        if (input.Action == SupportAction.Assign)
        {
            if (input.AssignedToId != null && !await Staff(tenant).AnyAsync(s => s.Id == input.AssignedToId, ct))
                throw new ArgumentException("Choose an active staff member for this store.");
            ticket.AssignedToId = input.AssignedToId;
        }
        ticket.Status = next;
        ticket.Version++;
        ticket.UpdatedUtc = now;
        if (staff && body != null && input.Action < SupportAction.InternalNote) ticket.StaffRespondedUtc ??= now;
        if (next == SupportStatus.Resolved && state != next) ticket.ResolvedUtc = now;
        if (input.Action == SupportAction.Reopen) ticket.ResolvedUtc = null;
        db.SupportEntries.Add(new() { TicketId = id, RequestId = input.RequestId, ActorId = actor, Staff = staff,
            Action = input.Action, OrderItemId = input.OrderItemId, Quantity = input.Quantity, FromStatus = state, ToStatus = next, Body = body, CreatedUtc = now, AssignedToId = input.AssignedToId });
        var kind = (staff, input.Action) switch
        {
            (false, _) => CustomerEmailKind.SupportStaff,
            (true, SupportAction.Reply) => CustomerEmailKind.SupportReply,
            (true, SupportAction.RequestInformation) => CustomerEmailKind.SupportInformation,
            (true, SupportAction.Resolve) => CustomerEmailKind.SupportResolved,
            _ => (CustomerEmailKind?)null
        };
        if (kind is { } notification) Notify(ticket, input.RequestId, notification, now);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    private async Task RecordItemAsync(SupportTicket ticket, ChangeSupport input, string actor, CancellationToken ct)
    {
        if (ticket.OrderId is not int orderId || input.OrderItemId is not int itemId ||
            input.Quantity is not decimal qty || qty <= 0 || decimal.Round(qty, 3) != qty)
            throw new ArgumentException("Select an affected order item and a positive quantity.");
        var tenant = ticket.TenantId;
        await FinancialWrite.LockOrderClientAsync(db, tenant, orderId);
        var item = await db.OrderItems.AsNoTracking().Where(i => i.TenantId == tenant && i.Id == itemId &&
                i.OrderId == orderId && i.Order!.TenantId == tenant && i.Order.Client!.TenantId == tenant &&
                i.Order.Client.UserId == ticket.OwnerId && i.Product!.TenantId == tenant)
            .Select(i => new { i.ProductId, i.Quantity, i.Order!.Status, i.Product!.IsLooseQuantity }).SingleOrDefaultAsync(ct);
        if (item == null || qty > item.Quantity || !item.IsLooseQuantity && qty != decimal.Truncate(qty))
            throw new ArgumentException("Check the product and quantity against the original order.");
        if (await db.LineCancellations.AnyAsync(e => e.TenantId == tenant && e.OrderId == orderId &&
            e.ProductId == item.ProductId && e.Action == "Approved", ct))
            throw new ArgumentException("This product was cancelled. Review its existing resolution.");
        var entries = await db.SupportEntries.AsNoTracking().Where(e => e.OrderItemId == itemId &&
            db.SupportTickets.Any(t => t.Id == e.TicketId && t.TenantId == tenant && t.OrderId == orderId))
            .Select(e => new { e.TicketId, e.Action, e.Quantity }).ToListAsync(ct);
        decimal Total(SupportAction action, bool all = false) =>
            entries.Where(e => (all || e.TicketId == ticket.Id) && e.Action == action).Sum(e => e.Quantity ?? 0);
        var affected = Total(SupportAction.AffectedItem);
        if (input.Action == SupportAction.AffectedItem)
        {
            if (affected + qty > item.Quantity) throw new ArgumentException("The affected quantity exceeds the order line.");
            return;
        }
        if (input.Action == SupportAction.IssueReplacement)
        {
            if (item.Status != OrderStatus.Delivered ||
                Total(input.Action) + qty > Total(SupportAction.AuthorizeReplacement))
                throw new ArgumentException("Check the remaining authorized replacement quantity for this delivered order.");
            try
            {
                await new InventoryService(db).AdjustStock(tenant, item.ProductId, -qty, "Replacement",
                    $"Support FM-SUP-{ticket.Id:D6}, order {orderId}, item {itemId}", actor, "Support", ticket.Id.ToString());
            }
            catch (InvalidOperationException) { throw new ArgumentException("Check stock and quantity before issuing the replacement."); }
            return;
        }
        if (Total(SupportAction.AuthorizeReplacement) + Total(SupportAction.RefundReview) + qty > affected ||
            Total(SupportAction.AuthorizeReplacement, true) + Total(SupportAction.RefundReview, true) + qty > item.Quantity)
            throw new ArgumentException("Record the affected quantity first. Check other resolutions for this item.");
        if (input.Action == SupportAction.AuthorizeReplacement && item.Status != OrderStatus.Delivered)
            throw new ArgumentException("Replacements require a delivered order.");
        // Refund review only refers staff to the existing financial workflow. It never posts a payment.
    }

    private IQueryable<SupportTicket> Visible(int tenant, string actor, bool staff) =>
        db.SupportTickets.Where(t => t.TenantId == tenant && (staff || t.OwnerId == actor));

    private async Task<List<SupportRow>> Rows(IQueryable<SupportTicket> source, bool staff, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return await source.Select(t => new SupportRow(t.Id, t.Category, t.Status, t.OrderId,
            db.Orders.Where(o => o.Id == t.OrderId && o.TenantId == t.TenantId).Select(o => o.OrderNumber).FirstOrDefault(),
            staff && t.OwnerId != null ? db.Users.Where(u => u.Id == t.OwnerId && u.TenantId == t.TenantId)
                .Select(u => ((u.FirstName ?? "") + " " + (u.LastName ?? "")).Trim()).FirstOrDefault() ?? "" : null,
            t.CreatedUtc, t.UpdatedUtc,
            t.Status != SupportStatus.Closed && t.Status != SupportStatus.Resolved && t.StaffRespondedUtc == null && t.AcknowledgeByUtc <= now,
            t.Status != SupportStatus.Closed && t.Status != SupportStatus.Resolved && t.ResolveByUtc <= now)).ToListAsync(ct);
    }

    private void Notify(SupportTicket ticket, Guid operation, CustomerEmailKind kind, DateTime now)
    {
        if (kind == CustomerEmailKind.SupportStaff ? Settings.Inbox(ticket.Category) == null : ticket.OwnerId == null) return;
        db.CustomerEmails.Add(new()
        {
            Id = $"support:{ticket.Id}:{operation:N}:{kind}", Kind = kind, TenantId = ticket.TenantId,
            UserId = kind == CustomerEmailKind.SupportStaff ? "support-inbox" : ticket.OwnerId!,
            SupportTicketId = ticket.Id, NextAttemptUtc = now
        });
    }

    private static string ValidateBody(string? value) => value?.Trim() is { Length: >= 3 and <= 4000 } text ? text
        : throw new ArgumentException("Enter a message between 3 and 4,000 characters.");
}
