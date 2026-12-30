using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>Vehicles, regular passengers and drivers that move to another initiative, and the rides of the former one.</summary>
[Trait("Bereich", "Initiativen")]
[Trait("Anforderung", "F14")]
public sealed class InitiativeMoveApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    [MariaDbTheory]
    [InlineData("vehicle", "Das Fahrzeug ist noch für")]
    [InlineData("passenger", "Der Fahrgast ist noch für")]
    [InlineData("driver", "Diese Person ist noch für")]
    public async Task NobodyMovesAwayFromPlannedRides(string who, string reason)
    {
        var (vehicle, passenger) = (await AddVehicleAsync(8), await AddRegularPassengerAsync("Anna", "Testgast"));
        var (user, driver) = await AddDriverAsync();
        var now = RideTimes.LocalNow();
        // Rides that are over or cancelled do not need them anymore.
        await PlanAsync(now.Date.AddDays(-3).AddHours(9));
        var cancelled = await PlanAsync(NextStart());
        await api.WithDbAsync(db => db.Fahrten.Where(ride => ride.Id == cancelled.Id).ExecuteUpdateAsync(set => set.SetProperty(ride => ride.Status, "Storniert")));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, await MoveAsync(api.Data.InitiativeB));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, await MoveAsync(api.Data.InitiativeA));

        // Without an end the ride is still on its way.
        var running = await PlanAsync(now.AddMinutes(-5), withEnd: false);
        var draft = await PlanAsync(NextStart(), "Gespeichert");
        // Without a time it is stored with the beginning of the day.
        var draftForToday = await PlanAsync(now.Date, "Gespeichert", withEnd: false);
        // Whoever ticked too early can take that back, and then the ride is planned again.
        var tickedTooEarly = await PlanAsync(NextStart());
        await CheckOffAsync(tickedTooEarly.Teilnehmer[0].Id);
        await PlanAsync(NextStart());

        await AssertRefusedAsync(HttpStatusCode.Conflict, $"{reason} 5 Fahrten der bisherigen Initiative eingeplant.", await MoveAsync(api.Data.InitiativeB));
        foreach (var ride in new[] { running, draft, draftForToday, tickedTooEarly })
            await DeleteAsync(ride.Id);
        await AssertRefusedAsync(HttpStatusCode.Conflict, $"{reason} 1 Fahrt der bisherigen Initiative eingeplant.", await MoveAsync(api.Data.InitiativeB));
        // Everything else can be changed.
        await ApiAssert.StatusAsync(HttpStatusCode.OK, await MoveAsync(api.Data.InitiativeA));

        async Task<HttpResponseMessage> MoveAsync(int initiative)
        {
            var admin = await api.ClientAsync(TestAccounts.AdminA);
            return who switch
            {
                "vehicle" => await admin.PutAsJsonAsync($"/api/v1/vehicles/{vehicle}", new UpdateFahrzeugRequest("T-UMZUG", "Testbus", 8, 0, new DateTime(2026, 1, 1), initiative, null, null)),
                "passenger" => await admin.PutAsJsonAsync($"/api/v1/passengers/{passenger}", new CreateFahrgastDto("Anna", "Testgast", "Teststraße 1", null, "+49 000 111", null, null, null, null, null, true, initiative)),
                _ => await admin.PutAsJsonAsync($"/api/v1/users/{user}/initiative", new UpdateInitiativeRequest(initiative))
            };
        }

        Task<FahrtenDto> PlanAsync(DateTime start, string status = "Offen", bool withEnd = true) => PlanRideAsync(vehicle, passenger, start, status, withEnd, driver);
    }

    [MariaDbFact]
    public async Task ARentedVehicleStaysUntilTheLastDay()
    {
        var vehicle = await AddVehicleAsync(8);
        var start = RideTimes.LocalNow().Date.AddDays(-5).AddHours(9);
        var rental = Request(start) with { Fahrt = Request(start).Fahrt with { Fahrttyp = "Vermietung", DatumBis = RideTimes.LocalNow().Date, Endzeit = null, FahrzeugId = vehicle } };
        await ApiAssert.StatusAsync(HttpStatusCode.OK, await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", rental));

        var moved = await (await api.ClientAsync(TestAccounts.AdminA)).PutAsJsonAsync($"/api/v1/vehicles/{vehicle}",
            new UpdateFahrzeugRequest("T-MIETE", "Testbus", 8, 0, new DateTime(2026, 1, 1), api.Data.InitiativeB, null, null));

        await AssertRefusedAsync(HttpStatusCode.Conflict, "1 Fahrt der bisherigen Initiative", moved);
    }

    [MariaDbFact]
    [Trait("Anforderung", "F16")]
    public async Task AVehicleStaysUntilItsRentalRequestsAreDecided()
    {
        var vehicle = await AddVehicleAsync(8);
        var (admin, dispatcher) = (await api.ClientAsync(TestAccounts.AdminA), await DispatcherAsync());
        var (first, second) = (await AskAsync(60), await AskAsync(61));
        // Even if the period is over, somebody still waits for an answer.
        await api.WithDbAsync(db => db.Mietanfragen.Where(item => item.Id == second).ExecuteUpdateAsync(set => set
            .SetProperty(item => item.Von, DateTime.Today.AddDays(-2)).SetProperty(item => item.Bis, DateTime.Today.AddDays(-1))));

        await AssertRefusedAsync(HttpStatusCode.Conflict, "in der bisherigen Initiative noch 2 offene Mietanfragen.", await MoveAsync(api.Data.InitiativeB));
        // Everything else can be changed.
        await ApiAssert.StatusAsync(HttpStatusCode.OK, await MoveAsync(api.Data.InitiativeA));
        await DecideAsync(second, "reject");
        await AssertRefusedAsync(HttpStatusCode.Conflict, "in der bisherigen Initiative noch 1 offene Mietanfrage.", await MoveAsync(api.Data.InitiativeB));

        // From now on it is a rental, which keeps the vehicle like any other ride.
        await DecideAsync(first, "accept");
        await AssertRefusedAsync(HttpStatusCode.Conflict, "1 Fahrt der bisherigen Initiative", await MoveAsync(api.Data.InitiativeB));
        await api.WithDbAsync(db => db.Fahrten.Where(ride => ride.FahrzeugId == vehicle).ExecuteUpdateAsync(set => set.SetProperty(ride => ride.Status, "Storniert")));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, await MoveAsync(api.Data.InitiativeB));

        async Task<int> AskAsync(int inDays)
        {
            var start = RideTimes.LocalNow().Date.AddDays(inDays).AddHours(9);
            using var asked = await dispatcher.PostAsJsonAsync("/api/v1/rental-requests",
                new CreateMietanfrageRequest(vehicle, start, start.AddHours(8), "Vereinsausflug", 8, "Testverein", null, "+49 000 111", null));
            await ApiAssert.StatusAsync(HttpStatusCode.OK, asked);
            return (await asked.Content.ReadFromJsonAsync<MietanfrageDto>())!.Id;
        }

        async Task DecideAsync(int request, string decision)
            => await ApiAssert.StatusAsync(HttpStatusCode.OK, await dispatcher.PostAsJsonAsync($"/api/v1/rental-requests/{request}/{decision}", new { }));

        Task<HttpResponseMessage> MoveAsync(int initiative) => admin.PutAsJsonAsync($"/api/v1/vehicles/{vehicle}",
            new UpdateFahrzeugRequest("T-ANFRAGE", "Testbus", 8, 0, new DateTime(2026, 1, 1), initiative, null, null));
    }

    [MariaDbFact]
    public async Task ChangesByAnotherInitiativeAreInTheHistoryOfTheRide()
    {
        var (vehicle, passenger) = (await AddVehicleAsync(8), await AddRegularPassengerAsync("Anna", "Testgast"));
        var ride = await PlanRideAsync(vehicle, passenger, NextStart());
        await MoveAsync(vehicle, passenger, api.Data.InitiativeB);
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentB);

        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, await dispatcher.DeleteAsync($"/api/v1/vehicles/{vehicle}?confirmPlannedRides=true"));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, await dispatcher.DeleteAsync($"/api/v1/passengers/{passenger}?confirmPlannedRides=true"));

        Assert.Equal(["Test Disponent B: Fahrgastdaten gelöscht", "Test Disponent B: Fahrzeug"], await ReadHistoryAsync(ride.Id));
        Assert.Null((await ReadRideAsync(ride.Id)).FahrzeugId);
        // The other initiative does not see the entry, because it names a ride that is not its own.
        Assert.Equal([api.Data.InitiativeA], await InitiativesOfEntriesAsync(ride.Id));
    }

    [MariaDbFact]
    public async Task RidesKeepTheNamesWhenTheNewInitiativeIsDeleted()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var (vehicle, passenger, initiative) = (await AddVehicleAsync(8), await AddRegularPassengerAsync("Anna", "Testgast"), await api.AddDeletableInitiativeAsync());
        var ride = await PlanRideAsync(vehicle, passenger, NextStart());
        await MoveAsync(vehicle, passenger, initiative);

        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, await admin.DeleteAsync($"/api/v1/admin/initiatives/{initiative}"));

        var after = await ReadRideAsync(ride.Id);
        Assert.Equal((null, null, "Anna", "Abholstelle Anna"), (after.FahrzeugId, after.Teilnehmer[0].FahrgastId, after.Teilnehmer[0].Vorname, after.Teilnehmer[0].Teilstrecken[0].Abholadresse));
        Assert.NotEqual(ride.Version, after.Version);
        Assert.Equal(["Test Admin A: Fahrzeug, Stammgast (Anna Testgast)"], await ReadHistoryAsync(ride.Id));
        Assert.Equal([api.Data.InitiativeA], await InitiativesOfEntriesAsync(ride.Id));
        // From now on a passenger like any other without an entry in the list, whose data is deleted some time after the ride.
        Assert.True(await api.WithDbAsync(db => db.FahrtTeilnehmer.Where(item => item.FahrtId == ride.Id).Select(item => item.IstTemporaer).SingleAsync()));
    }

    // Whoever plans the driver at this moment waits for the move and finds somebody of another initiative.
    [MariaDbTheory]
    [InlineData("assign", HttpStatusCode.BadRequest)]
    [InlineData("create", HttpStatusCode.BadRequest)]
    [InlineData("change", HttpStatusCode.BadRequest)]
    [InlineData("take over", HttpStatusCode.Forbidden)]
    public async Task ADriverWhoMovesAtThisMomentIsNotPlannedAnymore(string how, HttpStatusCode expected)
    {
        var (user, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var driver = await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == user).Select(item => item.Id).SingleAsync());
        using var own = await api.LoginAsync(email, SeededApiFixture.Password);
        var dispatcher = await DispatcherAsync();
        var ride = await CreateRideAsync(Passenger("Anna"));
        var (edit, another) = (Edit(ride), Request(NextStart(), Passenger("Anna")));

        var status = Assert.Single(await DuringAsync(
            db => db.Benutzer.Where(item => item.Id == user).ExecuteUpdateAsync(set => set.SetProperty(item => item.InitiativeId, api.Data.InitiativeB)),
            _ =>
            [
                how switch
                {
                    "assign" => AssignAsync(ride.Id, $"driver/{driver}"),
                    "create" => dispatcher.PostAsJsonAsync("/api/v1/rides", another with { Fahrt = another.Fahrt with { FahrerId = driver } }),
                    "change" => PutAsync(edit with { Fahrt = edit.Fahrt with { FahrerId = driver } }, ride.Id),
                    _ => own.PostAsync($"/api/v1/rides/{ride.Id}/self-registration?version={ride.Version}", null)
                }
            ]));

        // On a slow machine the account has moved before its sign-in is checked. Then the sign-in is not valid anymore.
        Assert.True(status == expected || (how == "take over" && status == HttpStatusCode.Unauthorized), $"unexpected answer {status}");
        Assert.False(await api.WithDbAsync(db => db.Fahrten.AnyAsync(item => item.FahrerId == driver)));
    }

    [MariaDbFact]
    public async Task ADriverWhoIsPlannedAtThisMomentDoesNotMove()
    {
        var (user, driver) = await AddDriverAsync();
        var ride = await CreateRideAsync(Passenger("Anna"));

        Assert.Equal([HttpStatusCode.Conflict], await DuringAsync(
            async db =>
            {
                await db.Database.ExecuteSqlAsync($"SELECT Id FROM Benutzer WHERE Id = {user} LOCK IN SHARE MODE");
                await db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(set => set.SetProperty(item => item.FahrerId, driver));
            },
            admin => [admin.PutAsJsonAsync($"/api/v1/users/{user}/initiative", new UpdateInitiativeRequest(api.Data.InitiativeB))]));

        Assert.Equal(api.Data.InitiativeA, await api.WithDbAsync(db => db.Benutzer.Where(item => item.Id == user).Select(item => item.InitiativeId).SingleAsync()));
    }

    // The database looks up the initiative and the account for every entry in the log. So whoever still has to write one
    // must not wait for somebody who already waits for them.
    [MariaDbFact]
    [Trait("Anforderung", "P6")]
    public async Task AnInitiativeIsDeletedWhileOneOfItsAddressesIsSaved()
    {
        var initiative = await api.AddDeletableInitiativeAsync();
        var address = await AddAddressAsync(initiative);

        Assert.Equal([HttpStatusCode.NoContent], await DuringAsync(
            db => db.Database.ExecuteSqlAsync($"SELECT Id FROM Zieladressen WHERE Id = {address} FOR UPDATE"),
            admin => [admin.DeleteAsync($"/api/v1/admin/initiatives/{initiative}")],
            db => AddEntryAsync(db, initiative)));
    }

    [MariaDbFact]
    [Trait("Anforderung", "P6")]
    public async Task AnInitiativeIsSavedWhileTheAccountOfTheAdminIsChanged()
    {
        var own = await api.WithDbAsync(db => db.Benutzer.Where(user => user.Email == TestAccounts.AdminA.Email).Select(user => user.Id).SingleAsync());
        var initiative = await api.AddDeletableInitiativeAsync();

        Assert.Equal([HttpStatusCode.OK], await DuringAsync(
            db => db.Database.ExecuteSqlAsync($"SELECT Id FROM Benutzer WHERE Id = {own} FOR UPDATE"),
            admin => [RenameAsync(admin, initiative)],
            db => AddEntryAsync(db, initiative)));
    }

    [MariaDbFact]
    [Trait("Anforderung", "P6")]
    public async Task SeveralAdminsCanSaveTheSameInitiativeAtOnce()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var initiative = await api.AddDeletableInitiativeAsync();
        for (var round = 0; round < 5; round++)
        {
            Assert.All(await TogetherAsync([.. Enumerable.Range(0, 4).Select(_ => RenameAsync(admin, initiative))]),
                status => Assert.Equal(HttpStatusCode.OK, status));
        }
    }

    // The deletion has begun and waits, either for the first account of the initiative or with everything locked. Then
    // another admin of the initiative comes.
    [MariaDbTheory]
    [InlineData("rename", false, HttpStatusCode.OK)]
    [InlineData("password", false, HttpStatusCode.OK)]
    [InlineData("reject", false, HttpStatusCode.NotFound)]
    [InlineData("rename", true, HttpStatusCode.NotFound)]
    [InlineData("password", true, HttpStatusCode.Unauthorized)]
    [InlineData("reject", true, HttpStatusCode.NotFound)]
    [Trait("Anforderung", "P6")]
    public async Task AnInitiativeIsDeletedWhileOneOfItsAdminsIsWorking(string what, bool isLocked, HttpStatusCode expected)
    {
        var initiative = await api.AddDeletableInitiativeAsync();
        var (first, _) = await AddAdminAsync(initiative);
        var (_, email) = await AddAdminAsync(initiative);
        var request = await AddRentalRequestAsync(initiative, first);
        await api.WithDbAsync(db =>
        {
            db.AdminNotifications.Add(new AdminNotification { Id = Guid.NewGuid(), Title = "Test", Message = "Test", InitiativeId = initiative, CreatedByUserId = first });
            return db.SaveChangesAsync();
        });
        using var admin = await api.LoginAsync(email, SeededApiFixture.Password);
        Task<HttpResponseMessage>? other = null;

        Assert.Equal([HttpStatusCode.NoContent], await DuringAsync(
            db => isLocked
                ? db.Database.ExecuteSqlAsync($"SELECT Id FROM AdminNotifications WHERE InitiativeId = {initiative} FOR UPDATE")
                : db.Database.ExecuteSqlAsync($"SELECT Id FROM Benutzer WHERE Id = {first} FOR UPDATE"),
            deleting => [deleting.DeleteAsync($"/api/v1/admin/initiatives/{initiative}")],
            async db =>
            {
                await SeededApiFixture.SomebodyWaitsAsync(db);
                other = what switch
                {
                    "rename" => RenameAsync(admin, initiative),
                    "password" => admin.PostAsJsonAsync("/api/v1/auth/change-password", new ChangePasswordRequest(SeededApiFixture.Password, "Own new password 1!")),
                    _ => RejectAsync(admin, request)
                };
                await Task.WhenAny(other, Task.Delay(expected == HttpStatusCode.OK ? 10_000 : 500));
            }));

        using var answer = await other!;
        // On a slow machine the initiative is gone before the sign-in is checked. Then the sign-in is not valid anymore.
        if (expected == HttpStatusCode.OK || answer.StatusCode != HttpStatusCode.Unauthorized)
            await ApiAssert.StatusAsync(expected, answer);
    }

    // Whoever has locked something of the initiative may still delete it, move it away or decide about it.
    [MariaDbTheory]
    [InlineData("passenger")]
    [InlineData("vehicle")]
    [InlineData("address")]
    [InlineData("request")]
    [Trait("Anforderung", "P6")]
    public async Task AnInitiativeIsDeletedWhileSomethingLeavesIt(string what)
    {
        var initiative = await api.AddDeletableInitiativeAsync();
        var (guest, _) = await AddAdminAsync(initiative);
        var (vehicle, passenger, address, request) = (await AddVehicleAsync(8), await AddRegularPassengerAsync(), await AddAddressAsync(initiative), await AddRentalRequestAsync(initiative, guest));
        await MoveAsync(vehicle, passenger, initiative);

        Assert.Equal([HttpStatusCode.NoContent], await DuringAsync(
            db => what switch
            {
                "passenger" => db.Database.ExecuteSqlAsync($"SELECT Id FROM Fahrgaeste WHERE Id = {passenger} FOR UPDATE"),
                "vehicle" => RideOccupancyService.LockVehicleAsync(db, vehicle),
                "address" => db.Database.ExecuteSqlAsync($"SELECT Id FROM Zieladressen WHERE Id = {address} FOR UPDATE"),
                _ => db.Database.ExecuteSqlAsync($"SELECT Id FROM Mietanfragen WHERE Id = {request} FOR UPDATE")
            },
            admin => [admin.DeleteAsync($"/api/v1/admin/initiatives/{initiative}")],
            db => what switch
            {
                "passenger" => db.Fahrgaeste.Where(item => item.Id == passenger).ExecuteUpdateAsync(set => set.SetProperty(item => item.InitiativeId, api.Data.InitiativeB)),
                "vehicle" => db.Fahrzeuge.Where(item => item.Id == vehicle).ExecuteUpdateAsync(set => set.SetProperty(item => item.InitiativeId, api.Data.InitiativeB)),
                "address" => db.Zieladressen.Where(item => item.Id == address).ExecuteDeleteAsync(),
                _ => db.Mietanfragen.Where(item => item.Id == request).ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, MietanfrageStatus.Abgelehnt))
            }));
    }

    // Something new needs the initiative first and only then, for the entry in the log, the account.
    [MariaDbFact]
    [Trait("Anforderung", "P6")]
    public async Task AnInitiativeIsDeletedWhileOneOfItsAdminsEntersSomethingNew()
    {
        var initiative = await api.AddDeletableInitiativeAsync();
        var (admin, _) = await AddAdminAsync(initiative);

        Assert.Equal([HttpStatusCode.NoContent], await DuringAsync(
            db => db.Database.ExecuteSqlAsync($"SELECT Id FROM Initiativen WHERE Id = {initiative} LOCK IN SHARE MODE"),
            deleting => [deleting.DeleteAsync($"/api/v1/admin/initiatives/{initiative}")],
            db => db.Database.ExecuteSqlAsync($"SELECT Id FROM Benutzer WHERE Id = {admin} LOCK IN SHARE MODE")));
    }

    [MariaDbFact]
    [Trait("Anforderung", "P6")]
    public async Task OnlyOneOfTwoAdminsDeletesTheInitiative()
    {
        var initiative = await api.AddDeletableInitiativeAsync();
        var (first, _) = await AddAdminAsync(initiative);

        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.NotFound], await DuringAsync(
            db => db.Database.ExecuteSqlAsync($"SELECT Id FROM Benutzer WHERE Id = {first} FOR UPDATE"),
            admin => [admin.DeleteAsync($"/api/v1/admin/initiatives/{initiative}"), admin.DeleteAsync($"/api/v1/admin/initiatives/{initiative}")]));
    }

    // Accounts without the admin role keep it from being deleted. Whoever works on one of them is not disturbed.
    [MariaDbFact]
    [Trait("Anforderung", "P6")]
    public async Task ADeletionThatIsRefusedWaitsForNoAccount()
    {
        var initiative = await api.AddDeletableInitiativeAsync();
        var (user, _) = await AddDriverAsync();
        await api.WithDbAsync(db => db.Benutzer.Where(item => item.Id == user).ExecuteUpdateAsync(set => set.SetProperty(item => item.InitiativeId, initiative)));
        Task<HttpResponseMessage>? deletion = null;

        Assert.Equal([HttpStatusCode.Conflict], await DuringAsync(
            db => db.Database.ExecuteSqlAsync($"SELECT Id FROM Benutzer WHERE Id = {user} FOR UPDATE"),
            admin => [deletion = admin.DeleteAsync($"/api/v1/admin/initiatives/{initiative}")],
            _ => deletion!.WaitAsync(TimeSpan.FromSeconds(10))));
    }

    [MariaDbFact]
    [Trait("Anforderung", "P6")]
    public async Task ADeletionGivesUpWhenTheInitiativeStaysInUse()
    {
        var initiative = await api.AddDeletableInitiativeAsync();
        Task<HttpResponseMessage>? deletion = null;

        Assert.Equal([HttpStatusCode.Conflict], await DuringAsync(
            db => db.Database.ExecuteSqlAsync($"SELECT Id FROM Initiativen WHERE Id = {initiative} LOCK IN SHARE MODE"),
            admin => [deletion = admin.DeleteAsync($"/api/v1/admin/initiatives/{initiative}")],
            _ => deletion!.WaitAsync(TimeSpan.FromSeconds(25))));
    }

    // The deletion waits for the first admin and has already locked the one who is invited.
    [MariaDbFact]
    [Trait("Anforderung", "P6")]
    public async Task AnAdminIsInvitedAgainWhileTheInitiativeIsDeleted()
    {
        var initiative = await api.AddDeletableInitiativeAsync();
        var (invited, _, _) = await api.InviteAsync();
        var (last, _) = await AddAdminAsync(initiative);
        await api.WithDbAsync(async db =>
        {
            var admin = await db.Rollen.Where(role => role.Rollenname == AuthUtils.AdminRole).Select(role => role.Id).SingleAsync();
            await db.BenutzerRollen.Where(role => role.BenutzerId == invited).ExecuteUpdateAsync(set => set.SetProperty(role => role.RolleId, admin));
            return await db.Benutzer.Where(user => user.Id == invited).ExecuteUpdateAsync(set => set.SetProperty(user => user.InitiativeId, initiative));
        });
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        Task<HttpResponseMessage>? invitation = null;

        Assert.Equal([HttpStatusCode.NoContent], await DuringAsync(
            db => db.Database.ExecuteSqlAsync($"SELECT Id FROM Benutzer WHERE Id = {last} FOR UPDATE"),
            deleting => [deleting.DeleteAsync($"/api/v1/admin/initiatives/{initiative}")],
            async db =>
            {
                await SeededApiFixture.SomebodyWaitsAsync(db);
                await Task.WhenAny(invitation = admin.PostAsync($"/api/v1/users/{invited}/invitation", null), Task.Delay(500));
            }));

        using var answer = await invitation!;
        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, answer);
    }

    // The mail about it takes a moment, and what it is about is stored before.
    [MariaDbTheory]
    [InlineData("ask", HttpStatusCode.OK)]
    [InlineData("accept", HttpStatusCode.NotFound)]
    [InlineData("reject", HttpStatusCode.OK)]
    [Trait("Anforderung", "F16")]
    public async Task ARentalRequestIsAnsweredWhenTheInitiativeIsDeletedRightAfterIt(string what, HttpStatusCode expected)
    {
        var deleting = await api.ClientAsync(TestAccounts.AdminA);
        var initiative = await api.AddDeletableInitiativeAsync();
        var (guest, email) = await AddAdminAsync(initiative);
        var (vehicle, request) = (await AddVehicleAsync(8), await AddRentalRequestAsync(initiative, guest));
        await api.WithDbAsync(db => db.Fahrzeuge.Where(item => item.Id == vehicle).ExecuteUpdateAsync(set => set.SetProperty(item => item.InitiativeId, initiative)));
        using var admin = await api.LoginAsync(email, SeededApiFixture.Password);
        var day = DateTime.Today.AddDays(90);

        // To the disposition it is only stored for later, to the guest it is a mail right away.
        Assert.Equal([expected], await DuringAsync(
            db => db.Database.ExecuteSqlRawAsync(what == "ask" ? "SELECT Id FROM WaitingNews FOR UPDATE" : "SELECT Id FROM EmailOutbox FOR UPDATE"),
            _ =>
            [
                what switch
                {
                    "ask" => admin.PostAsJsonAsync("/api/v1/rental-requests", new CreateMietanfrageRequest(vehicle, day, day.AddDays(1), "Vereinsausflug", 8, "Testverein", null, "+49 000 111", null)),
                    "accept" => admin.PostAsJsonAsync($"/api/v1/rental-requests/{request}/accept", new AcceptMietanfrageRequest(vehicle, null)),
                    _ => RejectAsync(admin, request)
                }
            ],
            async db =>
            {
                await SeededApiFixture.SomebodyWaitsAsync(db);
                using var deleted = await deleting.DeleteAsync($"/api/v1/admin/initiatives/{initiative}");
                await ApiAssert.StatusAsync(HttpStatusCode.NoContent, deleted);
            }));
    }

    private async Task<(int Id, string Email)> AddAdminAsync(int initiative)
    {
        var added = await api.CreateExtraAccountAsync(AuthUtils.AdminRole);
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == added.Id).ExecuteUpdateAsync(set => set.SetProperty(user => user.InitiativeId, initiative)));
        return added;
    }

    private Task<int> AddAddressAsync(int initiative) => api.WithDbAsync(async db =>
    {
        var added = new Zieladresse { InitiativeId = initiative, Bezeichnung = "Testziel", Adresse = "Teststraße 1" };
        db.Zieladressen.Add(added);
        await db.SaveChangesAsync();
        return added.Id;
    });

    private Task<int> AddRentalRequestAsync(int initiative, int guest) => api.WithDbAsync(async db =>
    {
        var added = new Mietanfrage
        {
            InitiativeId = initiative, GastId = guest, Von = DateTime.Today.AddDays(60), Bis = DateTime.Today.AddDays(61), Zweck = "Vereinsausflug",
            Personenzahl = 8, Mieter = "Testverein", Telefon = "+49 000 111", Status = MietanfrageStatus.Offen, AngelegtAm = DateTime.UtcNow
        };
        db.Mietanfragen.Add(added);
        await db.SaveChangesAsync();
        return added.Id;
    });

    private static Task<HttpResponseMessage> RejectAsync(HttpClient admin, int request)
        => admin.PostAsJsonAsync($"/api/v1/rental-requests/{request}/reject", new RejectMietanfrageRequest(null));

    private static Task<HttpResponseMessage> RenameAsync(HttpClient admin, int initiative)
        => admin.PutAsJsonAsync($"/api/v1/admin/initiatives/{initiative}", new UpdateInitiativeDetailsRequest($"Test {Guid.NewGuid():N}", null));

    private static Task AddEntryAsync(AppDbContext db, int initiative)
    {
        db.AuditLogs.Add(new AuditLog { Action = "Updated", EntityType = "Test", Result = "Success", TimestampUtc = DateTime.UtcNow, InitiativeId = initiative });
        return db.SaveChangesAsync();
    }

    private async Task<FahrtenDto> PlanRideAsync(int vehicle, int passenger, DateTime start, string status = "Offen", bool withEnd = true, int? driver = null)
    {
        var request = Request(start, Passenger("Anna") with { FahrgastId = passenger });
        request = request with { Fahrt = request.Fahrt with { FahrzeugId = vehicle, FahrerId = driver, Status = status, Endzeit = withEnd ? request.Fahrt.Endzeit : null } };
        return await ReadAnswerAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides?confirmOverlaps=true", request));
    }

    // As it was possible earlier, although they are needed.
    private Task MoveAsync(int vehicle, int passenger, int initiative) => api.WithDbAsync(async db =>
    {
        await db.Fahrzeuge.Where(item => item.Id == vehicle).ExecuteUpdateAsync(set => set.SetProperty(item => item.InitiativeId, initiative));
        return await db.Fahrgaeste.Where(item => item.Id == passenger).ExecuteUpdateAsync(set => set.SetProperty(item => item.InitiativeId, initiative));
    });

    // The vehicle calendar treats an end before the start as missing as well.
    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NobodyMovesAwayFromAnOlderRideThatEndsBeforeItStarts(bool isVehicle)
    {
        var (vehicle, passenger) = (await AddVehicleAsync(8), await AddRegularPassengerAsync("Anna", "Testgast"));
        var request = Request(NextStart(), Passenger("Anna") with { FahrgastId = passenger });
        var ride = await ReadAnswerAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides",
            request with { Fahrt = request.Fahrt with { FahrzeugId = vehicle } }));
        var (start, end) = (RideTimes.LocalNow().AddHours(1), RideTimes.LocalNow().AddHours(-1));
        await api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(set => set
            .SetProperty(item => item.Datum, start.Date).SetProperty(item => item.Startzeit, start).SetProperty(item => item.Endzeit, end)));

        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var moved = isVehicle
            ? await admin.PutAsJsonAsync($"/api/v1/vehicles/{vehicle}", new UpdateFahrzeugRequest("T-ENDE", "Testbus", 8, 0, new DateTime(2026, 1, 1), api.Data.InitiativeB, null, null))
            : await admin.PutAsJsonAsync($"/api/v1/passengers/{passenger}", new CreateFahrgastDto("Anna", "Testgast", "Teststraße 1", null, "+49 000 111", null, null, null, null, null, true, api.Data.InitiativeB));

        await AssertRefusedAsync(HttpStatusCode.Conflict, "1 Fahrt der bisherigen Initiative", moved);
    }

    // Newest first, without the entry about the creation.
    private async Task<List<string>> ReadHistoryAsync(int ride)
        => [.. (await (await DispatcherAsync()).GetFromJsonAsync<List<FahrtVerlaufDto>>($"/api/v1/rides/{ride}/history"))!
            .Where(entry => entry.Art != "Angelegt")
            .Select(entry => $"{entry.Person}: {string.Join(", ", entry.Aenderungen.Select(change => change.Feld + (change.Fahrgast is null ? "" : $" ({change.Fahrgast})")))}")];

    private Task<List<int?>> InitiativesOfEntriesAsync(int ride) => api.WithDbAsync(db => db.AuditLogs
        .Where(entry => entry.EntityType == "Ride" && entry.EntityId == ride.ToString()).Select(entry => entry.InitiativeId).Distinct().ToListAsync());
}
