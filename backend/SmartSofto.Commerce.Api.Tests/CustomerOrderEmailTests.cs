using System.Collections.Concurrent;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using SmartSofto.Commerce.Api.Services;
using SmartSofto.Commerce.Api.Settings;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Identity;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Api.Tests;

public sealed class CustomerOrderEmailTests
{
    [Theory]
    [InlineData("customer@fixture.invalid\r\nBcc: other@fixture.invalid", "Order confirmed")]
    [InlineData("customer@fixture.invalid", "Order confirmed\r\nBcc: other@fixture.invalid")]
    public async Task SmtpRejectsInjectedHeadersBeforeConnecting(string recipient, string subject)
    {
        var sender = new SmtpEmailSender(Options.Create(new SmtpSettings
        {
            Host = "relay.fixture.invalid", FromEmail = "store@fixture.invalid"
        }));
        await Assert.ThrowsAsync<FormatException>(() => sender.SendAsync(recipient, new TransactionalMessage(subject, "<p>Order</p>", "Order"), default));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AttachesAuthorizedInvoiceOrNotifiesOnceWhenAvailable(bool invoiceAvailable)
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.Pdf.Available = invoiceAvailable;
        var confirmation = await fixture.Queue(CustomerEmailKind.OrderConfirmed);
        var invoice = await fixture.Queue(CustomerEmailKind.Invoice);
        await Task.WhenAll(fixture.Send(confirmation), fixture.Send(confirmation));
        var sent = Assert.Single(fixture.Sender.Messages);
        Assert.Equal("verified@fixture.invalid", sent.Recipient);
        Assert.Contains("Order: ORD10", sent.Message.Text);
        Assert.Contains("Payment status: Paid via Razorpay", sent.Message.Text);
        Assert.Contains("Order total: INR 112.50", sent.Message.Text);
        Assert.Contains("Amount paid: INR 100.00", sent.Message.Text);
        Assert.Contains("Line total: INR 100.00", sent.Message.Text);
        Assert.DoesNotContain("9876543210", sent.Message.Text);
        Assert.DoesNotContain("9876543210", sent.Message.Html);
        Assert.Contains("1 Piece", sent.Message.Text);
        Assert.Contains("https://freshmooz.com/order/10", sent.Message.Text);
        Assert.Contains("&lt;script&gt;", sent.Message.Html);
        Assert.DoesNotContain("<script>", sent.Message.Html);
        Assert.Equal(invoiceAvailable, sent.Message.InvoicePdf != null);
        await fixture.Send(invoice);
        fixture.Pdf.Available = true;
        await fixture.MakeDue(invoice);
        await fixture.Send(invoice);
        await fixture.Send(invoice);
        Assert.Equal(invoiceAvailable ? 1 : 2, fixture.Sender.Messages.Count);
        if (!invoiceAvailable)
        {
            var notice = fixture.Sender.Messages.Last().Message;
            Assert.Equal("Your FreshMooz invoice", notice.Subject);
            Assert.Contains("https://freshmooz.com/order/10#invoice", notice.Text);
            Assert.Contains("Invoice: INV", notice.Text);
        }
        Assert.All(fixture.Pdf.Calls, call => Assert.Equal((1, 101), call));
    }

    [Theory]
    [InlineData("other", 1, true)]
    [InlineData("buyer", 2, true)]
    [InlineData("buyer", 1, false)]
    public async Task NeverRendersOrSendsForUnverifiedOrWrongOwner(string userId, int tenantId, bool verified)
    {
        await using var fixture = await Fixture.CreateAsync();
        if (!verified) await fixture.Db.Users.ExecuteUpdateAsync(update => update.SetProperty(u => u.EmailConfirmed, false));
        await fixture.Send(await fixture.Queue(CustomerEmailKind.OrderConfirmed, userId: userId, tenantId: tenantId));
        Assert.Empty(fixture.Sender.Messages);
        Assert.Empty(fixture.Pdf.Calls);
    }

    [Fact]
    public async Task LifecycleUpdatesRecheckStateAndNeverExposeStaffNotes()
    {
        await using var fixture = await Fixture.CreateAsync();
        var db = fixture.Db;
        var request = Guid.NewGuid();
        db.OrderCancellations.Add(new() { Id = request, TenantId = 1, OrderId = 10, RequestedByUserId = "buyer",
            RequestedAtUtc = DateTime.UtcNow, Reason = CancellationReason.ChangedMind, State = CancellationState.Requested });
        await db.SaveChangesAsync();
        var requested = await fixture.Queue(CustomerEmailKind.CancellationRequested, cancellationId: request);
        await db.OrderCancellations.ExecuteUpdateAsync(update => update.SetProperty(c => c.State, CancellationState.Rejected)
            .SetProperty(c => c.DecisionNote, "internal-only reconciliation memo"));
        await fixture.Send(requested);
        var rejected = await fixture.Queue(CustomerEmailKind.CancellationRejected, cancellationId: request);
        await Task.WhenAll(fixture.Send(rejected), fixture.Send(rejected));
        var sent = Assert.Single(fixture.Sender.Messages).Message;
        Assert.Equal("Cancellation request declined", sent.Subject);
        Assert.DoesNotContain("internal-only", sent.Text);
        Assert.Equal(CustomerEmailState.Suppressed, await db.CustomerEmails.Where(x => x.Id == requested).Select(x => x.State).SingleAsync());

        var checkout = await db.RazorpayCheckouts.SingleAsync();
        db.RazorpayRefunds.Add(new() { Id = "rfnd_sample", CheckoutId = checkout.Id, PaymentId = "payment",
            AmountPaise = 2000, Status = RazorpayRefundStatus.Pending });
        await db.SaveChangesAsync();
        var processing = await fixture.Queue(CustomerEmailKind.RefundProcessing, refundId: "rfnd_sample");
        await db.RazorpayRefunds.ExecuteUpdateAsync(update => update.SetProperty(r => r.Status, RazorpayRefundStatus.Failed));
        await fixture.Send(processing);
        var failed = await fixture.Queue(CustomerEmailKind.RefundFailed, refundId: "rfnd_sample");
        await db.RazorpayRefunds.ExecuteUpdateAsync(update => update.SetProperty(r => r.Status, RazorpayRefundStatus.Processed));
        await fixture.Send(failed);
        await fixture.Send(await fixture.Queue(CustomerEmailKind.Refund, refundId: "rfnd_sample"));
        Assert.Equal(new[] { "Cancellation request declined", "Partial refund processed" },
            fixture.Sender.Messages.Select(x => x.Message.Subject));
    }

    [Fact]
    public async Task DispatchRequiresCurrentCommittedHandoverAndSendsOnce()
    {
        await using var fixture = await Fixture.CreateAsync();
        var db = fixture.Db;
        await db.Orders.Where(o => o.Id == 10).ExecuteUpdateAsync(update => update.SetProperty(o => o.Status, OrderStatus.OutForDelivery));
        var id = await fixture.Queue(CustomerEmailKind.Dispatched);
        await fixture.Send(id);
        Assert.Empty(fixture.Sender.Messages);
        db.OrderStatusChanges.Add(new() { TenantId = 1, OrderId = 10, PreviousStatus = OrderStatus.Preparing,
            NewStatus = OrderStatus.OutForDelivery, ChangedAtUtc = DateTime.UtcNow });
        await db.SaveChangesAsync();
        await db.CustomerEmails.Where(e => e.Id == id).ExecuteUpdateAsync(update => update.SetProperty(e => e.State, CustomerEmailState.Pending));
        await Task.WhenAll(fixture.Send(id), fixture.Send(id));
        var sent = Assert.Single(fixture.Sender.Messages).Message;
        Assert.Equal("Your order is on its way", sent.Subject);
        Assert.Contains("https://freshmooz.com/order/10", sent.Text);
        Assert.DoesNotContain("Porter", sent.Text);
    }

    [Fact]
    public async Task SendsLifecycleAndProcessedRefundAmountsWithOrderReference()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.Db.Orders.Where(o => o.Id == 10).ExecuteUpdateAsync(update => update.SetProperty(o => o.Status, OrderStatus.Delivered));
        await fixture.Send(await fixture.Queue(CustomerEmailKind.Delivered));
        await fixture.Db.Orders.Where(o => o.Id == 10).ExecuteUpdateAsync(update => update.SetProperty(o => o.Status, OrderStatus.Cancelled));
        await fixture.Send(await fixture.Queue(CustomerEmailKind.Cancelled));
        var checkout = await fixture.Db.RazorpayCheckouts.SingleAsync();
        fixture.Db.RazorpayRefunds.AddRange(
            new RazorpayRefund { Id = "partial", CheckoutId = checkout.Id, AmountPaise = 3500, PaymentId = "payment", Status = RazorpayRefundStatus.Processed },
            new RazorpayRefund { Id = "final", CheckoutId = checkout.Id, AmountPaise = 6500, PaymentId = "payment", Status = RazorpayRefundStatus.Processed },
            new RazorpayRefund { Id = "failed", CheckoutId = checkout.Id, AmountPaise = 100, PaymentId = "payment", Status = RazorpayRefundStatus.Failed });
        await fixture.Db.SaveChangesAsync();
        await fixture.Send(await fixture.Queue(CustomerEmailKind.Refund, refundId: "partial"));
        await fixture.Send(await fixture.Queue(CustomerEmailKind.Refund, refundId: "final", fullyRefunded: true));
        await fixture.Send(await fixture.Queue(CustomerEmailKind.Refund, refundId: "failed"));
        var messages = fixture.Sender.Messages.Select(sent => sent.Message).ToArray();
        Assert.Equal(new[] { "Order delivered", "Order cancelled", "Partial refund processed", "Full refund processed" },
            messages.Select(m => m.Subject));
        Assert.Contains("INR 35.00", messages[2].Text);
        Assert.Contains("INR 65.00", messages[3].Text);
        Assert.All(messages, m => Assert.Contains("Order: ORD10", m.Text));
    }

    [Fact]
    public async Task FieldbookTemporaryRejectionKeepsIdentity()
    {
        await using var fixture = await Fixture.CreateAsync();
        var id = await fixture.Queue(CustomerEmailKind.OrderConfirmed);
        fixture.Sender.TemporaryRejection = true;
        await fixture.Send(id);
        var pending = await fixture.Db.CustomerEmails.AsNoTracking().SingleAsync(e => e.Id == id);
        Assert.Equal(CustomerEmailState.Pending, pending.State);
        Assert.True(pending.NextAttemptUtc > DateTime.UtcNow);
        fixture.Sender.TemporaryRejection = false;
        await fixture.Send(id);
        Assert.Empty(fixture.Sender.Messages);
        await fixture.Db.CustomerEmails.Where(e => e.Id == id)
            .ExecuteUpdateAsync(u => u.SetProperty(e => e.NextAttemptUtc, DateTime.UtcNow.AddMinutes(-1)));
        await fixture.Send(id);
        await fixture.Send(id);
        Assert.Equal("verified@fixture.invalid", Assert.Single(fixture.Sender.Messages).Recipient);
        var sent = await fixture.Db.CustomerEmails.AsNoTracking().SingleAsync(e => e.Id == id);
        Assert.Equal(CustomerEmailState.Sent, sent.State);
        Assert.Equal(pending.Kind, sent.Kind);
        Assert.Equal(pending.OrderId, sent.OrderId);
    }

    [Fact]
    public async Task FencesAmbiguousAttachmentSubmissionAgainstRetriesAndInvoiceNotice()
    {
        await using var fixture = await Fixture.CreateAsync();
        var confirmation = await fixture.Queue(CustomerEmailKind.OrderConfirmed);
        var invoice = await fixture.Queue(CustomerEmailKind.Invoice);
        fixture.Sender.Fail = true;
        await fixture.Send(confirmation);
        fixture.Sender.Fail = false;
        await fixture.Send(confirmation);
        await fixture.Send(invoice);
        Assert.Single(fixture.Sender.Messages);
        Assert.Equal(CustomerEmailState.Submitting, (await fixture.Db.CustomerEmails.AsNoTracking()
            .SingleAsync(e => e.Id == confirmation)).State);
        Assert.Equal(1, await fixture.Db.Orders.CountAsync(o => o.Id == 10 && o.AmountPaid == 100));
    }

    private sealed class PdfStub : IInvoicePdfService
    {
        public bool Available { get; set; } = true;
        public ConcurrentQueue<(int Tenant, int Invoice)> Calls { get; } = new();
        public Task<InvoicePdfResult?> GenerateInvoicePdfAsync(int tenantId, int invoiceId)
        {
            Calls.Enqueue((tenantId, invoiceId));
            return Task.FromResult<InvoicePdfResult?>(Available ? new()
            {
                Content = "%PDF-test"u8.ToArray(), InvoiceNumber = "INV", SellerBusinessName = "FreshMooz", FileName = "invoice.pdf"
            } : null);
        }
    }

    [Fact]
    public async Task SupportNotificationsSendOnceToVerifiedOwnerOrApprovedInbox()
    {
        await using var fixture = await Fixture.CreateAsync();
        var settings = new SupportSettings { StaffInbox = "support-staff@fixture.invalid", AdminOrigin = "https://admin.freshmooz.com" };
        var service = new SupportService(fixture.Db, Microsoft.Extensions.Options.Options.Create(settings), TimeProvider.System);
        var input = new CreateSupport(Guid.NewGuid(), SupportCategory.MissingItem, "Private fictional complaint", 10);
        var ticketId = await service.CreateAsync(1, "buyer", input, default);
        Assert.NotNull(ticketId);
        Assert.Equal(ticketId, await service.CreateAsync(1, "buyer", input, default));
        var jobs = await fixture.Db.CustomerEmails.AsNoTracking().Where(e => e.SupportTicketId == ticketId).ToListAsync();
        Assert.Equal(2, jobs.Count);
        var receipt = jobs.Single(e => e.Kind == CustomerEmailKind.SupportReceived);
        var staff = jobs.Single(e => e.Kind == CustomerEmailKind.SupportStaff);
        await Task.WhenAll(fixture.Send(receipt.Id), fixture.Send(receipt.Id), fixture.Send(staff.Id), fixture.Send(staff.Id));
        Assert.Equal(2, fixture.Sender.Messages.Count);
        var received = Assert.Single(fixture.Sender.Messages, msg => msg.Recipient == "verified@fixture.invalid");
        Assert.Contains($"/account-support?id={ticketId}", received.Message.Html);
        Assert.DoesNotContain("Private fictional complaint", received.Message.Html);
        Assert.DoesNotContain("9876543210", received.Message.Text);
        var internalAlert = Assert.Single(fixture.Sender.Messages, msg => msg.Recipient == settings.StaffInbox);
        Assert.Contains($"https://admin.freshmooz.com/support?id={ticketId}", internalAlert.Message.Text);

        var buyer = await fixture.Db.Users.SingleAsync(u => u.Id == "buyer");
        buyer.EmailVerifiedAtUtc = null;
        await fixture.Db.SaveChangesAsync();
        var next = await service.CreateAsync(1, "buyer", input with { RequestId = Guid.NewGuid() }, default);
        var pending = await fixture.Db.CustomerEmails.AsNoTracking()
            .SingleAsync(e => e.SupportTicketId == next && e.Kind == CustomerEmailKind.SupportReceived);
        await fixture.Send(pending.Id);
        Assert.Equal(2, fixture.Sender.Messages.Count);

        fixture.Sender.Fail = true;
        var staffRetry = await fixture.Db.CustomerEmails.AsNoTracking()
            .SingleAsync(e => e.SupportTicketId == next && e.Kind == CustomerEmailKind.SupportStaff);
        await fixture.Send(staffRetry.Id);
        await fixture.MakeDue(staffRetry.Id);
        await fixture.Send(staffRetry.Id);
        Assert.Equal(3, fixture.Sender.Messages.Count);
        var state = await fixture.Db.CustomerEmails.AsNoTracking().SingleAsync(e => e.Id == staffRetry.Id);
        Assert.Equal(CustomerEmailState.Submitting, state.State);
    }

    private sealed class RecordingSender : IEmailSender
    {
        public bool TemporaryRejection { get; set; }
        public bool Fail { get; set; }
        public ConcurrentQueue<(string Recipient, TransactionalMessage Message)> Messages { get; } = new();
        public Task SendAsync(string toEmail, string subject, string htmlBody) => throw new NotSupportedException();
        public Task SendAsync(string toEmail, TransactionalMessage message, CancellationToken ct)
        {
            if (TemporaryRejection)
                throw new System.Net.Mail.SmtpException(System.Net.Mail.SmtpStatusCode.MailboxBusy);
            Messages.Enqueue((toEmail, message));
            return Fail ? Task.FromException(new TimeoutException("Mock SMTP outcome unknown.")) : Task.CompletedTask;
        }
    }

    private sealed class Fixture(string? path, ServiceProvider services, AsyncServiceScope scope, PdfStub pdf) : IAsyncDisposable
    {
        public PdfStub Pdf => pdf;
        public RecordingSender Sender { get; } = new();
        public ApplicationDbContext Db => scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        public static async Task<Fixture> CreateAsync()
        {
            var postgres = Environment.GetEnvironmentVariable("SMARTSOFTO_ORDER_EMAIL_TEST_POSTGRES");
            string? path = null;
            var collection = new ServiceCollection();
            collection.AddLogging();
            collection.AddSingleton(Microsoft.Extensions.Options.Options.Create(new SupportSettings
            {
                StaffInbox = "support-staff@fixture.invalid", AdminOrigin = "https://admin.freshmooz.com"
            }));
            if (string.IsNullOrWhiteSpace(postgres))
            {
                path = Path.Combine(Path.GetTempPath(), $"order-email-{Guid.NewGuid():N}.db");
                collection.AddDbContext<ApplicationDbContext>(options => options.UseSqlite($"Data Source={path};Pooling=False"));
            }
            else
            {
                var connection = new NpgsqlConnectionStringBuilder(postgres);
                Assert.Equal("127.0.0.1", connection.Host);
                Assert.NotEqual(5432, connection.Port);
                Assert.Equal("postgres", connection.Database);
                connection.Database = $"smartsofto_email_test_{Guid.NewGuid():N}";
                collection.AddDbContext<ApplicationDbContext>(options => options.UseNpgsql(connection.ConnectionString));
            }
            collection.AddIdentityCore<ApplicationUser>().AddRoles<IdentityRole>().AddEntityFrameworkStores<ApplicationDbContext>();
            collection.AddScoped<IOrderService>(sp =>
            {
                var db = sp.GetRequiredService<ApplicationDbContext>();
                return new OrderService(db, new InventoryService(db), new OrderPricingService(db), new ClientAccountService(db));
            });
            var pdf = new PdfStub();
            collection.AddSingleton<IInvoicePdfService>(pdf);
            var services = collection.BuildServiceProvider();
            var fixture = new Fixture(path, services, services.CreateAsyncScope(), pdf);
            var db = fixture.Db;
            await db.Database.EnsureCreatedAsync();
            await CustomerInvoiceDownloadTests.SeedAsync(db);
            var roleId = await db.Roles.Where(r => r.NormalizedName == "USER").Select(r => r.Id).SingleAsync();
            db.Users.Add(new ApplicationUser { Id = "other", TenantId = 1, Email = "other@fixture.invalid",
                EmailConfirmed = true, EmailVerifiedAtUtc = DateTimeOffset.UtcNow });
            var buyer = await db.Users.SingleAsync(u => u.Id == "buyer");
            buyer.Email = "verified@fixture.invalid";
            buyer.EmailConfirmed = true;
            buyer.EmailVerifiedAtUtc = DateTimeOffset.UtcNow;
            db.UserRoles.AddRange(new IdentityUserRole<string> { UserId = buyer.Id, RoleId = roleId },
                new IdentityUserRole<string> { UserId = "other", RoleId = roleId });
            var order = await db.Orders.SingleAsync(o => o.Id == 10);
            order.ShippingAddressLine1 = "<script>Street</script>";
            order.ShippingPhone = "9876543210";
            order.PaymentMethod = PaymentMethod.Razorpay;
            order.InvoiceStatus = InvoiceStatus.Paid;
            order.AmountPaid = 100;
            order.TotalAmount = 112.50m;
            db.OrderItems.Add(new() { OrderId = 10, TenantId = 1, ProductId = 1, ProductName = "Product",
                Quantity = 1, UnitPrice = 100, LineTotal = 100 });
            db.RazorpayCheckouts.Add(new() { Id = Guid.NewGuid(), TenantId = 1, ClientId = 1, UserId = buyer.Id,
                OrderId = 10, InvoiceId = 101, GatewayPaymentId = "payment", AmountPaise = 10000 });
            await db.SaveChangesAsync();
            return fixture;
        }

        public async Task<string> Queue(CustomerEmailKind kind, string userId = "buyer", int tenantId = 1,
            string? refundId = null, bool fullyRefunded = false, Guid? cancellationId = null)
        {
            var id = cancellationId is Guid request ? CustomerEmail.CancellationKey(10, kind, request)
                : refundId == null ? CustomerEmail.OrderKey(10, kind) : CustomerEmail.RefundKey(refundId, kind);
            Db.CustomerEmails.Add(new() { Id = id, Kind = kind, TenantId = tenantId, UserId = userId, OrderId = 10,
                RefundId = refundId, FullyRefunded = fullyRefunded });
            await Db.SaveChangesAsync();
            return id;
        }

        public Task MakeDue(string id) => Db.CustomerEmails.Where(e => e.Id == id)
            .ExecuteUpdateAsync(update => update.SetProperty(e => e.NextAttemptUtc, DateTime.UtcNow.AddMinutes(-1)));

        public async Task Send(string id)
        {
            await using var sending = services.CreateAsyncScope();
            using var worker = new CustomerEmailWorker(services.GetRequiredService<IServiceScopeFactory>(),
                new ConfigurationBuilder().Build(), NullLogger<CustomerEmailWorker>.Instance);
            await worker.SendAsync(sending.ServiceProvider, Sender, new Uri("https://freshmooz.com"), id, default);
        }

        public async ValueTask DisposeAsync()
        {
            if (path == null) await Db.Database.EnsureDeletedAsync();
            await scope.DisposeAsync();
            await services.DisposeAsync();
            if (path != null) File.Delete(path);
        }
    }
}
