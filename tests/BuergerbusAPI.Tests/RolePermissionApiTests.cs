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

[Trait("Bereich", "Rollen")]
[Trait("Anforderung", "F14")]
public sealed class RolePermissionApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string InternalRemark = "Interne Testbemerkung";
    private static int lastDay;

    // A second role adds rights; it never takes any away.
    [MariaDbTheory]
    [InlineData(AuthUtils.AdminRole, AuthUtils.FahrerRole)]
    [InlineData(AuthUtils.AdminRole, AuthUtils.GastRole)]
    [InlineData(AuthUtils.DisponentRole, AuthUtils.FahrerRole)]
    [InlineData(AuthUtils.DisponentRole, AuthUtils.GastRole)]
    public async Task PlannerWithSecondRoleStillWorksWithEveryRide(string role, string secondRole)
    {
        var (_, planner) = await LoginWithRolesAsync(role, secondRole);
        var draft = await CreateRideAsync("Gespeichert");
        var published = await CreateRideAsync("Offen", api.Data.DriverIds[TestAccounts.FahrerA.Key]);
        var path = $"/api/v1/rides/{draft.Id}";

        var rides = await planner.GetFromJsonAsync<FahrtenDto[]>(CalendarPaths.Rides(draft.Datum));
        var listed = Assert.Single(rides!, ride => ride.Id == draft.Id);
        Assert.Equal(InternalRemark, listed.Bemerkung);
        Assert.Single(listed.Teilnehmer);

        using var detail = await planner.GetAsync(path);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, detail);

        var request = RideRequest("Gespeichert");
        using var change = await planner.PutAsJsonAsync(path, new UpdateFahrtRequest(request.Fahrt, request.Teilnehmer));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, change);

        using var check = await CheckOffAsync(planner, published);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, check);
        Assert.Equal("Abgeschlossen", (await StatusAndDriverAsync(published.Id)).Status);

        using var deletion = await planner.DeleteAsync(path);
        Assert.True(deletion.IsSuccessStatusCode, deletion.StatusCode.ToString());
    }

    [MariaDbFact]
    public async Task DriverWithGuestRoleStillWorksWithOwnRides()
    {
        var (id, driver) = await LoginWithRolesAsync(AuthUtils.FahrerRole, AuthUtils.GastRole);
        var ride = await CreateRideAsync("Offen", await DriverIdAsync(id));

        var rides = await driver.GetFromJsonAsync<FahrtenDto[]>(CalendarPaths.Rides(ride.Datum));
        var listed = Assert.Single(rides!, item => item.Id == ride.Id);
        Assert.Equal(InternalRemark, listed.Bemerkung);
        Assert.Single(listed.Teilnehmer);

        var vehicles = await driver.GetFromJsonAsync<FahrzeugDto[]>("/api/v1/vehicles");
        Assert.Equal(8, Assert.Single(vehicles!, item => item.Id == api.Data.VehicleA).Kapazitaet);

        using var detail = await driver.GetAsync($"/api/v1/rides/{ride.Id}");
        await ApiAssert.StatusAsync(HttpStatusCode.OK, detail);

        using var check = await CheckOffAsync(driver, ride);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, check);
    }

    [MariaDbTheory]
    [InlineData(true, "Zugewiesen")]
    [InlineData(false, "Offen")]
    public async Task UndoingTheLastCheckOpensTheRideAgain(bool hasDriver, string expectedStatus)
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var ride = await CreateRideAsync("Offen", hasDriver ? api.Data.DriverIds[TestAccounts.FahrerA.Key] : null);
        using (await CheckOffAsync(dispatcher, ride))
            Assert.Equal("Abgeschlossen", (await StatusAndDriverAsync(ride.Id)).Status);

        using (await CheckOffAsync(dispatcher, ride, isCheckedOff: false))
            Assert.Equal(expectedStatus, (await StatusAndDriverAsync(ride.Id)).Status);
    }

    [MariaDbTheory]
    [InlineData("fahrer.a")]
    [InlineData("gast.a")]
    public async Task PassengersOfOtherPeoplesRidesCannotBeCheckedOff(string accountKey)
    {
        var client = await api.ClientAsync(TestAccounts.ByKey(accountKey));
        var ride = await CreateRideAsync("Offen", api.Data.DriverIds[TestAccounts.DisponentFahrerA.Key]);

        using var check = await CheckOffAsync(client, ride);

        await ApiAssert.StatusAsync(HttpStatusCode.Forbidden, check);
        Assert.Equal("Zugewiesen", (await StatusAndDriverAsync(ride.Id)).Status);
    }

    [MariaDbFact]
    public async Task AccountWithoutRoleSeesNoMoreThanAGuest()
    {
        var (id, email) = await api.CreateExtraAccountAsync();
        await api.WithDbAsync(db => db.BenutzerRollen.Where(item => item.BenutzerId == id).ExecuteDeleteAsync());
        var client = await api.LoginAsync(email, SeededApiFixture.Password);

        await AssertForbiddenAsync(client.GetAsync(CalendarPaths.Rides(TestData.FirstDay)));
        await AssertForbiddenAsync(client.GetAsync($"/api/v1/rides/{api.Data.RideA1}"));
        await AssertForbiddenAsync(client.GetAsync("/api/v1/drivers"));
        Assert.All((await client.GetFromJsonAsync<JsonElement[]>("/api/v1/vehicles"))!, AssertOnlyWhatGuestsSee);
        await AssertForbiddenAsync(client.GetAsync($"/api/v1/vehicles/{api.Data.VehicleA}/maintenance"));
        await AssertForbiddenAsync(client.GetAsync($"/api/v1/vehicles/{api.Data.VehicleA}/damages"));
    }

    [MariaDbFact]
    public async Task DriversNeitherSeeNorCheckOffTheirOwnDraft()
    {
        var (id, driver) = await LoginWithRolesAsync(AuthUtils.FahrerRole);
        var driverId = await DriverIdAsync(id);
        var draft = await CreateRideAsync("Gespeichert", driverId);

        Assert.DoesNotContain((await driver.GetFromJsonAsync<FahrtenDto[]>(CalendarPaths.Rides(draft.Datum)))!, ride => ride.Id == draft.Id);
        await AssertForbiddenAsync(driver.GetAsync($"/api/v1/rides/{draft.Id}"));
        await AssertForbiddenAsync(CheckOffAsync(driver, draft));

        Assert.Equal(("Gespeichert", driverId), await StatusAndDriverAsync(draft.Id));
    }

    // Checking off changes the status, so it would publish a draft without the checks of a real ride.
    [MariaDbTheory]
    [InlineData("admin.a")]
    [InlineData("disponent.a")]
    [InlineData("disponent-fahrer.a")]
    public async Task PassengersOfADraftCannotBeCheckedOff(string accountKey)
    {
        var planner = await api.ClientAsync(TestAccounts.ByKey(accountKey));
        var draft = await CreateRideAsync("Gespeichert");

        foreach (var isCheckedOff in new[] { true, false })
        {
            using var check = await CheckOffAsync(planner, draft, isCheckedOff);
            await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, check);
        }

        Assert.Equal(("Gespeichert", null), await StatusAndDriverAsync(draft.Id));
    }

    // The same reason. The driver of a draft is set when the ride is edited.
    [MariaDbFact]
    public async Task ADraftIsNotPublishedByAssigningADriver()
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var draft = await CreateRideAsync("Gespeichert");

        using var assignment = await dispatcher.PatchAsync(
            $"/api/v1/rides/{draft.Id}/driver/{api.Data.DriverIds[TestAccounts.FahrerA.Key]}", null);

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, assignment);
        Assert.Equal(("Gespeichert", null), await StatusAndDriverAsync(draft.Id));
    }

    [MariaDbTheory]
    [Trait("Anforderung", "F18")]
    [InlineData(AuthUtils.FahrerRole)]
    [InlineData(AuthUtils.FahrerRole, AuthUtils.DisponentRole)]
    public async Task DriversCannotTakeOverOrLeaveDrafts(params string[] roles)
    {
        var (id, driver) = await LoginWithRolesAsync(roles);
        var driverId = await DriverIdAsync(id);
        var free = await CreateRideAsync("Gespeichert");
        var own = await CreateRideAsync("Gespeichert", driverId);

        await AssertForbiddenAsync(driver.PostAsync($"/api/v1/rides/{free.Id}/self-registration", null));
        await AssertForbiddenAsync(driver.DeleteAsync($"/api/v1/rides/{own.Id}/self-registration"));

        // Either action would have published the draft without the checks of a real ride.
        Assert.Equal(("Gespeichert", null), await StatusAndDriverAsync(free.Id));
        Assert.Equal(("Gespeichert", driverId), await StatusAndDriverAsync(own.Id));
    }

    [MariaDbTheory]
    [Trait("Anforderung", "F18")]
    [InlineData(AuthUtils.FahrerRole)]
    [InlineData(AuthUtils.FahrerRole, AuthUtils.DisponentRole)]
    [InlineData(AuthUtils.FahrerRole, AuthUtils.GastRole)]
    public async Task DriversTakeOverAndLeavePublishedRides(params string[] roles)
    {
        var (id, driver) = await LoginWithRolesAsync(roles);
        var ride = await CreateRideAsync("Offen");
        var path = $"/api/v1/rides/{ride.Id}/self-registration";

        using var registration = await driver.PostAsync(path, null);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, registration);
        Assert.Equal(("Zugewiesen", await DriverIdAsync(id)), await StatusAndDriverAsync(ride.Id));

        using var cancellation = await driver.DeleteAsync(path);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, cancellation);
        Assert.Equal(("Offen", null), await StatusAndDriverAsync(ride.Id));
    }

    [MariaDbTheory]
    [Trait("Anforderung", "F18")]
    [InlineData("rental", "Vermietung")]
    [InlineData("standard", "Abgeschlossen")]
    public async Task DriversCannotTakeOverOrLeaveRentalsAndFinishedRides(string type, string status)
    {
        var (id, driver) = await LoginWithRolesAsync(AuthUtils.FahrerRole);
        var driverId = await DriverIdAsync(id);
        var free = await CreateRideAsync("Offen");
        var own = await CreateRideAsync("Offen", driverId);
        await api.WithDbAsync(db => db.Fahrten.Where(ride => ride.Id == free.Id || ride.Id == own.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(ride => ride.Fahrttyp, type).SetProperty(ride => ride.Status, status)));

        using var registration = await driver.PostAsync($"/api/v1/rides/{free.Id}/self-registration", null);
        using var cancellation = await driver.DeleteAsync($"/api/v1/rides/{own.Id}/self-registration");

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, registration);
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, cancellation);
        Assert.Equal((status, null), await StatusAndDriverAsync(free.Id));
        Assert.Equal((status, driverId), await StatusAndDriverAsync(own.Id));
    }

    // Admins work across all initiatives, but they drive only for their own.
    [MariaDbFact]
    [Trait("Anforderung", "F18")]
    public async Task AdminsTakeNoRideOfAnotherInitiative()
    {
        var (_, admin) = await LoginWithRolesAsync(AuthUtils.AdminRole, AuthUtils.FahrerRole);
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentB);
        using var created = await dispatcher.PostAsJsonAsync("/api/v1/rides", RideRequest("Offen", vehicleId: api.Data.VehicleB));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, created);
        var ride = (await created.Content.ReadFromJsonAsync<FahrtenDto>())!;

        await AssertForbiddenAsync(admin.PostAsync($"/api/v1/rides/{ride.Id}/self-registration", null));

        Assert.Equal(("Offen", null), await StatusAndDriverAsync(ride.Id));
    }

    [MariaDbFact]
    public async Task AdminsWithDispatcherRoleStillWorkInEveryInitiative()
    {
        var (_, admin) = await LoginWithRolesAsync(AuthUtils.AdminRole, AuthUtils.DisponentRole);
        var (id, _, _) = await api.InviteAsync(TestAccounts.InitiativeB);

        using var saved = await SaveRolesAsync(admin, id, AuthUtils.GastRole);
        var initiatives = await admin.GetFromJsonAsync<InitiativeDto[]>("/api/v1/initiatives/options");

        await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);
        Assert.Contains(initiatives!, initiative => initiative.Id == api.Data.InitiativeB);
    }

    [MariaDbFact]
    [Trait("Anforderung", "F18")]
    public async Task DriversCannotTakeARideFromAColleague()
    {
        var (_, driver) = await LoginWithRolesAsync(AuthUtils.FahrerRole);
        var colleague = api.Data.DriverIds[TestAccounts.FahrerA.Key];
        var ride = await CreateRideAsync("Offen", colleague);
        var path = $"/api/v1/rides/{ride.Id}/self-registration";

        using var registration = await driver.PostAsync(path, null);
        await ApiAssert.StatusAsync(HttpStatusCode.Conflict, registration);
        await AssertForbiddenAsync(driver.DeleteAsync(path));

        Assert.Equal(("Zugewiesen", colleague), await StatusAndDriverAsync(ride.Id));
    }

    [MariaDbFact]
    [Trait("Anforderung", "F18")]
    public async Task DriversWithADisabledProfileTakeNoRidesAndAreNotListed()
    {
        var (id, driver) = await LoginWithRolesAsync(AuthUtils.FahrerRole);
        await DisableDriverAsync(id);
        var ride = await CreateRideAsync("Offen");
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);

        await AssertForbiddenAsync(driver.PostAsync($"/api/v1/rides/{ride.Id}/self-registration", null));

        Assert.Equal(("Offen", null), await StatusAndDriverAsync(ride.Id));
        Assert.DoesNotContain((await dispatcher.GetFromJsonAsync<FahrerListItemDto[]>("/api/v1/drivers"))!, item => item.BenutzerId == id);
    }

    // EndpointRulesApiTests always sends the initiative as a filter. The pages also load these lists without one.
    [MariaDbTheory]
    [InlineData("fahrer.a", "/api/v1/passengers")]
    [InlineData("gast.a", "/api/v1/passengers")]
    [InlineData("fahrer.a", "/api/v1/users?page=1&pageSize=25")]
    [InlineData("gast.a", "/api/v1/users?page=1&pageSize=25")]
    [InlineData("gast.a", "/api/v1/drivers")]
    public async Task ListsAreAlsoClosedWithoutAFilter(string accountKey, string path)
        => await AssertForbiddenAsync((await api.ClientAsync(TestAccounts.ByKey(accountKey))).GetAsync(path));

    [MariaDbTheory]
    [InlineData(AuthUtils.FahrerRole)]
    [InlineData(AuthUtils.FahrerRole, AuthUtils.GastRole)]
    public async Task DriverListShowsDriversOnlyTheirOwnEntry(params string[] roles)
    {
        var (id, driver) = await LoginWithRolesAsync(roles);

        var drivers = await driver.GetFromJsonAsync<FahrerListItemDto[]>("/api/v1/drivers");

        Assert.Equal(id, Assert.Single(drivers!).BenutzerId);
    }

    [MariaDbTheory]
    [InlineData("admin.a")]
    [InlineData("disponent.a")]
    [InlineData("disponent-fahrer.a")]
    [InlineData("disponent-gast.a")]
    public async Task PlannersSeeTheWholeDriverList(string accountKey)
    {
        var (id, _) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.Telefonnummer, "0000 4711")));
        await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Bemerkung, InternalRemark)));
        var planner = await api.ClientAsync(TestAccounts.ByKey(accountKey));

        var drivers = await planner.GetFromJsonAsync<FahrerListItemDto[]>("/api/v1/drivers");

        var entry = Assert.Single(drivers!, item => item.BenutzerId == id);
        Assert.Equal("0000 4711", entry.Telefonnummer);
        Assert.Equal(InternalRemark, entry.Bemerkung);
        Assert.Contains(drivers!, item => item.FahrerId == api.Data.DriverIds[TestAccounts.FahrerA.Key]);
    }

    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GuestsSeeOnlyTheBasicsOfVehicles(bool isActive)
    {
        var vehicleId = await CreateVehicleAsync();
        await api.WithDbAsync(db => db.Fahrzeuge.Where(item => item.Id == vehicleId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Aktiv, isActive)));
        var guest = await api.ClientAsync(TestAccounts.GastA);

        var vehicles = await guest.GetFromJsonAsync<JsonElement[]>("/api/v1/vehicles");

        var vehicle = Assert.Single(vehicles!, item => item.GetProperty("id").GetInt32() == vehicleId);
        Assert.Equal("Testbus Rechte", vehicle.GetProperty("bezeichnung").GetString());
        Assert.StartsWith("T-", vehicle.GetProperty("kennzeichen").GetString());
        Assert.Equal(isActive, vehicle.GetProperty("aktiv").GetBoolean());
        Assert.All(vehicles!, AssertOnlyWhatGuestsSee);
    }

    [MariaDbTheory]
    [InlineData("fahrer.a", null)]
    [InlineData("disponent.a", InternalRemark)]
    [InlineData("disponent-fahrer.a", InternalRemark)]
    [InlineData("disponent-gast.a", InternalRemark)]
    public async Task OnlyPlannersSeeTheInternalRemarkOfAVehicle(string accountKey, string? expected)
    {
        var vehicleId = await CreateVehicleAsync();
        var client = await api.ClientAsync(TestAccounts.ByKey(accountKey));

        var vehicles = await client.GetFromJsonAsync<FahrzeugDto[]>("/api/v1/vehicles");

        var vehicle = Assert.Single(vehicles!, item => item.Id == vehicleId);
        Assert.Equal(expected, vehicle.Bemerkung);
        Assert.Equal(1, vehicle.OffeneSchaeden);
    }

    [MariaDbTheory]
    [InlineData("fahrer.a", HttpStatusCode.Forbidden)]
    [InlineData("gast.a", HttpStatusCode.Forbidden)]
    [InlineData("admin.a", HttpStatusCode.OK)]
    [InlineData("disponent.a", HttpStatusCode.OK)]
    [InlineData("disponent-fahrer.a", HttpStatusCode.OK)]
    [InlineData("disponent-gast.a", HttpStatusCode.OK)]
    public async Task OnlyPlannersSeeMaintenanceAndDamages(string accountKey, HttpStatusCode expected)
    {
        var vehicleId = await CreateVehicleAsync();
        var client = await api.ClientAsync(TestAccounts.ByKey(accountKey));

        foreach (var part in new[] { "maintenance", "damages" })
        {
            using var response = await client.GetAsync($"/api/v1/vehicles/{vehicleId}/{part}");

            await ApiAssert.StatusAsync(expected, response);
            if (expected == HttpStatusCode.OK)
                Assert.Single((await response.Content.ReadFromJsonAsync<JsonElement[]>())!);
        }
    }

    [MariaDbFact]
    public async Task RideStaysInItsInitiativeWhenAnAdminSendsNone()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var dispatcherB = await api.ClientAsync(TestAccounts.DisponentB);
        using var created = await dispatcherB.PostAsJsonAsync("/api/v1/rides", RideRequest("Gespeichert"));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, created);
        var ride = await created.Content.ReadFromJsonAsync<FahrtenDto>();
        var request = RideRequest("Gespeichert");
        request = request with { Fahrt = request.Fahrt with { FahrzeugId = api.Data.VehicleB } };
        Assert.Null(request.Fahrt.InitiativeId);

        using var change = await admin.PutAsJsonAsync($"/api/v1/rides/{ride!.Id}", new UpdateFahrtRequest(request.Fahrt, request.Teilnehmer));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, change);
        Assert.Equal(api.Data.InitiativeB, await api.WithDbAsync(db => db.Fahrten
            .Where(item => item.Id == ride.Id).Select(item => item.InitiativeId).SingleAsync()));
    }

    [MariaDbFact]
    public async Task AdminsCannotMoveARideToAnotherInitiative()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var request = RideRequest("Gespeichert");

        await AssertForbiddenAsync(admin.PutAsJsonAsync($"/api/v1/rides/{api.Data.RideB2Draft}", new UpdateFahrtRequest(
            request.Fahrt with { InitiativeId = api.Data.InitiativeA }, request.Teilnehmer)));
    }

    [MariaDbFact]
    public async Task DriversCannotReactivateTheirDriverProfile()
    {
        var (id, driver) = await LoginWithRolesAsync(AuthUtils.FahrerRole);
        await DisableDriverAsync(id);

        using var response = await SaveProfileAsync(driver, id, active: true);

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        Assert.False(await IsDriverActiveAsync(id));
    }

    [MariaDbFact]
    public async Task DriverProfileFollowsTheAccountStatusSetByAnAdmin()
    {
        var (id, _) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        using (await SaveProfileAsync(admin, id, active: false))
            Assert.False(await IsDriverActiveAsync(id));
        Assert.Contains("Kontostatus", (await api.WithDbAsync(db => db.AuditLogs
            .SingleAsync(item => item.Action == "Updated" && item.EntityId == id.ToString()))).MetadataJson);

        using (await SaveProfileAsync(admin, id, active: true))
            Assert.True(await IsDriverActiveAsync(id));
    }

    // The profile page always sends the status of the account, also if only the phone number changes.
    [MariaDbFact]
    public async Task SavingAProfileDoesNotReactivateTheDriverProfile()
    {
        var (id, _) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        using var response = await SaveProfileAsync(admin, id, active: true, new UpdateFahrerProfileRequest(null, false));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        Assert.False(await IsDriverActiveAsync(id));
    }

    [MariaDbTheory]
    [InlineData(false, true)]
    [InlineData(null, true)]
    [InlineData(null, false)]
    public async Task BlockedAccountsHaveNoActiveDriverProfile(bool? sentStatus, bool hasDriverProfile)
    {
        var (id, _) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        using (await SaveProfileAsync(admin, id, active: false)) { }
        if (!hasDriverProfile)
            await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == id).ExecuteDeleteAsync());

        using var response = await SaveProfileAsync(admin, id, sentStatus, new UpdateFahrerProfileRequest(null, true));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        Assert.False(await IsDriverActiveAsync(id));
    }

    [MariaDbFact]
    public async Task DriverProfileFollowsTheDriverRole()
    {
        var (id, _) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        using (await SaveRolesAsync(admin, id, AuthUtils.GastRole))
            Assert.False(await IsDriverActiveAsync(id));

        // Unblocking the account does not bring back what came with the role.
        using (await SaveProfileAsync(admin, id, active: false)) { }
        using (await SaveProfileAsync(admin, id, active: true))
            Assert.False(await IsDriverActiveAsync(id));

        using (await SaveRolesAsync(admin, id, AuthUtils.FahrerRole))
            Assert.True(await IsDriverActiveAsync(id));

        // The same roles once more are no new assignment.
        await DisableDriverAsync(id);
        using (await SaveRolesAsync(admin, id, AuthUtils.FahrerRole))
            Assert.False(await IsDriverActiveAsync(id));
    }

    [MariaDbTheory]
    [InlineData(AuthUtils.GastRole, true)]
    [InlineData(AuthUtils.GastRole, false)]
    [InlineData(AuthUtils.FahrerRole, true)]
    public async Task TheDriverRoleGivesABlockedAccountNoActiveProfile(string role, bool isBlocked)
    {
        var (id, _) = await api.CreateExtraAccountAsync(role);
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        if (isBlocked)
            using (await SaveProfileAsync(admin, id, active: false)) { }
        using (await SaveRolesAsync(admin, id, AuthUtils.GastRole)) { }

        using var response = await SaveRolesAsync(admin, id, AuthUtils.FahrerRole);

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        Assert.Equal(!isBlocked, await IsDriverActiveAsync(id));
    }

    [MariaDbFact]
    public async Task NobodyBlocksTheOwnAccount()
    {
        var (id, admin) = await LoginWithRolesAsync(AuthUtils.AdminRole);

        using var response = await SaveProfileAsync(admin, id, active: false);

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
        Assert.True(await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == id).Select(user => user.Aktiv).SingleAsync()));
    }

    [MariaDbFact]
    public async Task AdminsCannotDeleteTheirOwnAccount()
    {
        var (id, admin) = await LoginWithRolesAsync(AuthUtils.AdminRole);

        using var response = await admin.DeleteAsync($"/api/v1/users/{id}");

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
        Assert.True(await api.WithDbAsync(db => db.Benutzer.AnyAsync(user => user.Id == id)));
    }

    [MariaDbTheory]
    [InlineData(AuthUtils.GastRole, AuthUtils.AdminRole)]
    [InlineData(AuthUtils.AdminRole, AuthUtils.GastRole)]
    public async Task DispatchersNeitherGiveNorTakeTheAdminRole(string currentRole, string newRole)
    {
        var (id, _) = await api.CreateExtraAccountAsync(currentRole);

        await AssertForbiddenAsync(SaveRolesAsync(await api.ClientAsync(TestAccounts.DisponentA), id, newRole));

        Assert.Equal([currentRole], await RolesAsync(id));
    }

    [MariaDbTheory]
    [InlineData(AuthUtils.GastRole, AuthUtils.DisponentRole)]
    [InlineData(AuthUtils.DisponentRole)]
    public async Task NewRolesAreStoredWithTheHighestAsActiveRole(params string[] newRoles)
    {
        var (id, _) = await api.CreateExtraAccountAsync(AuthUtils.GastRole);
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);

        using var response = await SaveRolesAsync(dispatcher, id, newRoles);

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        Assert.Equal(AuthUtils.DisponentRole, (await response.Content.ReadFromJsonAsync<UserRolesDto>())!.ActiveRole);
        Assert.Equal(AuthUtils.DisponentRole, await api.WithDbAsync(db => db.Benutzer
            .Where(user => user.Id == id).Select(user => user.AktiveRolle).SingleAsync()));
    }

    [MariaDbFact]
    public async Task ARemovedRoleEndsTheLoginAndIsLogged()
    {
        var (id, former) = await LoginWithRolesAsync(AuthUtils.DisponentRole);
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);

        using (var change = await SaveRolesAsync(dispatcher, id, AuthUtils.GastRole))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, change);

        using var passengers = await former.GetAsync("/api/v1/passengers");
        await ApiAssert.StatusAsync(HttpStatusCode.Unauthorized, passengers);

        var entry = await api.WithDbAsync(db => db.AuditLogs
            .SingleAsync(item => item.Action == "RolesChanged" && item.EntityId == id.ToString()));
        Assert.Equal(await api.WithDbAsync(db => db.Benutzer
            .Where(user => user.Email == TestAccounts.DisponentA.Email).Select(user => user.Id).SingleAsync()), entry.UserId);
        var metadata = JsonSerializer.Deserialize<JsonElement>(entry.MetadataJson!);
        Assert.Equal("disponent", Assert.Single(metadata.GetProperty("previousRoles").EnumerateArray()).GetString());
        Assert.Equal("gast", Assert.Single(metadata.GetProperty("roles").EnumerateArray()).GetString());
    }

    // Every change of roles has to appear in the log, so without the entry there is no change.
    [MariaDbFact]
    public async Task RolesAreNotChangedWithoutLogEntry()
    {
        var (id, _) = await api.CreateExtraAccountAsync(AuthUtils.GastRole);
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);

        using var response = await api.WithoutLogEntryAsync("RolesChanged", () => SaveRolesAsync(dispatcher, id, AuthUtils.DisponentRole));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal([AuthUtils.GastRole], await RolesAsync(id));
        Assert.Equal(1, await api.WithDbAsync(db => db.Benutzer
            .Where(user => user.Id == id).Select(user => user.AuthVersion).SingleAsync()));
    }

    [MariaDbFact]
    public async Task AccountsAreNotCreatedWithoutLogEntry()
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var email = $"ohne-protokoll-{suffix}@example.invalid";

        using var response = await api.WithoutLogEntryAsync("Created", () => dispatcher.PostAsJsonAsync("/api/v1/users",
            new CreateBenutzerRequest($"Test Ohne Protokoll {suffix}", email, api.Data.RoleIds[AuthUtils.FahrerRole], api.Data.InitiativeA)));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.False(await api.WithDbAsync(db => db.Benutzer.AnyAsync(user => user.Email == email)));
        Assert.False(await api.WithDbAsync(db => db.EmailOutbox.AnyAsync(mail => mail.Recipient == email)));
    }

    private async Task<(int Id, HttpClient Client)> LoginWithRolesAsync(params string[] roles)
    {
        var (id, email) = await api.CreateExtraAccountAsync(roles);
        return (id, await api.LoginAsync(email, SeededApiFixture.Password));
    }

    private static void AssertOnlyWhatGuestsSee(JsonElement vehicle)
        => Assert.Equal(["aktiv", "bezeichnung", "id", "kennzeichen"], vehicle.EnumerateObject().Select(property => property.Name).Order());

    private static async Task AssertForbiddenAsync(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        await ApiAssert.StatusAsync(HttpStatusCode.Forbidden, response);
    }

    // Every ride gets its own day, so drivers and vehicles never overlap.
    private static CreateFahrtRequest RideRequest(string status, int? driverId = null, int? vehicleId = null)
        => TestData.RideRequest("Testfahrt Rechte", new DateTime(2031, 1, 1, 9, 0, 0).AddDays(Interlocked.Increment(ref lastDay)),
            status, driverId, vehicleId, remark: InternalRemark);

    private async Task<FahrtenDto> CreateRideAsync(string status, int? driverId = null)
    {
        var dispatcher = await api.ClientAsync(TestAccounts.DisponentA);
        using var response = await dispatcher.PostAsJsonAsync("/api/v1/rides", RideRequest(status, driverId, api.Data.VehicleA));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return (await response.Content.ReadFromJsonAsync<FahrtenDto>())!;
    }

    private static Task<HttpResponseMessage> CheckOffAsync(HttpClient client, FahrtenDto ride, bool isCheckedOff = true)
        => client.PatchAsJsonAsync($"/api/v1/participants/{ride.Teilnehmer.Single().Id}/completion", new FahrtTeilnehmerCheckDto(isCheckedOff));

    private Task<int> DriverIdAsync(int userId)
        => api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == userId).Select(item => item.Id).SingleAsync());

    private Task<int> DisableDriverAsync(int userId)
        => api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == userId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Aktiv, false)));

    private Task<List<string>> RolesAsync(int userId)
        => api.WithDbAsync(db => db.BenutzerRollen
            .Where(item => item.BenutzerId == userId).Select(item => item.Rolle!.Rollenname).ToListAsync());

    private Task<bool> IsDriverActiveAsync(int userId)
        => api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == userId).Select(item => item.Aktiv).SingleAsync());

    private async Task<(string Status, int? DriverId)> StatusAndDriverAsync(int rideId)
    {
        var ride = await api.WithDbAsync(db => db.Fahrten.AsNoTracking().SingleAsync(item => item.Id == rideId));
        return (ride.Status, ride.FahrerId);
    }

    private Task<int> CreateVehicleAsync()
        => api.WithDbAsync(async db =>
        {
            var vehicle = new Fahrzeug
            {
                InitiativeId = api.Data.InitiativeA,
                Kennzeichen = $"T-{Guid.NewGuid().ToString("N")[..8]}",
                Bezeichnung = "Testbus Rechte",
                Kapazitaet = 8,
                Status = "Einsatzbereit",
                Aktiv = true,
                Betriebsaufnahme = new DateTime(2026, 1, 1),
                Bemerkung = InternalRemark
            };
            db.Wartungen.Add(new Wartungen { Fahrzeug = vehicle, InitiativeId = api.Data.InitiativeA, Ort = "Testwerkstatt", LetzterTermin = new DateTime(2026, 5, 1) });
            db.Schaeden.Add(new Schaden { Fahrzeug = vehicle, InitiativeId = api.Data.InitiativeA, Beschreibung = "Testschaden", Status = "Offen", Enstanden_Am = new DateTime(2026, 5, 1) });
            await db.SaveChangesAsync();
            return vehicle.Id;
        });

    private async Task<HttpResponseMessage> SaveProfileAsync(
        HttpClient client, int id, bool? active, UpdateFahrerProfileRequest? driver = null)
    {
        var name = await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == id).Select(user => user.Nutzername).SingleAsync());
        return await client.PutAsJsonAsync($"/api/v1/users/{id}",
            new UpdateUserProfileRequest(null, null, name, null, null, null, null, null, null, null, null, active, driver));
    }

    private static Task<HttpResponseMessage> SaveRolesAsync(HttpClient client, int id, params string[] roles)
        => client.PutAsJsonAsync($"/api/v1/users/{id}/roles", new UpdateRolesRequest([.. roles], null));
}
