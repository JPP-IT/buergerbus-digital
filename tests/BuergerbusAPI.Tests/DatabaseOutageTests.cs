using System.Diagnostics;
using System.Net;
using BuergerbusAPI.Data;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BuergerbusAPI.Tests;

// The database is unreachable for a while. The application goes on by itself as soon as it is back.
[Trait("Bereich", "Betrieb")]
[Trait("Anforderung", "P6")]
public sealed class DatabaseOutageTests : IAsyncLifetime
{
    private static readonly TimeSpan Soon = TimeSpan.FromMilliseconds(50);

    private InterruptibleDatabase? database;
    private ApiTestHost? host;

    private InterruptibleDatabase Database => database!;
    private ApiTestHost Host => host!;
    private IServiceScopeFactory Scopes => Host.Services.GetRequiredService<IServiceScopeFactory>();

    public Task InitializeAsync()
    {
        if (TestDatabase.SkipReason is not null)
            return Task.CompletedTask;

        database = new InterruptibleDatabase();
        host = new ApiTestHost(connectionString: database.ConnectionString);
        _ = host.Server;
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (host is not null) await host.DisposeAsync();
        if (database is not null) await database.DisposeAsync();
    }

    [MariaDbFact]
    public async Task TheHealthEndpointsTellAnOutageFromAStoppedApplication()
    {
        using var client = Host.CreateApiClient();
        Assert.Equal(HttpStatusCode.OK, await StatusAsync("/health/ready"));

        Database.SwitchOff();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, await StatusAsync("/health/ready"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync("/health/live"));

        Database.SwitchOn();

        Assert.Equal(HttpStatusCode.OK, await StatusAsync("/health/ready"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync("/api/v1/public/footer"));

        async Task<HttpStatusCode> StatusAsync(string path)
        {
            using var response = await client.GetAsync(path);
            return response.StatusCode;
        }
    }

    // The driver itself waits 15 seconds for a database that takes the connection and then says nothing.
    [MariaDbFact]
    public async Task ADatabaseThatHangsIsReportedWithinSeconds()
    {
        using var client = Host.CreateApiClient();
        Database.Hang();
        var watch = Stopwatch.StartNew();

        using var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 10);
    }

    [MariaDbFact]
    public async Task TheDailyDeletionIsMadeUpForSoonAfterAnOutage()
    {
        var old = await AddOldLogEntryAsync();
        var log = new ErrorLog<RetentionCleanupBackgroundService>();
        using var worker = new RetentionCleanupBackgroundService(Scopes, log) { RetryDelay = Soon };

        await RunThroughOutageAsync(worker, log, async () => !await ExistsAsync<AuditLog>(item => item.Id == old));
    }

    [MariaDbFact]
    public async Task ADeletionThatFailsInPartIsRepeatedSoon()
    {
        var old = await AddOldLogEntryAsync();
        await SqlAsync("CREATE TRIGGER TestKeepsEntries BEFORE DELETE ON AuditLogs FOR EACH ROW SIGNAL SQLSTATE '45000'");
        var log = new ErrorLog<RetentionCleanupBackgroundService>();
        using var worker = new RetentionCleanupBackgroundService(Scopes, log) { RetryDelay = Soon };

        await worker.StartAsync(CancellationToken.None);
        // The failed run is in the change log itself.
        await UntilAsync(() => ExistsAsync<AuditLog>(item => item.Action == "RETENTION_CLEANUP" && item.Result == "failure"), "Der erste Lauf fehlt.");
        await SqlAsync("DROP TRIGGER TestKeepsEntries");

        await UntilAsync(async () => !await ExistsAsync<AuditLog>(item => item.Id == old), "Nicht nachgeholt.");
        await worker.StopAsync(CancellationToken.None);
    }

    [MariaDbFact]
    public async Task RegularPassengersAreCheckedAgainAfterAnOutage()
    {
        var id = await WithDbAsync(async db =>
        {
            var passenger = new Fahrgast
            {
                InitiativeId = (await db.Initiativen.FirstAsync()).Id, Vorname = "Testgast", Nachname = "Ausfall", Adresse = "Teststraße 1, 00000 Testort",
                Aktiv = true, AngelegtAm = DateTime.UtcNow.AddYears(-2), LetzteNutzung = DateTime.UtcNow.AddYears(-2)
            };
            db.Fahrgaeste.Add(passenger);
            await db.SaveChangesAsync();
            return passenger.Id;
        });
        var log = new ErrorLog<FahrgastCleanupService>();
        using var worker = new FahrgastCleanupService(Scopes, log) { Interval = Soon };

        await RunThroughOutageAsync(worker, log, () => ExistsAsync<Fahrgast>(item => item.Id == id && !item.Aktiv));
    }

    [MariaDbFact]
    public async Task WaitingMailsAreSentAfterAnOutage()
    {
        var id = Guid.NewGuid();
        await WithDbAsync(db =>
        {
            db.EmailOutbox.Add(new EmailOutbox
            {
                Id = id, Recipient = "test@example.invalid", Subject = "Test", EmailType = "Test", Status = "Pending",
                TemplateDataJson = """{"htmlBody":"Test"}""", CreatedAtUtc = DateTime.UtcNow, NextAttemptUtc = DateTime.UtcNow
            });
            return db.SaveChangesAsync();
        });
        var log = new ErrorLog<EmailBackgroundWorker>();
        using var worker = new EmailBackgroundWorker(Scopes, log) { Interval = Soon };

        // There is no mail server in the tests, so the attempt itself is what counts.
        await RunThroughOutageAsync(worker, log, () => ExistsAsync<EmailOutbox>(item => item.Id == id && item.Attempts > 0));
    }

    [Fact]
    public async Task TemporaryParticipantsAreRemovedSoonAfterAFailedRun()
    {
        var cleanup = new FailsTwice();
        await using var services = new ServiceCollection().AddSingleton<ITemporaryParticipantCleanupService>(cleanup).BuildServiceProvider();
        var log = new ErrorLog<TemporaryParticipantCleanupBackgroundService>();
        using var worker = new TemporaryParticipantCleanupBackgroundService(services.GetRequiredService<IServiceScopeFactory>(), log) { RetryDelay = Soon };

        await worker.StartAsync(CancellationToken.None);
        await UntilAsync(() => Task.FromResult(cleanup.Succeeded > 0), "Der Lauf wurde nicht wiederholt.");
        // After a run that worked the next one is due a day later.
        await Task.Delay(Soon * 5);
        await worker.StopAsync(CancellationToken.None);

        Assert.Equal(2, log.Count);
        Assert.Equal(1, cleanup.Succeeded);
    }

    private async Task RunThroughOutageAsync<T>(T worker, ErrorLog<T> log, Func<Task<bool>> done) where T : BackgroundService
    {
        Database.SwitchOff();
        await worker.StartAsync(CancellationToken.None);
        await UntilAsync(() => Task.FromResult(log.Count >= 2), "Der Dienst hat es während des Ausfalls nicht noch einmal versucht.");
        Assert.False(worker.ExecuteTask!.IsCompleted, "Der Dienst ist stehen geblieben.");

        Database.SwitchOn();

        await UntilAsync(done, "Nach dem Ausfall wurde die Arbeit nicht nachgeholt.");
        await worker.StopAsync(CancellationToken.None);
    }

    private static async Task UntilAsync(Func<Task<bool>> condition, string message)
    {
        var watch = Stopwatch.StartNew();
        while (!await condition())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), message);
            await Task.Delay(20);
        }
    }

    private Task<long> AddOldLogEntryAsync() => WithDbAsync(async db =>
    {
        var entry = new AuditLog { TimestampUtc = DateTime.UtcNow.AddYears(-3), Action = "Test", EntityType = "Test", Result = "Success" };
        db.AuditLogs.Add(entry);
        await db.SaveChangesAsync();
        return entry.Id;
    });

    private Task<int> SqlAsync(string sql) => WithDbAsync(db => db.Database.ExecuteSqlRawAsync(sql));

    private Task<bool> ExistsAsync<TEntity>(System.Linq.Expressions.Expression<Func<TEntity, bool>> condition) where TEntity : class
        => WithDbAsync(db => db.Set<TEntity>().AsNoTracking().AnyAsync(condition));

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = Scopes.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private sealed class FailsTwice : ITemporaryParticipantCleanupService
    {
        private int runs;

        public int Succeeded { get; private set; }

        public Task<int> CleanupAsync(int? userId = null, CancellationToken cancellationToken = default)
        {
            if (++runs <= 2) throw new InvalidOperationException("Test");
            return Task.FromResult(++Succeeded);
        }
    }

    private sealed class ErrorLog<T> : ILogger<T>
    {
        private int count;

        public int Count => Volatile.Read(ref count);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error) Interlocked.Increment(ref count);
        }
    }
}
