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
        var settings = await scope.ServiceProvider.GetRequiredService<SystemSettingsService>().ReadAsync();

        var cutoff = DateTime.UtcNow.AddDays(-settings.InactivePassengerRetentionDays);

        var oldFahrgaeste = await db.Fahrgaeste
            .Where(f => f.Aktiv && f.LetzteNutzung < cutoff)
            .Select(f => f.Id)
            .ToListAsync();

        // One at a time, because a single update would lock all regular passengers and could block rides that are being
        // saved. The date is checked again: one of these rides may be the next one of the passenger.
        foreach (var id in oldFahrgaeste)
        {
            await db.Fahrgaeste
                .Where(f => f.Id == id && f.LetzteNutzung < cutoff)
                .ExecuteUpdateAsync(setters => setters.SetProperty(f => f.Aktiv, false));
        }
    }
}
