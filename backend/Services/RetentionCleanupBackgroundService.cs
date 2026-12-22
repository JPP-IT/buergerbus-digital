namespace BuergerbusAPI.Services;

/// <summary>Runs the retention cleanup when the application starts and then once a day.</summary>
public sealed class RetentionCleanupBackgroundService(IServiceScopeFactory scopeFactory, ILogger<RetentionCleanupBackgroundService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    /// <summary>Wait after a failed run, so a short outage does not delay the deletion by a whole day.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var succeeded = false;
            try
            {
                using var scope = scopeFactory.CreateScope();
                var result = await scope.ServiceProvider.GetRequiredService<RetentionCleanupService>().CleanupAsync(DateTime.UtcNow, stoppingToken);
                succeeded = result.Failed.Count == 0;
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
                await Task.Delay(succeeded ? Interval : RetryDelay, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }
}
