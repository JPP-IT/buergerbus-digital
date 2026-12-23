using System.Collections.Concurrent;
using BuergerbusAPI.Data;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BuergerbusAPI.Tests;

// The start-up creates the first admin. It must not give back rights that an admin has taken away.
[Trait("Bereich", "Rollen")]
[Trait("Anforderung", "F14")]
public sealed class FirstAdminSeedTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private static readonly string Email = Environment.GetEnvironmentVariable("SEED_ADMIN_EMAIL") ?? "admin@example.com";

    [MariaDbFact]
    public async Task RestartDoesNotReturnATakenAdminRole()
    {
        await PrepareAsync(firstAdminExists: true, otherAdminIsActive: true);

        await RestartAsync();

        Assert.Empty(await RolesOfFirstAdminAsync());
    }

    [MariaDbFact]
    public async Task RestartDoesNotCreateADeletedAdminAgain()
    {
        await PrepareAsync(firstAdminExists: false, otherAdminIsActive: true);

        await RestartAsync();

        Assert.False(await api.WithDbAsync(db => db.Benutzer.AnyAsync(user => user.Email == Email)));
    }

    [MariaDbTheory]
    [InlineData(false, "Created")]
    [InlineData(true, "RolesChanged")]
    public async Task WithoutAnyAdminTheFirstOneIsAddedAndLogged(bool firstAdminExists, string expectedAction)
    {
        await PrepareAsync(firstAdminExists, otherAdminIsActive: false);

        await RestartAsync();

        Assert.Equal([AuthUtils.AdminRole], await RolesOfFirstAdminAsync());
        // A new account gets a password, the password of an existing one stays as it is.
        Assert.Equal(firstAdminExists, (await FirstAdminAsync()).PasswortHash.Length == 0);
        var entry = await api.WithDbAsync(db => db.AuditLogs.SingleAsync());
        Assert.Equal(expectedAction, entry.Action);
        Assert.Equal("User", entry.EntityType);
        Assert.Equal((await FirstAdminAsync()).Id.ToString(), entry.EntityId);
        Assert.Null(entry.UserId);

        // A further start changes nothing and therefore logs nothing.
        await RestartAsync();
        Assert.Equal(1, await api.WithDbAsync(db => db.AuditLogs.CountAsync()));
    }

    // An invited admin without a password cannot log in yet, one with a password can.
    [MariaDbTheory]
    [InlineData("", true)]
    [InlineData("irgendein Hash", false)]
    public async Task OnlyAnAdminWhoCanLogInCounts(string passwordHash, bool firstAdminExpected)
    {
        await PrepareAsync(firstAdminExists: false, otherAdminIsActive: true);
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Email == TestAccounts.AdminA.Email)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(user => user.AktiviertAm, (DateTime?)null).SetProperty(user => user.PasswortHash, passwordHash)));

        await RestartAsync();

        Assert.Equal(firstAdminExpected, await api.WithDbAsync(db => db.Benutzer.AnyAsync(user => user.Email == Email)));
    }

    [MariaDbFact]
    public async Task AnExistingAccountKeepsItsRolesAndHasToLogInAgain()
    {
        await PrepareAsync(firstAdminExists: true, otherAdminIsActive: false);
        await api.WithDbAsync(async db =>
        {
            var user = await db.Benutzer.SingleAsync(item => item.Email == Email);
            user.AktiveRolle = AuthUtils.FahrerRole;
            user.BenutzerRollen.Add(new BenutzerRolle { RolleId = api.Data.RoleIds[AuthUtils.FahrerRole] });
            return await db.SaveChangesAsync();
        });
        var before = await FirstAdminAsync();

        await RestartAsync();

        var after = await FirstAdminAsync();
        Assert.Equal([AuthUtils.AdminRole, AuthUtils.FahrerRole], (await RolesOfFirstAdminAsync()).Order());
        Assert.Equal(AuthUtils.AdminRole, after.AktiveRolle);
        Assert.Equal(before.AuthVersion + 1, after.AuthVersion);
    }

    [MariaDbTheory]
    [InlineData(false, "Created")]
    [InlineData(true, "RolesChanged")]
    public async Task WithoutLogEntryThereIsNoAdmin(bool firstAdminExists, string refusedAction)
    {
        await PrepareAsync(firstAdminExists, otherAdminIsActive: false);

        await api.WithoutLogEntryAsync(refusedAction, () => Assert.ThrowsAsync<DbUpdateException>(RestartAsync));

        Assert.Empty(await RolesOfFirstAdminAsync());
        Assert.Equal(firstAdminExists, await api.WithDbAsync(db => db.Benutzer.AnyAsync(user => user.Email == Email)));
    }

    [MariaDbFact]
    public async Task ABlockedAccountStaysBlockedAndTheLogSaysSo()
    {
        await PrepareAsync(firstAdminExists: true, otherAdminIsActive: false);
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Email == Email)
            .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.Aktiv, false)));
        using var log = new StartLog(LogLevel.Warning);
        api.Host.Services.GetRequiredService<ILoggerFactory>().AddProvider(log);

        await RestartAsync();

        Assert.Empty(await RolesOfFirstAdminAsync());
        Assert.False((await FirstAdminAsync()).Aktiv);
        Assert.Contains(log.Messages, message => message.Contains("SEED_ADMIN_EMAIL"));
    }

    // The address stays in the application, the log of the server names the account by its number.
    [MariaDbTheory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Anforderung", "P6")]
    public async Task TheServerLogContainsNoAddress(bool firstAdminExists)
    {
        await PrepareAsync(firstAdminExists, otherAdminIsActive: false);
        var log = new StartLog(LogLevel.Information);
        await using var host = api.Host.WithWebHostBuilder(builder => builder.ConfigureLogging(logging => logging
            .AddProvider(log).AddFilter<StartLog>(null, LogLevel.Information)));

        _ = host.Server;

        var id = (await FirstAdminAsync()).Id;
        Assert.Contains(log.Messages, message => message.StartsWith("Seed") && message.Contains($"Konto {id} "));
        Assert.DoesNotContain(log.Messages, message => message.Contains(Email));
    }

    private Task<Benutzer> FirstAdminAsync()
        => api.WithDbAsync(db => db.Benutzer.AsNoTracking().SingleAsync(user => user.Email == Email));

    private Task RestartAsync() => SeedData.InitializeAsync(api.Host.Services);

    private Task<List<string>> RolesOfFirstAdminAsync()
        => api.WithDbAsync(db => db.BenutzerRollen
            .Where(item => item.Benutzer!.Email == Email).Select(item => item.Rolle!.Rollenname).ToListAsync());

    // The first admin exists at most without a role, the log is empty.
    private Task<int> PrepareAsync(bool firstAdminExists, bool otherAdminIsActive)
        => api.WithDbAsync(async db =>
        {
            await db.Benutzer.Where(user => user.Email == Email).ExecuteDeleteAsync();
            await db.Benutzer.Where(user => user.Email == TestAccounts.AdminA.Email)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(user => user.Aktiv, otherAdminIsActive).SetProperty(user => user.AktiviertAm, DateTime.UtcNow));
            if (firstAdminExists)
                db.Benutzer.Add(new Benutzer
                {
                    Nutzername = Email, Email = Email, PasswortHash = string.Empty, Aktiv = true,
                    AngelegtAm = DateTime.UtcNow, AktiviertAm = DateTime.UtcNow, InitiativeId = api.Data.InitiativeA
                });
            await db.SaveChangesAsync();
            return await db.AuditLogs.ExecuteDeleteAsync();
        });

    private sealed class StartLog(LogLevel lowest) : ILoggerProvider, ILogger
    {
        public ConcurrentBag<string> Messages { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= lowest;
        public void Dispose() { }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel)) Messages.Add(formatter(state, exception));
        }
    }
}
