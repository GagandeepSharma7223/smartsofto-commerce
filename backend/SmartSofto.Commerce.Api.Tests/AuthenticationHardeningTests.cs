using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SmartSofto.Commerce.Api.Controllers;
using SmartSofto.Commerce.Api.Services;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Identity;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Api.Tests;

public sealed class AuthenticationHardeningTests
{
    private const string Password = "Customer@12345";

    [Fact]
    public async Task StorefrontRegistrationIsThrottledByClientIp()
    {
        await using var host = await TestHost.StartAsync();
        for (var attempt = 0; attempt < 5; attempt++)
            Assert.Equal(HttpStatusCode.BadRequest, await host.PostStatusAsync("/api/auth/customer/register",
                new { email = "customer@example.test", password = Password }));
        Assert.Equal(HttpStatusCode.TooManyRequests, await host.PostStatusAsync("/api/auth/customer/register",
            new { email = "customer@example.test", password = Password }));
    }

    [Theory]
    [InlineData(null, "issuer", "audience", "8")]
    [InlineData("short", "issuer", "audience", "8")]
    [InlineData("change-me-config-placeholder-not-for-production", "issuer", "audience", "8")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", "issuer", "audience", "8")]
    [InlineData("long-enough-synthetic-key-for-validation", "", "audience", "8")]
    [InlineData("long-enough-synthetic-key-for-validation", "issuer", "", "8")]
    [InlineData("long-enough-synthetic-key-for-validation", "issuer", "audience", "0")]
    public void InvalidJwtConfigurationFailsBeforeTheHostStarts(string? key, string issuer, string audience, string duration)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["JwtSettings:SecretKey"] = key, ["JwtSettings:Issuer"] = issuer,
            ["JwtSettings:Audience"] = audience, ["JwtSettings:ExpirationInHours"] = duration
        }).Build();

        var error = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddCommerceJwtAuthentication(config));
        Assert.Contains("Configure JwtSettings", error.Message);
        if (!string.IsNullOrEmpty(key)) Assert.DoesNotContain(key, error.Message);
    }

    [Fact]
    public async Task LoginEnforcesActiveAccountLockoutAndIpRateLimit()
    {
        await using var host = await TestHost.StartAsync();
        await host.SetActiveAsync("customer", false);
        Assert.Equal(HttpStatusCode.Unauthorized, await host.PostStatusAsync("/api/Auth/login", new { username = "customer", password = Password }));
        Assert.Equal(HttpStatusCode.Unauthorized, await host.PostStatusAsync("/api/auth/customer/login", new { email = "customer@example.test", password = Password }));

        Assert.False((await host.ReadAsync("staff")).LockoutEnabled);
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, await host.PostStatusAsync("/api/Auth/login", new { username = "staff", password = "wrong" }));
        var locked = await host.ReadAsync("staff");
        Assert.True(locked.LockoutEnabled);
        Assert.True(locked.LockoutEnd > DateTimeOffset.UtcNow);
        Assert.Equal(HttpStatusCode.Unauthorized, await host.PostStatusAsync("/api/Auth/login", new { username = "staff", password = Password }));

        // Both sign-in routes share the same client-IP budget.
        for (var i = 8; i < 20; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, await host.PostStatusAsync("/api/Auth/login", new { username = "unknown", password = "wrong" }));
        Assert.Equal(HttpStatusCode.TooManyRequests, await host.PostStatusAsync("/api/auth/customer/login",
            new { email = "unknown@example.test", password = "wrong" }));
        Assert.Equal(HttpStatusCode.TooManyRequests, await host.PostStatusAsync("/api/Auth/login", new { username = "unknown", password = "wrong" }));
    }

    [Fact]
    public async Task ActiveCustomerAndStaffCanSignInAndStoredJwtLosesAccessWhenAccountIsDisabled()
    {
        await using var host = await TestHost.StartAsync();
        var customer = await host.LoginAsync("customer", storefront: true);
        var admin = await host.LoginAsync("staff");
        Assert.Equal(HttpStatusCode.OK, await host.SendAsync(HttpMethod.Get, "/session", customer));
        Assert.Equal(HttpStatusCode.OK, await host.SendAsync(HttpMethod.Get, "/api/User", admin));

        await host.SetActiveAsync("customer", false);
        await host.SetActiveAsync("staff", false);
        Assert.Equal(HttpStatusCode.Unauthorized, await host.SendAsync(HttpMethod.Get, "/session", customer));
        Assert.Equal(HttpStatusCode.Unauthorized, await host.SendAsync(HttpMethod.Get, "/api/User", admin));
    }

    [Fact]
    public async Task PasswordResetRevokesCustomerBearerAndIdentityTokenCanOnlyBeUsedOnce()
    {
        await using var host = await TestHost.StartAsync();
        var bearer = await host.LoginAsync("customer", storefront: true);
        var resetToken = await host.PrepareResetAfterStampChangeAsync("customer");
        Assert.Equal(HttpStatusCode.OK, await host.SendAsync(HttpMethod.Get, "/session", bearer));
        const string newPassword = "Replacement@2345";
        var request = new { email = "customer@example.test", token = resetToken, newPassword };
        Assert.Equal(HttpStatusCode.NoContent, await host.PostStatusAsync("/api/auth/customer/reset-password", request));
        Assert.Equal(HttpStatusCode.Unauthorized, await host.SendAsync(HttpMethod.Get, "/session", bearer));
        Assert.Equal(HttpStatusCode.BadRequest, await host.PostStatusAsync("/api/auth/customer/reset-password", request));
        Assert.Equal(HttpStatusCode.OK, await host.PostStatusAsync("/api/auth/customer/login",
            new { email = "customer@example.test", password = newPassword }));
    }

    [Theory]
    [InlineData("https://admin.freshmooz.com", true)]
    [InlineData("https://admin.smartsofto.com/", true)]
    [InlineData("https://freshmooz.com", false)]
    [InlineData("http://admin.freshmooz.com", false)]
    [InlineData("https://admin.freshmooz.com/reset-password", false)]
    public void StaffRecoveryOnlyUsesApprovedHttpsOrigins(string candidate, bool valid)
    {
        Assert.Equal(valid, PasswordRecovery.StaffOrigin(candidate) != null);
    }

    [Fact]
    public async Task StaffChangesAreTenantScopedAtomicAndInvalidateRevokedStaffSessions()
    {
        await using var host = await TestHost.StartAsync();
        var admin = await host.LoginAsync("staff");
        var otherAdmin = await host.LoginAsync("other-staff");
        var target = await host.LoginAsync("target");
        var customer = await host.LoginAsync("customer", storefront: true);
        var change = new RegisterRequest { Username = "target", Email = "target@example.test", Role = "User" };
        Assert.Equal(HttpStatusCode.Forbidden, await host.SendAsync(HttpMethod.Put, "/api/User/target", customer, change));
        Assert.Equal(HttpStatusCode.NotFound, await host.SendAsync(HttpMethod.Put, "/api/User/target", otherAdmin, change));
        change.TenantId = 2;
        Assert.Equal(HttpStatusCode.Forbidden, await host.SendAsync(HttpMethod.Put, "/api/User/target", admin, change));
        Assert.Equal(HttpStatusCode.Forbidden, await host.SendAsync(HttpMethod.Post, "/api/User", admin, change));
        change.TenantId = null;
        change.Role = "UnsupportedRole";
        Assert.Equal(HttpStatusCode.BadRequest, await host.SendAsync(HttpMethod.Put, "/api/User/target", admin, change));
        Assert.Equal(HttpStatusCode.BadRequest, await host.SendAsync(HttpMethod.Post, "/api/User", admin, change));
        change.Role = "User";
        change.FirstName = "Should roll back";
        change.Password = "invalid";
        Assert.Equal(HttpStatusCode.BadRequest, await host.SendAsync(HttpMethod.Put, "/api/User/target", admin, change));
        Assert.Null((await host.ReadAsync("target")).FirstName);
        Assert.Equal(HttpStatusCode.OK, await host.SendAsync(HttpMethod.Get, "/api/User", target));

        change.Password = "";
        Assert.Equal(HttpStatusCode.NoContent, await host.SendAsync(HttpMethod.Put, "/api/User/target", admin, change));
        Assert.Equal(HttpStatusCode.Unauthorized, await host.SendAsync(HttpMethod.Get, "/api/User", target));
        Assert.Equal(HttpStatusCode.Forbidden, await host.SendAsync(HttpMethod.Get, "/api/User", await host.LoginAsync("target")));
        change.Role = "Admin";
        Assert.Equal(HttpStatusCode.NoContent, await host.SendAsync(HttpMethod.Put, "/api/User/target", admin, change));
        Assert.Equal(HttpStatusCode.Unauthorized, await host.SendAsync(HttpMethod.Get, "/api/User", target));
        Assert.Equal(HttpStatusCode.OK, await host.SendAsync(HttpMethod.Get, "/api/User", await host.LoginAsync("target")));
    }

    private sealed class TestHost(WebApplication app, SqliteConnection connection, HttpClient client) : IAsyncDisposable
    {
        public static async Task<TestHost> StartAsync()
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JwtSettings:SecretKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
                ["JwtSettings:Issuer"] = "test-issuer", ["JwtSettings:Audience"] = "test-audience"
            });
            builder.Services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(connection));
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            builder.Services.AddIdentity<ApplicationUser, IdentityRole>().AddEntityFrameworkStores<ApplicationDbContext>().AddDefaultTokenProviders();
            builder.Services.AddCommerceJwtAuthentication(builder.Configuration);
            builder.Services.AddAuthorization();
            builder.Services.AddControllers().AddApplicationPart(typeof(AuthController).Assembly);
            builder.Services.AddScoped<JwtService>();
            builder.Services.AddSingleton<PasswordRecovery>();
            builder.Services.AddScoped<CustomerContactVerification>();
            builder.Services.AddScoped<IEmailSender, NoOpEmailSender>();
            builder.Services.AddScoped<ISmsSender, UnavailableSmsSender>();
            builder.Services.AddSingleton(TimeProvider.System);
            builder.Services.AddScoped<ICurrentTenantService, CurrentTenantService>();
            builder.Services.AddRateLimiter(options =>
            {
                options.AddPolicy<string, LegacyLoginRateLimitPolicy>(LegacyLoginRateLimitPolicy.Name);
                PasswordRecovery.ConfigureRateLimits(options);
                ContactVerificationRateLimits.Configure(options);
            });
            var app = builder.Build();
            app.UseRouting();
            app.UseAuthentication();
            app.UseRateLimiter();
            app.UseAuthorization();
            app.MapControllers();
            app.MapGet("/session", () => Results.Ok()).RequireAuthorization();

            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                await db.Database.EnsureCreatedAsync();
                db.Tenants.Add(new Tenant { Id = 2, Name = "Other", Code = "other", IsActive = true });
                await db.SaveChangesAsync();
                var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
                foreach (var role in new[] { "Admin", "User" })
                    if (!await roles.RoleExistsAsync(role)) Assert.True((await roles.CreateAsync(new IdentityRole(role))).Succeeded);
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                foreach (var (id, tenant, role) in new[] { ("staff", 1, "Admin"), ("target", 1, "Admin"), ("other-staff", 2, "Admin"), ("customer", 1, "User") })
                {
                    var user = new ApplicationUser { Id = id, UserName = id, Email = $"{id}@example.test", TenantId = tenant };
                    Assert.True((await users.CreateAsync(user, Password)).Succeeded);
                    Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
                    if (id == "staff") Assert.True((await users.SetLockoutEnabledAsync(user, false)).Succeeded);
                }
            }
            await app.StartAsync();
            return new TestHost(app, connection, new HttpClient { BaseAddress = new Uri(Assert.Single(app.Urls)) });
        }

        public async Task<string> LoginAsync(string name, bool storefront = false)
        {
            var path = storefront ? "/api/auth/customer/login" : "/api/Auth/login";
            object body = storefront ? new { email = $"{name}@example.test", password = Password } : new { username = name, password = Password };
            using var response = await client.PostAsJsonAsync(path, body);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<LoginResponse>())!.Token;
        }

        public Task<HttpStatusCode> PostStatusAsync(string path, object body) => SendAsync(HttpMethod.Post, path, null, body);

        public async Task<HttpStatusCode> SendAsync(HttpMethod method, string path, string? token, object? body = null)
        {
            using var request = new HttpRequestMessage(method, path);
            if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (body != null) request.Content = JsonContent.Create(body);
            using var response = await client.SendAsync(request);
            return response.StatusCode;
        }

        public async Task<ApplicationUser> ReadAsync(string id)
        {
            using var scope = app.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users.SingleAsync(x => x.Id == id);
        }

        public async Task<string> PrepareResetAfterStampChangeAsync(string id)
        {
            using var scope = app.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await users.FindByIdAsync(id))!;
            Assert.True((await users.UpdateSecurityStampAsync(user)).Succeeded);
            return await users.GeneratePasswordResetTokenAsync(user);
        }

        public async Task SetActiveAsync(string id, bool active)
        {
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            (await db.Users.SingleAsync(x => x.Id == id)).IsActive = active;
            await db.SaveChangesAsync();
        }

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await app.DisposeAsync();
            await connection.DisposeAsync();
        }
    }
}
