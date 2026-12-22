namespace BuergerbusAPI.Services;

/// <summary>Runs the retention cleanup when the application starts and then once a day, after a failed run sooner.</summary>
public sealed class RetentionCleanupBackgroundService(IServiceScopeFactory scopeFactory, ILogger<RetentionCleanupBackgroundService> logger) : BackgroundService
{
    /// <summary>Wait after the first failed run, see <see cref="DailyRun"/>.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var failuresInARow = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var result = await scope.ServiceProvider.GetRequiredService<RetentionCleanupService>().CleanupAsync(DateTime.UtcNow, stoppingToken);
                failuresInARow = result.Failed.Count == 0 ? 0 : failuresInARow + 1;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // A short database outage must not stop the application; the next run tries again.
                failuresInARow++;
                logger.LogError(ex, "Fehler beim Löschen nach Löschfristen.");
            }

            try
            {
                await Task.Delay(DailyRun.DelayAfter(failuresInARow, RetryDelay), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }
}
