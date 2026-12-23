using Microsoft.Extensions.DependencyInjection;

namespace BuergerbusAPI.Services;

public class TemporaryParticipantCleanupBackgroundService : BackgroundService
{
    /// <summary>Wait after the first failed run, see <see cref="DailyRun"/>.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromHours(1);

    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly ILogger<TemporaryParticipantCleanupBackgroundService> _logger;

    public TemporaryParticipantCleanupBackgroundService(
        IServiceScopeFactory serviceScopeFactory,
        ILogger<TemporaryParticipantCleanupBackgroundService> logger)
    {
        _serviceScopeFactory = serviceScopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("TemporaryParticipantCleanupBackgroundService gestartet.");

        var failuresInARow = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            _logger.LogInformation("Starte Cleanup temporärer Fahrtteilnehmer.");

            failuresInARow = await RunCleanupAsync(stoppingToken) ? 0 : failuresInARow + 1;

            _logger.LogInformation("Cleanup temporärer Fahrtteilnehmer beendet.");

            try
            {
                await Task.Delay(DailyRun.DelayAfter(failuresInARow, RetryDelay), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }
        }
    }

    private async Task<bool> RunCleanupAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = _serviceScopeFactory.CreateScope();
            var cleanupService = scope.ServiceProvider.GetRequiredService<ITemporaryParticipantCleanupService>();

            await cleanupService.CleanupAsync(cancellationToken: stoppingToken);
            return true;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fehler beim Cleanup temporärer Fahrtteilnehmer.");
            return false;
        }
    }
}