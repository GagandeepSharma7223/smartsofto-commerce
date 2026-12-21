using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartSofto.Commerce.Api.Services;
using SmartSofto.Commerce.Api.Controllers;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Identity;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Api.Tests;

public sealed class CustomerContactVerificationTests
{
    private const string Password = "Existing!Password123";
    private const string FirstEmail = "first@fixture.invalid";
    private const string Mobile = "+919876543210";

    [Theory]
    [InlineData("09876543210", Mobile)]
    [InlineData("+91 (98765) 43210", Mobile)]
    [InlineData("919876543210", Mobile)]
    [InlineData("+1 9876543210", null)]
    [InlineData("98765abc43210", null)]
    [InlineData("5876543210", null)]
    public void NormalizesIndianMobileNumbers(string input, string? expected) =>
        Assert.Equal(expected, CustomerContactVerification.NormalizeIndianMobile(input));

    [Fact]
    public async Task OtpIsHashedScopedSingleUseAndExpiresAfterFiveMinutes()
    {
        await using var fixture = await Fixture.CreateAsync();
        var challenge = await fixture.Issue("first", 1, "email");
        var code = fixture.Sender.Code(FirstEmail);
        Assert.Matches("^[0-9]{6}$", code);
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var saved = await db.CustomerContactChallenges.SingleAsync();
            Assert.Equal(32, saved.CodeHash.Length);
            Assert.False(saved.CodeHash.SequenceEqual(System.Text.Encoding.UTF8.GetBytes(code)));
        }
        await Expect(400, () => fixture.Confirm("other", 2, challenge.Id, code));
        await Expect(400, () => fixture.Confirm("second", 1, challenge.Id, code));
        Assert.NotNull((await fixture.Confirm("first", 1, challenge.Id, code)).Email.VerifiedAtUtc);
        await Expect(400, () => fixture.Confirm("first", 1, challenge.Id, code));

        var mobile = await fixture.Issue("first", 1, "mobile", Mobile);
        fixture.Clock.Advance(TimeSpan.FromMinutes(5));
        await Expect(400, () => fixture.Confirm("first", 1, mobile.Id, fixture.Sender.Code(Mobile)));
    }

    [Fact]
    public async Task FirstEmailVerificationQueuesWelcomeAndChangingAddressDoesNotQueueAgain()
    {
        await using var fixture = await Fixture.CreateAsync();
        var challenge = await fixture.Issue("first", 1, "email");
        await fixture.Confirm("first", 1, challenge.Id, fixture.Sender.Code(FirstEmail));
        fixture.Clock.Advance(TimeSpan.FromMinutes(2));
        const string replacement = "replacement@fixture.invalid";
        var change = await fixture.Issue("first", 1, "email", replacement, Password);
        await fixture.Confirm("first", 1, change.Id, fixture.Sender.Code(replacement));
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var welcome = Assert.Single(await db.CustomerEmails.ToListAsync());
        Assert.Equal("first", welcome.UserId);
        Assert.Equal("welcome:first", welcome.Id);
        Assert.Equal(1, welcome.TenantId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WelcomeUsesVerifiedRecipientAndPreventsResendingAfterRestart(bool ambiguousDelivery)
    {
        await using var fixture = await Fixture.CreateAsync();
        var challenge = await fixture.Issue("first", 1, "email");
        await fixture.Confirm("first", 1, challenge.Id, fixture.Sender.Code(FirstEmail));
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByIdAsync("first");
        Assert.NotNull(user);
        user.FirstName = "<img src=x onerror=alert(1)>";
        Assert.True((await users.AddToRoleAsync(user, "User")).Succeeded);

        var scopes = fixture.Services.GetRequiredService<IServiceScopeFactory>();
        var configuration = new ConfigurationBuilder().Build();
        var origin = new Uri("https://freshmooz.com");
        using var worker = new CustomerEmailWorker(scopes, configuration, NullLogger<CustomerEmailWorker>.Instance);
        fixture.Sender.WelcomeFailure = new System.Net.Mail.SmtpException(System.Net.Mail.SmtpStatusCode.MailboxBusy);
        await worker.SendAsync(services, fixture.Sender, origin, "welcome:first", default);
        var db = services.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(CustomerEmailState.Pending, (await db.CustomerEmails.AsNoTracking().SingleAsync()).State);
        await db.CustomerEmails.ExecuteUpdateAsync(update => update.SetProperty(e => e.NextAttemptUtc, DateTime.UtcNow.AddMinutes(-1)));

        fixture.Sender.WelcomeFailure = ambiguousDelivery ? new TimeoutException("Mock SMTP delivery outcome unknown") : null;
        await worker.SendAsync(services, fixture.Sender, origin, "welcome:first", default);
        using var restarted = new CustomerEmailWorker(scopes, configuration, NullLogger<CustomerEmailWorker>.Instance);
        await restarted.SendAsync(services, fixture.Sender, origin, "welcome:first", default);
        Assert.Equal(ambiguousDelivery ? CustomerEmailState.Submitting : CustomerEmailState.Sent,
            (await db.CustomerEmails.AsNoTracking().SingleAsync()).State);
        Assert.Equal(2, fixture.Sender.WelcomeMessages.Count);
        Assert.All(fixture.Sender.WelcomeMessages, sent =>
        {
            Assert.Equal(FirstEmail, sent.Recipient);
            Assert.DoesNotContain(user.FirstName, sent.Message.Html);
            Assert.Contains("&lt;img", sent.Message.Html);
            Assert.Contains("https://freshmooz.com/products", sent.Message.Text);
        });
    }

    [Theory]
    [InlineData("https://freshmooz.com/", true)]
    [InlineData("https://www.freshmooz.com", true)]
    [InlineData("http://freshmooz.com", false)]
    [InlineData("https://freshmooz.com@fixture.invalid", false)]
    [InlineData("https://freshmooz.com.fixture.invalid", false)]
    [InlineData("https://freshmooz.com/?returnTo=https://fixture.invalid", false)]
    public void CustomerEmailOriginUsesOnlyCanonicalHttpsHosts(string candidate, bool trusted) =>
        Assert.Equal(trusted, TransactionalEmail.StorefrontOrigin(candidate) != null);

    [Fact]
    public async Task ResendCooldownAndAttemptLimitsSurviveResending()
    {
        await using var fixture = await Fixture.CreateAsync();
        var first = await fixture.Issue("first", 1, "email");
        await Expect(429, () => fixture.Issue("first", 1, "email"));
        var correct = fixture.Sender.Code(FirstEmail);
        var wrong = correct == "000000" ? "000001" : "000000";
        for (var attempt = 0; attempt < 5; attempt++)
            await Expect(400, () => fixture.Confirm("first", 1, first.Id, wrong));
        await Expect(400, () => fixture.Confirm("first", 1, first.Id, correct));

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        var second = await fixture.Issue("first", 1, "email");
        var newCode = fixture.Sender.Code(FirstEmail);
        wrong = newCode == "000000" ? "000001" : "000000";
        for (var attempt = 0; attempt < 5; attempt++)
            await Expect(400, () => fixture.Confirm("first", 1, second.Id, wrong));
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        await Expect(429, () => fixture.Issue("first", 1, "email"));
    }

    [Fact]
    public async Task ReplacementRequiresPasswordAndKeepsOldRecoveryAddressUntilVerified()
    {
        await using var fixture = await Fixture.CreateAsync();
        var first = await fixture.Issue("first", 1, "email");
        await fixture.Confirm("first", 1, first.Id, fixture.Sender.Code(FirstEmail));
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        const string replacement = "replacement@fixture.invalid";
        await Expect(400, () => fixture.Issue("first", 1, "email", replacement, "incorrect"));
        var pending = await fixture.Issue("first", 1, "email", replacement, Password);
        string resetToken;
        using (var scope = fixture.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var original = await users.FindByEmailAsync(FirstEmail);
            Assert.NotNull(original);
            Assert.Null(await users.FindByEmailAsync(replacement));
            resetToken = await users.GeneratePasswordResetTokenAsync(original);
        }
        await fixture.Confirm("first", 1, pending.Id, fixture.Sender.Code(replacement));
        using (var scope = fixture.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.Null(await users.FindByEmailAsync(FirstEmail));
            var updated = await users.FindByEmailAsync(replacement);
            Assert.NotNull(updated);
            Assert.True(await users.CheckPasswordAsync(updated, Password));
            Assert.False((await users.ResetPasswordAsync(updated, resetToken, "New!Password123")).Succeeded);
            Assert.True((await users.ResetPasswordAsync(updated, await users.GeneratePasswordResetTokenAsync(updated), "New!Password123")).Succeeded);
        }
    }

    [Fact]
    public async Task VerifiedMobileIsUniquePerTenantAndNeverChangesDeliveryAddress()
    {
        await using var fixture = await Fixture.CreateAsync();
        var challenge = await fixture.Issue("first", 1, "mobile", Mobile);
        await fixture.Confirm("first", 1, challenge.Id, fixture.Sender.Code(Mobile));
        var duplicate = await fixture.Issue("second", 1, "mobile", "09876543210");
        await Expect(409, () => fixture.Confirm("second", 1, duplicate.Id, fixture.Sender.Code(Mobile)));
        var otherTenant = await fixture.Issue("other", 2, "mobile", Mobile);
        await fixture.Confirm("other", 2, otherTenant.Id, fixture.Sender.Code(Mobile));
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(2, await db.Users.CountAsync(user => user.PhoneNumber == Mobile && user.MobileVerifiedAtUtc != null));
        Assert.Equal("9876500000", (await db.ClientAddresses.SingleAsync()).Phone);
        Assert.Equal("9876500000", (await db.Clients.SingleAsync()).PhoneNumber);
    }

    [Fact]
    public async Task ExistingNormalizedLoginEmailCannotBeClaimedByAnotherAccount()
    {
        await using var fixture = await Fixture.CreateAsync();
        var challenge = await fixture.Issue("second", 1, "email", FirstEmail.ToUpperInvariant(), Password);
        await Expect(409, () => fixture.Confirm("second", 1, challenge.Id, fixture.Sender.Code(FirstEmail.ToUpperInvariant())));
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Null((await db.Users.SingleAsync(user => user.Id == "second")).EmailVerifiedAtUtc);
    }

    [Fact]
    public async Task ConcurrentIssueAndConfirmEachHaveOnlyOneWinner()
    {
        await using var fixture = await Fixture.CreateAsync();
        var issued = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            try { return await fixture.Issue("first", 1, "mobile", Mobile); }
            catch (Exception ex) when (ex is ContactVerificationException { StatusCode: 429 } || ContactVerificationException.IsWriteConflict(ex)) { return null; }
        })));
        var challenge = Assert.Single(issued.OfType<CustomerContactVerification.ChallengeResponse>());
        Assert.Single(fixture.Sender.Deliveries);
        var code = fixture.Sender.Code(Mobile);
        var confirmed = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            try { await fixture.Confirm("first", 1, challenge.Id, code); return true; }
            catch (Exception ex) when (ex is ContactVerificationException { StatusCode: 400 } || ContactVerificationException.IsWriteConflict(ex)) { return false; }
        })));
        Assert.Single(confirmed, result => result);
    }

    [Fact]
    public async Task DirectOrderEndpointRequiresStaffRegardlessOfVerificationPolicy()
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.Settings.RequireEmail = true;
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("tenant_id", "1"), new Claim(ClaimTypes.NameIdentifier, "first"), new Claim(ClaimTypes.Role, "User")], "Test")),
        };
        var accessor = new HttpContextAccessor { HttpContext = http };
        var orders = new OrderService(db, new InventoryService(db), new OrderPricingService(db), new ClientAccountService(db));
        var controller = new OrdersController(orders, new CurrentTenantService(accessor), new CurrentUserService(accessor),
            scope.ServiceProvider.GetRequiredService<ContactVerificationPolicy>())
        {
            ControllerContext = new ControllerContext { HttpContext = http },
        };
        Assert.IsType<ForbidResult>(await controller.CreateOrder(new()));
        fixture.Settings.RequireEmail = false;
        Assert.IsType<ForbidResult>(await controller.CreateOrder(new()));
        Assert.Empty(db.Orders);
    }

    [Fact]
    public async Task ProvidersFailClosedAndFlagsAreIndependent()
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.Sender.IsConfigured = false;
        await Expect(503, () => fixture.Issue("first", 1, "mobile", Mobile));
        fixture.Settings.HashKeyBase64 = null;
        await Expect(503, () => fixture.Issue("first", 1, "email"));
        using var scope = fixture.Services.CreateScope();
        var policy = scope.ServiceProvider.GetRequiredService<ContactVerificationPolicy>();
        await policy.EnsureNewPurchaseAsync(1, "first");
        fixture.Settings.RequireMobile = true;
        Assert.Contains("mobile", (await Assert.ThrowsAsync<InvalidOperationException>(() => policy.EnsureNewPurchaseAsync(1, "first"))).Message);
        fixture.Settings.RequireMobile = false;
        fixture.Settings.RequireEmail = true;
        Assert.Contains("email", (await Assert.ThrowsAsync<InvalidOperationException>(() => policy.EnsureNewPurchaseAsync(1, "first"))).Message);
        Assert.Empty(fixture.Sender.Deliveries);
    }

    private static async Task Expect(int status, Func<Task> action) =>
        Assert.Equal(status, (await Assert.ThrowsAsync<ContactVerificationException>(action)).StatusCode);

    private sealed class Fixture(string path, ServiceProvider services, CapturingSender sender,
        TestClock clock, ContactVerificationSettings settings) : IAsyncDisposable
    {
        private bool ownsPostgresDatabase;

        public ServiceProvider Services => services;
        public CapturingSender Sender => sender;
        public TestClock Clock => clock;
        public ContactVerificationSettings Settings => settings;

        public async Task<CustomerContactVerification.ChallengeResponse> Issue(string id, int tenant, string channel,
            string? destination = null, string? password = null)
        {
            await using var scope = services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<CustomerContactVerification>()
                .IssueAsync(tenant, id, channel, destination, password, default);
        }

        public async Task<CustomerContactVerification.VerificationStatus> Confirm(string id, int tenant, Guid challengeId, string code)
        {
            await using var scope = services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<CustomerContactVerification>()
                .ConfirmAsync(tenant, id, challengeId, code, default);
        }

        public static async Task<Fixture> CreateAsync()
        {
            var path = Path.Combine(Path.GetTempPath(), $"contact-otp-{Guid.NewGuid():N}.db");
            var sender = new CapturingSender();
            var clock = new TestClock();
            var settings = new ContactVerificationSettings { HashKeyBase64 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) };
            var collection = new ServiceCollection();
            collection.AddLogging();
            collection.AddDataProtection().UseEphemeralDataProtectionProvider();
            var portSetting = Environment.GetEnvironmentVariable("FRESHMOOZ_CONTACT_TEST_PG_PORT");
            var postgres = !string.IsNullOrEmpty(portSetting);
            if (postgres && (!int.TryParse(portSetting, out var parsedPort) || parsedPort is <= 0 or > 65535 or 5432))
                throw new InvalidOperationException("Use a disposable loopback PostgreSQL cluster on a non-default port.");
            var database = $"contact_verification_test_{Guid.NewGuid():N}";
            collection.AddDbContext<ApplicationDbContext>(options =>
            {
                if (postgres)
                    options.UseNpgsql($"Host=127.0.0.1;Port={portSetting};Database={database};Username=contact_test;Pooling=false");
                else
                    options.UseSqlite($"Data Source={path};Pooling=False;Default Timeout=10");
            });
            collection.AddIdentityCore<ApplicationUser>().AddRoles<IdentityRole>().AddEntityFrameworkStores<ApplicationDbContext>().AddDefaultTokenProviders();
            collection.AddSingleton<IOptions<ContactVerificationSettings>>(Options.Create(settings));
            collection.AddSingleton<IEmailSender>(sender);
            collection.AddSingleton<ISmsSender>(sender);
            collection.AddSingleton<TimeProvider>(clock);
            collection.AddScoped<CustomerContactVerification>();
            collection.AddScoped<ContactVerificationPolicy>();
            var services = collection.BuildServiceProvider();
            var fixture = new Fixture(path, services, sender, clock, settings);
            try
            {
                await using var scope = services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                if (postgres)
                {
                    await db.GetService<IRelationalDatabaseCreator>().CreateAsync();
                    fixture.ownsPostgresDatabase = true;
                }
                Assert.True(await db.Database.EnsureCreatedAsync());
                db.Tenants.Add(new Tenant { Id = 2, Name = "Second Tenant", Code = "second" });
                await scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>().CreateAsync(new IdentityRole("User"));
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                foreach (var (id, tenant, email) in new[] { ("first", 1, FirstEmail), ("second", 1, "second@fixture.invalid"), ("other", 2, "other@fixture.invalid") })
                    Assert.True((await users.CreateAsync(new ApplicationUser { Id = id, TenantId = tenant, UserName = id, Email = email }, Password)).Succeeded);
                var client = new Client { TenantId = 1, UserId = "first", Name = "Customer", ReferenceName = "Customer", PhoneNumber = "9876500000" };
                db.Clients.Add(client);
                await db.SaveChangesAsync();
                db.ClientAddresses.Add(new ClientAddress { TenantId = 1, ClientId = client.Id, Phone = "9876500000" });
                await db.SaveChangesAsync();
                return fixture;
            }
            catch
            {
                await fixture.DisposeAsync();
                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (ownsPostgresDatabase)
                {
                    await using var scope = services.CreateAsyncScope();
                    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                    await db.Database.EnsureDeletedAsync();
                }
            }
            finally
            {
                await services.DisposeAsync();
                File.Delete(path);
            }
        }
    }

    private sealed class CapturingSender : IEmailSender, ISmsSender
    {
        public ConcurrentQueue<(string Destination, string Message)> Deliveries { get; } = new();
        public bool IsConfigured { get; set; } = true;
        public Exception? WelcomeFailure { get; set; }
        public ConcurrentQueue<(string Recipient, TransactionalMessage Message)> WelcomeMessages { get; } = new();
        public Task SendAsync(string toEmail, string subject, string htmlBody) => Capture(toEmail, htmlBody);
        public Task SendAsync(string toEmail, TransactionalMessage message, CancellationToken ct)
        {
            if (message.Subject != "Welcome to FreshMooz")
            {
                Assert.Contains("Verification code:", message.Text);
                return Capture(toEmail, message.Html);
            }
            WelcomeMessages.Enqueue((toEmail, message));
            return WelcomeFailure == null ? Task.CompletedTask : Task.FromException(WelcomeFailure);
        }
        public Task SendAsync(string destinationE164, string message, CancellationToken ct) => Capture(destinationE164, message);
        public string Code(string destination)
        {
            var body = Deliveries.Last(message => message.Destination == destination).Message;
            var match = Regex.Match(body, @"(?:>|code is )(?<code>[0-9]{6})(?:</td>|\.)");
            Assert.True(match.Success, "Expected a verification code in the HTML code cell or SMS.");
            return match.Groups["code"].Value;
        }
        private Task Capture(string destination, string message) { Deliveries.Enqueue((destination, message)); return Task.CompletedTask; }
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan elapsed) => now = now.Add(elapsed);
    }
}
