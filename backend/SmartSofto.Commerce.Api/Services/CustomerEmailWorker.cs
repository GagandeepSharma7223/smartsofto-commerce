using System.Net.Mail;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Identity;

namespace SmartSofto.Commerce.Api.Services;

internal sealed class CustomerEmailWorker(IServiceScopeFactory scopes, IConfiguration configuration,
    ILogger<CustomerEmailWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                if (!configuration.GetValue<bool>("CustomerEmails:Enabled")) continue;
                var origin = TransactionalEmail.StorefrontOrigin(configuration["StorefrontBaseUrl"]);
                if (origin == null)
                {
                    logger.LogWarning("Customer email delivery requires a trusted storefront origin.");
                    continue;
                }
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var sender = scope.ServiceProvider.GetRequiredService<IEmailSender>();
                if (sender is NoOpEmailSender) continue;
                if (sender is SmtpEmailSender { UsesTls: false })
                {
                    logger.LogWarning("Customer email delivery requires SMTP TLS.");
                    continue;
                }
                var ids = await db.CustomerEmails.Where(x => x.State == CustomerEmailState.Pending && x.NextAttemptUtc <= DateTime.UtcNow)
                    .OrderBy(x => x.NextAttemptUtc).ThenBy(x => x.Id).Select(x => x.Id).Take(20).ToListAsync(ct);
                foreach (var id in ids)
                {
                    try { await SendAsync(scope.ServiceProvider, sender, origin, id, ct); }
                    catch (Exception ex) when (!ct.IsCancellationRequested)
                    {
                        // Defer preparation failures. An already claimed submission stays fenced.
                        await db.CustomerEmails.Where(x => x.Id == id && x.State == CustomerEmailState.Pending)
                            .ExecuteUpdateAsync(update => update.SetProperty(x => x.NextAttemptUtc, DateTime.UtcNow.AddMinutes(10)), ct);
                        logger.LogWarning("Customer email processing failed ({FailureType}).", ex.GetType().Name);
                    }
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Customer email queue polling failed ({FailureType}).", ex.GetType().Name);
            }
        }
    }

    internal async Task SendAsync(IServiceProvider services, IEmailSender sender, Uri origin, string id, CancellationToken ct)
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var pending = db.CustomerEmails.Where(x => x.Id == id && x.State == CustomerEmailState.Pending && x.NextAttemptUtc <= DateTime.UtcNow);
        var email = await pending.AsNoTracking().SingleOrDefaultAsync(ct);
        if (email == null) return;

        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == email.UserId
            && x.TenantId == email.TenantId && x.IsActive, ct);
        var template = await TransactionalEmail.ForTenantAsync(db, email.TenantId, ct);
        if (user?.Email == null || !template.IsFreshMooz || !await db.Tenants.AnyAsync(t => t.Id == email.TenantId && t.IsActive, ct)
            || !await users.IsInRoleAsync(user, "User")
            || await users.IsInRoleAsync(user, "Admin"))
        {
            await pending.ExecuteUpdateAsync(update => update.SetProperty(x => x.State, CustomerEmailState.Suppressed), ct);
            return;
        }
        if (!user.EmailConfirmed || user.EmailVerifiedAtUtc == null)
        {
            await pending.ExecuteUpdateAsync(update => update.SetProperty(x => x.NextAttemptUtc, DateTime.UtcNow.AddHours(1)), ct);
            return;
        }

        var greeting = user.DisplayName.Length == 0 ? "Hello" : $"Hello {user.DisplayName}";
        var prepared = email.Kind == CustomerEmailKind.Welcome
            ? new OrderEmailContent(template.Notification("Welcome to FreshMooz", $"{greeting}, your email is verified.",
                "Welcome to FreshMooz. Your account is ready to use.", "Start Shopping", new Uri(origin, "/products")))
            : await OrderEmailContent.PrepareAsync(services, db, email, template, greeting, origin, ct);
        if (prepared.Wait)
        {
            await pending.ExecuteUpdateAsync(update => update.SetProperty(x => x.NextAttemptUtc, DateTime.UtcNow.AddMinutes(10)), ct);
            return;
        }
        if (prepared.Message == null)
        {
            await pending.ExecuteUpdateAsync(update => update.SetProperty(x => x.State, CustomerEmailState.Suppressed), ct);
            return;
        }
        // SMTP has no idempotency key. Keep interrupted or ambiguous submissions fenced for reconciliation.
        var authorized = pending.Where(e => db.Users.Any(x => x.Id == user.Id && x.TenantId == e.TenantId && x.IsActive
            && x.EmailConfirmed && x.EmailVerifiedAtUtc == user.EmailVerifiedAtUtc && x.Email == user.Email)
            && (!e.OrderId.HasValue || db.Orders.Any(o => o.Id == e.OrderId && o.TenantId == e.TenantId
                && db.Clients.Any(c => c.Id == o.ClientId && c.TenantId == e.TenantId && c.UserId == e.UserId && c.IsActive))));
        if (await authorized.ExecuteUpdateAsync(update => update.SetProperty(x => x.State, CustomerEmailState.Submitting)
            .SetProperty(x => x.InvoiceId, prepared.InvoiceId)
            .SetProperty(x => x.NextAttemptUtc, DateTime.UtcNow), ct) == 0)
            return;
        var submitted = db.CustomerEmails.Where(x => x.Id == id && x.State == CustomerEmailState.Submitting);
        try
        {
            await sender.SendAsync(user.Email, prepared.Message, ct);
        }
        catch (SmtpException ex) when (ex.StatusCode is SmtpStatusCode.ServiceNotAvailable
            or SmtpStatusCode.MailboxBusy or SmtpStatusCode.LocalErrorInProcessing or SmtpStatusCode.InsufficientStorage)
        {
            await submitted.ExecuteUpdateAsync(update => update.SetProperty(x => x.State, CustomerEmailState.Pending)
                .SetProperty(x => x.InvoiceId, (int?)null)
                .SetProperty(x => x.NextAttemptUtc, DateTime.UtcNow.AddMinutes(10)), ct);
            logger.LogWarning("Customer email was rejected temporarily ({Kind}).", email.Kind);
            return;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Customer email submission requires reconciliation ({Kind}, {FailureType}).", email.Kind, ex.GetType().Name);
            return;
        }
        await submitted.ExecuteUpdateAsync(update => update.SetProperty(x => x.State, CustomerEmailState.Sent), ct);
    }
}
