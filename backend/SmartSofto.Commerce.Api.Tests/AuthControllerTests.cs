using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.RateLimiting;
using SmartSofto.Commerce.Api.Controllers;
using SmartSofto.Commerce.Api.Services;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Application.Settings;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Identity;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Api.Tests
{
    public class AuthControllerTests
    {
        [Fact]
        public async Task FieldbookCustomerRoleAtStaffBoundary()
        {
            await using var fixture = await AuthControllerFixture.CreateAsync();
            var password = Guid.NewGuid().ToString("N") + "Aa1!";
            var registration = await fixture.CreateStorefront().Register(new("fictional@fixture.invalid", password, "Tester"), default);
            var customer = Assert.IsType<StorefrontAuthController.RegistrationResponse>(
                Assert.IsType<OkObjectResult>(registration.Result).Value).User;
            var login = await fixture.CreateController().Login(new LoginRequest { Username = customer.Username, Password = password });
            var response = Assert.IsType<LoginResponse>(login.Value);
            Assert.Equal("User", response.User.Role);

            var services = new ServiceCollection().AddLogging().AddAuthorization();
            await using var provider = services.BuildServiceProvider();
            var auth = provider.GetRequiredService<Microsoft.AspNetCore.Authorization.IAuthorizationService>();
            var policies = provider.GetRequiredService<Microsoft.AspNetCore.Authorization.IAuthorizationPolicyProvider>();
            var principal = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
                new[] { new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, response.User.Role!) }, "fixture"));
            foreach (var action in new[] {
                typeof(AdminInventoryController).GetMethod(nameof(AdminInventoryController.AdjustInventory))!,
                typeof(RazorpayCheckoutController).GetMethod(nameof(RazorpayCheckoutController.Exceptions))!
            })
            {
                var attributes = action.DeclaringType!.GetCustomAttributes(true).Concat(action.GetCustomAttributes(true)).ToList();
                Assert.Empty(attributes.OfType<Microsoft.AspNetCore.Authorization.IAllowAnonymous>());
                var policy = await Microsoft.AspNetCore.Authorization.AuthorizationPolicy.CombineAsync(policies,
                    attributes.OfType<Microsoft.AspNetCore.Authorization.IAuthorizeData>());
                Assert.NotNull(policy);
                Assert.False((await auth.AuthorizeAsync(principal, null, policy.Requirements)).Succeeded);
            }
        }

        [Fact]
        public async Task StorefrontEmailLoginPreservesExistingUsernamesAndRejectsOtherTenants()
        {
            await using var fixture = await AuthControllerFixture.CreateAsync();
            const string password = "Customer@12345";
            var user = new ApplicationUser { UserName = "legacy-name", Email = "existing@example.com", TenantId = 1 };
            Assert.True((await fixture.UserManager.CreateAsync(user, password)).Succeeded);
            Assert.True((await fixture.UserManager.AddToRoleAsync(user, "User")).Succeeded);
            fixture.Db.Tenants.Add(new SmartSofto.Commerce.Domain.Models.Tenant { Id = 2, Code = "other", Name = "Other", IsActive = true });
            await fixture.Db.SaveChangesAsync();

            var credentials = new StorefrontAuthController.Credentials(" EXISTING@example.com ", password);
            var login = Assert.IsType<OkObjectResult>((await fixture.CreateStorefront().Login(credentials, default)).Result);
            Assert.Equal("legacy-name", Assert.IsType<LoginResponse>(login.Value).User.Username);
            Assert.IsType<UnauthorizedObjectResult>((await fixture.CreateStorefront("other").Login(credentials, default)).Result);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(" \t\u00a0 ")]
        public async Task StorefrontRegistrationRejectsMissingFirstName(string? firstName)
        {
            await using var fixture = await AuthControllerFixture.CreateAsync();
            const string email = "new@example.com";
            var result = await fixture.CreateStorefront().Register(new(email, "Customer@12345", firstName), default);

            var badRequest = Assert.IsType<BadRequestObjectResult>(result.Result);
            Assert.Equal("Please enter your first name.", JsonSerializer.SerializeToElement(badRequest.Value).GetProperty("message").GetString());
            Assert.Null(await fixture.UserManager.FindByEmailAsync(email));
        }

        [Theory]
        [InlineData(null, null)]
        [InlineData("  D'Souza  ", "D'Souza")]
        public async Task StorefrontRegistrationTrimsNamesAndKeepsLastNameOptional(string? lastName, string? expectedLastName)
        {
            await using var fixture = await AuthControllerFixture.CreateAsync();
            const string email = "new@example.com";
            var result = await fixture.CreateStorefront().Register(new(email, "Customer@12345", "  María José-Anne O’Neill  ", lastName), default);

            Assert.IsType<OkObjectResult>(result.Result);
            var user = await fixture.UserManager.FindByEmailAsync(email);
            Assert.NotNull(user);
            Assert.Equal("María José-Anne O’Neill", user.FirstName);
            Assert.Equal(expectedLastName, user.LastName);
            Assert.Equal(user.DisplayName, Assert.IsType<StorefrontAuthController.RegistrationResponse>(
                Assert.IsType<OkObjectResult>(result.Result).Value).User.DisplayName);
        }

        [Fact]
        public async Task StorefrontRegistrationRejectsMismatchedPasswordConfirmation()
        {
            await using var fixture = await AuthControllerFixture.CreateAsync();
            const string email = "confirm@example.com";
            var result = await fixture.CreateStorefront().Register(new(email, "Customer@12345", "Test",
                ConfirmPassword: "Customer@12345 "), default);
            var error = Assert.IsType<BadRequestObjectResult>(result.Result);
            Assert.Equal("Passwords do not match.", JsonSerializer.SerializeToElement(error.Value).GetProperty("message").GetString());
            Assert.Null(await fixture.UserManager.FindByEmailAsync(email));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task StorefrontRegistrationInitiatesOtpAndKeepsAccountWhenDeliveryFails(bool failDelivery)
        {
            await using var fixture = await AuthControllerFixture.CreateAsync();
            const string email = "new@example.com", password = "Customer@12345";
            fixture.EmailSender.Fail = failDelivery;
            var controller = fixture.CreateStorefront(enableVerification: true);
            var registered = Assert.IsType<OkObjectResult>((await controller.Register(new(email, password, "Customer"), default)).Result);
            var session = Assert.IsType<StorefrontAuthController.RegistrationResponse>(registered.Value);
            Assert.Equal(!failDelivery, session.VerificationEmailSent);
            var challenge = Assert.Single(await fixture.Db.CustomerContactChallenges.ToListAsync());
            Assert.Equal(session.User.Id, challenge.UserId);
            Assert.Equal(email, challenge.Destination);
            Assert.Equal(!failDelivery, fixture.EmailSender.Sent.Task.IsCompleted);
            if (!failDelivery)
            {
                var message = await fixture.EmailSender.Sent.Task;
                Assert.Equal(email, message.Recipient);
                Assert.Equal(1, fixture.EmailSender.Count);
                Assert.True(message.Body.Contains("code", StringComparison.OrdinalIgnoreCase));
                Assert.True(message.Body.Contains("minute", StringComparison.OrdinalIgnoreCase));
            }
            Assert.IsType<OkObjectResult>((await controller.Login(new(email, password), default)).Result);
        }

        [Fact]
        public async Task StorefrontFieldbookIdentity()
        {
            await using var fixture = await AuthControllerFixture.CreateAsync();
            var controller = fixture.CreateStorefront();
            var password = Guid.NewGuid().ToString("N") + "!Ab1";
            const string email = "fieldbook@example.test";
            Assert.IsType<OkObjectResult>((await controller.Register(new(email, password, "Tester"), default)).Result);
            foreach (var duplicate in new[] { email, $" {email} " })
            {
                // The controller translates PostgreSQL unique violations. SQLite exposes the constraint directly.
                var error = await Assert.ThrowsAsync<DbUpdateException>(() => controller.Register(new(duplicate, password, "Tester"), default));
                Assert.Equal(2067, Assert.IsType<SqliteException>(error.InnerException).SqliteExtendedErrorCode);
                fixture.Db.ChangeTracker.Clear();
            }
            Assert.Single(await fixture.UserManager.Users.Where(u => u.NormalizedEmail == email.ToUpper()).ToListAsync());
            var wrong = Assert.IsType<UnauthorizedObjectResult>((await controller.Login(new(email, password + "x"), default)).Result);
            var unknown = Assert.IsType<UnauthorizedObjectResult>((await controller.Login(new("absent@example.test", password), default)).Result);
            Assert.Equal(JsonSerializer.Serialize(wrong.Value), JsonSerializer.Serialize(unknown.Value));
            Assert.IsType<OkObjectResult>((await controller.Login(new(email.ToUpperInvariant(), password), default)).Result);
        }

        [Fact]
        public async Task StorefrontFieldbookCaseVariant()
        {
            await using var fixture = await AuthControllerFixture.CreateAsync();
            var controller = fixture.CreateStorefront();
            var password = Guid.NewGuid().ToString("N") + "!Ab1";
            const string email = "case@example.test";
            Assert.IsType<OkObjectResult>((await controller.Register(new(email, password, "Tester"), default)).Result);
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => controller.Register(new(email.ToUpperInvariant(), password, "Tester"), default));
            Assert.Equal(2067, Assert.IsType<SqliteException>(error.InnerException).SqliteExtendedErrorCode);
            fixture.Db.ChangeTracker.Clear();
            Assert.Equal(1, await fixture.UserManager.Users.CountAsync(u => u.NormalizedEmail == email.ToUpper()));
        }

        [Fact]
        public async Task StorefrontRegistrationAndReset_ValidateWithoutConsuming_RejectExpiredAndReusedTokens()
        {
            await using var fixture = await AuthControllerFixture.CreateAsync();
            var controller = fixture.CreateStorefront();
            const string email = "new@example.com", password = "Customer@12345", changed = "Changed@12345";
            var registered = Assert.IsType<OkObjectResult>((await controller.Register(new(email, password, "Test"), default)).Result);
            Assert.StartsWith("customer-", Assert.IsType<StorefrontAuthController.RegistrationResponse>(registered.Value).User.Username);
            var user = (await fixture.UserManager.FindByEmailAsync(email))!;
            var token = await fixture.UserManager.GeneratePasswordResetTokenAsync(user);
            var request = new ResetPasswordDto { Email = email, Token = token, NewPassword = changed };
            Assert.IsType<BadRequestObjectResult>(await controller.ValidateReset(new(email, "invalid"), default));
            Assert.IsType<BadRequestObjectResult>(await controller.ResetPassword(
                new ResetPasswordDto { Email = email, Token = "invalid", NewPassword = changed }, default));

            var lifetime = fixture.TokenOptions.TokenLifespan;
            fixture.TokenOptions.TokenLifespan = TimeSpan.FromSeconds(-1);
            try
            {
                Assert.IsType<BadRequestObjectResult>(await controller.ValidateReset(new(email, token), default));
                Assert.IsType<BadRequestObjectResult>(await controller.ResetPassword(request, default));
            }
            finally { fixture.TokenOptions.TokenLifespan = lifetime; }

            Assert.IsType<OkObjectResult>(await controller.ValidateReset(new(email, token), default));
            Assert.IsType<OkObjectResult>(await controller.ValidateReset(new(email, token), default));
            Assert.IsType<NoContentResult>(await controller.ResetPassword(request, default));
            Assert.IsType<BadRequestObjectResult>(await controller.ValidateReset(new(email, token), default));
            Assert.IsType<BadRequestObjectResult>(await controller.ResetPassword(request, default));
            Assert.IsType<UnauthorizedObjectResult>((await controller.Login(new(email, password), default)).Result);
            Assert.IsType<OkObjectResult>((await controller.Login(new(email, changed), default)).Result);
        }

        [Fact]
        public async Task StorefrontRecoveryUsesFragmentAndKeepsResponsesGeneric()
        {
            await using var fixture = await AuthControllerFixture.CreateAsync();
            const string email = "customer+test@example.com";
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
            using var recovery = new PasswordRecovery(fixture.ScopeFactory, builder.Configuration,
                builder.Environment, NullLogger<PasswordRecovery>.Instance);
            var controller = fixture.CreateStorefront(recovery: recovery);
            Assert.IsType<OkObjectResult>((await controller.Register(new(email, "Customer@12345", "Test"), default)).Result);
            var unknown = Assert.IsType<OkObjectResult>(await controller.ForgotPassword(new() { Email = "unknown@example.com" }, default));
            var existing = Assert.IsType<OkObjectResult>(await controller.ForgotPassword(new() { Email = email }, default));
            Assert.Equal(JsonSerializer.Serialize(unknown.Value), JsonSerializer.Serialize(existing.Value));

            await recovery.StartAsync(default);
            try
            {
                var sent = await fixture.EmailSender.Sent.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(email, sent.Recipient);
                Assert.Equal(1, fixture.EmailSender.Count);
                var href = Assert.Single(System.Text.RegularExpressions.Regex.Matches(sent.Body, @"href=""([^""]+)"""));
                var link = new Uri(WebUtility.HtmlDecode(href.Groups[1].Value));
                Assert.Equal("/reset-password", link.AbsolutePath);
                Assert.Empty(link.Query);
                var fragment = QueryHelpers.ParseQuery(link.Fragment[1..]);
                Assert.Equal(email, fragment["email"].ToString());
                Assert.IsType<OkObjectResult>(await controller.ValidateReset(new(email, fragment["token"].ToString()), default));
                fixture.TokenOptions.TokenLifespan = TimeSpan.FromMinutes(-1);
                Assert.IsType<BadRequestObjectResult>(await controller.ValidateReset(new(email, fragment["token"].ToString()), default));
            }
            finally
            {
                await recovery.StopAsync(default);
            }
        }

        [Theory]
        [InlineData("Development", null, "http://localhost:3001")]
        [InlineData("Production", null, "https://freshmooz.com")]
        [InlineData("Production", "https://www.freshmooz.com/", "https://www.freshmooz.com")]
        public async Task Recovery_UsesStorefrontLink_AndDoesNotDiscloseAccounts(
            string environment, string? configuredStorefront, string expectedOrigin)
        {
            await using var fixture = await AuthControllerFixture.CreateAsync();
            const string email = "customer+test@example.com";
            var user = new ApplicationUser { UserName = email, Email = email, IsActive = true, TenantId = 1 };
            Assert.True((await fixture.UserManager.CreateAsync(user, "Customer@12345")).Succeeded);
            var other = new ApplicationUser
            {
                UserName = "inactive@example.com", Email = "inactive@example.com", IsActive = false, TenantId = 1
            };
            Assert.True((await fixture.UserManager.CreateAsync(other)).Succeeded);
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FrontendBaseUrl"] = "https://admin.example",
                ["StorefrontBaseUrl"] = configuredStorefront
            }).Build();
            using var recovery = new PasswordRecovery(fixture.ScopeFactory, configuration,
                builder.Environment, NullLogger<PasswordRecovery>.Instance);
            var controller = fixture.CreateController(recovery);

            string? response = null;
            string? invalidReset = null;
            foreach (var address in new[] { "not-registered@example.com", other.Email!, email })
            {
                var forgot = Assert.IsType<OkObjectResult>(controller.ForgotPassword(new ForgotPasswordDto { Email = address }));
                response ??= JsonSerializer.Serialize(forgot.Value);
                Assert.Equal(response, JsonSerializer.Serialize(forgot.Value));
                var reset = Assert.IsType<BadRequestObjectResult>(await controller.ResetPassword(new ResetPasswordDto
                {
                    Email = address, Token = "invalid", NewPassword = "Changed@12345"
                }));
                invalidReset ??= JsonSerializer.Serialize(reset.Value);
                Assert.Equal(invalidReset, JsonSerializer.Serialize(reset.Value));
            }

            Assert.False(fixture.EmailSender.Sent.Task.IsCompleted);
            await recovery.StartAsync(CancellationToken.None);
            try
            {
                var (recipient, body) = await fixture.EmailSender.Sent.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(email, recipient);
                Assert.Contains("https://freshmooz.com/media/logo.png", body);
                var href = Assert.Single(System.Text.RegularExpressions.Regex.Matches(body, @"href=""([^""]+)"""));
                var link = new Uri(WebUtility.HtmlDecode(href.Groups[1].Value));
                Assert.Equal(expectedOrigin + "/reset-password", link.GetLeftPart(UriPartial.Path));
                Assert.Empty(link.Query);
                var query = QueryHelpers.ParseQuery(link.Fragment.TrimStart('#'));
                Assert.Equal(email, query["email"].ToString());
                Assert.IsType<OkObjectResult>(await controller.ResetPassword(new ResetPasswordDto
                {
                    Email = query["email"].ToString(), Token = query["token"].ToString(),
                    NewPassword = "Changed@12345"
                }));
            }
            finally
            {
                await recovery.StopAsync(CancellationToken.None);
            }
        }

        [Fact]
        public async Task RecoveryRateLimits_ThrottleBothEndpointsSeparately()
        {
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddRateLimiter(PasswordRecovery.ConfigureRateLimits);
            await using var app = builder.Build();
            app.UseRouting();
            app.UseRateLimiter();
            foreach (var (name, path) in new[]
            {
                (nameof(AuthController.ForgotPassword), "/forgot-password"),
                (nameof(AuthController.ResetPassword), "/reset-password")
            })
            {
                var metadata = typeof(AuthController).GetMethod(name)!
                    .GetCustomAttributes(typeof(EnableRateLimitingAttribute), false);
                app.MapPost(path, () => "ok").WithMetadata(Assert.Single(metadata));
            }

            await app.StartAsync();
            using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(app.Urls)) };
            foreach (var (path, limit) in new[] { ("/forgot-password", 5), ("/reset-password", 10) })
            {
                for (var attempt = 0; attempt <= limit; attempt++)
                {
                    using var result = await client.PostAsJsonAsync(path, new { email = $"address-{attempt}@example.com" });
                    Assert.Equal(attempt < limit ? HttpStatusCode.OK : HttpStatusCode.TooManyRequests, result.StatusCode);
                }
            }
        }

        [Fact]
        public async Task Register_Ignores_ClientSupplied_AdminRole_And_TenantId()
        {
            await using var fixture = await AuthControllerFixture.CreateAsync();
            var controller = fixture.CreateController();

            var result = await controller.Register(new RegisterRequest
            {
                Username = "freshmooz-customer",
                Email = "customer@example.com",
                Password = "Customer@12345",
                FirstName = "Fresh",
                LastName = "Customer",
                Role = "Admin",
                TenantId = 999
            });

            var response = Assert.IsType<LoginResponse>(result.Value);
            Assert.Equal("User", response.User.Role);

            var user = await fixture.UserManager.FindByNameAsync("freshmooz-customer");
            Assert.NotNull(user);
            Assert.Equal(1, user.TenantId);

            var roles = await fixture.UserManager.GetRolesAsync(user);
            Assert.Equal(["User"], roles);
        }

        private sealed class AuthControllerFixture : IAsyncDisposable
        {
            private readonly SqliteConnection _connection;
            private readonly ServiceProvider _services;

            private AuthControllerFixture(SqliteConnection connection, ServiceProvider services)
            {
                _connection = connection;
                _services = services;
            }

            public UserManager<ApplicationUser> UserManager => _services.GetRequiredService<UserManager<ApplicationUser>>();
            public ApplicationDbContext Db => _services.GetRequiredService<ApplicationDbContext>();
            public DataProtectionTokenProviderOptions TokenOptions =>
                _services.GetRequiredService<IOptions<DataProtectionTokenProviderOptions>>().Value;
            public IServiceScopeFactory ScopeFactory => _services.GetRequiredService<IServiceScopeFactory>();
            public FakeEmailSender EmailSender => _services.GetRequiredService<FakeEmailSender>();

            public static async Task<AuthControllerFixture> CreateAsync()
            {
                var connection = new SqliteConnection("DataSource=:memory:");
                await connection.OpenAsync();

                var services = new ServiceCollection();
                services.AddLogging();
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                services.AddHttpContextAccessor();
                services.AddSingleton<FakeEmailSender>();
                services.AddSingleton<IEmailSender>(provider => provider.GetRequiredService<FakeEmailSender>());
                services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(connection));
                services
                    .AddIdentity<ApplicationUser, IdentityRole>()
                    .AddEntityFrameworkStores<ApplicationDbContext>()
                    .AddDefaultTokenProviders();

                var provider = services.BuildServiceProvider();
                var context = provider.GetRequiredService<ApplicationDbContext>();
                await context.Database.EnsureCreatedAsync();

                var roleManager = provider.GetRequiredService<RoleManager<IdentityRole>>();
                if (!await roleManager.RoleExistsAsync("User"))
                {
                    await roleManager.CreateAsync(new IdentityRole("User"));
                }

                if (!await roleManager.RoleExistsAsync("Admin"))
                {
                    await roleManager.CreateAsync(new IdentityRole("Admin"));
                }

                return new AuthControllerFixture(connection, provider);
            }

            public AuthController CreateController(PasswordRecovery? recovery = null)
            {
                var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
                var signIn = _services.GetRequiredService<SignInManager<ApplicationUser>>();
                signIn.Context = context;
                return new AuthController(UserManager, signIn, CreateJwt(), recovery!, Db)
                {
                    ControllerContext = new ControllerContext { HttpContext = context }
                };
            }

            public StorefrontAuthController CreateStorefront(string tenant = "freshmooz", PasswordRecovery? recovery = null,
                bool enableVerification = false)
            {
                var configuration = new ConfigurationBuilder().AddInMemoryCollection(
                    new Dictionary<string, string?> { ["StorefrontTenantCode"] = tenant }).Build();
                var signIn = _services.GetRequiredService<SignInManager<ApplicationUser>>();
                signIn.Context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
                var settings = new ContactVerificationSettings
                {
                    HashKeyBase64 = enableVerification
                        ? Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)) : null
                };
                var verification = new CustomerContactVerification(Db, UserManager, EmailSender,
                    new UnavailableSmsSender(), Options.Create(settings), TimeProvider.System);
                return new StorefrontAuthController(Db, configuration, UserManager, signIn, CreateJwt(), recovery!,
                    verification, NullLogger<StorefrontAuthController>.Instance);
            }

            private static JwtService CreateJwt() => new(Options.Create(new JwtSettings
                {
                    SecretKey = "test-secret-key-change-me-1234567890123456",
                    Issuer = "test-issuer",
                    Audience = "test-audience",
                    ExpirationInHours = 1
                }));

            public async ValueTask DisposeAsync()
            {
                await _services.DisposeAsync();
                await _connection.DisposeAsync();
            }
        }

        private sealed class FakeEmailSender : IEmailSender
        {
            public int Count { get; private set; }
            public bool Fail { get; set; }
            public TaskCompletionSource<(string Recipient, string Body)> Sent { get; } =
                new(TaskCreationOptions.RunContinuationsAsynchronously);

            public Task SendAsync(string toEmail, TransactionalMessage message, CancellationToken ct) =>
                SendAsync(toEmail, message.Subject, message.Html);

            public Task SendAsync(string toEmail, string subject, string htmlBody)
            {
                if (Fail) throw new System.Net.Mail.SmtpException("Mock delivery failure");
                Count++;
                Sent.TrySetResult((toEmail, htmlBody));
                return Task.CompletedTask;
            }
        }
    }
}
