using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using SmartSofto.Commerce.Api.Services;
using SmartSofto.Commerce.Infrastructure;

namespace SmartSofto.Commerce.Api.Tests;

public sealed class DatabaseReadinessTests
{
    [Fact]
    public async Task ReadinessReturnsOnlyStatusForReachableAndUnavailableDatabases()
    {
        var healthyOptions = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite("Data Source=:memory:").Options;
        await using var healthyDb = new ApplicationDbContext(healthyOptions);
        var check = await new DatabaseReadiness(healthyDb).CheckHealthAsync(new HealthCheckContext());
        Assert.Equal(HealthStatus.Healthy, check.Status);

        var missing = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(Path.GetTempPath(), $"readiness-missing-{Guid.NewGuid():N}.db"),
            Mode = SqliteOpenMode.ReadOnly
        };
        var failedOptions = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(missing.ConnectionString).Options;
        await using var failedDb = new ApplicationDbContext(failedOptions);
        check = await new DatabaseReadiness(failedDb).CheckHealthAsync(new HealthCheckContext());
        Assert.Equal(HealthStatus.Unhealthy, check.Status);
        Assert.Null(check.Exception);
        Assert.Null(check.Description);
        Assert.Empty(check.Data);
    }
}
