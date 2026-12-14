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

// Saving a ride changes what was changed, and nothing else.
[Trait("Bereich", "Fahrten")]
[Trait("Anforderung", "F07")]
public sealed class RidePassengerApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private static int lastDay;

    [MariaDbFact]
    public async Task EverythingUntouchedStaysAsItWas()
    {
        var regular = await AddRegularPassengerAsync();
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert") with { FahrgastId = regular });
        await CheckOffAsync(ride.Teilnehmer[0].Id);
        // New master data must not change rides that are already planned.
        await api.WithDbAsync(db => db.Fahrgaeste.Where(item => item.Id == regular).ExecuteUpdateAsync(setters => setters
            .SetProperty(item => item.Nachname, "Umbenannt").SetProperty(item => item.Adresse, "Neue Straße 9").SetProperty(item => item.Telefonnummer, "+49 000 999")));
        var before = await ReadRideAsync(ride.Id);
        var end = before.Endzeit!.Value.AddMinutes(5);

        var saved = await SaveAsync(Edit(before) with { Fahrt = Edit(before).Fahrt with { Bemerkung = "Neue Bemerkung", Endzeit = end } }, ride.Id);

        AssertSame(before with { Bemerkung = "Neue Bemerkung", Endzeit = end }, saved);
        AssertSame(saved, await ReadRideAsync(ride.Id));
    }

    [MariaDbFact]
    public async Task ChangingOnePassengerLeavesTheOthersAlone()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"), Passenger("Cora"));
        await CheckOffAsync(ride.Teilnehmer[2].Id);
        var before = await ReadRideAsync(ride.Id);
        var request = Edit(before);

        var saved = await SaveAsync(request with
        {
            Teilnehmer = [request.Teilnehmer[0], request.Teilnehmer[1] with { Abholadresse = "Andere Abholstelle" }, request.Teilnehmer[2]]
        }, ride.Id);

        var changed = before.Teilnehmer[1] with { Teilstrecken = [before.Teilnehmer[1].Teilstrecken.Single() with { Abholadresse = "Andere Abholstelle" }] };
        AssertSame(before with { Teilnehmer = [before.Teilnehmer[0], changed, before.Teilnehmer[2]] }, saved);
    }

    [MariaDbFact]
    public async Task PassengersCanBeAddedAndRemovedInOneGo()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        await CheckOffAsync(ride.Teilnehmer[1].Id);
        var before = await ReadRideAsync(ride.Id);

        var saved = await SaveAsync(Edit(before) with { Teilnehmer = [Edit(before).Teilnehmer[1], Passenger("Cora")] }, ride.Id);

        Assert.Equal(["Bert", "Cora"], saved.Teilnehmer.Select(item => item.Vorname));
        AssertSame(before.Teilnehmer[1], saved.Teilnehmer[0]);
        Assert.Equal(3, saved.Teilnehmer[1].Teilstrecken.Single().Reihenfolge);
        Assert.Equal(2, await api.WithDbAsync(db => db.Teilstrecken.CountAsync(segment => segment.FahrtId == ride.Id)));
    }

    [MariaDbFact]
    public async Task TheRideKeepsWhoPlannedItAndWhen()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));

        var saved = await SaveAsync(Edit(ride), ride.Id, TestAccounts.AdminA);

        Assert.Equal((ride.AngelegtVonUserId, ride.AngelegtAm), (saved.AngelegtVonUserId, saved.AngelegtAm));
    }

    [MariaDbFact]
    public async Task ACompletedRideIsOpenAgainOnlyWithANewPassenger()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));
        await CheckOffAsync(ride.Teilnehmer[0].Id);
        var completed = await ReadRideAsync(ride.Id);
        Assert.Equal("Abgeschlossen", completed.Status);

        // The form sends the status that follows from the driver.
        var request = Edit(completed) with { Fahrt = Edit(completed).Fahrt with { Status = "Offen" } };
        Assert.Equal("Abgeschlossen", (await SaveAsync(request, ride.Id)).Status);
        Assert.Equal("Offen", (await SaveAsync(request with { Teilnehmer = [.. request.Teilnehmer, Passenger("Bert")] }, ride.Id)).Status);
    }

    [MariaDbFact]
    public async Task CheckMarksDoNotChangeThePlannedTimes()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));

        foreach (var (index, isChecked) in new[] { (0, true), (1, true), (0, false) })
        {
            await CheckOffAsync(ride.Teilnehmer[index].Id, isChecked);
            var current = await ReadRideAsync(ride.Id);
            Assert.Equal((ride.Startzeit, ride.Endzeit), (current.Startzeit, current.Endzeit));
        }
    }

    // Old rides may have no end. The check mark has its own time.
    [MariaDbFact]
    public async Task TheLastCheckMarkDoesNotInventAnEnd()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));
        await api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Endzeit, (DateTime?)null)));

        await CheckOffAsync(ride.Teilnehmer[0].Id);

        Assert.Null((await ReadRideAsync(ride.Id)).Endzeit);
    }

    [MariaDbFact]
    public async Task ThePhoneNumberOfARegularPassengerCanDifferInOneRide()
    {
        var regular = await AddRegularPassengerAsync();
        var ride = await CreateRideAsync(Passenger("Anna") with { FahrgastId = regular, Telefonnummer = null });
        Assert.Equal(("Testgast", "+49 000 111"), (ride.Teilnehmer[0].Vorname, ride.Teilnehmer[0].Telefonnummer));
        Assert.Equal("+49 000 100", (await CreateRideAsync(Passenger("Anna") with { FahrgastId = regular })).Teilnehmer[0].Telefonnummer);

        foreach (var phone in new[] { "+49 000 222", null })
        {
            var request = Edit(await ReadRideAsync(ride.Id));
            await SaveAsync(request with { Teilnehmer = [request.Teilnehmer[0] with { Telefonnummer = phone }] }, ride.Id);
            Assert.Equal(phone, (await ReadRideAsync(ride.Id)).Teilnehmer[0].Telefonnummer);
        }

        Assert.Equal("+49 000 111", await api.WithDbAsync(db => db.Fahrgaeste.Where(item => item.Id == regular).Select(item => item.Telefonnummer).SingleAsync()));
    }

    [MariaDbFact]
    public async Task ChoosingARegularPassengerAgainTakesTheCurrentName()
    {
        var regular = await AddRegularPassengerAsync();
        var ride = await CreateRideAsync(Passenger("Anna") with { FahrgastId = regular });
        await api.WithDbAsync(db => db.Fahrgaeste.Where(item => item.Id == regular).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Nachname, "Umbenannt")));
        var request = Edit(ride);

        var saved = await SaveAsync(request with { Teilnehmer = [request.Teilnehmer[0] with { Nachname = "Andere Schreibweise", Telefonnummer = null }] }, ride.Id);

        Assert.Equal((ride.Teilnehmer[0].Id, "Umbenannt", null), (saved.Teilnehmer[0].Id, saved.Teilnehmer[0].Nachname, saved.Teilnehmer[0].Telefonnummer));
    }

    [MariaDbFact]
    public async Task TwoRegularPassengersCanChangePlaces()
    {
        var first = await AddRegularPassengerAsync();
        var second = await AddRegularPassengerAsync();
        var ride = await CreateRideAsync(Passenger("Anna") with { FahrgastId = first }, Passenger("Bert") with { FahrgastId = second });
        var request = Edit(ride);

        var saved = await SaveAsync(request with
        {
            Teilnehmer = [request.Teilnehmer[0] with { FahrgastId = second }, request.Teilnehmer[1] with { FahrgastId = first }]
        }, ride.Id);

        Assert.Equal([(ride.Teilnehmer[0].Id, second), (ride.Teilnehmer[1].Id, first)],
            saved.Teilnehmer.OrderBy(item => item.Id).Select(item => (item.Id, item.FahrgastId!.Value)));
    }

    [MariaDbFact]
    public async Task APassengerCanBecomeARegularOneLater()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));
        await CheckOffAsync(ride.Teilnehmer[0].Id);
        var request = Edit(await ReadRideAsync(ride.Id));

        var saved = Assert.Single((await SaveAsync(request with { Teilnehmer = [request.Teilnehmer[0] with { AlsStammgastSpeichern = true }] }, ride.Id)).Teilnehmer);

        Assert.Equal((ride.Teilnehmer[0].Id, true, true, false), (saved.Id, saved.IstAbgehakt, saved.AlsStammgastGespeichert, saved.IstTemporaer));
        var regular = await api.WithDbAsync(db => db.Fahrgaeste.SingleAsync(item => item.Id == saved.FahrgastId));
        Assert.Equal(("Anna", "Testgast", "Abholstelle Anna", "+49 000 100", true), (regular.Vorname, regular.Nachname, regular.Adresse, regular.Telefonnummer, regular.Aktiv));
    }

    // The cleanup skips passengers it has already made anonymous.
    [MariaDbFact]
    public async Task NewPersonalDataOfAnAnonymousPassengerIsCleanedUpAgain()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"), Passenger("Cora"));
        await api.WithDbAsync(db => db.FahrtTeilnehmer.Where(item => item.FahrtId == ride.Id).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.AnonymisiertAm, DateTime.UtcNow)));
        var request = Edit(ride);

        await SaveAsync(request with { Teilnehmer = [request.Teilnehmer[0], request.Teilnehmer[1] with { Abholadresse = "Andere Abholstelle" }, request.Teilnehmer[2] with { Telefonnummer = "+49 000 222" }] }, ride.Id);

        Assert.Equal([true, false, false], await api.WithDbAsync(db => db.FahrtTeilnehmer.Where(item => item.FahrtId == ride.Id).OrderBy(item => item.Id).Select(item => item.AnonymisiertAm != null).ToListAsync()));
    }

    [MariaDbFact]
    public async Task ARegularPassengerCanBecomeAOneOffPassenger()
    {
        var ride = await CreateRideAsync(Passenger("Anna") with { AlsStammgastSpeichern = true });
        await CheckOffAsync(ride.Teilnehmer[0].Id);
        var request = Edit(ride);

        var saved = Assert.Single((await SaveAsync(request with { Teilnehmer = [request.Teilnehmer[0] with { FahrgastId = null, Vorname = "Anne" }] }, ride.Id)).Teilnehmer);

        Assert.Equal((ride.Teilnehmer[0].Id, true, null, true, false, null), (saved.Id, saved.IstAbgehakt, saved.FahrgastId, saved.IstTemporaer, saved.AlsStammgastGespeichert, saved.Adresse));
        Assert.Null(saved.Teilstrecken.Single().FahrgastId);
    }

    // The form offers every regular passenger in every row.
    [MariaDbFact]
    public async Task SomebodyElseInTheSameRowIsNotCheckedOff()
    {
        var first = await AddRegularPassengerAsync();
        var second = await AddRegularPassengerAsync();
        var ride = await CreateRideAsync(Passenger("Anna") with { FahrgastId = first }, Passenger("Bert"), Passenger("Cora"));
        foreach (var passenger in ride.Teilnehmer)
            await CheckOffAsync(passenger.Id);
        var request = Edit(await ReadRideAsync(ride.Id));

        var saved = await SaveAsync(request with
        {
            Teilnehmer =
            [
                request.Teilnehmer[0] with { FahrgastId = second },
                request.Teilnehmer[1] with { Vorname = "Dora", Nachname = "Andere" },
                request.Teilnehmer[2] with { Vorname = "Korrigiert" }
            ]
        }, ride.Id);

        Assert.Equal([false, false, true], saved.Teilnehmer.Select(item => item.IstAbgehakt));
        Assert.Equal([false, false, true], saved.Teilnehmer.Select(item => item.AbgehaktAm.HasValue));
        Assert.Equal(("Korrigiert", "Offen"), (saved.Teilnehmer[2].Vorname, saved.Status));
    }

    // Regular passengers who have not travelled for a while are deactivated.
    [MariaDbFact]
    public async Task EditingAnOldRideDoesNotSetTheLastUseBack()
    {
        var regular = await AddRegularPassengerAsync();
        var old = await CreateRideAsync(Passenger("Anna") with { FahrgastId = regular });
        var recent = await CreateRideAsync(Passenger("Anna") with { FahrgastId = regular });
        Task<DateTime?> LastUseAsync() => api.WithDbAsync(db => db.Fahrgaeste.Where(item => item.Id == regular).Select(item => item.LetzteNutzung).SingleAsync());

        await SaveAsync(Edit(old), old.Id);
        Assert.Equal(recent.Startzeit, await LastUseAsync());

        var later = NextStart();
        var request = Edit(recent);
        await SaveAsync(new UpdateFahrtRequest(request.Fahrt with { Datum = later.Date, Startzeit = later, Endzeit = later.AddHours(2) },
            [request.Teilnehmer[0] with { Startzeit = later }]), recent.Id);
        Assert.Equal(later, await LastUseAsync());
    }

    // Deleting a regular passenger empties name and addresses in the rides, moving one hides the master data.
    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARegularPassengerWhoIsGoneDoesNotBlockTheRide(bool isDeleted)
    {
        var regular = await AddRegularPassengerAsync();
        var ride = await CreateRideAsync(Passenger("Anna") with { FahrgastId = regular }, Passenger("Bert"));
        if (isDeleted)
        {
            using var deleted = await (await DispatcherAsync()).DeleteAsync($"/api/v1/passengers/{regular}");
            await ApiAssert.StatusAsync(HttpStatusCode.OK, deleted);
        }
        else
        {
            await api.WithDbAsync(db => db.Fahrgaeste.Where(item => item.Id == regular).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.InitiativeId, api.Data.InitiativeB)));
        }
        var before = await ReadRideAsync(ride.Id);
        var request = Edit(before);

        var saved = await SaveAsync(request with { Teilnehmer = [request.Teilnehmer[0], request.Teilnehmer[1] with { Telefonnummer = "+49 000 222" }] }, ride.Id);

        // An empty phone number is stored as none.
        var gone = isDeleted ? before.Teilnehmer[0] with { Telefonnummer = null } : before.Teilnehmer[0];
        AssertSame(before with { Teilnehmer = [gone, before.Teilnehmer[1] with { Telefonnummer = "+49 000 222" }] }, saved);

        var somebodyElse = Passenger("Dora") with { Id = ride.Teilnehmer[0].Id, Abholadresse = "" };
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "Abholadresse", await PutAsync(request with { Teilnehmer = [somebodyElse, request.Teilnehmer[1]] }, ride.Id));
    }

    // The form was opened before, or the list of regular passengers in it is older.
    [MariaDbFact]
    public async Task DataOfADeletedRegularPassengerDoesNotComeBack()
    {
        var regular = await AddRegularPassengerAsync();
        var ride = await CreateRideAsync(Passenger("Anna") with { FahrgastId = regular });
        var request = Edit(ride);
        using (var deleted = await (await DispatcherAsync()).DeleteAsync($"/api/v1/passengers/{regular}"))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, deleted);
        var before = await ReadRideAsync(ride.Id);

        await AssertRefusedAsync(HttpStatusCode.Conflict, "nicht mehr aktiv", await PutAsync(request, ride.Id));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "nicht mehr aktiv", await ChangeAsync(ride.Teilnehmer[0].Id, request.Teilnehmer[0]));
        var other = await CreateRideAsync(Passenger("Bert"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "nicht mehr aktiv", await AddAsync(other.Id, request.Teilnehmer[0] with { Startzeit = other.Startzeit }));

        AssertSame(before, await ReadRideAsync(ride.Id));
        AssertSame(other, await ReadRideAsync(other.Id));
    }

    // Vehicle, driver and overlaps are checked when they change, not because of a new phone number.
    [MariaDbFact]
    public async Task OnlyWhatWasChangedIsCheckedAgain()
    {
        var (driverUser, _) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var driver = await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == driverUser).Select(item => item.Id).SingleAsync());
        var vehicle = await AddVehicleAsync(capacity: 2);
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        var request = Edit(ride);
        ride = await SaveAsync(request with { Fahrt = request.Fahrt with { FahrerId = driver, FahrzeugId = vehicle } }, ride.Id);
        await api.WithDbAsync(async db =>
        {
            await db.Fahrer.Where(item => item.Id == driver).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Aktiv, false));
            await db.Fahrzeuge.Where(item => item.Id == vehicle).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Aktiv, false).SetProperty(item => item.Kapazitaet, 1));
            // Another ride with the same driver and vehicle at the same time.
            var other = await db.Fahrten.AsNoTracking().SingleAsync(item => item.Id == ride.Id);
            other.Id = 0;
            db.Fahrten.Add(other);
            return await db.SaveChangesAsync();
        });
        request = Edit(ride);

        await SaveAsync(request with { Teilnehmer = [request.Teilnehmer[0] with { Telefonnummer = "+49 000 222" }, request.Teilnehmer[1]] }, ride.Id);

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "Fahrgastplätze", await PutAsync(request with { Teilnehmer = [.. request.Teilnehmer, Passenger("Cora")] }, ride.Id));
        var another = await CreateRideAsync(Passenger("Anna"));
        var withOldVehicle = Edit(another);
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "Fahrzeug ist inaktiv",
            await PutAsync(withOldVehicle with { Fahrt = withOldVehicle.Fahrt with { FahrzeugId = vehicle } }, another.Id));
        foreach (var fahrt in new[]
        {
            request.Fahrt with { Startzeit = ride.Startzeit.AddMinutes(-5) },
            request.Fahrt with { Endzeit = ride.Endzeit!.Value.AddMinutes(5) },
            request.Fahrt with { DatumBis = ride.Datum.AddDays(1) },
            request.Fahrt with { FahrerId = api.Data.DriverIds[TestAccounts.FahrerA.Key] },
            request.Fahrt with { FahrzeugId = api.Data.VehicleA }
        })
            await AssertRefusedAsync(HttpStatusCode.Conflict, "in diesem Zeitraum bereits", await PutAsync(request with { Fahrt = fahrt }, ride.Id));
        // The driver of a rental is not checked, so that has to happen when it becomes a ride.
        await api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Fahrttyp, "rental")));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "in diesem Zeitraum bereits", await PutAsync(request, ride.Id));
        AssertSame(ride.Teilnehmer[1], (await ReadRideAsync(ride.Id)).Teilnehmer[1]);
    }

    // Nothing in the application cancels a ride today, but older data may contain such rides.
    [MariaDbFact]
    public async Task ACancelledRideStaysCancelled()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));
        await api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Status, "Storniert")));

        Assert.Equal("Storniert", (await ReadAnswerAsync(await AddAsync(ride.Id, Passenger("Bert")))).Status);
        await CheckOffAsync(ride.Teilnehmer[0].Id);
        Assert.Equal("Storniert", (await ReadRideAsync(ride.Id)).Status);
    }

    [MariaDbFact]
    public async Task ANewDriverDoesNotReopenACompletedRide()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));
        await CheckOffAsync(ride.Teilnehmer[0].Id);

        using var response = await (await DispatcherAsync()).PatchAsync($"/api/v1/rides/{ride.Id}/driver/{api.Data.DriverIds[TestAccounts.FahrerA.Key]}", null);

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        Assert.Equal("Abgeschlossen", (await ReadRideAsync(ride.Id)).Status);
    }

    [MariaDbFact]
    public async Task TheSameRegularPassengerTwiceIsRefusedWithAReason()
    {
        var regular = await AddRegularPassengerAsync();
        CreateFahrtTeilnehmerDto[] twice = [Passenger("Anna") with { FahrgastId = regular }, Passenger("Anna") with { FahrgastId = regular }];
        var ride = await CreateRideAsync(twice[0]);

        foreach (var status in new[] { "Offen", "Gespeichert" })
        {
            var request = Request(NextStart(), twice);
            request = request with { Fahrt = request.Fahrt with { Status = status } };
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "nur einmal", await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", request));
        }
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "nur einmal", await PutAsync(Edit(ride) with { Teilnehmer = [.. twice] }, ride.Id));

        AssertSame(ride, await ReadRideAsync(ride.Id));
    }

    // Somebody else has removed the passenger in the meantime, or the id belongs to another ride.
    [MariaDbFact]
    public async Task APassengerWhoIsNotInTheRideIsRefused()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));
        var other = await CreateRideAsync(Passenger("Bert"));
        var request = Edit(ride);

        foreach (var id in new[] { other.Teilnehmer[0].Id, int.MaxValue })
            await AssertRefusedAsync(HttpStatusCode.Conflict, "neu", await PutAsync(request with { Teilnehmer = [.. request.Teilnehmer, Passenger("Cora") with { Id = id }] }, ride.Id));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "doppelt", await PutAsync(request with { Teilnehmer = [.. request.Teilnehmer, .. request.Teilnehmer] }, ride.Id));

        AssertSame(ride, await ReadRideAsync(ride.Id));
        AssertSame(other, await ReadRideAsync(other.Id));
    }

    [MariaDbFact]
    public async Task AFailedSaveLeavesEverythingAsItWas()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        await CheckOffAsync(ride.Teilnehmer[0].Id);
        var before = await ReadRideAsync(ride.Id);
        var request = Edit(before);
        var regulars = await api.WithDbAsync(db => db.Fahrgaeste.CountAsync());

        // Only the last step fails, when everything else is already written.
        using var response = await api.WithoutLogEntryAsync("Updated", () => PutAsync(new UpdateFahrtRequest(
            request.Fahrt with { Bemerkung = "Neue Bemerkung" },
            [request.Teilnehmer[0] with { Abholadresse = "Andere Abholstelle" }, Passenger("Cora") with { AlsStammgastSpeichern = true }]), ride.Id));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains("konnte nicht gespeichert werden", await response.Content.ReadAsStringAsync());
        AssertSame(before, await ReadRideAsync(ride.Id));
        Assert.Equal(regulars, await api.WithDbAsync(db => db.Fahrgaeste.CountAsync()));
    }

    [MariaDbFact]
    public async Task AFailedCreationLeavesNothingBehind()
    {
        var request = Request(NextStart(), Passenger("Anna") with { AlsStammgastSpeichern = true });
        Task<(int, int)> CountAsync() => api.WithDbAsync(async db => (await db.Fahrten.CountAsync(), await db.Fahrgaeste.CountAsync()));
        var before = await CountAsync();

        using var response = await api.WithoutLogEntryAsync("Created", async () => await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", request));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(before, await CountAsync());
    }

    [MariaDbFact]
    public async Task OnePassengerCanBeAddedWithoutTheRide()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        await CheckOffAsync(ride.Teilnehmer[0].Id);
        var before = await ReadRideAsync(ride.Id);

        var saved = await ReadAnswerAsync(await AddAsync(ride.Id, Passenger("Cora") with { Startzeit = ride.Startzeit.AddMinutes(30) }));

        Assert.Equal("Cora", saved.Teilnehmer[2].Vorname);
        Assert.Equal(3, saved.Teilnehmer[2].Teilstrecken.Single().Reihenfolge);
        AssertSame(before with { AnzahlFahrgaeste = 3, Teilnehmer = [.. before.Teilnehmer, saved.Teilnehmer[2]] }, saved);
        AssertSame(saved, await ReadRideAsync(ride.Id));
    }

    [MariaDbFact]
    public async Task OnePassengerCanBeChangedWithoutTheRide()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        await CheckOffAsync(ride.Teilnehmer[1].Id);
        var before = await ReadRideAsync(ride.Id);
        var bert = before.Teilnehmer[1];

        var saved = await ReadAnswerAsync(await ChangeAsync(bert.Id, Edit(bert) with { Telefonnummer = "+49 000 222", Zieladresse = "Anderes Ziel", Startzeit = ride.Startzeit.AddMinutes(45), Endzeit = ride.Startzeit.AddMinutes(60), Reihenfolge = null }));

        var changed = bert with { Telefonnummer = "+49 000 222", Teilstrecken = [bert.Teilstrecken.Single() with { Zieladresse = "Anderes Ziel", Startzeit = ride.Startzeit.AddMinutes(45), Endzeit = ride.Startzeit.AddMinutes(60) }] };
        AssertSame(before with { Teilnehmer = [before.Teilnehmer[0], changed] }, saved);
        AssertSame(saved, await ReadRideAsync(ride.Id));

        var withoutTimes = (await ReadAnswerAsync(await ChangeAsync(bert.Id, Edit(bert) with { Startzeit = null }))).Teilnehmer[1].Teilstrecken.Single();
        Assert.Equal((null, null), (withoutTimes.Startzeit, withoutTimes.Endzeit));
    }

    [MariaDbFact]
    public async Task OnePassengerCanBeRemovedWithoutTheRide()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"), Passenger("Cora"));
        await CheckOffAsync(ride.Teilnehmer[2].Id);
        var before = await ReadRideAsync(ride.Id);

        // The first passenger also gave the ride its start, which must stay.
        var saved = await ReadAnswerAsync(await RemoveAsync(ride.Teilnehmer[0].Id));

        AssertSame(before with { AnzahlFahrgaeste = 2, Teilnehmer = [before.Teilnehmer[1], before.Teilnehmer[2]] }, saved);
        AssertSame(saved, await ReadRideAsync(ride.Id));
    }

    [MariaDbFact]
    public async Task TheStatusFollowsFromTheRemainingPassengers()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        await CheckOffAsync(ride.Teilnehmer[0].Id);

        Assert.Equal("Abgeschlossen", (await ReadAnswerAsync(await RemoveAsync(ride.Teilnehmer[1].Id))).Status);
        Assert.Equal("Offen", (await ReadAnswerAsync(await AddAsync(ride.Id, Passenger("Cora")))).Status);
    }

    // A passenger can be changed even if something else about the ride would no longer be accepted.
    [MariaDbFact]
    public async Task OtherProblemsOfTheRideDoNotMatterForOnePassenger()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));
        var vehicle = await AddVehicleAsync(capacity: 3, isActive: false);
        await api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(setters => setters
            .SetProperty(item => item.FahrzeugId, vehicle).SetProperty(item => item.Endzeit, (DateTime?)null)));
        await api.WithDbAsync(db => db.Fahrzeuge.Where(item => item.Id == vehicle).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.InitiativeId, api.Data.InitiativeB)));

        Assert.Equal(2, (await ReadAnswerAsync(await AddAsync(ride.Id, Passenger("Bert")))).AnzahlFahrgaeste);
        await ReadAnswerAsync(await ChangeAsync(ride.Teilnehmer[0].Id, Edit(ride.Teilnehmer[0]) with { Abholadresse = "Andere Abholstelle" }));
        Assert.Equal(1, (await ReadAnswerAsync(await RemoveAsync(ride.Teilnehmer[0].Id))).AnzahlFahrgaeste);
        await api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.FahrzeugId, (int?)null)));
        await ReadAnswerAsync(await AddAsync(ride.Id, Passenger("Cora")));
    }

    [MariaDbFact]
    public async Task WrongDataOfOnePassengerIsRefusedWithAReason()
    {
        var regular = await AddRegularPassengerAsync();
        var ride = await CreateRideAsync(Passenger("Anna") with { FahrgastId = regular }, Passenger("Bert"));
        var bert = ride.Teilnehmer[1];
        (string Reason, CreateFahrtTeilnehmerDto Passenger)[] cases =
        [
            ("Vorname und Nachname", Passenger(" ")),
            ("Vorname und Nachname", Passenger("Cora") with { Nachname = "" }),
            ("Abholadresse", Passenger("Cora") with { Abholadresse = " " }),
            ("Zieladresse", Passenger("Cora") with { Zieladresse = "" }),
            ("nicht vor Beginn der Fahrt", Passenger("Cora") with { Startzeit = ride.Startzeit.AddMinutes(-1) }),
            ("nach dem Ende der Fahrt", Passenger("Cora") with { Startzeit = ride.Endzeit!.Value.AddMinutes(1) }),
            ("nicht vor der Abholzeit", Passenger("Cora") with { Startzeit = ride.Startzeit.AddMinutes(10), Endzeit = ride.Startzeit.AddMinutes(5) }),
            ("vor Beginn der Fahrt", Passenger("Cora") with { Endzeit = ride.Startzeit.AddMinutes(-1) }),
            ("nach dem Ende der Fahrt", Passenger("Cora") with { Endzeit = ride.Endzeit!.Value.AddMinutes(1) }),
            ("nur einmal", Passenger("Cora") with { FahrgastId = regular })
        ];

        foreach (var (reason, passenger) in cases)
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, reason, await AddAsync(ride.Id, passenger));
            await AssertRefusedAsync(HttpStatusCode.BadRequest, reason, await ChangeAsync(bert.Id, passenger));
        }
        var ofAnotherInitiative = Passenger("Cora") with { FahrgastId = api.Data.PassengerB };
        await AssertRefusedAsync(HttpStatusCode.NotFound, "nicht gefunden", await AddAsync(ride.Id, ofAnotherInitiative));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "nicht gefunden", await ChangeAsync(bert.Id, ofAnotherInitiative));

        AssertSame(ride, await ReadRideAsync(ride.Id));
    }

    [MariaDbFact]
    public async Task AFullVehicleTakesNobodyElse()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        var vehicle = await AddVehicleAsync(capacity: 2);
        await api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.FahrzeugId, vehicle)));

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "nur 2 Fahrgastplätze", await AddAsync(ride.Id, Passenger("Cora")));

        await ReadAnswerAsync(await ChangeAsync(ride.Teilnehmer[0].Id, Edit(ride.Teilnehmer[0])));

        var smaller = await AddVehicleAsync(capacity: 1);
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "nur 1 Fahrgastplätze", await PutAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrzeugId = smaller } }, ride.Id));
    }

    [MariaDbFact]
    public async Task OnlyDraftsCanBeEmptyOrIncomplete()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "Mindestens ein", await RemoveAsync(ride.Teilnehmer[0].Id));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "Mindestens ein", await PutAsync(Edit(ride) with { Teilnehmer = [] }, ride.Id));

        await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { Status = "Gespeichert" } }, ride.Id);
        Assert.Empty((await ReadAnswerAsync(await RemoveAsync(ride.Teilnehmer[0].Id))).Teilnehmer);
        var saved = await ReadAnswerAsync(await AddAsync(ride.Id, Passenger("") with { Abholadresse = "", Zieladresse = "" }));
        Assert.Equal(("Gespeichert", 1), (saved.Status, saved.AnzahlFahrgaeste));

        // Everything is checked when the draft is published, also what has not changed.
        var draft = await SaveAsync(Edit(saved), ride.Id);
        var published = Edit(draft) with { Fahrt = Edit(draft).Fahrt with { Status = "Offen" } };
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "Vorname und Nachname", await PutAsync(published, ride.Id));
        var vehicle = await AddVehicleAsync(capacity: 2, isActive: false);
        await api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.FahrzeugId, vehicle)));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "Fahrzeug ist inaktiv", await PutAsync(published with { Fahrt = published.Fahrt with { FahrzeugId = vehicle } }, ride.Id));
    }

    [MariaDbFact]
    public async Task ARentalHasNoPassengers()
    {
        var request = Request(NextStart());
        using var created = await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", request with { Fahrt = request.Fahrt with { Fahrttyp = "rental" } });
        var rental = await ReadAnswerAsync(created);

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "Vermietung", await AddAsync(rental.Id, Passenger("Anna")));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "Vermietung", await PutAsync(Edit(rental) with { Teilnehmer = [Passenger("Anna")] }, rental.Id));
    }

    [MariaDbFact]
    public async Task AFailureWithOnePassengerLeavesEverythingAsItWas()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        await CheckOffAsync(ride.Teilnehmer[0].Id);
        var before = await ReadRideAsync(ride.Id);
        var regulars = await api.WithDbAsync(db => db.Fahrgaeste.CountAsync());
        (string Action, Func<Task<HttpResponseMessage>> Call)[] calls =
        [
            ("PassengerAdded", () => AddAsync(ride.Id, Passenger("Cora") with { AlsStammgastSpeichern = true })),
            ("PassengerUpdated", () => ChangeAsync(ride.Teilnehmer[1].Id, Passenger("Cora") with { AlsStammgastSpeichern = true })),
            ("PassengerRemoved", () => RemoveAsync(ride.Teilnehmer[1].Id))
        ];

        foreach (var (action, call) in calls)
        {
            using var response = await api.WithoutLogEntryAsync(action, call);
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            AssertSame(before, await ReadRideAsync(ride.Id));
        }

        Assert.Equal(regulars, await api.WithDbAsync(db => db.Fahrgaeste.CountAsync()));
    }

    // A double click, or two people at work.
    [MariaDbFact]
    public async Task ChangesAtTheSameTimeAreMadeOneAfterTheOther()
    {
        var vehicle = await AddVehicleAsync(capacity: 3);
        for (var round = 0; round < 5; round++)
        {
            var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
            var (anna, bert) = (ride.Teilnehmer[0].Id, ride.Teilnehmer[1].Id);
            var request = Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrzeugId = vehicle } };
            request = request with { Teilnehmer = [.. request.Teilnehmer, Passenger("Cora")] };

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK], await TogetherAsync(CheckAsync(anna), CheckAsync(bert)));
            Assert.Equal("Abgeschlossen", (await ReadRideAsync(ride.Id)).Status);
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK], await TogetherAsync(PutAsync(request, ride.Id), PutAsync(request, ride.Id)));
            Assert.Equal(3, (await ReadRideAsync(ride.Id)).AnzahlFahrgaeste);
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.NotFound], await TogetherAsync(RemoveAsync(anna), RemoveAsync(anna)));
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.BadRequest], await TogetherAsync(AddAsync(ride.Id, Passenger("Dora")), AddAsync(ride.Id, Passenger("Emil"))));
            foreach (var passenger in (await ReadRideAsync(ride.Id)).Teilnehmer.Skip(2))
                await ReadAnswerAsync(await RemoveAsync(passenger.Id));
            var remaining = (await ReadRideAsync(ride.Id)).Teilnehmer;
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.BadRequest], await TogetherAsync(RemoveAsync(remaining[0].Id), RemoveAsync(remaining[1].Id)));
        }
    }

    [MariaDbFact]
    public async Task AssigningAndDeletingWaitForOtherChanges()
    {
        var driver = api.Data.DriverIds[TestAccounts.FahrerA.Key];
        for (var round = 0; round < 10; round++)
        {
            var assigned = await CreateRideAsync(Passenger("Anna"));
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK], await TogetherAsync(CheckAsync(assigned.Teilnehmer[0].Id), AssignAsync(assigned.Id, $"driver/{driver}")));
            Assert.Equal("Abgeschlossen", (await ReadRideAsync(assigned.Id)).Status);

            // The driver is too late if the last passenger is checked off first.
            var registered = await CreateRideAsync(Passenger("Anna"));
            Assert.Equal(HttpStatusCode.OK, (await TogetherAsync(CheckAsync(registered.Teilnehmer[0].Id), RegisterAsync(registered.Id)))[0]);
            Assert.Equal("Abgeschlossen", (await ReadRideAsync(registered.Id)).Status);

            var deleted = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
            var codes = await TogetherAsync(DeleteAsync(deleted.Id), PutAsync(Edit(deleted), deleted.Id), CheckAsync(deleted.Teilnehmer[0].Id),
                AddAsync(deleted.Id, Passenger("Cora")), AssignAsync(deleted.Id, $"driver/{driver}"), AssignAsync(deleted.Id, $"vehicle/{api.Data.VehicleA}"));
            Assert.All(codes, code => Assert.Contains(code, new[] { HttpStatusCode.OK, HttpStatusCode.NotFound }));
            Assert.False(await api.WithDbAsync(db => db.Fahrten.AnyAsync(ride => ride.Id == deleted.Id)));
        }
    }

    [MariaDbFact]
    public async Task RidesWithTheSameRegularPassengersCanBeSavedAtTheSameTime()
    {
        var (first, second) = (await AddRegularPassengerAsync(), await AddRegularPassengerAsync());
        var client = await DispatcherAsync();
        Task<HttpResponseMessage> PlanAsync(DateTime start, params int[] regulars) => client.PostAsJsonAsync("/api/v1/rides",
            Request(start, [.. regulars.Select(regular => Passenger("Anna") with { FahrgastId = regular })]));
        Assert.Equal([HttpStatusCode.OK], await TogetherAsync(PlanAsync(NextStart(), first, second)));

        // Only the later ride is a new last ride of the passengers.
        for (var round = 0; round < 20; round++)
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK], await TogetherAsync(PlanAsync(NextStart(), first, second), PlanAsync(NextStart().AddYears(-1), second, first)));
    }

    // The destination is often somebody's home. A driver who is blocked or has moved stays in the ride all the same.
    [MariaDbFact]
    public async Task OnlyAnActiveDriverOfTheInitiativeIsToldAboutChanges()
    {
        var (user, email) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        var driver = await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == user).Select(item => item.Id).SingleAsync());
        var ride = await CreateRideAsync(Passenger("Anna"));
        ride = await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrerId = driver } }, ride.Id);
        async Task<int> CountNewMailsAsync(string destination)
        {
            Task<int> CountAsync() => api.WithDbAsync(db => db.EmailOutbox.CountAsync(mail => mail.Recipient == email));
            var before = await CountAsync();
            var saved = await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { Zielort = destination } }, ride.Id, TestAccounts.AdminA);
            Assert.Equal((destination, driver), (saved.Zielort, saved.FahrerId));
            return await CountAsync() - before;
        }

        Assert.Equal(1, await CountNewMailsAsync("Rathaus"));
        await api.WithDbAsync(db => db.Fahrer.Where(item => item.Id == driver).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Aktiv, false)));
        Assert.Equal(0, await CountNewMailsAsync("Klinik"));
        await api.WithDbAsync(db => db.Fahrer.Where(item => item.Id == driver).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Aktiv, true)));
        await api.WithDbAsync(db => db.Benutzer.Where(item => item.Id == user).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.InitiativeId, api.Data.InitiativeB)));
        Assert.Equal(0, await CountNewMailsAsync("Bahnhof"));
    }

    private static async Task<List<HttpStatusCode>> TogetherAsync(params Task<HttpResponseMessage>[] requests)
    {
        var responses = await Task.WhenAll(requests);
        var codes = responses.Select(response => response.StatusCode).Order().ToList();
        foreach (var response in responses)
            response.Dispose();
        return codes;
    }

    private static DateTime NextStart() => new DateTime(2033, 1, 1, 9, 0, 0).AddDays(Interlocked.Increment(ref lastDay));

    private static CreateFahrtTeilnehmerDto Passenger(string firstName)
        => new(null, firstName, "Testgast", null, "+49 000 100", false, $"Abholstelle {firstName}", "Testziel", null, null, null, null);

    private CreateFahrtRequest Request(DateTime start, params CreateFahrtTeilnehmerDto[] passengers) => new(
        new FahrtMetaDto("Testfahrt", start.Date, null, "Testziel", "standard", start, start.AddHours(2), "Testbemerkung", "Offen", null, api.Data.VehicleA, null),
        [.. passengers.Select((passenger, index) => passenger with { Startzeit = start.AddMinutes(10 * index) })]);

    // The same ride again, as the form sends it when nothing was changed.
    private static UpdateFahrtRequest Edit(FahrtenDto ride) => new(
        new FahrtMetaDto(ride.Titel, ride.Datum, ride.DatumBis, ride.Zielort, ride.Fahrttyp, ride.Startzeit, ride.Endzeit, ride.Bemerkung, ride.Status, ride.FahrerId, ride.FahrzeugId, null),
        [.. ride.Teilnehmer.Select(Edit)]);

    private static CreateFahrtTeilnehmerDto Edit(FahrtTeilnehmerDto passenger)
    {
        var segment = passenger.Teilstrecken.Single();
        return new CreateFahrtTeilnehmerDto(passenger.FahrgastId, passenger.Vorname, passenger.Nachname, null, passenger.Telefonnummer, false,
            segment.Abholadresse, segment.Zieladresse, segment.Startzeit, segment.Endzeit, null, null, passenger.Id);
    }

    private Task<HttpClient> DispatcherAsync() => api.ClientAsync(TestAccounts.DisponentA);

    private async Task<FahrtenDto> CreateRideAsync(params CreateFahrtTeilnehmerDto[] passengers)
    {
        using var response = await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", Request(NextStart(), passengers));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return await ReadRideAsync((await response.Content.ReadFromJsonAsync<FahrtenDto>())!.Id);
    }

    private async Task<FahrtenDto> ReadRideAsync(int id)
        => (await (await DispatcherAsync()).GetFromJsonAsync<FahrtenDto>($"/api/v1/rides/{id}"))!;

    private async Task<HttpResponseMessage> PutAsync(UpdateFahrtRequest request, int rideId, TestAccount? account = null)
        => await (await api.ClientAsync(account ?? TestAccounts.DisponentA)).PutAsJsonAsync($"/api/v1/rides/{rideId}", request);

    private async Task<FahrtenDto> SaveAsync(UpdateFahrtRequest request, int rideId, TestAccount? account = null)
        => await ReadAnswerAsync(await PutAsync(request, rideId, account));

    private async Task<HttpResponseMessage> AddAsync(int rideId, CreateFahrtTeilnehmerDto passenger)
        => await (await DispatcherAsync()).PostAsJsonAsync($"/api/v1/rides/{rideId}/participants", passenger);

    private async Task<HttpResponseMessage> ChangeAsync(int passengerId, CreateFahrtTeilnehmerDto passenger)
        => await (await DispatcherAsync()).PutAsJsonAsync($"/api/v1/participants/{passengerId}", passenger);

    private async Task<HttpResponseMessage> RemoveAsync(int passengerId)
        => await (await DispatcherAsync()).DeleteAsync($"/api/v1/participants/{passengerId}");

    private async Task<HttpResponseMessage> AssignAsync(int rideId, string what)
        => await (await DispatcherAsync()).PatchAsync($"/api/v1/rides/{rideId}/{what}", null);

    private async Task<HttpResponseMessage> RegisterAsync(int rideId)
        => await (await api.ClientAsync(TestAccounts.FahrerA)).PostAsync($"/api/v1/rides/{rideId}/self-registration", null);

    private async Task<HttpResponseMessage> DeleteAsync(int rideId)
        => await (await DispatcherAsync()).DeleteAsync($"/api/v1/rides/{rideId}");

    private static async Task<FahrtenDto> ReadAnswerAsync(HttpResponseMessage response)
    {
        using (response)
        {
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
            return (await response.Content.ReadFromJsonAsync<FahrtenDto>())!;
        }
    }

    private async Task<HttpResponseMessage> CheckAsync(int passengerId, bool isChecked = true)
        => await (await DispatcherAsync()).PatchAsJsonAsync($"/api/v1/participants/{passengerId}/completion", new FahrtTeilnehmerCheckDto(isChecked));

    private async Task CheckOffAsync(int passengerId, bool isChecked = true)
    {
        using var response = await CheckAsync(passengerId, isChecked);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
    }

    private Task<int> AddRegularPassengerAsync() => api.WithDbAsync(async db =>
    {
        var passenger = new Fahrgast
        {
            InitiativeId = api.Data.InitiativeA, Vorname = "Testgast", Nachname = $"Stamm {Guid.NewGuid():N}", Adresse = "Teststraße 1, 00000 Testort",
            Telefonnummer = "+49 000 111", Aktiv = true, AngelegtAm = DateTime.UtcNow
        };
        db.Fahrgaeste.Add(passenger);
        await db.SaveChangesAsync();
        return passenger.Id;
    });

    private Task<int> AddVehicleAsync(byte capacity, bool isActive = true) => api.WithDbAsync(async db =>
    {
        var vehicle = new Fahrzeug
        {
            InitiativeId = api.Data.InitiativeA, Kennzeichen = $"T-{Guid.NewGuid():N}"[..10], Bezeichnung = "Testbus", Kapazitaet = capacity,
            Status = "Einsatzbereit", Aktiv = isActive, Betriebsaufnahme = new DateTime(2026, 1, 1)
        };
        db.Fahrzeuge.Add(vehicle);
        await db.SaveChangesAsync();
        return vehicle.Id;
    });

    private static async Task AssertRefusedAsync(HttpStatusCode status, string reason, HttpResponseMessage response)
    {
        using (response)
        {
            await ApiAssert.StatusAsync(status, response);
            Assert.Contains(reason, await response.Content.ReadAsStringAsync());
        }
    }

    // Compares every field, also of the passengers and their route segments.
    private static void AssertSame<T>(T expected, T actual)
        => Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(actual));
}
