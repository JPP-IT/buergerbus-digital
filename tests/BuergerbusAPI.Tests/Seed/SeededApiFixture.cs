using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;
using Xunit;

namespace BuergerbusAPI.Tests.Seed;

// One isolated MariaDB database and one API host per test class. The seeded accounts
// and objects stay unchanged; tests that change an account create their own.
public sealed class SeededApiFixture : IAsyncLifetime
{
    internal const string Password = "Synthetic seed password 1!";

    private readonly ConcurrentDictionary<string, Task<HttpClient>> clients = new();
    private ApiTestHost? host;
    private string? connectionString;
    private bool started;
    private TestData? data;
    private int lastClientAddress;

    internal ApiTestHost Host => host ?? throw new InvalidOperationException($"{TestDatabase.ConnectionVariable} ist nicht gesetzt.");
    internal TestData Data => data ?? throw new InvalidOperationException("Die Testdaten fehlen.");

    public async Task InitializeAsync()
    {
        if (TestDatabase.SkipReason is not null)
            return;

        connectionString = TestDatabase.CreateIsolatedConnectionString();
        host = new ApiTestHost(connectionString: connectionString) { SendsNewsAtOnce = true };
        // Starting the host applies all migrations and the application's own base seed.
        _ = host.Server;
        started = true;
        data = await TestData.CreateAsync(this);
    }

    public async Task DisposeAsync()
    {
        if (host is null)
            return;

        try
        {
            foreach (var client in clients.Values.Where(task => task.IsCompletedSuccessfully))
                client.Result.Dispose();

            // After a failed start, Host.Services would start the host a second time.
            if (started)
                await WithDbAsync(db => db.Database.EnsureDeletedAsync());
            else if (connectionString is not null)
                await TestDatabase.DropQuietlyAsync(connectionString);
        }
        finally
        {
            await host.DisposeAsync();
        }
    }

    // A second server for the same data that waits only 3 seconds for the database instead of 30.
    internal ApiTestHost CreateImpatientHost()
        => new(connectionString: new MySqlConnectionStringBuilder(connectionString!) { DefaultCommandTimeout = 3 }.ConnectionString);

    internal HttpClient CreateAnonymousClient() => Host.CreateApiClient(NextClientAddress());

    // Logged-in client per seeded account, shared by the tests of one class.
    internal Task<HttpClient> ClientAsync(TestAccount account)
        => clients.GetOrAdd(account.Key, _ => LoginAsync(account.Email, Password));

    internal async Task<HttpClient> LoginAsync(string email, string password)
    {
        var client = CreateAnonymousClient();
        using var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = await response.Content.ReadFromJsonAsync<LoginResponseDto>();
        Assert.NotNull(login);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.Token);
        return client;
    }

    // Additional account in initiative A for tests that change password, status or roles.
    // Without roles it is a dispatcher; a driver also gets the driver profile, as in the application.
    internal async Task<(int Id, string Email)> CreateExtraAccountAsync(params string[] extraRoles)
    {
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var account = new TestAccount($"extra-{suffix}", $"Test Extra {suffix}", TestAccounts.InitiativeA,
            extraRoles is [] ? [AuthUtils.DisponentRole] : extraRoles);
        var id = await WithScopeAsync(async services =>
        {
            var db = services.GetRequiredService<AppDbContext>();
            var initiative = await db.Initiativen.SingleAsync(item => item.Id == Data.InitiativeA);
            var roles = await db.Rollen.ToDictionaryAsync(item => item.Rollenname);
            var user = TestData.CreateUser(account, initiative, roles,
                services.GetRequiredService<IPasswordHasher<Benutzer>>(), DateTime.UtcNow);
            if (account.Roles.Contains(AuthUtils.FahrerRole))
                user.Fahrer = new Fahrer { Aktiv = true, AngelegtAm = DateTime.UtcNow };
            db.Benutzer.Add(user);
            await db.SaveChangesAsync();
            return user.Id;
        });
        return (id, account.Email);
    }

    // New account that was invited but not activated yet.
    internal async Task<(int Id, string Email, string Token)> InviteAsync(
        string initiativeKey = TestAccounts.InitiativeA, TestAccount? invitedBy = null)
    {
        var sender = await ClientAsync(invitedBy ?? TestAccounts.AdminA);
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var email = $"eingeladen-{suffix}@example.invalid";
        using var created = await sender.PostAsJsonAsync("/api/v1/users", new
        {
            Name = $"Test Eingeladen {suffix}",
            Email = email,
            RoleId = Data.RoleIds[AuthUtils.FahrerRole],
            InitiativeId = Data.InitiativeId(initiativeKey)
        });
        await ApiAssert.StatusAsync(HttpStatusCode.Created, created);
        var user = await created.Content.ReadFromJsonAsync<UserProfileDto>();
        Assert.NotNull(user);
        return (user.Id, email, await ReadLatestLinkTokenAsync(email));
    }

    // The application refuses to delete an initiative unless "Default" exists.
    internal Task<int> AddDeletableInitiativeAsync() => WithDbAsync(async db =>
    {
        if (!await db.Initiativen.AnyAsync(item => item.Name == "Default"))
            db.Initiativen.Add(new Initiativen { Name = "Default", AngelegtAm = DateTime.UtcNow });
        var initiative = new Initiativen { Name = $"Test Löschen {Guid.NewGuid():N}", AngelegtAm = DateTime.UtcNow };
        db.Initiativen.Add(initiative);
        await db.SaveChangesAsync();
        return initiative.Id;
    });

    // Until a request waits for a lock of the given test. On a busy machine a fixed pause can be over before it does.
    internal static async Task SomebodyWaitsAsync(AppDbContext db)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            if (await CountWaitingAsync(db) > 0)
                return;
            await Task.Delay(150);
        }

        Assert.Fail("No request waits for the lock.");
    }

    // How many wait for a lock of somebody else.
    internal static async Task<long> CountWaitingAsync(AppDbContext db) => (await db.Database.SqlQuery<long>($"""
        SELECT COUNT(*) FROM information_schema.INNODB_TRX trx
        JOIN information_schema.PROCESSLIST client ON client.ID = trx.trx_mysql_thread_id
        WHERE trx.trx_state = 'LOCK WAIT' AND client.DB = DATABASE()
        """).ToListAsync())[0];

    // Mails are only queued in the outbox during tests; nothing is sent.
    internal async Task<string> ReadLatestMailAsync(string recipient)
    {
        var templateData = await WithDbAsync(db => db.EmailOutbox
            .AsNoTracking()
            .Where(item => item.Recipient == recipient)
            .OrderByDescending(item => item.CreatedAtUtc)
            .Select(item => item.TemplateDataJson)
            .FirstAsync());
        Assert.NotNull(templateData);
        return JsonDocument.Parse(templateData).RootElement.GetProperty("htmlBody").GetString() ?? string.Empty;
    }

    internal async Task<string> ReadLatestLinkTokenAsync(string recipient)
    {
        return ReadLinkToken(await ReadLatestMailAsync(recipient));
    }

    internal static string ReadLinkToken(string mailText)
    {
        var match = Regex.Match(mailText, @"(?:reset-password|konto-aktivieren)#token=([A-Za-z0-9_%-]+)");
        Assert.True(match.Success, "Die Mail enthält keinen Link mit Token.");
        return Uri.UnescapeDataString(match.Groups[1].Value);
    }

    internal async Task<T> WithScopeAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = Host.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    // The database refuses only this log entry, so everything before it is stored as usual.
    internal Task<T> WithoutLogEntryAsync<T>(string action, Func<Task<T>> run)
        => WithRefusedInsertAsync("AuditLogs", $"NEW.Action = '{action}'", run);

    // The database refuses only the mail to this address.
    internal Task<T> WithoutMailToAsync<T>(string recipient, Func<Task<T>> run)
        => WithRefusedInsertAsync("EmailOutbox", $"NEW.Recipient = '{recipient}'", run);

    // Nothing that happens can be told to anybody (F12.6).
    internal Task<T> WithoutNewsAsync<T>(Func<Task<T>> run)
        => WithRefusedInsertAsync("WaitingNews", "TRUE", run);

    // Another request holds the entry and does not let go of it in time (F17).
    internal Task<T> WithBlockedBroadcastsAsync<T>(Func<Task<T>> run)
        => WithRefusedInsertAsync("Notifications", "TRUE", run, "'HY000' SET MYSQL_ERRNO = 1205");

    private async Task<T> WithRefusedInsertAsync<T>(string table, string condition, Func<Task<T>> run, string signal = "'45000'")
    {
        var trigger = $"CREATE TRIGGER TestRefusesEntry BEFORE INSERT ON {table} FOR EACH ROW IF {condition} THEN SIGNAL SQLSTATE {signal}; END IF";
        await WithDbAsync(db => db.Database.ExecuteSqlRawAsync(trigger));
        try
        {
            return await run();
        }
        finally
        {
            await WithDbAsync(db => db.Database.ExecuteSqlRawAsync("DROP TRIGGER TestRefusesEntry"));
        }
    }

    internal Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
        => WithScopeAsync(services => action(services.GetRequiredService<AppDbContext>()));

    private IPAddress NextClientAddress()
    {
        var next = Interlocked.Increment(ref lastClientAddress);
        return new IPAddress([10, 20, (byte)(next / 250), (byte)(next % 250 + 1)]);
    }
}
