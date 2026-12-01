using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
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
        [Theory]
        [InlineData("Development", null, "http://localhost:3001")]
        [InlineData("Production", null, "https://freshmooz.com")]
        [InlineData("Production", "https://storefront.example/", "https://storefront.example")]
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
                var link = new Uri(WebUtility.HtmlDecode(body.Split('"')[1]));
                Assert.Equal(expectedOrigin + "/reset-password", link.GetLeftPart(UriPartial.Path));
                var query = QueryHelpers.ParseQuery(link.Query);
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
            public IServiceScopeFactory ScopeFactory => _services.GetRequiredService<IServiceScopeFactory>();
            public FakeEmailSender EmailSender => _services.GetRequiredService<FakeEmailSender>();

            public static async Task<AuthControllerFixture> CreateAsync()
            {
                var connection = new SqliteConnection("DataSource=:memory:");
                await connection.OpenAsync();

                var services = new ServiceCollection();
                services.AddLogging();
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
                var jwt = new JwtService(Options.Create(new JwtSettings
                {
                    SecretKey = "test-secret-key-change-me-1234567890123456",
                    Issuer = "test-issuer",
                    Audience = "test-audience",
                    ExpirationInHours = 1
                }));

                return new AuthController(
                    UserManager,
                    null!,
                    jwt,
                    recovery!);
            }

            public async ValueTask DisposeAsync()
            {
                await _services.DisposeAsync();
                await _connection.DisposeAsync();
            }
        }

        private sealed class FakeEmailSender : IEmailSender
        {
            public TaskCompletionSource<(string Recipient, string Body)> Sent { get; } =
                new(TaskCreationOptions.RunContinuationsAsynchronously);

            public Task SendAsync(string toEmail, string subject, string htmlBody)
            {
                Sent.TrySetResult((toEmail, htmlBody));
                return Task.CompletedTask;
            }
        }
    }
}
