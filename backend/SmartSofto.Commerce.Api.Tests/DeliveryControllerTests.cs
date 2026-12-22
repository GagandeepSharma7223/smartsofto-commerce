using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using SmartSofto.Commerce.Api.Controllers;
using SmartSofto.Commerce.Api.Services;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Api.Tests;

public class DeliveryControllerTests
{
    [Fact]
    public async Task AdminCanMovePinsAtomicallyAndConflictsDoNotChangeCoverage()
    {
        await WithApp(async (client, key) =>
        {
            var token = new JwtSecurityToken(claims: [new Claim("tenant_id", "1"), new Claim(ClaimTypes.Role, "Admin")],
                expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
            const string endpoint = "/api/admin/delivery/zones";
            var settings = await client.GetFromJsonAsync<DeliveryController.ZoneSettingsRequest>(endpoint);
            Assert.NotNull(settings);
            var original = Assert.Single(settings.Zones);
            Assert.Equal("Disabled", original.GstTreatment);
            var service = original with { GstTreatment = "Separate", ServiceGstRate = 12m, SacCode = "996812" };
            foreach (var invalid in new[] { service with { SacCode = null }, service with { ServiceGstRate = null },
                service with { SacCode = "ABCDEF" }, service with { ServiceGstRate = -1 },
                service with { ServiceGstRate = 1.123m }, service with { GstTreatment = "Unknown" },
                service with { GstTreatment = "Proportional" } })
            {
                using var rejected = await client.PutAsJsonAsync(endpoint, settings with { Zones = [invalid] });
                Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            }
            var next = new DeliveryController.ZoneSettings(null, "Second", false, 100, 20, 500, ["123-456"]);
            using var conflicting = await client.PutAsJsonAsync(endpoint, settings with { Zones = [original, next] });
            Assert.Equal(HttpStatusCode.BadRequest, conflicting.StatusCode);
            await CheckPin(client, "?pin=123456", HttpStatusCode.OK, true);

            using var moved = await client.PutAsJsonAsync(endpoint, settings with { Zones = [service with { PinCodes = [] }, next] });
            Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
            var saved = await moved.Content.ReadFromJsonAsync<DeliveryController.ZoneSettingsRequest>();
            Assert.NotNull(saved);
            Assert.Equal("996812", saved.Zones.Single(z => z.Id == original.Id).SacCode);
            Assert.Equal("123456", Assert.Single(saved.Zones.Single(zone => zone.Name == "Second").PinCodes));
            await CheckPin(client, "?pin=123456", HttpStatusCode.OK, false);
            using var stale = await client.PutAsJsonAsync(endpoint, settings);
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        });
    }

    [Fact]
    public async Task Serviceability_UsesOnlyTheCurrentOrPublicTenant_AndKeepsOrdersProtected()
    {
        await WithApp(async (client, key) =>
        {
            await CheckPin(client, "?pin=123456", HttpStatusCode.OK, true);
            await CheckPin(client, "?pin=654321&tenantId=2", HttpStatusCode.OK, false);
            await CheckPin(client, "?pin=invalid", HttpStatusCode.BadRequest, false);
            await CheckPin(client, "?pin=" + new string('1', 33), HttpStatusCode.BadRequest, false);
            await CheckPin(client, "", HttpStatusCode.BadRequest, false);

            using var settings = await client.GetAsync("/api/admin/delivery/pins");
            using var order = await client.PostAsync("/api/Orders", null);
            using var checkout = await client.PostAsync("/api/checkout/razorpay/orders", null);
            Assert.Equal(HttpStatusCode.Unauthorized, settings.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, order.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, checkout.StatusCode);

            var token = new JwtSecurityToken(claims: [new Claim("tenant_id", "2")],
                expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
            await CheckPin(client, "?pin=654321", HttpStatusCode.OK, true);
            await CheckPin(client, "?pin=123456", HttpStatusCode.OK, false);
        });
    }

    [Fact]
    public async Task AnonymousServiceability_ThrottlesRequestsAcrossDifferentPins()
    {
        await WithApp(async (client, _) =>
        {
            for (var attempt = 0; attempt < 20; attempt++)
                await CheckPin(client, $"?pin={200000 + attempt}", HttpStatusCode.OK, false);

            using var limited = await client.GetAsync("/api/delivery/serviceability?pin=123456");
            Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
            Assert.NotNull(limited.Headers.RetryAfter?.Delta);
            Assert.Equal(string.Empty, await limited.Content.ReadAsStringAsync());
        });
    }

    [Fact]
    public async Task PublicTerms_ExposeOnlyTheMatchedZonesShoppingConditions()
    {
        await WithApp(async (client, _) =>
        {
            using var response = await client.GetAsync("/api/delivery/serviceability?pin=123456&details=true");
            response.EnsureSuccessStatusCode();
            Assert.True(response.Headers.CacheControl?.NoStore);
            using var data = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = data.RootElement;
            Assert.Equal(4, root.EnumerateObject().Count());
            Assert.True(root.GetProperty("serviceable").GetBoolean());
            Assert.Equal(0m, root.GetProperty("minimumOrder").GetDecimal());
            Assert.Equal(0m, root.GetProperty("deliveryCharge").GetDecimal());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("freeDeliveryThreshold").ValueKind);
            await CheckPin(client, "?pin=654321&tenantId=2&details=true", HttpStatusCode.OK, false);
        });
    }

    private static async Task CheckPin(HttpClient client, string query, HttpStatusCode status, bool serviceable)
    {
        using var response = await client.GetAsync("/api/delivery/serviceability" + query);
        Assert.Equal(status, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var field = Assert.Single(body.RootElement.EnumerateObject());
        Assert.Equal("serviceable", field.Name);
        Assert.Equal(serviceable, field.Value.GetBoolean());
    }

    private static async Task WithApp(Func<HttpClient, SymmetricSecurityKey, Task> test)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var key = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllers().AddApplicationPart(typeof(DeliveryController).Assembly);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<ICurrentTenantService, CurrentTenantService>();
        builder.Services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(connection));
        builder.Services.AddRateLimiter(PasswordRecovery.ConfigureRateLimits);
        builder.Services.AddRateLimiter(DeliveryPinRateLimitPolicy.Configure);
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
            options.TokenValidationParameters = new TokenValidationParameters
            {
                IssuerSigningKey = key,
                ValidateIssuerSigningKey = true,
                ValidateIssuer = false,
                ValidateAudience = false
            });
        await using var app = builder.Build();
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.EnsureCreatedAsync();
            db.Tenants.Add(new Tenant { Id = 2, Code = "other", Name = "Other" });
            db.DeliveryZones.AddRange(
                new DeliveryZone { TenantId = 1, Name = "Default delivery", IsActive = true,
                    Pins = [new DeliveryZonePin { TenantId = 1, PinCode = "123456" }] },
                new DeliveryZone { TenantId = 2, Name = "Default delivery", IsActive = true,
                    Pins = [new DeliveryZonePin { TenantId = 2, PinCode = "654321" }] });
            await db.SaveChangesAsync();
        }

        app.UseRouting();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(app.Urls)) };
        await test(client, key);
    }
}
