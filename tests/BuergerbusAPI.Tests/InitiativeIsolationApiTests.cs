using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Initiativen")]
[Trait("Anforderung", "F14")]
public sealed class InitiativeIsolationApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private static readonly string SeededRides = CalendarPaths.Rides(TestData.FirstDay, TestData.LastDay);

    [MariaDbTheory]
    [InlineData("/api/v1/rides?from=2030-07-15&to=2030-07-16")]
    [InlineData("/api/v1/passengers")]
    [InlineData("/api/v1/users?page=1&pageSize=100")]
    [InlineData("/api/v1/vehicles")]
    [InlineData("/api/v1/drivers")]
    public async Task DispatcherListsContainOnlyOwnInitiative(string path)
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);

        using var response = await dispatcher.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var initiatives = await ReadInitiativeIdsAsync(response);
        Assert.NotEmpty(initiatives);
        Assert.All(initiatives, initiativeId => Assert.Equal(api.Data.InitiativeA, initiativeId));
    }

    // Only admins can filter rides. For everybody else the list stays the own one.
    // Lists that refuse the filter are covered in EndpointRulesApiTests.
    [MariaDbTheory]
    [InlineData("disponent.a")]
    [InlineData("fahrer.a")]
    public async Task FilterForOtherInitiativeRevealsNoForeignRides(string accountKey)
    {
        var client = await api.ClientAsync(TestAccounts.ByKey(accountKey));

        using var response = await client.GetAsync($"{SeededRides}&initiativeId={api.Data.InitiativeB}");

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        var initiatives = await ReadInitiativeIdsAsync(response);
        Assert.NotEmpty(initiatives);
        Assert.All(initiatives, initiativeId => Assert.Equal(api.Data.InitiativeA, initiativeId));
    }

    [MariaDbFact]
    public async Task NewRideIsStoredInDispatchersInitiative()
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var request = OwnRideRequest("Testfahrt mit Angabe B", new DateTime(2030, 8, 1, 9, 0, 0),
            initiativeId: api.Data.InitiativeB);

        using var response = await dispatcher.PostAsJsonAsync("/api/v1/rides", request);

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        var ride = await response.Content.ReadFromJsonAsync<FahrtenDto>();
        Assert.NotNull(ride);
        Assert.Equal(api.Data.InitiativeA, ride.InitiativeId);
    }

    [MariaDbTheory]
    [InlineData("driver", 2, "Offen")]
    [InlineData("vehicle", 3, "Offen")]
    [InlineData("passenger", 4, "Offen")]
    [InlineData("driver", 5, "Gespeichert")]
    [InlineData("vehicle", 6, "Gespeichert")]
    [InlineData("passenger", 7, "Gespeichert")]
    public async Task RidesRejectDriverVehicleOrPassengerOfOtherInitiative(string reference, int day, string status)
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var start = new DateTime(2030, 8, day, 9, 0, 0);
        // The same request with own references is accepted, so the route and the other fields are valid.
        using var control = await dispatcher.PostAsJsonAsync("/api/v1/rides",
            OwnRideRequest($"Testfahrt Kontrolle {reference} {status}", start, status: status));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, control);
        var ownRide = (await control.Content.ReadFromJsonAsync<FahrtenDto>())!;

        var title = $"Testfahrt mit fremdem Bezug {reference} {status}";
        var foreign = OwnRideRequest(title, start.AddHours(3), status: status);
        var request = reference switch
        {
            "driver" => foreign with { Fahrt = foreign.Fahrt with { FahrerId = api.Data.DriverIds[TestAccounts.FahrerB.Key] } },
            "vehicle" => foreign with { Fahrt = foreign.Fahrt with { FahrzeugId = api.Data.VehicleB } },
            _ => OwnRideRequest(title, start.AddHours(3), status: status, passengerId: api.Data.PassengerB)
        };

        // The filter in the database does not apply to admins, so for them only the endpoint checks this.
        foreach (var planner in new[] { dispatcher, await api.ClientAsync(TestAccounts.AdminA) })
        {
            using var created = await planner.PostAsJsonAsync("/api/v1/rides", request);
            AssertRejected(created);
            using var changed = await planner.PutAsJsonAsync($"/api/v1/rides/{ownRide.Id}", request);
            AssertRejected(changed);
        }

        Assert.False(await api.WithDbAsync(db => db.Fahrten.AnyAsync(ride => ride.Titel == title)));
    }

    [MariaDbTheory]
    [InlineData("driver", 8)]
    [InlineData("vehicle", 9)]
    public async Task ExistingRideCannotGetDriverOrVehicleOfOtherInitiative(string reference, int day)
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var ownDriver = api.Data.DriverIds[TestAccounts.FahrerA.Key];
        int rideId;
        using (var created = await dispatcher.PostAsJsonAsync("/api/v1/rides",
                   OwnRideRequest($"Testfahrt Zuweisung {reference}", new DateTime(2030, 8, day, 9, 0, 0))))
        {
            await ApiAssert.StatusAsync(HttpStatusCode.OK, created);
            rideId = (await created.Content.ReadFromJsonAsync<FahrtenDto>())!.Id;
        }

        var (ownPath, foreignPath) = reference == "driver"
            ? ($"/api/v1/rides/{rideId}/driver/{ownDriver}",
               $"/api/v1/rides/{rideId}/driver/{api.Data.DriverIds[TestAccounts.FahrerB.Key]}")
            : ($"/api/v1/rides/{rideId}/vehicle/{api.Data.VehicleA}",
               $"/api/v1/rides/{rideId}/vehicle/{api.Data.VehicleB}");
        // Assigning the own driver or vehicle works, so the route exists and the ride may be changed.
        using (var control = await dispatcher.PatchAsync(ownPath, content: null))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, control);

        foreach (var planner in new[] { dispatcher, await api.ClientAsync(TestAccounts.AdminA) })
        {
            using var response = await planner.PatchAsync(foreignPath, content: null);
            AssertRejected(response);
        }

        var ride = await api.WithDbAsync(db => db.Fahrten.AsNoTracking().SingleAsync(item => item.Id == rideId));
        Assert.Equal(ownDriver, ride.FahrerId);
        Assert.Equal(api.Data.VehicleA, ride.FahrzeugId);
    }

    [MariaDbFact]
    public async Task AdminSeesAllInitiativesAndCanFilterByOne()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        var all = await admin.GetFromJsonAsync<FahrtenDto[]>(SeededRides);
        var onlyB = await admin.GetFromJsonAsync<FahrtenDto[]>($"{SeededRides}&initiativeId={api.Data.InitiativeB}");
        var initiatives = await admin.GetFromJsonAsync<InitiativeDetailsDto[]>("/api/v1/admin/initiatives");

        Assert.NotNull(all);
        Assert.Contains(all, ride => ride.Id == api.Data.RideA1);
        Assert.Contains(all, ride => ride.Id == api.Data.RideB1);
        Assert.NotNull(onlyB);
        Assert.Contains(onlyB, ride => ride.Id == api.Data.RideB1);
        Assert.Contains(onlyB, ride => ride.Id == api.Data.RideB2Draft);
        Assert.All(onlyB, ride => Assert.Equal(api.Data.InitiativeB, ride.InitiativeId));
        Assert.NotNull(initiatives);
        Assert.Contains(initiatives, initiative => initiative.Id == api.Data.InitiativeA);
        Assert.Contains(initiatives, initiative => initiative.Id == api.Data.InitiativeB);
    }

    [MariaDbFact]
    public async Task RidePlannedByAdminOfAnotherInitiativeStaysVisible()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentB);
        var request = TestData.RideRequest("Testfahrt vom Admin", new DateTime(2030, 8, 10, 9, 0, 0), "Offen",
            api.Data.DriverIds[TestAccounts.FahrerB.Key], api.Data.VehicleB, api.Data.InitiativeB);
        int rideId;
        using (var created = await admin.PostAsJsonAsync("/api/v1/rides", request))
        {
            await ApiAssert.StatusAsync(HttpStatusCode.OK, created);
            rideId = (await created.Content.ReadFromJsonAsync<FahrtenDto>())!.Id;
        }

        var rides = await dispatcher.GetFromJsonAsync<FahrtenDto[]>(CalendarPaths.Rides(request.Fahrt.Datum));
        var detail = await dispatcher.GetFromJsonAsync<FahrtenDto>($"/api/v1/rides/{rideId}");

        Assert.Equal(TestAccounts.AdminA.Name, Assert.Single(rides!, ride => ride.Id == rideId).AngelegtVonUserName);
        Assert.Equal(TestAccounts.AdminA.Name, detail!.AngelegtVonUserName);
        using var changed = await dispatcher.PutAsJsonAsync($"/api/v1/rides/{rideId}", new UpdateFahrtRequest(request.Fahrt, request.Teilnehmer));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, changed);
    }

    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NameAndEmailInUseInAnotherInitiativeAreRefused(bool sameEmail)
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var suffix = Guid.NewGuid().ToString("N")[..12];

        using var response = await dispatcher.PostAsJsonAsync("/api/v1/users", new
        {
            Name = sameEmail ? $"Test Neu {suffix}" : TestAccounts.FahrerB.Name,
            Email = sameEmail ? TestAccounts.FahrerB.Email : $"neu-{suffix}@example.invalid",
            RoleId = api.Data.RoleIds[AuthUtils.FahrerRole],
            InitiativeId = api.Data.InitiativeA
        });

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
        Assert.Contains("bereits vergeben", await response.Content.ReadAsStringAsync());
    }

    [MariaDbFact]
    public async Task OwnNameCannotBeChangedToOneInUseInAnotherInitiative()
    {
        var (id, email) = await api.CreateExtraAccountAsync();
        using var client = await api.LoginAsync(email, SeededApiFixture.Password);

        using var response = await client.PutAsJsonAsync($"/api/v1/users/{id}", new { Username = TestAccounts.FahrerB.Name });

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
        Assert.Contains("bereits vergeben", await response.Content.ReadAsStringAsync());
    }

    [MariaDbTheory]
    [InlineData("@")]
    // Other forms of the sign that the database treats as the same.
    [InlineData("\uFF20")]
    [InlineData("\uFE6B")]
    public async Task NameCannotBeTheEmailOfAnotherPerson(string at)
    {
        // Both work at login, so the same text for two accounts would leave open who logs in.
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var (id, email) = await api.CreateExtraAccountAsync(AuthUtils.GastRole);
        using var client = await api.LoginAsync(email, SeededApiFixture.Password);
        var inUse = TestAccounts.FahrerB.Email.ToUpperInvariant().Replace("@", at);
        var free = $"frei-{Guid.NewGuid():N}{at}example.invalid";

        HttpResponseMessage[] answers =
        [
            await RenameAsync(inUse), await RenameAsync(free), await InviteAsync(inUse), await InviteAsync(free)
        ];

        foreach (var answer in answers)
            await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, answer);
        // The answer must not tell whether the address has an account.
        Assert.Single((await Task.WhenAll(answers.Select(answer => answer.Content.ReadAsStringAsync()))).Distinct());
        await ApiAssert.StatusAsync(HttpStatusCode.OK, await RenameAsync(email));

        Task<HttpResponseMessage> RenameAsync(string name) => client.PutAsJsonAsync($"/api/v1/users/{id}", new { Username = name });
        Task<HttpResponseMessage> InviteAsync(string name) => dispatcher.PostAsJsonAsync("/api/v1/users", new CreateBenutzerRequest(
            name, $"neu-{Guid.NewGuid():N}@example.invalid", api.Data.RoleIds[AuthUtils.FahrerRole], api.Data.InitiativeA));
    }

    [MariaDbFact]
    public async Task AccountWithTheEmailOfAnotherPersonAsFormerNameStaysUsable()
    {
        // Such names were possible earlier.
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var (_, otherEmail) = await api.CreateExtraAccountAsync();
        var (id, _) = await api.CreateExtraAccountAsync();
        var freeEmail = $"name-{Guid.NewGuid():N}@example.invalid";
        var (secondId, _) = await api.CreateExtraAccountAsync();
        await RenameAccountAsync(id, otherEmail);
        await RenameAccountAsync(secondId, freeEmail);

        using var saved = await admin.PutAsJsonAsync($"/api/v1/users/{id}", new { Username = otherEmail, Telefonnummer = "0123 45", Aktiv = false });
        using var invited = await dispatcher.PostAsJsonAsync("/api/v1/users", new CreateBenutzerRequest(
            $"Test Neu {Guid.NewGuid():N}", freeEmail, api.Data.RoleIds[AuthUtils.FahrerRole], api.Data.InitiativeA));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, invited);
    }

    [MariaDbFact]
    public async Task NoticesOfADeletedInitiativeDoNotBecomeVisibleToOthers()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var guest = await api.ClientAsync(TestAccounts.GastB);
        var title = $"Testhinweis {Guid.NewGuid():N}";
        var initiativeId = await api.AddDeletableInitiativeAsync();
        await api.WithDbAsync(db =>
        {
            foreach (var (text, initiative) in new (string, int?)[] { ("gelöscht", initiativeId), ("B", api.Data.InitiativeB), ("alle", null) })
                db.AdminNotifications.Add(new AdminNotification
                {
                    Id = Guid.NewGuid(), Title = $"{title} {text}", Message = "Testtext", InitiativeId = initiative,
                    Audience = AdminNotificationAudience.All, IsActive = true, ValidFromUtc = DateTime.UtcNow.AddDays(-1)
                });
            return db.SaveChangesAsync();
        });

        var preview = await admin.GetFromJsonAsync<InitiativeDeletePreviewDto>($"/api/v1/admin/initiatives/{initiativeId}/delete-preview");
        using var deleted = await admin.DeleteAsync($"/api/v1/admin/initiatives/{initiativeId}");

        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, deleted);
        Assert.Equal(1, preview!.Affected.Notices);
        using var visible = JsonDocument.Parse(await guest.GetStringAsync("/api/v1/notifications/active"));
        Assert.Equal([$"{title} alle", $"{title} B"], visible.RootElement.EnumerateArray()
            .Select(item => item.GetProperty("title").GetString()!).Where(item => item.StartsWith(title)).Order());
    }

    [MariaDbFact]
    public async Task VehicleMovedToAnotherInitiativeKeepsItsMaintenanceDamagesAndBlockedPeriods()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentB);
        var vehicleId = await api.WithDbAsync(async db =>
        {
            var vehicle = new Fahrzeug
            {
                InitiativeId = api.Data.InitiativeA, Kennzeichen = "TEST-UMZUG", Bezeichnung = "Testbus Umzug",
                Kapazitaet = 8, Status = "Einsatzbereit", Aktiv = true, Betriebsaufnahme = new DateTime(2026, 1, 1)
            };
            var remaining = await db.Fahrzeuge.SingleAsync(item => item.Id == api.Data.VehicleA);
            foreach (var item in new[] { vehicle, remaining })
            {
                db.Wartungen.Add(new Wartungen { Fahrzeug = item, InitiativeId = api.Data.InitiativeA, Ort = "Testwerkstatt", LetzterTermin = new DateTime(2026, 5, 1) });
                db.Schaeden.Add(new Schaden { Fahrzeug = item, InitiativeId = api.Data.InitiativeA, Beschreibung = "Testschaden", Status = "Offen", Enstanden_Am = new DateTime(2026, 5, 1) });
                db.Sperrzeiten.Add(new Sperrzeit { Fahrzeug = item, InitiativeId = api.Data.InitiativeA, Grund = "Testwerkstatt", Von = new DateTime(2026, 5, 1), Bis = new DateTime(2026, 5, 2) });
            }

            await db.SaveChangesAsync();
            return vehicle.Id;
        });

        using var moved = await admin.PutAsJsonAsync($"/api/v1/vehicles/{vehicleId}", new UpdateFahrzeugRequest(
            "TEST-UMZUG", "Testbus Umzug", 8, 0, new DateTime(2026, 1, 1), api.Data.InitiativeB, null, "Einsatzbereit"));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, moved);
        Assert.Single((await dispatcher.GetFromJsonAsync<WartungDto[]>($"/api/v1/vehicles/{vehicleId}/maintenance"))!);
        Assert.Single((await dispatcher.GetFromJsonAsync<SchadenDto[]>($"/api/v1/vehicles/{vehicleId}/damages"))!);
        Assert.Single((await dispatcher.GetFromJsonAsync<SperrzeitDto[]>("/api/v1/blocked-periods"))!, item => item.FahrzeugId == vehicleId);
        // The records of the other vehicles stay where they are.
        Assert.Equal([api.Data.InitiativeA], await api.WithDbAsync(db => db.Wartungen
            .Where(item => item.FahrzeugId == api.Data.VehicleA).Select(item => item.InitiativeId).Distinct().ToListAsync()));
        Assert.Equal([api.Data.InitiativeA], await api.WithDbAsync(db => db.Schaeden
            .Where(item => item.FahrzeugId == api.Data.VehicleA).Select(item => item.InitiativeId).Distinct().ToListAsync()));
        Assert.Equal([api.Data.InitiativeA], await api.WithDbAsync(db => db.Sperrzeiten
            .Where(item => item.FahrzeugId == api.Data.VehicleA).Select(item => item.InitiativeId).Distinct().ToListAsync()));
    }

    [MariaDbFact]
    public async Task DeletedPassengerIsAlsoRemovedFromRidesOfTheFormerInitiative()
    {
        var dispatcherA = await api.ClientAsync(TestAccounts.DisponentA);
        var dispatcherB = await api.ClientAsync(TestAccounts.DisponentB);
        var passengerId = await api.WithDbAsync(async db =>
        {
            var passenger = new Fahrgast { InitiativeId = api.Data.InitiativeA, Vorname = "Testgast", Nachname = "Umzug", Adresse = "Testweg 2, 00000 Testort", Aktiv = true };
            db.Fahrgaeste.Add(passenger);
            await db.SaveChangesAsync();
            return passenger.Id;
        });
        using (var ride = await dispatcherA.PostAsJsonAsync("/api/v1/rides",
                   OwnRideRequest("Testfahrt vor dem Umzug", new DateTime(2030, 8, 11, 9, 0, 0), passengerId: passengerId)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, ride);
        await api.WithDbAsync(db => db.Fahrgaeste.Where(item => item.Id == passengerId)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.InitiativeId, api.Data.InitiativeB)));

        using var response = await dispatcherB.DeleteAsync($"/api/v1/passengers/{passengerId}?confirmPlannedRides=true");

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        var participant = await api.WithDbAsync(db => db.FahrtTeilnehmer.AsNoTracking()
            .Include(item => item.Teilstrecken).SingleAsync(item => item.FahrgastId == passengerId));
        Assert.Equal("Gelöschter", participant.Vorname);
        Assert.Equal("", participant.Adresse);
        Assert.Equal("", Assert.Single(participant.Teilstrecken).Abholadresse);
    }

    [MariaDbFact]
    public async Task AccountMovedToAnotherInitiativeHasToLogInAgain()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var (id, email) = await api.CreateExtraAccountAsync();
        using var formerLogin = await api.LoginAsync(email, SeededApiFixture.Password);

        using var moved = await admin.PutAsJsonAsync($"/api/v1/users/{id}/initiative", new { InitiativeId = api.Data.InitiativeB });

        await ApiAssert.StatusAsync(HttpStatusCode.OK, moved);
        // The login still names the former initiative and would open its data.
        await AssertLoginEndedAsync(formerLogin);
        using var newLogin = await api.LoginAsync(email, SeededApiFixture.Password);
        using var passengers = await newLogin.GetAsync("/api/v1/passengers");
        await ApiAssert.StatusAsync(HttpStatusCode.OK, passengers);
        Assert.All(await ReadInitiativeIdsAsync(passengers), initiativeId => Assert.Equal(api.Data.InitiativeB, initiativeId));
    }

    [MariaDbFact]
    public async Task AccessTokenIsOnlyValidForTheCurrentInitiative()
    {
        // Whatever moved the account: a token that names the former initiative must not open its data.
        var (id, email) = await api.CreateExtraAccountAsync();
        using var client = await api.LoginAsync(email, SeededApiFixture.Password);
        await MoveAccountAsync(id, api.Data.InitiativeB);

        using var response = await client.GetAsync("/api/v1/passengers");

        await ApiAssert.StatusAsync(HttpStatusCode.Unauthorized, response);
    }

    [MariaDbTheory]
    [InlineData(AuthUtils.AdminRole, true)]
    [InlineData(AuthUtils.DisponentRole, false)]
    public async Task LoginStaysOpenWhenNoAccessChanges(string role, bool ownAccount)
    {
        var (id, email) = await api.CreateExtraAccountAsync(role);
        using var client = await api.LoginAsync(email, SeededApiFixture.Password);
        var sender = ownAccount ? client : await api.ClientAsync(TestAccounts.AdminA);

        using var saved = await sender.PutAsJsonAsync($"/api/v1/users/{id}/initiative",
            new { InitiativeId = ownAccount ? api.Data.InitiativeB : api.Data.InitiativeA });

        await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);
        using var response = await client.GetAsync(SeededRides);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
    }

    [MariaDbFact]
    public async Task AdminOfADeletedInitiativeHasToLogInAgain()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var initiativeId = await api.AddDeletableInitiativeAsync();
        var (id, email) = await api.CreateExtraAccountAsync(AuthUtils.AdminRole);
        await MoveAccountAsync(id, initiativeId);
        using var formerLogin = await api.LoginAsync(email, SeededApiFixture.Password);

        using var deleted = await admin.DeleteAsync($"/api/v1/admin/initiatives/{initiativeId}");

        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, deleted);
        await AssertLoginEndedAsync(formerLogin);
        using var newLogin = await api.LoginAsync(email, SeededApiFixture.Password);
        using var profile = await newLogin.GetAsync("/api/v1/users/me");
        await ApiAssert.StatusAsync(HttpStatusCode.OK, profile);
    }

    [MariaDbTheory]
    [InlineData(1, "Dieser Initiative ist noch 1 Konto ohne Admin-Rolle zugeordnet.")]
    [InlineData(2, "Dieser Initiative sind noch 2 Konten ohne Admin-Rolle zugeordnet.")]
    public async Task InitiativeWithAccountsIsNotDeleted(int accounts, string reason)
    {
        // Somewhere else, these people would see the data of others.
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var initiativeId = await api.AddDeletableInitiativeAsync();
        var ids = new List<int>();
        foreach (var role in new[] { AuthUtils.AdminRole, AuthUtils.GastRole, AuthUtils.FahrerRole }.Take(accounts + 1))
        {
            var (id, _) = await api.CreateExtraAccountAsync(role);
            await MoveAccountAsync(id, initiativeId);
            ids.Add(id);
        }

        var preview = await admin.GetFromJsonAsync<InitiativeDeletePreviewDto>($"/api/v1/admin/initiatives/{initiativeId}/delete-preview");
        using var refused = await admin.DeleteAsync($"/api/v1/admin/initiatives/{initiativeId}");

        await ApiAssert.StatusAsync(HttpStatusCode.Conflict, refused);
        Assert.StartsWith(reason, await refused.Content.ReadFromJsonAsync<string>());
        Assert.False(preview!.CanDelete);
        Assert.StartsWith(reason, preview.Reason);
        Assert.Equal(accounts + 1, await api.WithDbAsync(db => db.Benutzer.CountAsync(user => ids.Contains(user.Id) && user.InitiativeId == initiativeId)));

        foreach (var id in ids.Skip(1))
            await MoveAccountAsync(id, api.Data.InitiativeA);
        preview = await admin.GetFromJsonAsync<InitiativeDeletePreviewDto>($"/api/v1/admin/initiatives/{initiativeId}/delete-preview");
        using var deleted = await admin.DeleteAsync($"/api/v1/admin/initiatives/{initiativeId}");

        Assert.True(preview!.CanDelete);
        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, deleted);
    }

    [MariaDbFact]
    public async Task WithoutTheDefaultInitiativeThePreviewRefusesLikeTheDeletion()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var initiativeId = await api.AddDeletableInitiativeAsync();
        var defaultId = await api.WithDbAsync(db => db.Initiativen.Where(item => item.Name == "Default").Select(item => item.Id).SingleAsync());
        await RenameInitiativeAsync(admin, defaultId, "Testverein");
        try
        {
            var preview = await admin.GetFromJsonAsync<InitiativeDeletePreviewDto>($"/api/v1/admin/initiatives/{initiativeId}/delete-preview");
            using var refused = await admin.DeleteAsync($"/api/v1/admin/initiatives/{initiativeId}");

            await ApiAssert.StatusAsync(HttpStatusCode.Conflict, refused);
            Assert.False(preview!.CanDelete);
            Assert.Equal("Es gibt keine Initiative mit dem Namen „Default“. Bitte lege sie zuerst an, denn die Admin-Konten wechseln dorthin.", preview.Reason);
            Assert.Equal(preview.Reason, await refused.Content.ReadFromJsonAsync<string>());
        }
        finally
        {
            await RenameInitiativeAsync(admin, defaultId, "Default");
        }
    }

    [MariaDbFact]
    public async Task AccountAssignedWhileItsInitiativeIsDeletedIsNotMovedAlong()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var initiativeId = await api.AddDeletableInitiativeAsync();
        var (id, _) = await api.CreateExtraAccountAsync();

        using var response = await api.WithDbAsync(async db =>
        {
            await using var assignment = await db.Database.BeginTransactionAsync();
            await db.Benutzer.Where(user => user.Id == id).ExecuteUpdateAsync(set => set.SetProperty(user => user.InitiativeId, initiativeId));
            var deletion = admin.DeleteAsync($"/api/v1/admin/initiatives/{initiativeId}");
            await Task.WhenAny(deletion, Task.Delay(500));
            await assignment.CommitAsync();
            return await deletion;
        });

        await ApiAssert.StatusAsync(HttpStatusCode.Conflict, response);
        Assert.Equal(initiativeId, await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == id).Select(user => user.InitiativeId).SingleAsync()));
    }

    [MariaDbFact]
    public async Task RidesStayWhenAnAdminOfAnotherInitiativeDeletesTheirCreator()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentB);
        var (id, email) = await api.CreateExtraAccountAsync();
        await MoveAccountAsync(id, api.Data.InitiativeB);
        using var creator = await api.LoginAsync(email, SeededApiFixture.Password);
        using var created = await creator.PostAsJsonAsync("/api/v1/rides", TestData.RideRequest(
            "Testfahrt eines gelöschten Kontos", new DateTime(2030, 8, 11, 9, 0, 0), "Offen",
            api.Data.DriverIds[TestAccounts.FahrerB.Key], api.Data.VehicleB));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, created);
        var rideId = (await created.Content.ReadFromJsonAsync<FahrtenDto>())!.Id;

        using var deleted = await admin.DeleteAsync($"/api/v1/users/{id}");

        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, deleted);
        using var ride = await dispatcher.GetAsync($"/api/v1/rides/{rideId}");
        await ApiAssert.StatusAsync(HttpStatusCode.OK, ride);
    }

    [MariaDbFact]
    [Trait("Anforderung", "F17")]
    public async Task AMailToOneInitiativeReachesNobodyElse()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var subject = $"Testmail {Guid.NewGuid():N}";

        using var sent = await admin.PostAsJsonAsync("/api/v1/admin/broadcast-emails",
            new SendBroadcastNotificationRequest(subject, "Testtext", "GeneralInfo", [api.Data.InitiativeA], Everybody: true));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, sent);
        var recipients = await api.WithDbAsync(db => db.EmailOutbox
            .Where(mail => mail.Subject == subject).Select(mail => mail.Recipient).ToListAsync());
        Assert.Contains(TestAccounts.GastA.Email, recipients);
        Assert.DoesNotContain(TestAccounts.GastB.Email, recipients);
    }

    private Task<int> MoveAccountAsync(int id, int initiativeId) => api.WithDbAsync(db => db.Benutzer
        .Where(user => user.Id == id)
        .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.InitiativeId, initiativeId)));

    private static async Task RenameInitiativeAsync(HttpClient admin, int id, string name)
    {
        using var renamed = await admin.PutAsJsonAsync($"/api/v1/admin/initiatives/{id}", new UpdateInitiativeDetailsRequest(name, null));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, renamed);
    }

    private Task<int> RenameAccountAsync(int id, string name) => api.WithDbAsync(db => db.Benutzer
        .Where(user => user.Id == id)
        .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.Nutzername, name)));

    private CreateFahrtRequest OwnRideRequest(
        string title, DateTime start, int? initiativeId = null, string status = "Offen", int? passengerId = null)
        => TestData.RideRequest(title, start, status,
            api.Data.DriverIds[TestAccounts.FahrerA.Key], api.Data.VehicleA, initiativeId, passengerId);

    // A foreign reference is refused as invalid, not allowed or not found, not by a conflict or a crash.
    private static void AssertRejected(HttpResponseMessage response)
        => Assert.True(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden or HttpStatusCode.NotFound,
            $"Erwartet: 400, 403 oder 404, erhalten: {(int)response.StatusCode}");

    // Neither the access token nor the cookie may go on.
    private static async Task AssertLoginEndedAsync(HttpClient client)
    {
        using var request = await client.GetAsync("/api/v1/users/me");
        await ApiAssert.StatusAsync(HttpStatusCode.Unauthorized, request);
        using var renewal = await client.PostAsync("/api/v1/auth/refresh", null);
        await ApiAssert.StatusAsync(HttpStatusCode.Unauthorized, renewal);
    }

    // Reads the initiative of every item, whatever shape the list has.
    private async Task<int[]> ReadInitiativeIdsAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var items = document.RootElement.ValueKind == JsonValueKind.Array
            ? document.RootElement
            : document.RootElement.GetProperty("items");
        var initiativeIds = new List<int>();
        var userIds = new List<int>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.TryGetProperty("initiativeId", out var initiativeId))
                initiativeIds.Add(initiativeId.GetInt32());
            else if (item.TryGetProperty("initiative", out var initiative))
                initiativeIds.Add(initiative.GetProperty("id").GetInt32());
            else
                userIds.Add(item.GetProperty("benutzerId").GetInt32());
        }

        if (userIds.Count > 0)
            initiativeIds.AddRange(await api.WithDbAsync(db => db.Benutzer
                .Where(user => userIds.Contains(user.Id))
                .Select(user => user.InitiativeId)
                .ToListAsync()));

        return [.. initiativeIds];
    }
}
