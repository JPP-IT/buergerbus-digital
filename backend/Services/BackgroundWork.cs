namespace BuergerbusAPI.Services;

/// <summary>
/// Startet Arbeit, auf die die Antwort nicht warten soll, mit eigenen Diensten und ohne die Anfrage.
/// </summary>
public class BackgroundWork(IServiceScopeFactory scopes, ILogger<BackgroundWork> logger)
{
    public virtual Task Start(Func<IServiceProvider, Task> work)
    {
        // The request ends in the meantime, so nothing of it may be used here.
        using (ExecutionContext.SuppressFlow())
            return Task.Run(RunAsync);

        async Task RunAsync()
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await work(scope.ServiceProvider);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Arbeit im Hintergrund ist fehlgeschlagen.");
            }
        }
    }
}
