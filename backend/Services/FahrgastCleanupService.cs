using BuergerbusAPI.Data;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Services;

public class FahrgastCleanupService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<FahrgastCleanupService> _logger;

    public FahrgastCleanupService(IServiceScopeFactory scopeFactory, ILogger<FahrgastCleanupService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public TimeSpan Interval { get; init; } = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(Interval, stoppingToken);
            try { await DeactivateOldFahrgaeste(); }
            catch (Exception ex) { _logger.LogError(ex, "Inaktive Stammgäste konnten nicht ermittelt werden."); }
        }
    }

    public async Task DeactivateOldFahrgaeste()
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var audit = scope.ServiceProvider.GetRequiredService<AuditService>();
        var settings = await scope.ServiceProvider.GetRequiredService<SystemSettingsService>().ReadAsync();

        var cutoff = DateTime.UtcNow.AddDays(-settings.InactivePassengerRetentionDays);

        var oldFahrgaeste = await db.Fahrgaeste
            .Where(f => f.Aktiv && f.LetzteNutzung < cutoff)
            .Select(f => new { f.Id, f.InitiativeId })
            .ToListAsync();

        // One at a time, because a single update would lock all regular passengers and could block rides that are being
        // saved. The date is checked again: one of these rides may be the next one of the passenger.
        foreach (var old in oldFahrgaeste)
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var deactivated = await db.Fahrgaeste
                .Where(f => f.Id == old.Id && f.Aktiv && f.LetzteNutzung < cutoff)
                .ExecuteUpdateAsync(setters => setters.SetProperty(f => f.Aktiv, false));
            if (deactivated == 0)
            {
                continue;
            }

            await audit.WriteAsync("Updated", "Passenger", "Success", entityId: old.Id.ToString(), initiativeId: old.InitiativeId,
                metadata: new { changes = new[] { "Aktivstatus" }, reason = "period_without_ride" });
            await transaction.CommitAsync();
        }
    }
}
