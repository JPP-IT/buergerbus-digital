using System.Linq.Expressions;
using System.Security.Claims;
using BuergerbusAPI.Data;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuergerbusAPI.Tests;

// Reads and writes directly through the database context, without the checks of the endpoints.
[Trait("Bereich", "Initiativen")]
[Trait("Anforderung", "F14")]
public sealed class InitiativeFilterTests(InitiativeFilterTests.Data seed) : IClassFixture<InitiativeFilterTests.Data>
{
    // Settings and texts that are the same for everybody. A new table needs either an initiative or a place here.
    private static readonly Type[] SharedTables =
        [typeof(EmailTemplate), typeof(FooterLink), typeof(Rollen), typeof(SitePage), typeof(SystemSettings)];

    private static readonly Table[] TablesOfAnInitiative =
    [
        Table.Of<Initiativen>(item => item.Id, id => item => item.Id == id),
        Table.Of<Benutzer>(item => item.Id, id => item => item.InitiativeId == id),
        Table.Of<BenutzerRolle>(item => (item.BenutzerId, item.RolleId), id => item => item.Benutzer!.InitiativeId == id),
        Table.Of<Fahrer>(item => item.Id, id => item => item.Benutzer!.InitiativeId == id),
        Table.Of<Abwesenheit>(item => item.Id, id => item => item.InitiativeId == id),
        Table.Of<Dienstzeit>(item => item.Id, id => item => item.InitiativeId == id),
        Table.Of<PasswordResetToken>(item => item.Id, id => item => item.Benutzer!.InitiativeId == id),
        Table.Of<RefreshSession>(item => item.Id, id => item => item.Benutzer!.InitiativeId == id),
        Table.Of<Fahrten>(item => item.Id, id => item => item.InitiativeId == id),
        Table.Of<FahrtSerie>(item => item.Id, id => item => item.InitiativeId == id),
        Table.Of<Mietanfrage>(item => item.Id, id => item => item.InitiativeId == id),
        Table.Of<FahrtTeilnehmer>(item => item.Id, id => item => item.Fahrt!.InitiativeId == id),
        Table.Of<Teilstrecke>(item => item.Id, id => item => item.Fahrt!.InitiativeId == id),
        Table.Of<Fahrzeug>(item => item.Id, id => item => item.InitiativeId == id),
        Table.Of<Wartungen>(item => item.Id, id => item => item.InitiativeId == id),
        Table.Of<Schaden>(item => item.Id, id => item => item.InitiativeId == id),
        Table.Of<Sperrzeit>(item => item.Id, id => item => item.InitiativeId == id),
        Table.Of<Fahrgast>(item => item.Id, id => item => item.InitiativeId == id),
        Table.Of<Zieladresse>(item => item.Id, id => item => item.InitiativeId == id),
        Table.Of<AuditLog>(item => item.Id, id => item => item.InitiativeId == id),
        Table.Of<EmailOutbox>(item => item.Id, id => item => item.InitiativeId == id),
        Table.Of<WaitingNews>(item => item.Id, id => item => item.InitiativeId == id),
        // Without an initiative it is a message that only the administration sees, for example an invitation.
        Table.Of<Notification>(item => item.Id, id => item => item.InitiativeId == id),
        Table.Of<NotificationRecipient>(item => item.Id, id => item => item.Notification!.InitiativeId == id),
        Table.Of<AdminNotification>(item => item.Id, id => item => item.InitiativeId == id || item.InitiativeId == null)
    ];

    [Fact]
    public async Task EveryTableHasAFilterOrIsSharedOnPurpose()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql("Server=127.0.0.1", ServerVersion.Parse("11.4.14-mariadb")).Options);

        var withoutFilter = db.Model.GetEntityTypes()
            .Where(type => type.GetDeclaredQueryFilters().Count == 0)
            .Select(type => type.ClrType.Name);

        Assert.Equal(SharedTables.Select(type => type.Name).Order(), withoutFilter.Order());
    }

    [Fact]
    public async Task EveryTableWithAFilterIsCheckedBelow()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql("Server=127.0.0.1", ServerVersion.Parse("11.4.14-mariadb")).Options);

        Assert.Equal(
            db.Model.GetEntityTypes().Select(type => type.ClrType.Name).Except(SharedTables.Select(type => type.Name)).Order(),
            TablesOfAnInitiative.Select(table => table.Name).Order());
    }

    [Fact]
    public async Task OnlyLoginAndLinksFromMailsWorkAcrossInitiatives()
    {
        await using var host = new ApiTestHost();

        var paths = host.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .Where(endpoint => endpoint.Metadata.GetMetadata<AcrossInitiativesMetadata>() is not null)
            .Select(endpoint => ((RouteEndpoint)endpoint).RoutePattern.RawText);

        Assert.Equal(
            ["/api/v1/auth/forgot-password", "/api/v1/auth/login", "/api/v1/auth/logout", "/api/v1/auth/refresh", "/api/v1/auth/reset-password"],
            paths.Order());
    }

    [MariaDbTheory]
    [InlineData(AuthUtils.DisponentRole)]
    [InlineData(AuthUtils.FahrerRole)]
    [InlineData(AuthUtils.GastRole)]
    public async Task EveryRoleButAdminSeesOnlyItsOwnInitiative(string role)
    {
        foreach (var table in TablesOfAnInitiative)
        {
            var own = await AsAsync(null, db => table.ReadAsync(db, seed.Api.Data.InitiativeA));

            var visible = await AsAsync(User(role, seed.Api.Data.InitiativeA), db => table.ReadAsync(db));

            AssertSame(table, own, visible);
        }
    }

    [MariaDbFact]
    public async Task EveryTableHasRowsOfBothInitiatives()
    {
        // Without foreign rows the tests of this class would prove nothing.
        foreach (var table in TablesOfAnInitiative)
        foreach (var initiative in new[] { seed.Api.Data.InitiativeA, seed.Api.Data.InitiativeB })
            Assert.True((await AsAsync(null, db => table.ReadAsync(db, initiative))).Count > 0, table.Name);
        Assert.True(await AsAsync(null, db => db.Notifications.AnyAsync(item => item.InitiativeId == null)));
    }

    [MariaDbFact]
    public async Task RequestWithoutLoginSeesNothing()
    {
        foreach (var table in TablesOfAnInitiative)
        {
            var visible = await AsAsync(new ClaimsPrincipal(new ClaimsIdentity()), db => table.ReadAsync(db));

            AssertSame(table, [], visible);
        }
    }

    [MariaDbFact]
    public async Task LoginWithoutInitiativeSeesNothing()
    {
        foreach (var table in TablesOfAnInitiative)
        {
            var visible = await AsAsync(User(AuthUtils.DisponentRole, null), db => table.ReadAsync(db));

            AssertSame(table, [], visible);
        }
    }

    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AdminsAndBackgroundServicesSeeAllInitiatives(bool admin)
    {
        var user = admin ? User(AuthUtils.AdminRole, seed.Api.Data.InitiativeA) : null;

        var vehicles = await AsAsync(user, db => db.Fahrzeuge.Select(item => item.Id).ToListAsync());

        Assert.Contains(seed.Api.Data.VehicleA, vehicles);
        Assert.Contains(seed.Api.Data.VehicleB, vehicles);
    }

    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NewRowForAnotherInitiativeIsNotSaved(bool asynchronous)
    {
        var dispatcher = User(AuthUtils.DisponentRole, seed.Api.Data.InitiativeA);

        await Assert.ThrowsAsync<InvalidOperationException>(() => AsAsync(dispatcher, db =>
        {
            db.Fahrgaeste.Add(new Fahrgast { Vorname = "Testgast", Nachname = "Fremd neu", Adresse = "Testweg 1", InitiativeId = seed.Api.Data.InitiativeB });
            return asynchronous ? db.SaveChangesAsync() : Task.FromResult(db.SaveChanges());
        }));

        Assert.False(await AsAsync(null, db => db.Fahrgaeste.AnyAsync(item => item.Nachname == "Fremd neu")));
    }

    [MariaDbFact]
    public async Task OwnRowCannotBeMovedToAnotherInitiative()
    {
        var dispatcher = User(AuthUtils.DisponentRole, seed.Api.Data.InitiativeA);

        await Assert.ThrowsAsync<InvalidOperationException>(() => AsAsync(dispatcher, async db =>
        {
            (await db.Fahrgaeste.SingleAsync(item => item.Id == seed.Api.Data.PassengerA)).InitiativeId = seed.Api.Data.InitiativeB;
            return await db.SaveChangesAsync();
        }));

        Assert.Equal(seed.Api.Data.InitiativeA, await AsAsync(null, db => db.Fahrgaeste
            .Where(item => item.Id == seed.Api.Data.PassengerA).Select(item => item.InitiativeId).SingleAsync()));
    }

    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RowOfAnotherInitiativeCannotBeChangedOrDeleted(bool delete)
    {
        // Read without a limit on purpose, as a future query might do by mistake.
        var foreign = await AsAsync(null, db => db.Fahrgaeste.AsNoTracking().SingleAsync(item => item.Id == seed.Api.Data.PassengerB));
        var dispatcher = User(AuthUtils.DisponentRole, seed.Api.Data.InitiativeA);

        await Assert.ThrowsAsync<InvalidOperationException>(() => AsAsync(dispatcher, db =>
        {
            db.Fahrgaeste.Attach(foreign);
            if (delete)
                db.Fahrgaeste.Remove(foreign);
            else
                foreign.Bemerkung = "Fremd geändert";
            return db.SaveChangesAsync();
        }));

        var stored = await AsAsync(null, db => db.Fahrgaeste.AsNoTracking().SingleOrDefaultAsync(item => item.Id == seed.Api.Data.PassengerB));
        Assert.NotNull(stored);
        Assert.NotEqual("Fremd geändert", stored.Bemerkung);
    }

    [MariaDbTheory]
    [InlineData(Change.Edit)]
    [InlineData(Change.TakeOver)]
    [InlineData(Change.Delete)]
    public async Task EveryTableWithTheColumnRejectsChangesToOtherInitiatives(Change change)
    {
        var dispatcher = User(AuthUtils.DisponentRole, seed.Api.Data.InitiativeA);
        var tables = TablesOfAnInitiative.Where(table => table.ReadForeignRow is not null).ToList();
        Assert.Contains(tables, table => table.Name == nameof(Fahrten));

        foreach (var table in tables)
        {
            var foreign = await AsAsync(null, db => table.ReadForeignRow!(db, seed.Api.Data.InitiativeB));

            await Assert.ThrowsAsync<InvalidOperationException>(() => AsAsync(dispatcher, db =>
            {
                var entry = db.Entry(foreign);
                entry.State = change == Change.Delete ? EntityState.Deleted : EntityState.Modified;
                if (change == Change.TakeOver)
                    entry.Property("InitiativeId").CurrentValue = seed.Api.Data.InitiativeA;
                return db.SaveChangesAsync();
            }));
        }
    }

    public enum Change { Edit, TakeOver, Delete }

    private static ClaimsPrincipal User(string role, int? initiativeId)
    {
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], "Test");
        if (initiativeId.HasValue)
            identity.AddClaim(new Claim(AuthUtils.InitiativeIdClaim, initiativeId.Value.ToString()));
        return new ClaimsPrincipal(identity);
    }

    // Uses the registered context of the API. Without a user it works like a background service.
    private Task<T> AsAsync<T>(ClaimsPrincipal? user, Func<AppDbContext, Task<T>> action)
        => seed.Api.WithScopeAsync(services =>
        {
            services.GetRequiredService<IHttpContextAccessor>().HttpContext =
                user is null ? null : new DefaultHttpContext { User = user };
            return action(services.GetRequiredService<AppDbContext>());
        });

    private static void AssertSame(Table table, IReadOnlyCollection<string> expected, IReadOnlyCollection<string> visible)
        => Assert.True(expected.Order().SequenceEqual(visible.Order()),
            $"{table.Name}: {expected.Count} Zeilen erwartet, {visible.Count} sichtbar");

    private sealed record Table(
        string Name, Func<AppDbContext, int?, Task<List<string>>> Read, Func<AppDbContext, int, Task<object>>? ReadForeignRow)
    {
        public Task<List<string>> ReadAsync(AppDbContext db, int? initiativeId = null) => Read(db, initiativeId);

        public static Table Of<T>(Func<T, object> key, Func<int, Expression<Func<T, bool>>> belongsTo) where T : class
            => new(typeof(T).Name, async (db, initiativeId) =>
            {
                IQueryable<T> rows = db.Set<T>().AsNoTracking();
                if (initiativeId.HasValue)
                    rows = rows.Where(belongsTo(initiativeId.Value));
                return (await rows.ToListAsync()).Select(item => key(item).ToString()!).ToList();
            },
            typeof(T).GetProperty("InitiativeId") is null
                ? null
                : async (db, initiativeId) => await db.Set<T>().AsNoTracking()
                    .FirstAsync(item => EF.Property<int?>(item, "InitiativeId") == initiativeId));
    }

    // Adds the rows that the common test data does not have.
    public sealed class Data : IAsyncLifetime
    {
        internal SeededApiFixture Api { get; } = new();

        public async Task InitializeAsync()
        {
            await Api.InitializeAsync();
            if (TestDatabase.SkipReason is not null)
                return;

            await Api.InviteAsync(TestAccounts.InitiativeA);
            await Api.InviteAsync(TestAccounts.InitiativeB);
            await Api.WithDbAsync(async db =>
            {
                foreach (var (initiative, vehicle) in new[] { (Api.Data.InitiativeA, Api.Data.VehicleA), (Api.Data.InitiativeB, Api.Data.VehicleB) })
                {
                    db.Wartungen.Add(new Wartungen { FahrzeugId = vehicle, InitiativeId = initiative, Ort = "Testwerkstatt", LetzterTermin = new DateTime(2026, 5, 1) });
                    db.Schaeden.Add(new Schaden { FahrzeugId = vehicle, InitiativeId = initiative, Beschreibung = "Testschaden", Status = "Offen", Enstanden_Am = new DateTime(2026, 5, 1) });
                    db.Sperrzeiten.Add(new Sperrzeit { FahrzeugId = vehicle, InitiativeId = initiative, Grund = "Testwerkstatt", Von = new DateTime(2026, 5, 1), Bis = new DateTime(2026, 5, 2) });
                    db.AdminNotifications.Add(new AdminNotification { Id = Guid.NewGuid(), Title = "Testhinweis", Message = "Für eine Initiative", InitiativeId = initiative });
                    db.FahrtSerien.Add(new FahrtSerie { Regel = SerienRegel.Woechentlich, Wochentage = 1, Beginn = new DateTime(2026, 5, 4), Anzahl = 2, InitiativeId = initiative });
                    db.Abwesenheiten.Add(new Abwesenheit
                    {
                        InitiativeId = initiative, FahrerId = await db.Fahrer.Where(driver => driver.Benutzer!.InitiativeId == initiative).Select(driver => driver.Id).FirstAsync(),
                        Von = new DateTime(2026, 5, 4), Bis = new DateTime(2026, 5, 9), Art = AbwesenheitsArt.Urlaub
                    });
                    db.Dienstzeiten.Add(new Dienstzeit
                    {
                        InitiativeId = initiative, FahrerId = await db.Fahrer.Where(driver => driver.Benutzer!.InitiativeId == initiative).Select(driver => driver.Id).FirstAsync(),
                        Wochentag = 1, Von = new TimeOnly(8, 0), Bis = new TimeOnly(12, 0)
                    });
                    db.Mietanfragen.Add(new Mietanfrage
                    {
                        InitiativeId = initiative, FahrzeugId = vehicle, GastId = await db.Benutzer.Where(user => user.InitiativeId == initiative).Select(user => user.Id).FirstAsync(),
                        Von = new DateTime(2026, 5, 4, 9, 0, 0), Bis = new DateTime(2026, 5, 4, 17, 0, 0), Zweck = "Testzweck", Personenzahl = 5, Mieter = "Testmieter", Telefon = "0000 000000"
                    });
                    db.Zieladressen.Add(new Zieladresse { Bezeichnung = "Testziel", Adresse = "Testplatz 1, 00000 Testort", InitiativeId = initiative });
                    db.Notifications.Add(new Notification
                    {
                        Id = Guid.NewGuid(), Type = "GeneralInfo", Subject = "Testrundmail", Message = "Testtext", InitiativeId = initiative, CreatedAt = DateTime.UtcNow, Status = "Sent", RecipientGroup = "Test",
                        Recipients = [new NotificationRecipient { Id = Guid.NewGuid(), UserId = 1, Email = "test@example.invalid", DisplayName = "Test", Status = "Sent", CreatedAt = DateTime.UtcNow }]
                    });
                    db.WaitingNews.Add(new WaitingNews { InitiativeId = initiative, RideId = 1, EventJson = "{}", CreatedAtUtc = DateTime.UtcNow.AddYears(1) });
                }

                db.AdminNotifications.Add(new AdminNotification { Id = Guid.NewGuid(), Title = "Testhinweis", Message = "Für alle Initiativen" });
                return await db.SaveChangesAsync();
            });
        }

        public Task DisposeAsync() => Api.DisposeAsync();
    }
}
