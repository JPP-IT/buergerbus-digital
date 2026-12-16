namespace BuergerbusAPI.Services;

/// <summary>Runs the retention cleanup when the application starts and then once a day.</summary>
public sealed class RetentionCleanupBackgroundService(IServiceScopeFactory scopeFactory, ILogger<RetentionCleanupBackgroundService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<RetentionCleanupService>().CleanupAsync(DateTime.UtcNow, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // A short database outage must not stop the application; the next run tries again.
                logger.LogError(ex, "Fehler beim Löschen nach Löschfristen.");
            }

            try
            {
                await Task.Delay(Interval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }
}
