using BuergerbusAPI.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace BuergerbusAPI.Services;

internal sealed class DatabaseReadinessCheck(AppDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var connectionString = db.Database.GetConnectionString();
        if (string.IsNullOrWhiteSpace(connectionString) ||
            connectionString.Contains("${", StringComparison.Ordinal))
        {
            return HealthCheckResult.Unhealthy();
        }

        // The driver ends the attempt only after its own limit of 15 seconds.
        return await db.Database.CanConnectAsync(cancellationToken).WaitAsync(cancellationToken)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy();
    }
}
