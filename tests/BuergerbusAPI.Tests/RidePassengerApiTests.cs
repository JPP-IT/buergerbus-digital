using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BuergerbusAPI.Tests;

// Saving a ride changes what was changed, and nothing else.
[Trait("Bereich", "Fahrten")]
[Trait("Anforderung", "F07")]
public sealed class RidePassengerApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    [MariaDbFact]
    public async Task EverythingUntouchedStaysAsItWas()
    {
        var regular = await AddRegularPassengerAsync();
        var ride = await CreateRideAsync(Passenger("Anna") with { HatBegleitperson = true }, Passenger("Bert") with { FahrgastId = regular, Hilfsmittel = " Rollator " });
        Assert.Equal((true, "Rollator"), (ride.Teilnehmer[0].HatBegleitperson, ride.Teilnehmer[1].Hilfsmittel));
        await CheckOffAsync(ride.Teilnehmer[0].Id);
        // New master data must not change rides that are already planned.
        await api.WithDbAsync(db => db.Fahrgaeste.Where(item => item.Id == regular).ExecuteUpdateAsync(setters => setters
            .SetProperty(item => item.Nachname, "Umbenannt").SetProperty(item => item.Adresse, "Neue Straße 9").SetProperty(item => item.Telefonnummer, "+49 000 999")));
        var before = await ReadRideAsync(ride.Id);
        var end = before.Endzeit!.Value.AddMinutes(5);

        var saved = await SaveAsync(Edit(before) with { Fahrt = Edit(before).Fahrt with { Bemerkung = "Neue Bemerkung", Endzeit = end } }, ride.Id);

        AssertSameContent(before with { Bemerkung = "Neue Bemerkung", Endzeit = end, GeplantesEnde = end, Belegung = saved.Belegung }, saved);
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
        AssertSameContent(before with { Teilnehmer = [before.Teilnehmer[0], changed, before.Teilnehmer[2]] }, saved);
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

    [MariaDbFact]
    public async Task ACheckMarkBelongsToOnePassengerAndCanBeTakenBack()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));

        await CheckOffAsync(ride.Teilnehmer[1].Id);
        var current = await ReadRideAsync(ride.Id);
        AssertSame(ride.Teilnehmer[0], current.Teilnehmer[0]);
        Assert.Equal((true, true), (current.Teilnehmer[1].IstAbgehakt, current.Teilnehmer[1].AbgehaktAm.HasValue));

        await CheckOffAsync(ride.Teilnehmer[1].Id, false);
        AssertSameContent(ride, await ReadRideAsync(ride.Id));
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

    // After a lost connection the form asks to save again, but the first try may have worked.
    [MariaDbFact]
    public async Task SavingTheSameFormAgainDoesNotDoubleARegularPassenger()
    {
        var lastName = $"Neu {Guid.NewGuid():N}";
        Task<List<int>> RegularsAsync() => api.WithDbAsync(db => db.Fahrgaeste.Where(item => item.Nachname == lastName).OrderBy(item => item.Id).Select(item => item.Id).ToListAsync());
        CreateFahrtTeilnehmerDto NewRegular(string firstName) => Passenger(firstName) with { Nachname = lastName, AlsStammgastSpeichern = true };
        var ride = await CreateRideAsync(Passenger("Anna") with { Nachname = lastName });
        var request = Edit(ride) with { Teilnehmer = [Edit(ride.Teilnehmer[0]) with { AlsStammgastSpeichern = true }, NewRegular("Bert")] };

        var first = await SaveAsync(request, ride.Id);
        var second = await SaveAsync(request, ride.Id);

        Assert.Equal(first.Teilnehmer.Select(item => item.FahrgastId), second.Teilnehmer.Select(item => item.FahrgastId));
        Assert.Equal(2, (await RegularsAsync()).Count);

        var anna = second.Teilnehmer[0];
        Assert.Equal(anna.FahrgastId, (await ReadAnswerAsync(await ChangeAsync(anna.Id, request.Teilnehmer[0]))).Teilnehmer[0].FahrgastId);

        // With other data it is somebody else. The name stays as it was entered, also where the database sees no difference.
        foreach (var other in new[] { NewRegular("Bert") with { Abholadresse = "Andere Abholstelle" }, NewRegular("Bért") })
        {
            var before = (await RegularsAsync()).Count;
            var saved = await SaveAsync(request with { Teilnehmer = [request.Teilnehmer[0], other] }, ride.Id);
            Assert.Equal((anna.FahrgastId, other.Vorname), (saved.Teilnehmer[0].FahrgastId, saved.Teilnehmer[1].Vorname));
            Assert.Equal(before + 1, (await RegularsAsync()).Count);
            await SaveAsync(request, ride.Id);
        }

        // Nobody is in a ride twice, even if two people have the same data.
        var chosen = Passenger("Anna") with { FahrgastId = anna.FahrgastId };
        foreach (var passengers in new CreateFahrtTeilnehmerDto[][] { [NewRegular("Anna"), chosen], [chosen, NewRegular("Anna")], [NewRegular("Anna"), NewRegular("Anna")] })
            Assert.Equal(2, (await SaveAsync(request with { Teilnehmer = [.. passengers] }, ride.Id)).Teilnehmer.Select(item => item.FahrgastId).OfType<int>().Distinct().Count());
    }

    // The other way round it is refused as well: a form with the master data that was opened before the deletion.
    [MariaDbFact]
    public async Task ADeletedRegularPassengerCannotBeChangedAnyMore()
    {
        var client = await DispatcherAsync();
        var regular = await AddRegularPassengerAsync("Anna", "Testgast");
        var form = new { Vorname = "Anna", Nachname = "Testgast", Adresse = "Teststraße 1, 00000 Testort", Telefonnummer = "+49 000 100", Aktiv = true };
        Task<HttpResponseMessage> SaveFormAsync() => client.PutAsJsonAsync($"/api/v1/passengers/{regular}", form);

        using (var changed = await SaveFormAsync())
            await ApiAssert.StatusAsync(HttpStatusCode.OK, changed);
        using (var deleted = await client.DeleteAsync($"/api/v1/passengers/{regular}"))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, deleted);

        await AssertRefusedAsync(HttpStatusCode.Conflict, "wurde gelöscht", await SaveFormAsync());
        var stored = await api.WithDbAsync(db => db.Fahrgaeste.SingleAsync(item => item.Id == regular));
        Assert.Equal(("Gelöschter", "Fahrgast", "", "", false), (stored.Vorname, stored.Nachname, stored.Adresse, stored.Telefonnummer, stored.Aktiv));
    }

    // The form has the box also in a draft, where the name may still be missing.
    [MariaDbTheory]
    [InlineData("", "")]
    [InlineData("Anna", "")]
    [InlineData("", "Testgast")]
    public async Task SomebodyWithoutANameDoesNotBecomeARegularPassenger(string firstName, string lastName)
    {
        var regulars = await api.WithDbAsync(db => db.Fahrgaeste.CountAsync());
        var request = Request(NextStart(), Passenger(firstName) with { Nachname = lastName, AlsStammgastSpeichern = true });

        using var created = await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", request with { Fahrt = request.Fahrt with { Status = "Gespeichert" } });

        Assert.Null(Assert.Single((await ReadAnswerAsync(created)).Teilnehmer).FahrgastId);
        Assert.Equal(regulars, await api.WithDbAsync(db => db.Fahrgaeste.CountAsync()));
    }

    [MariaDbFact]
    public async Task ANewRegularPassengerBelongsToTheInitiativeOfTheRide()
    {
        var request = Request(NextStart(), Passenger("Anna") with { AlsStammgastSpeichern = true });
        request = request with { Fahrt = request.Fahrt with { InitiativeId = api.Data.InitiativeB, FahrzeugId = api.Data.VehicleB } };

        using var created = await (await api.ClientAsync(TestAccounts.AdminA)).PostAsJsonAsync("/api/v1/rides", request);

        var ride = await ReadAnswerAsync(created);
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var participants = $"/api/v1/rides/{ride.Id}/participants";
        var later = await ReadAnswerAsync(await admin.PostAsJsonAsync(participants, Passenger("Bert") with { AlsStammgastSpeichern = true }));
        var regulars = later.Teilnehmer.Select(item => item.FahrgastId).ToList();
        Assert.Equal([api.Data.InitiativeB, api.Data.InitiativeB], await api.WithDbAsync(db => db.Fahrgaeste.Where(item => regulars.Contains(item.Id)).Select(item => item.InitiativeId).ToListAsync()));

        // An admin sees the regular passengers of every initiative, but they travel only with their own.
        var ofAnotherInitiative = Passenger("Cora") with { FahrgastId = api.Data.PassengerA };
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "nicht zur Initiative", await admin.PostAsJsonAsync(participants, ofAnotherInitiative));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "nicht zur Initiative", await admin.PutAsJsonAsync($"/api/v1/participants/{ride.Teilnehmer[0].Id}", ofAnotherInitiative));
    }

    [MariaDbFact]
    [Trait("Anforderung", "P6")]
    public async Task ANewRegularPassengerIsInTheLogWhicheverFormAddsIt()
    {
        static CreateFahrtTeilnehmerDto NewRegular(string firstName) => Passenger(firstName) with { AlsStammgastSpeichern = true };

        var ride = await CreateRideAsync(NewRegular("Anna"), Passenger("Bert"));
        await AssertAddedInTheLogAsync([ride.Teilnehmer[0].FahrgastId]);

        ride = await SaveAsync(Edit(ride) with { Teilnehmer = [.. Edit(ride).Teilnehmer, NewRegular("Cora")] }, ride.Id);
        await AssertAddedInTheLogAsync([ride.Teilnehmer[2].FahrgastId]);

        ride = await ReadAnswerAsync(await AddAsync(ride.Id, NewRegular("Dora")));
        await AssertAddedInTheLogAsync([ride.Teilnehmer[3].FahrgastId]);

        ride = await ReadAnswerAsync(await ChangeAsync(ride.Teilnehmer[1].Id, Edit(ride.Teilnehmer[1]) with { AlsStammgastSpeichern = true }));
        ride = await SaveAsync(Edit(ride), ride.Id);
        Assert.Equal(4, ride.Teilnehmer.Count);
        await AssertAddedInTheLogAsync(ride.Teilnehmer.Select(passenger => passenger.FahrgastId));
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

    // The form was opened before the cleanup. Saved again, the names would stay for good, because the ride would be open again.
    [MariaDbFact]
    public async Task DataOfAnAnonymousPassengerDoesNotComeBack()
    {
        var regular = await AddRegularPassengerAsync();
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert") with { FahrgastId = regular });
        var open = await CreateRideAsync(Passenger("Cora"));
        foreach (var passenger in ride.Teilnehmer)
            await CheckOffAsync(passenger.Id);
        var longAgo = DateTime.UtcNow.AddDays(-30);
        await api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == ride.Id || item.Id == open.Id).ExecuteUpdateAsync(setters => setters
            .SetProperty(item => item.Datum, longAgo.Date).SetProperty(item => item.Startzeit, longAgo).SetProperty(item => item.Endzeit, longAgo.AddHours(2))));
        await api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.AbgeschlossenAm, longAgo.AddHours(2))));
        await api.WithDbAsync(db => db.Teilstrecken.Where(item => item.FahrtId == ride.Id).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Startzeit, longAgo)));
        var (before, openBefore) = (await ReadRideAsync(ride.Id), await ReadRideAsync(open.Id));

        await api.WithScopeAsync(services => services.GetRequiredService<ITemporaryParticipantCleanupService>().CleanupAsync());

        // Only one-off passengers of completed rides.
        var cleaned = await ReadRideAsync(ride.Id);
        var (anna, bert) = (Only(cleaned, isRegular: false), Only(cleaned, isRegular: true));
        Assert.Equal(("Gelöschter", "Fahrgast", null, "Anonymisiert"), (anna.Vorname, anna.Nachname, anna.Telefonnummer, anna.Teilstrecken.Single().Abholadresse));
        AssertSame(Only(before, isRegular: true), bert);
        AssertSame(openBefore, await ReadRideAsync(open.Id));

        foreach (var status in new[] { "Offen", "Gespeichert" })
            await AssertRefusedAsync(HttpStatusCode.Conflict, "inzwischen gelöscht", await PutAsync(Edit(before) with { Fahrt = Edit(before).Fahrt with { Status = status } }, ride.Id));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "inzwischen gelöscht", await ChangeAsync(anna.Id, Edit(Only(before, isRegular: false))));
        AssertSame(cleaned, await ReadRideAsync(ride.Id));

        static FahrtTeilnehmerDto Only(FahrtenDto ride, bool isRegular) => ride.Teilnehmer.Single(item => item.FahrgastId.HasValue == isRegular);
    }

    // Somebody can tick off everybody long before the ride. Their data is needed until it is over, and seven days longer.
    [MariaDbTheory]
    [InlineData(null, true, "Anna")]
    // The times of a ride are local, the limit is not.
    [InlineData(30, true, "Anna")]
    [InlineData(-30, true, "Gelöschter")]
    // Without an end, the ride lasts an hour.
    [InlineData(30, false, "Anna")]
    [InlineData(-30, false, "Gelöschter")]
    public async Task DataIsKeptUntilSevenDaysAfterThePlannedEnd(int? minutes, bool hasEnd, string name)
    {
        var ride = await CreateRideAsync(Passenger("Anna"));
        await CheckOffAsync(ride.Teilnehmer[0].Id);
        if (minutes.HasValue)
        {
            var end = RideTimes.ToLocal(DateTime.UtcNow.AddDays(-7)).AddMinutes(minutes.Value);
            await MoveIntoThePastAsync([ride.Id], end.AddHours(-1), hasEnd);
        }

        await api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.AbgeschlossenAm, DateTime.UtcNow.AddDays(-30))));
        await api.WithScopeAsync(services => services.GetRequiredService<ITemporaryParticipantCleanupService>().CleanupAsync());

        Assert.Equal(name, (await ReadRideAsync(ride.Id)).Teilnehmer[0].Vorname);
    }

    // The ride was completed late.
    [MariaDbFact]
    public async Task DataIsKeptUntilSevenDaysAfterTheCompletion()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));
        await CheckOffAsync(ride.Teilnehmer[0].Id);
        await MoveIntoThePastAsync([ride.Id]);
        await api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.AbgeschlossenAm, DateTime.UtcNow.AddDays(-6))));

        await api.WithScopeAsync(services => services.GetRequiredService<ITemporaryParticipantCleanupService>().CleanupAsync());

        Assert.Equal("Anna", (await ReadRideAsync(ride.Id)).Teilnehmer[0].Vorname);
    }

    private Task<int> MoveIntoThePastAsync(IReadOnlyCollection<int> ids, DateTime? moved = null, bool hasEnd = true) => api.WithDbAsync(async db =>
    {
        var start = moved ?? RideTimes.LocalNow().AddDays(-30);
        await db.Teilstrecken.Where(item => ids.Contains(item.FahrtId)).ExecuteUpdateAsync(setters => setters
            .SetProperty(item => item.Startzeit, start).SetProperty(item => item.Terminzeit, (DateTime?)null).SetProperty(item => item.Endzeit, (DateTime?)null));
        return await db.Fahrten.Where(item => ids.Contains(item.Id)).ExecuteUpdateAsync(setters => setters
            .SetProperty(item => item.Datum, start.Date).SetProperty(item => item.Startzeit, start)
            .SetProperty(item => item.Endzeit, hasEnd ? start.AddHours(1) : null)
            .SetProperty(item => item.AbgeschlossenAm, DateTime.UtcNow.AddDays(-30)));
    });

    // The cleanup waits for the change and then looks at the ride again.
    [MariaDbFact]
    [Trait("Anforderung", "F13")]
    public async Task TheCleanupLeavesARideThatIsOpenedAgainAtThisMoment()
    {
        var rides = new[] { await CreateRideAsync(Passenger("Anna")), await CreateRideAsync(Passenger("Bert")) };
        var ids = rides.Select(ride => ride.Id).ToList();
        foreach (var ride in rides)
            await CheckOffAsync(ride.Teilnehmer[0].Id);
        await MoveIntoThePastAsync(ids);

        await api.WithDbAsync(async db =>
        {
            await using var change = await db.Database.BeginTransactionAsync();
            await db.Fahrten.Where(item => item.Id == ids[0]).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Status, "Offen"));
            var cleanup = api.WithScopeAsync(services => services.GetRequiredService<ITemporaryParticipantCleanupService>().CleanupAsync());
            await Task.WhenAny(cleanup, Task.Delay(500));
            await change.CommitAsync();
            return await cleanup;
        });

        Assert.Equal(["Anna", "Gelöschter"], (await Task.WhenAll(ids.Select(ReadRideAsync))).Select(ride => ride.Teilnehmer[0].Vorname));
    }

    // The names are gone for good, so the log has to say when and how many.
    [MariaDbFact]
    [Trait("Anforderung", "P6")]
    public async Task TheCleanupLeavesAProofOfWhatItRemoved()
    {
        await api.WithScopeAsync(services => services.GetRequiredService<ITemporaryParticipantCleanupService>().CleanupAsync());
        var before = await ProofsAsync();
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        foreach (var passenger in ride.Teilnehmer)
            await CheckOffAsync(passenger.Id);
        await MoveIntoThePastAsync([ride.Id]);

        await api.WithScopeAsync(services => services.GetRequiredService<ITemporaryParticipantCleanupService>().CleanupAsync());

        var proof = Assert.Single(await ProofsAsync(), item => before.All(earlier => earlier.Id != item.Id));
        Assert.Equal(("success", null, """{"temporaryParticipants":2,"failedRides":0}"""), (proof.Result, proof.UserId, proof.MetadataJson));

        // Nothing is left to remove.
        await api.WithScopeAsync(services => services.GetRequiredService<ITemporaryParticipantCleanupService>().CleanupAsync());
        Assert.Equal(before.Count + 1, (await ProofsAsync()).Count);
    }

    [MariaDbFact]
    [Trait("Anforderung", "P6")]
    public async Task ACleanupStartedByAnAdminIsInTheLogWithTheAccount()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));
        await CheckOffAsync(ride.Teilnehmer[0].Id);
        await MoveIntoThePastAsync([ride.Id]);

        using var response = await (await api.ClientAsync(TestAccounts.AdminA)).PostAsync("/api/v1/admin/cleanup/temporary-participants", null);

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        Assert.Equal(await api.WithDbAsync(db => db.Benutzer.Where(user => user.Email == TestAccounts.AdminA.Email).Select(user => (int?)user.Id).SingleAsync()),
            (await ProofsAsync()).Last().UserId);
    }

    private Task<List<AuditLog>> ProofsAsync() => api.WithDbAsync(db => db.AuditLogs.AsNoTracking()
        .Where(item => item.Action == "RETENTION_CLEANUP").OrderBy(item => item.Id).ToListAsync());

    [MariaDbFact]
    public async Task ARideThatCannotBeCleanedUpDoesNotStopTheOthers()
    {
        var rides = new[] { await CreateRideAsync(Passenger("Anna")), await CreateRideAsync(Passenger("Bert")) };
        var ids = rides.Select(ride => ride.Id).ToList();
        foreach (var ride in rides)
            await CheckOffAsync(ride.Teilnehmer[0].Id);
        await MoveIntoThePastAsync(ids);
        var trigger = $"CREATE TRIGGER TestRefusesOneCleanup BEFORE UPDATE ON FahrtTeilnehmer FOR EACH ROW IF OLD.FahrtId = {ids[0]} THEN SIGNAL SQLSTATE '45000'; END IF";
        await api.WithDbAsync(db => db.Database.ExecuteSqlRawAsync(trigger));
        try
        {
            Assert.Equal(1, await api.WithScopeAsync(services => services.GetRequiredService<ITemporaryParticipantCleanupService>().CleanupAsync()));
        }
        finally
        {
            await api.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("DROP TRIGGER TestRefusesOneCleanup"));
        }

        Assert.Equal(["Anna", "Gelöschter"], (await Task.WhenAll(ids.Select(ReadRideAsync))).Select(ride => ride.Teilnehmer[0].Vorname));
        var proof = (await ProofsAsync()).Last();
        Assert.Equal(("failure", """{"temporaryParticipants":1,"failedRides":1}"""), (proof.Result, proof.MetadataJson));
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

    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARegularPassengerInPlaceOfAOneOffOneIsNotCheckedOff(bool isWholeRide)
    {
        var (first, second) = (await AddRegularPassengerAsync(), await AddRegularPassengerAsync());
        var ride = await CreateRideAsync(Passenger("Anna") with { FahrgastId = first }, Passenger("Bert"));
        foreach (var passenger in ride.Teilnehmer)
            await CheckOffAsync(passenger.Id);
        var typed = Edit(ride.Teilnehmer[0]) with { FahrgastId = null, Vorname = "Dora", Nachname = "Andere" };
        var chosen = Edit(ride.Teilnehmer[1]) with { FahrgastId = second, Vorname = "Emil", Nachname = "Ausgewählt" };

        if (isWholeRide)
            await SaveAsync(Edit(ride) with { Teilnehmer = [typed, chosen] }, ride.Id);
        else
            foreach (var changed in new[] { typed, chosen })
                await ReadAnswerAsync(await ChangeAsync(changed.Id!.Value, changed));

        var saved = await ReadRideAsync(ride.Id);
        Assert.All(saved.Teilnehmer, passenger => Assert.Equal((false, null), (passenger.IstAbgehakt, passenger.AbgehaktAm)));
        Assert.Equal("Offen", saved.Status);
    }

    // Not a corrected name: the regular passenger was chosen from the list. The form has one field for the whole
    // name, so it cannot know where the last name begins.
    [MariaDbTheory]
    [InlineData("Bert", "Maria Testgast", false)]
    [InlineData("Anna", "Testgast", false)]
    [InlineData("Anna", "Maria Testgast", true)]
    [InlineData("Anna Maria", "Testgast", true)]
    [InlineData("anna maria ", "Testgast", true)]
    public async Task ARegularPassengerWithAnotherNameIsSomebodyElse(string firstName, string lastName, bool isSamePerson)
    {
        // The master data may have been entered with spaces around the name.
        var regular = await AddRegularPassengerAsync(firstName, lastName);
        var ride = await CreateRideAsync(Passenger("Anna") with { Nachname = "Maria Testgast" });
        await CheckOffAsync(ride.Teilnehmer[0].Id);

        // Only the id counts, also if the name in the request is still the old one.
        var saved = await SaveAsync(Edit(ride) with { Teilnehmer = [Edit(ride.Teilnehmer[0]) with { FahrgastId = regular }] }, ride.Id);

        Assert.Equal((firstName, isSamePerson, isSamePerson ? "Abgeschlossen" : "Offen"), (saved.Teilnehmer[0].Vorname, saved.Teilnehmer[0].IstAbgehakt, saved.Status));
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
        // The departure is a clock time and the last use a moment.
        Assert.Equal(RideTimes.ToUtc(recent.Startzeit), await LastUseAsync());

        var later = NextStart();
        var request = Edit(recent);
        await SaveAsync(new UpdateFahrtRequest(request.Fahrt with { Datum = later.Date, Startzeit = later, Endzeit = later.AddHours(2) },
            [request.Teilnehmer[0] with { Startzeit = later }]), recent.Id);
        Assert.Equal(RideTimes.ToUtc(later), await LastUseAsync());

        var passenger = new { Vorname = "Testgast", Nachname = "Neuer Name", Adresse = "Teststraße 2, 00000 Testort", Aktiv = true };
        using var changed = await (await DispatcherAsync()).PutAsJsonAsync($"/api/v1/passengers/{regular}", passenger);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, changed);
        Assert.Equal(RideTimes.ToUtc(later), await LastUseAsync());

        // Somebody who is made active again must not be deactivated right away.
        foreach (var longAgo in new DateTime?[] { null, DateTime.UtcNow.AddDays(-90) })
        {
            await api.WithDbAsync(db => db.Fahrgaeste.Where(item => item.Id == regular).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.LetzteNutzung, longAgo)));
            using var activated = await (await DispatcherAsync()).PutAsJsonAsync($"/api/v1/passengers/{regular}", passenger);
            await ApiAssert.StatusAsync(HttpStatusCode.OK, activated);
            Assert.True(await LastUseAsync() > DateTime.UtcNow.AddMinutes(-5));
        }
    }

    // A regular passenger who is not active cannot be chosen any more.
    [MariaDbFact]
    public async Task OnlyRegularPassengersWithoutARecentRideAreDeactivated()
    {
        var (travelling, gone) = (await AddRegularPassengerAsync(), await AddRegularPassengerAsync());
        await api.WithDbAsync(db => db.Fahrgaeste.Where(item => item.Id == travelling || item.Id == gone).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.LetzteNutzung, DateTime.UtcNow.AddDays(-90))));
        await CreateRideAsync(Passenger("Anna") with { FahrgastId = travelling });

        // Somebody is saving another ride with this passenger. The cleanup must not wait for that, or both can block each other.
        await api.WithDbAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT Id FROM Fahrgaeste WHERE Id = {travelling} FOR UPDATE");
            await CleanupService(api.Host.Services.GetRequiredService<IServiceScopeFactory>()).DeactivateOldFahrgaeste().WaitAsync(TimeSpan.FromSeconds(10));
            return true;
        });

        Assert.Equal([travelling], await api.WithDbAsync(db => db.Fahrgaeste.Where(item => (item.Id == travelling || item.Id == gone) && item.Aktiv).Select(item => item.Id).ToListAsync()));
    }

    // An error that leaves a background service stops the whole backend.
    [Fact]
    public async Task TheCleanupGoesOnWhenTheDatabaseIsNotAvailable()
    {
        var database = new UnavailableDatabase();
        using var service = CleanupService(database);

        await service.StartAsync(CancellationToken.None);
        await database.SecondCall.WaitAsync(TimeSpan.FromSeconds(10));
        await service.StopAsync(CancellationToken.None);

        Assert.False(service.ExecuteTask!.IsFaulted);
    }

    private static FahrgastCleanupService CleanupService(IServiceScopeFactory database)
        => new(database, NullLogger<FahrgastCleanupService>.Instance) { Interval = TimeSpan.FromMilliseconds(1) };

    private sealed class UnavailableDatabase : IServiceScopeFactory
    {
        private readonly TaskCompletionSource secondCall = new();
        private int calls;

        public Task SecondCall => secondCall.Task;

        public IServiceScope CreateScope()
        {
            if (Interlocked.Increment(ref calls) == 2)
                secondCall.SetResult();
            throw new InvalidOperationException("Test");
        }
    }

    // Otherwise the cleanup would deactivate somebody who has just been entered from an old ride.
    [MariaDbTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ANewRegularPassengerCountsAsUsed(bool isOldRide)
    {
        var ride = await CreateRideAsync(Passenger("Anna"));
        var start = isOldRide ? new DateTime(2020, 1, 1, 9, 0, 0) : ride.Startzeit;
        await api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(setters => setters
            .SetProperty(item => item.Datum, start.Date).SetProperty(item => item.Startzeit, start).SetProperty(item => item.Endzeit, start.AddHours(2))));
        var before = DateTime.UtcNow.AddSeconds(-1);

        var passenger = Edit(ride.Teilnehmer[0]) with { Startzeit = start, AlsStammgastSpeichern = true };
        var regular = (await ReadAnswerAsync(await ChangeAsync(ride.Teilnehmer[0].Id, passenger))).Teilnehmer[0].FahrgastId;

        var lastUse = await api.WithDbAsync(db => db.Fahrgaeste.Where(item => item.Id == regular).Select(item => item.LetzteNutzung).SingleAsync());
        if (isOldRide)
            Assert.InRange(lastUse!.Value, before, DateTime.UtcNow);
        else
            Assert.Equal(RideTimes.ToUtc(start), lastUse);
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
            using var deleted = await (await DispatcherAsync()).DeleteAsync($"/api/v1/passengers/{regular}?confirmPlannedRides=true");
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
        AssertSameContent(before with { Teilnehmer = [gone, before.Teilnehmer[1] with { Telefonnummer = "+49 000 222" }] }, saved);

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
        using (var deleted = await (await DispatcherAsync()).DeleteAsync($"/api/v1/passengers/{regular}?confirmPlannedRides=true"))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, deleted);
        var before = await ReadRideAsync(ride.Id);

        await AssertRefusedAsync(HttpStatusCode.Conflict, "nicht mehr aktiv", await PutAsync(request, ride.Id));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "nicht mehr aktiv", await ChangeAsync(ride.Teilnehmer[0].Id, request.Teilnehmer[0]));
        var other = await CreateRideAsync(Passenger("Bert"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "nicht mehr aktiv", await AddAsync(other.Id, request.Teilnehmer[0] with { Startzeit = other.Startzeit }));

        AssertSame(before, await ReadRideAsync(ride.Id));
        AssertSame(other, await ReadRideAsync(other.Id));
    }

    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeletingARegularPassengerAlsoEmptiesARowThatWasLinkedLater(bool isChosen)
    {
        var chosen = await AddRegularPassengerAsync();
        var ride = await CreateRideAsync(Passenger("Anna") with { Hilfsmittel = "Rollator" }, Passenger("Bert") with { Hilfsmittel = "Rollstuhl" });
        var request = Edit(ride);
        var anna = isChosen ? request.Teilnehmer[0] with { FahrgastId = chosen } : request.Teilnehmer[0] with { AlsStammgastSpeichern = true };
        var regular = (await SaveAsync(request with { Teilnehmer = [anna, request.Teilnehmer[1]] }, ride.Id)).Teilnehmer[0].FahrgastId;

        using var deleted = await (await DispatcherAsync()).DeleteAsync($"/api/v1/passengers/{regular}?confirmPlannedRides=true");
        await ApiAssert.StatusAsync(HttpStatusCode.OK, deleted);

        var after = (await ReadRideAsync(ride.Id)).Teilnehmer;
        Assert.Equal(("", "", null), (after[0].Teilstrecken.Single().Abholadresse, after[0].Teilstrecken.Single().Zieladresse, after[0].Hilfsmittel));
        AssertSame(ride.Teilnehmer[1], after[1]);
    }

    // The form knows only the first route segment.
    [MariaDbFact]
    public async Task FurtherRouteSegmentsStayAsTheyWere()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));
        var way = ride.Teilnehmer[0].Teilstrecken.Single();
        // Stored later, but earlier on the way.
        await api.WithDbAsync(async db =>
        {
            await db.Teilstrecken.Where(item => item.Id == way.Id).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Startzeit, ride.Startzeit.AddMinutes(60)));
            db.Teilstrecken.Add(new Teilstrecke { FahrtId = ride.Id, FahrtTeilnehmerId = ride.Teilnehmer[0].Id, Abholadresse = "Hin ab", Zieladresse = "Hin an", Startzeit = ride.Startzeit, Reihenfolge = 7 });
            return await db.SaveChangesAsync();
        });
        var before = (await ReadRideAsync(ride.Id)).Teilnehmer[0];

        var saved = await SaveAsync(Edit(ride) with { Teilnehmer = [Edit(ride.Teilnehmer[0]) with { Abholadresse = "Andere Abholstelle", Zieladresse = "Hin an" }] }, ride.Id);

        Assert.Equal("Hin ab", before.Teilstrecken[0].Abholadresse);
        AssertSame(before with { Teilstrecken = [before.Teilstrecken[0] with { Abholadresse = "Andere Abholstelle" }, before.Teilstrecken[1]] }, saved.Teilnehmer[0]);
    }

    // Old rides have the address only with the passenger.
    [MariaDbFact]
    public async Task AnOldRideWithoutRouteSegmentsCanBeSaved()
    {
        var regular = await AddRegularPassengerAsync();
        var ride = await CreateRideAsync(Passenger("Anna") with { FahrgastId = regular }, Passenger("Bert"));
        await api.WithDbAsync(db => db.Teilstrecken.Where(item => item.FahrtId == ride.Id).ExecuteDeleteAsync());

        var saved = await SaveAsync(Edit(ride), ride.Id);

        Assert.Equal([("Abholstelle Anna", regular), ("Abholstelle Bert", null)],
            saved.Teilnehmer.Select(item => item.Teilstrecken.Single()).Select(item => (item.Abholadresse, item.FahrgastId)));
    }

    [MariaDbFact]
    public async Task ACorrectionOfTheCaseIsSaved()
    {
        var ride = await CreateRideAsync(Passenger("anna"));

        var saved = await SaveAsync(Edit(ride) with { Teilnehmer = [Edit(ride.Teilnehmer[0]) with { Vorname = "Anna" }] }, ride.Id);

        Assert.Equal("Anna", saved.Teilnehmer[0].Vorname);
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
        await api.WithDbAsync(db => db.Fahrzeuge.Where(item => item.Id == vehicle).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Kapazitaet, 2)));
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
        AssertSameContent(before with { AnzahlFahrgaeste = 3, Teilnehmer = [.. before.Teilnehmer, saved.Teilnehmer[2]], Belegung = saved.Belegung }, saved);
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
        AssertSameContent(before with { Teilnehmer = [before.Teilnehmer[0], changed], Belegung = saved.Belegung }, saved);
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

        AssertSameContent(before with { AnzahlFahrgaeste = 2, Teilnehmer = [before.Teilnehmer[1], before.Teilnehmer[2]], Belegung = saved.Belegung }, saved);
        AssertSame(saved, await ReadRideAsync(ride.Id));
    }

    [MariaDbFact]
    public async Task TheAddressDecidesWhoIsChangedAndNotTheIdInTheText()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        var (anna, bert) = (ride.Teilnehmer[0], ride.Teilnehmer[1]);

        var changed = await ReadAnswerAsync(await ChangeAsync(anna.Id, Edit(anna) with { Id = bert.Id, Telefonnummer = "+49 000 222" }));
        AssertSameContent(ride with { Teilnehmer = [anna with { Telefonnummer = "+49 000 222" }, bert] }, changed);

        var added = await ReadAnswerAsync(await AddAsync(ride.Id, Passenger("Cora") with { Id = bert.Id, Startzeit = ride.Startzeit.AddMinutes(30) }));
        Assert.Equal(["Anna", "Bert", "Cora"], added.Teilnehmer.Select(item => item.Vorname));
        AssertSame(bert, added.Teilnehmer[1]);
    }

    [MariaDbFact]
    public async Task TheLogNamesThePassenger()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));
        var bert = (await ReadAnswerAsync(await AddAsync(ride.Id, Passenger("Bert") with { Startzeit = ride.Startzeit.AddMinutes(5) }))).Teilnehmer[1];
        await ReadAnswerAsync(await ChangeAsync(bert.Id, Edit(bert) with { Telefonnummer = "+49 000 222" }));
        await ReadAnswerAsync(await RemoveAsync(bert.Id));

        var log = await api.WithDbAsync(db => db.AuditLogs.Where(item => item.EntityType == "Ride" && item.EntityId == ride.Id.ToString() && item.Action.StartsWith("Passenger"))
            .OrderBy(item => item.Id).Select(item => new { item.Action, item.MetadataJson }).ToListAsync());
        Assert.Equal(["PassengerAdded", "PassengerUpdated", "PassengerRemoved"], log.Select(item => item.Action));
        Assert.All(log, item => Assert.Contains($"\"participantId\":{bert.Id},", item.MetadataJson));
    }

    [MariaDbFact]
    public async Task TheStatusFollowsFromTheRemainingPassengers()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        await CheckOffAsync(ride.Teilnehmer[0].Id);
        // The moment of completion goes with the status, whichever way it changes.
        Task<DateTime?> CompletedAtAsync() => api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == ride.Id).Select(item => item.AbgeschlossenAm).SingleAsync());

        Assert.Equal("Abgeschlossen", (await ReadAnswerAsync(await RemoveAsync(ride.Teilnehmer[1].Id))).Status);
        var completedAt = await CompletedAtAsync();
        Assert.NotNull(completedAt);
        Assert.Equal("Offen", (await ReadAnswerAsync(await AddAsync(ride.Id, Passenger("Cora")))).Status);
        Assert.Null(await CompletedAtAsync());

        var request = Edit(await ReadRideAsync(ride.Id));
        var saved = await SaveAsync(request with { Teilnehmer = [.. request.Teilnehmer.Where(item => item.Id == ride.Teilnehmer[0].Id)] }, ride.Id);
        Assert.Equal((1, "Abgeschlossen"), (saved.Teilnehmer.Count, saved.Status));
        var completedAgain = await CompletedAtAsync();
        Assert.True(completedAgain >= completedAt);
        // Saving it again does not complete it again.
        await SaveAsync(Edit(saved) with { Fahrt = Edit(saved).Fahrt with { Bemerkung = "Später ergänzt" } }, ride.Id);
        Assert.Equal(completedAgain, await CompletedAtAsync());
    }

    [MariaDbFact]
    public async Task AThemeRideStaysOne()
    {
        var theme = Request(NextStart(), Passenger("Anna"));
        using var created = await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", theme with { Fahrt = theme.Fahrt with { Fahrttyp = "theme" } });
        var ride = await ReadAnswerAsync(created);

        Assert.Equal("Themenfahrt", (await ReadAnswerAsync(await AddAsync(ride.Id, Passenger("Bert")))).Status);
        Assert.Equal("Themenfahrt", (await SaveAsync(Edit(await ReadRideAsync(ride.Id)), ride.Id)).Status);
        foreach (var passenger in (await ReadRideAsync(ride.Id)).Teilnehmer)
            await CheckOffAsync(passenger.Id);
        Assert.Equal("Abgeschlossen", (await ReadRideAsync(ride.Id)).Status);
        await CheckOffAsync(ride.Teilnehmer[0].Id, isChecked: false);
        Assert.Equal("Themenfahrt", (await ReadRideAsync(ride.Id)).Status);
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
        // A check mark used to set the end, sometimes to a time before the start.
        await api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Endzeit, ride.Startzeit.AddHours(-1))));
        await ReadAnswerAsync(await AddAsync(ride.Id, Passenger("Dora") with { Startzeit = ride.Startzeit }));
        // But not without a seat.
        await api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.FahrzeugId, vehicle)));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "mehr als 3", await AddAsync(ride.Id, Passenger("Emil") with { Startzeit = ride.Startzeit }));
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
            ("Abholzeit von Cora Testgast darf nicht vor der Abfahrt", Passenger("Cora") with { Startzeit = ride.Startzeit.AddMinutes(-1) }),
            ("nach dem Ende der Fahrt", Passenger("Cora") with { Startzeit = ride.Endzeit!.Value.AddMinutes(1) }),
            ("nicht vor der Abholzeit", Passenger("Cora") with { Startzeit = ride.Startzeit.AddMinutes(10), Endzeit = ride.Startzeit.AddMinutes(5) }),
            ("vor der Abfahrt", Passenger("Cora") with { Endzeit = ride.Startzeit.AddMinutes(-1) }),
            ("Termin- bzw. Ankunftszeit von Cora Testgast darf nicht vor der Abfahrt", Passenger("Cora") with { Terminzeit = ride.Startzeit.AddMinutes(-1) }),
            ("nach dem Ende der Fahrt", Passenger("Cora") with { Endzeit = ride.Endzeit!.Value.AddMinutes(1) }),
            ("nach dem Einstieg", Passenger("Cora") with { Startzeit = ride.Startzeit.AddMinutes(10), Endzeit = ride.Startzeit.AddMinutes(10) }),
            ("höchstens 200 Zeichen", Passenger("Cora") with { Hilfsmittel = new string('x', 201) }),
            ("nur einmal", Passenger("Cora") with { FahrgastId = regular }),
            ("fehlt die Abholzeit", Passenger("Cora") with { Rueckfahrt = new CreateRueckfahrtDto("Testziel", "Abholstelle Cora", null, null) }),
            ("Abholort und Ziel", Passenger("Cora") with { Rueckfahrt = new CreateRueckfahrtDto(" ", "", ride.Startzeit.AddMinutes(30), null) }),
            ("nach der Ankunft der Hinfahrt", Passenger("Cora") with { Startzeit = ride.Startzeit.AddMinutes(30), Rueckfahrt = new CreateRueckfahrtDto("Testziel", "Abholstelle Cora", ride.Startzeit.AddMinutes(20), null) })
        ];

        foreach (var (reason, passenger) in cases)
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, reason, await PutAsync(Edit(ride) with { Teilnehmer = [Edit(ride.Teilnehmer[0]), passenger with { Id = bert.Id }] }, ride.Id));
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

        const string full = "mehr als 2 Fahrgastplätze";
        var companion = Edit(ride.Teilnehmer[0]) with { HatBegleitperson = true };
        await AssertRefusedAsync(HttpStatusCode.BadRequest, full, await AddAsync(ride.Id, Passenger("Cora")));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, full, await ChangeAsync(ride.Teilnehmer[0].Id, companion));
        await ReadAnswerAsync(await ChangeAsync(ride.Teilnehmer[0].Id, Edit(ride.Teilnehmer[0]) with { Hilfsmittel = "Rollator" }));

        // Somebody who gets out makes room for the next one, and for nobody before that.
        var change = ride.Startzeit.AddHours(1);
        var saved = await ReadAnswerAsync(await ChangeAsync(ride.Teilnehmer[0].Id, Edit(ride.Teilnehmer[0]) with { Endzeit = change }));
        Assert.Equal([1, 2, 1], saved.Belegung!.Abschnitte.Select(section => section.Belegt));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, full, await AddAsync(ride.Id, Passenger("Cora") with { Startzeit = change.AddMinutes(-1) }));
        saved = await ReadAnswerAsync(await AddAsync(ride.Id, Passenger("Cora") with { Startzeit = change }));
        Assert.Equal((3, 2), (saved.AnzahlFahrgaeste, saved.Belegung!.MaximaleBelegung));
        AssertSame(saved, await ReadRideAsync(ride.Id));

        // The same in a draft.
        await SaveAsync(Edit(saved) with { Fahrt = Edit(saved).Fahrt with { Status = "Gespeichert" } }, ride.Id);
        await AssertRefusedAsync(HttpStatusCode.BadRequest, full, await AddAsync(ride.Id, Passenger("Dora")));

        ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        var smaller = await AddVehicleAsync(capacity: 1);
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "mehr als 1 Fahrgastplätze", await PutAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrzeugId = smaller } }, ride.Id));
        var tooMany = Request(NextStart(), Passenger("Anna"), Passenger("Bert"));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "mehr als 1 Fahrgastplätze", await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", tooMany with { Fahrt = tooMany.Fahrt with { FahrzeugId = smaller } }));
    }

    // The form shows two of two seats taken. What is missing is the name of the third passenger.
    [MariaDbTheory]
    [InlineData("Offen", "Vorname und Nachname")]
    [InlineData("Gespeichert", "mehr als 2 Fahrgastplätze")]
    public async Task AnIncompletePassengerInAFullRideIsNamedBeforeTheSeats(string status, string expected)
    {
        var request = Request(NextStart(), Passenger("Anna"), Passenger("Bert"), Passenger("") with { Nachname = "", Abholadresse = "" });
        request = request with { Fahrt = request.Fahrt with { Status = status, FahrzeugId = await AddVehicleAsync(capacity: 2) } };

        await AssertRefusedAsync(HttpStatusCode.BadRequest, expected, await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", request));
    }

    // The seat of somebody whose way back has no time yet is free for the next passenger, as in the preview of the form.
    [MariaDbFact]
    public async Task ADraftWithAWayBackWithoutATimeCanBeSaved()
    {
        var start = NextStart();
        var change = start.AddMinutes(30);
        var anna = Passenger("Anna") with { Endzeit = change, Rueckfahrt = new CreateRueckfahrtDto("Testziel", "Abholstelle Anna", null, null) };
        var request = Request(start, anna, Passenger("Bert"));
        request = new CreateFahrtRequest(request.Fahrt with { Status = "Gespeichert", FahrzeugId = await AddVehicleAsync(capacity: 1) },
            [request.Teilnehmer[0], request.Teilnehmer[1] with { Startzeit = change }]);

        var draft = await ReadRideAsync((await ReadAnswerAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", request))).Id);
        Assert.Equal((2, 1), (draft.Teilnehmer[0].Teilstrecken.Count, draft.Belegung!.MaximaleBelegung));
        AssertSame(draft, await SaveAsync(Edit(draft), draft.Id));

        // With a time it needs the seat that Bert has.
        var form = Edit(draft);
        var wayBack = form.Teilnehmer[0].Rueckfahrt! with { Startzeit = change.AddMinutes(30) };
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "mehr als 1",
            await PutAsync(form with { Teilnehmer = [form.Teilnehmer[0] with { Rueckfahrt = wayBack }, form.Teilnehmer[1]] }, draft.Id));
    }

    // Without an end the ride lasts until its last time, for one passenger as for the whole ride, but not
    // into the day after next.
    [MariaDbFact]
    public async Task ARideWithoutAnEndGrowsWithOnePassengerToo()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));
        ride = await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { Status = "Gespeichert", Endzeit = null } }, ride.Id);
        var bert = Passenger("Bert") with { Startzeit = ride.Startzeit.AddHours(5) };
        var tooLate = bert with { Startzeit = ride.Datum.AddDays(2) };

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "außerhalb des zulässigen Fahrtdatums", await PutAsync(Edit(ride) with { Teilnehmer = [.. Edit(ride).Teilnehmer, tooLate] }, ride.Id));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "außerhalb des zulässigen Fahrtdatums", await AddAsync(ride.Id, tooLate));
        var saved = await ReadAnswerAsync(await AddAsync(ride.Id, bert));
        Assert.Equal((null, bert.Startzeit!.Value.AddHours(1)), (saved.Endzeit, saved.GeplantesEnde));
        AssertSame(saved, await SaveAsync(Edit(saved), ride.Id));
    }

    // Rides planned before the seats were checked can have too many passengers.
    [MariaDbFact]
    public async Task AnOverbookedRideCanBeChangedButNotFilledFurther()
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
        var vehicle = await AddVehicleAsync(capacity: 1);
        await api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.FahrzeugId, vehicle)));
        var request = Edit(await ReadRideAsync(ride.Id));
        var companion = request.Teilnehmer[0] with { HatBegleitperson = true };

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "mehr als 1", await AddAsync(ride.Id, Passenger("Cora")));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "mehr als 1", await ChangeAsync(ride.Teilnehmer[0].Id, companion));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "mehr als 1", await PutAsync(request with { Teilnehmer = [companion, request.Teilnehmer[1]] }, ride.Id));

        await ReadAnswerAsync(await ChangeAsync(ride.Teilnehmer[0].Id, request.Teilnehmer[0] with { Telefonnummer = "+49 000 999" }));
        await SaveAsync(request with { Fahrt = request.Fahrt with { Bemerkung = "Neu" } }, ride.Id);
        Assert.Equal(1, (await ReadAnswerAsync(await RemoveAsync(ride.Teilnehmer[0].Id))).Belegung!.MaximaleBelegung);
    }

    [MariaDbTheory]
    [InlineData("Offen")]
    [InlineData("Gespeichert")]
    public async Task AnOverbookedPartOfTheRideIsNoReasonToOverbookAnother(string status)
    {
        var ride = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"), Passenger("Cora"));
        var change = ride.Startzeit.AddMinutes(30);
        await SaveAsync(Edit(ride) with { Teilnehmer = [.. Edit(ride).Teilnehmer.Select((passenger, index) => index < 2 ? passenger with { Startzeit = ride.Startzeit, Endzeit = change } : passenger with { Startzeit = change })] }, ride.Id);
        var vehicle = await AddVehicleAsync(capacity: 1);
        await api.WithDbAsync(db => db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.FahrzeugId, vehicle).SetProperty(item => item.Status, status)));
        ride = await ReadRideAsync(ride.Id);
        var request = Edit(ride);
        var dora = Passenger("Dora") with { Startzeit = change };

        Assert.Equal([2, 1], ride.Belegung!.Abschnitte.Select(section => section.Belegt));
        AssertSame(ride, await SaveAsync(request, ride.Id));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "mehr als 1", await PutAsync(request with { Teilnehmer = [.. request.Teilnehmer, dora] }, ride.Id));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "mehr als 1", await AddAsync(ride.Id, dora));
        // Bert stays longer now.
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "mehr als 1", await ChangeAsync(ride.Teilnehmer[1].Id, request.Teilnehmer[1] with { Endzeit = null }));
        AssertSame(ride, await ReadRideAsync(ride.Id));
    }

    // The request has only the first route segment of a passenger. The others stay, and they need a seat too.
    [MariaDbFact]
    public async Task FurtherRouteSegmentsNeedASeatToo()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));
        var vehicle = await AddVehicleAsync(capacity: 1);
        var (leaves, returns) = (ride.Startzeit.AddMinutes(20), ride.Startzeit.AddMinutes(60));
        await api.WithDbAsync(async db =>
        {
            await db.Fahrten.Where(item => item.Id == ride.Id).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.FahrzeugId, vehicle));
            await db.Teilstrecken.Where(item => item.FahrtId == ride.Id).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Startzeit, ride.Startzeit).SetProperty(item => item.Endzeit, leaves));
            db.Teilstrecken.Add(new Teilstrecke { FahrtId = ride.Id, FahrtTeilnehmerId = ride.Teilnehmer[0].Id, Abholadresse = "Zurück ab", Zieladresse = "Zurück an", Startzeit = returns, Reihenfolge = 2 });
            return await db.SaveChangesAsync();
        });
        ride = await ReadRideAsync(ride.Id);
        var request = Edit(ride);
        var bert = Passenger("Bert") with { Startzeit = returns };

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "mehr als 1", await PutAsync(request with { Teilnehmer = [.. request.Teilnehmer, bert] }, ride.Id));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "mehr als 1", await AddAsync(ride.Id, bert));
        var saved = await SaveAsync(request with { Teilnehmer = [.. request.Teilnehmer, bert with { Startzeit = leaves, Endzeit = returns }] }, ride.Id);

        // Now with one more in the second segment of Anna, who then wants to bring somebody.
        await api.WithDbAsync(db => db.Fahrzeuge.Where(item => item.Id == vehicle).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Kapazitaet, 2)));
        await ReadAnswerAsync(await ChangeAsync(saved.Teilnehmer[1].Id, Edit(saved.Teilnehmer[1]) with { Startzeit = returns, Endzeit = null }));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "mehr als 2", await ChangeAsync(saved.Teilnehmer[0].Id, Edit(saved.Teilnehmer[0]) with { HatBegleitperson = true }));
    }

    // One of them has to wait for the other, also if the passenger is changed without the rest of the ride.
    [MariaDbFact]
    public async Task SeatsAreNotTakenAwayWhileSomebodyIsAdded()
    {
        for (var round = 0; round < 10; round++)
        {
            var id = await AddVehicleAsync(capacity: 2);
            var vehicle = await api.WithDbAsync(db => db.Fahrzeuge.SingleAsync(item => item.Id == id));
            var ride = await CreateRideAsync(Passenger("Anna"));
            await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrzeugId = id } }, ride.Id);
            var smaller = new UpdateFahrzeugRequest(vehicle.Kennzeichen, vehicle.Bezeichnung, 1, vehicle.Kilometerstand, vehicle.Betriebsaufnahme, vehicle.InitiativeId, null, vehicle.Status);

            var codes = await TogetherAsync((await DispatcherAsync()).PutAsJsonAsync($"/api/v1/vehicles/{id}", smaller), AddAsync(ride.Id, Passenger("Bert")));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.BadRequest], codes);
            var after = (await ReadRideAsync(ride.Id)).Belegung!;
            Assert.True(after.MaximaleBelegung <= after.Kapazitaet);
        }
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
        // The form leaves a missing last name empty.
        saved = await ReadAnswerAsync(await ChangeAsync(saved.Teilnehmer[0].Id, Passenger("Max") with { Nachname = "", Abholadresse = "", Zieladresse = "" }));
        Assert.Equal(("Max", ""), (saved.Teilnehmer[0].Vorname, saved.Teilnehmer[0].Nachname));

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

        // First without the entry of the new regular passenger, then without the one of the ride.
        foreach (var (action, call) in calls.Prepend(("Created", calls[0].Call)))
        {
            using var response = await api.WithoutLogEntryAsync(action, call);
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            AssertSame(before, await ReadRideAsync(ride.Id));
        }

        Assert.Equal(regulars, await api.WithDbAsync(db => db.Fahrgaeste.CountAsync()));
    }

    [MariaDbFact]
    public async Task ARideIsDeletedCompletelyOrNotAtAll()
    {
        var regular = await AddRegularPassengerAsync();
        var other = await CreateRideAsync(Passenger("Anna") with { FahrgastId = regular });
        var ride = await CreateRideAsync(Passenger("Anna") with { FahrgastId = regular }, Passenger("Bert"));
        other = await ReadRideAsync(other.Id);

        using (var refused = await api.WithoutLogEntryAsync("Deleted", () => DeleteAsync(ride.Id)))
            Assert.Equal(HttpStatusCode.InternalServerError, refused.StatusCode);
        AssertSame(ride, await ReadRideAsync(ride.Id));

        using (var deleted = await DeleteAsync(ride.Id))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, deleted);
        Assert.Equal((0, 0, 1), await api.WithDbAsync(async db => (
            await db.FahrtTeilnehmer.CountAsync(item => item.FahrtId == ride.Id),
            await db.Teilstrecken.CountAsync(item => item.FahrtId == ride.Id),
            await db.AuditLogs.CountAsync(item => item.Action == "Deleted" && item.EntityId == ride.Id.ToString()))));
        AssertSame(other, await ReadRideAsync(other.Id));
    }

    // A double click, or two people at work. What is based on the same version is saved only once.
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
            var version = (await ReadRideAsync(ride.Id)).Version;
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], await TogetherAsync(PutAsync(request, ride.Id, version: version), PutAsync(request, ride.Id, version: version)));
            Assert.Equal(3, (await ReadRideAsync(ride.Id)).AnzahlFahrgaeste);
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.NotFound], await TogetherAsync(RemoveAsync(anna), RemoveAsync(anna)));
            version = (await ReadRideAsync(ride.Id)).Version;
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], await TogetherAsync(AddAsync(ride.Id, Passenger("Dora"), version), AddAsync(ride.Id, Passenger("Emil"), version)));
            foreach (var passenger in (await ReadRideAsync(ride.Id)).Teilnehmer.Skip(2))
                await ReadAnswerAsync(await RemoveAsync(passenger.Id));
            var remaining = await ReadRideAsync(ride.Id);
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], await TogetherAsync(remaining.Teilnehmer.Select(passenger => RemoveAsync(passenger.Id, remaining.Version)).ToArray()));
        }
    }

    [MariaDbFact]
    public async Task AssigningAndDeletingWaitForOtherChanges()
    {
        var driver = api.Data.DriverIds[TestAccounts.FahrerA.Key];
        for (var round = 0; round < 10; round++)
        {
            // The check mark is refused if the ride got its driver first.
            var assigned = await CreateRideAsync(Passenger("Anna"));
            var codes = await TogetherAsync(CheckAsync(assigned.Teilnehmer[0].Id), AssignAsync(assigned.Id, $"driver/{driver}"));
            Assert.Equal(HttpStatusCode.OK, codes[0]);
            Assert.Equal(codes[1] == HttpStatusCode.OK ? "Abgeschlossen" : "Zugewiesen", (await ReadRideAsync(assigned.Id)).Status);

            // The driver is too late if the last passenger is checked off first.
            var registered = await CreateRideAsync(Passenger("Anna"));
            Assert.Equal(HttpStatusCode.OK, (await TogetherAsync(CheckAsync(registered.Teilnehmer[0].Id), RegisterAsync(registered.Id)))[0]);
            var after = await ReadRideAsync(registered.Id);
            Assert.Equal(after.Teilnehmer[0].IstAbgehakt ? "Abgeschlossen" : "Zugewiesen", after.Status);

            var deleted = await CreateRideAsync(Passenger("Anna"), Passenger("Bert"));
            var deletion = DeleteAsync(deleted.Id);
            codes = await TogetherAsync(PutAsync(Edit(deleted), deleted.Id), CheckAsync(deleted.Teilnehmer[0].Id),
                AddAsync(deleted.Id, Passenger("Cora")), AssignAsync(deleted.Id, $"driver/{driver}"), AssignAsync(deleted.Id, $"vehicle/{api.Data.VehicleA}"));
            Assert.All(codes, code => Assert.Contains(code, new[] { HttpStatusCode.OK, HttpStatusCode.NotFound, HttpStatusCode.Conflict }));
            using var answer = await deletion;
            Assert.Contains(answer.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict });
            Assert.Equal(answer.StatusCode == HttpStatusCode.Conflict, await api.WithDbAsync(db => db.Fahrten.AnyAsync(ride => ride.Id == deleted.Id)));
        }
    }

    // The regular passenger is entered again in one ride, so the request does not say who it is, and chosen in the other.
    [MariaDbFact]
    public async Task TwoRidesWithTheSameRegularPassengerDoNotWaitForEachOther()
    {
        var regular = await AddRegularPassengerAsync();
        var vehicle = await AddVehicleAsync(capacity: 8);
        var (first, second) = (await CreateRideAsync(Passenger("Anna") with { FahrgastId = regular }), await CreateRideAsync(Passenger("Anna") with { FahrgastId = regular }));
        var stored = await api.WithDbAsync(db => db.Fahrgaeste.AsNoTracking().SingleAsync(item => item.Id == regular));
        var again = Passenger(stored.Vorname) with { Nachname = stored.Nachname, Adresse = stored.Adresse, Telefonnummer = stored.Telefonnummer, AlsStammgastSpeichern = true };
        var (entered, chosen) = (Edit(first) with { Teilnehmer = [again] }, Edit(second));
        (entered, chosen) = (entered with { Fahrt = entered.Fahrt with { FahrzeugId = vehicle } }, chosen with { Fahrt = chosen.Fahrt with { FahrzeugId = vehicle } });

        for (var round = 0; round < 20; round++)
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK], await TogetherAsync(PutAsync(entered, first.Id), PutAsync(chosen, second.Id)));
    }

    // The deletion writes the same rows, in another order. One of the two has to wait before it writes anything.
    [MariaDbFact]
    public async Task WhoeverLeavesTheRideIsLockedLikeWhoeverComes()
    {
        var (leaving, coming) = (await AddRegularPassengerAsync(), await AddRegularPassengerAsync());
        var ride = await CreateRideAsync(Passenger("Anna") with { FahrgastId = leaving });
        var another = await CreateRideAsync(Passenger("Anna") with { FahrgastId = leaving }, Passenger("Bert"));
        Task<HttpResponseMessage>[] changes = [];

        await api.WithDbAsync(async db =>
        {
            await using var deletion = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT Id FROM Fahrgaeste WHERE Id = {leaving} FOR UPDATE");
            changes = [PutAsync(Edit(ride) with { Teilnehmer = [Edit(ride.Teilnehmer[0]) with { FahrgastId = coming }] }, ride.Id), RemoveAsync(another.Teilnehmer[0].Id)];
            await Task.Delay(1000);
            Assert.All(changes, change => Assert.False(change.IsCompleted));
            await deletion.CommitAsync();
            return 0;
        });

        foreach (var change in changes)
            await ApiAssert.StatusAsync(HttpStatusCode.OK, await change);
    }

    // Either the ride comes first and is emptied as well, or the deletion does and the passenger is refused.
    [MariaDbFact]
    public async Task ADeletedRegularPassengerDoesNotStayInARideSavedAtTheSameTime()
    {
        var client = await DispatcherAsync();
        for (var round = 0; round < 10; round++)
        {
            var regular = await AddRegularPassengerAsync("Anna", "Testgast");
            var chosen = Passenger("Anna") with { FahrgastId = regular };
            await CreateRideAsync(chosen);
            var (first, second, third) = (await CreateRideAsync(Passenger("Bert")), await CreateRideAsync(Passenger("Bert")), await CreateRideAsync(Passenger("Bert")));

            var deletion = client.DeleteAsync($"/api/v1/passengers/{regular}?confirmPlannedRides=true");
            Task<HttpResponseMessage>[] changes =
            [
                PutAsync(Edit(first) with { Teilnehmer = [Edit(first.Teilnehmer[0]) with { FahrgastId = regular }] }, first.Id),
                AddAsync(second.Id, chosen),
                ChangeAsync(third.Teilnehmer[0].Id, chosen with { Startzeit = null }),
                client.PostAsJsonAsync("/api/v1/rides", Request(NextStart(), chosen))
            ];

            Assert.Equal([HttpStatusCode.OK], await TogetherAsync(deletion));
            Assert.All(await TogetherAsync(changes), code => Assert.Contains(code, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }));
            var left = await api.WithDbAsync(db => db.FahrtTeilnehmer.Where(item => item.FahrgastId == regular)
                .Select(item => item.Vorname + item.Adresse + item.Telefonnummer + item.Teilstrecken.Single().Abholadresse).Distinct().ToListAsync());
            Assert.Equal(["Gelöschter"], left);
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
}
