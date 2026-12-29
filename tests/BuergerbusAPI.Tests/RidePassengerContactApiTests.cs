using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

// Mobile and landline number and the notes of a passenger belong to the ride, so the driver can see them.
// Choosing a regular passenger fills them in from the master data; what the ride changes stays with the ride.
[Trait("Bereich", "Fahrten")]
[Trait("Anforderung", "F02")]
public sealed class RidePassengerContactApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    [MariaDbFact]
    public async Task AOneTimePassengerKeepsNumbersAndNotesOnTheRide()
    {
        var ride = await CreateRideAsync(Passenger("Anna") with { Festnetznummer = " 040 123 456 ", Handynummer = "0171 1", Hinweise = " Rollator und Stock " });

        var passenger = ride.Teilnehmer[0];
        Assert.Equal(("040 123 456", "0171 1", "Rollator und Stock"), (passenger.Festnetznummer, passenger.Handynummer, passenger.Hinweise));
        Assert.Null(passenger.FahrgastId);

        // Saved again unchanged, nothing gets lost.
        var saved = await SaveAsync(Edit(ride), ride.Id);
        Assert.Equal(("040 123 456", "0171 1", "Rollator und Stock"), (saved.Teilnehmer[0].Festnetznummer, saved.Teilnehmer[0].Handynummer, saved.Teilnehmer[0].Hinweise));

        // And emptied, they are empty.
        var emptied = Edit(saved) with { Teilnehmer = [Edit(saved.Teilnehmer[0]) with { Festnetznummer = " ", Handynummer = null, Hinweise = "" }] };
        var empty = (await SaveAsync(emptied, ride.Id)).Teilnehmer[0];
        Assert.Equal((null, null, null), (empty.Festnetznummer, empty.Handynummer, empty.Hinweise));
    }

    [MariaDbFact]
    public async Task WhatTheRideChangesOfARegularPassengerStaysWithTheRide()
    {
        var regular = await AddRegularPassengerAsync();
        await api.WithDbAsync(db => db.Fahrgaeste.Where(item => item.Id == regular).ExecuteUpdateAsync(setters => setters
            .SetProperty(item => item.Festnetznummer, "040 1").SetProperty(item => item.Handynummer, "0171 1").SetProperty(item => item.Hinweise, "alt")));

        var ride = await CreateRideAsync(Passenger("Anna") with { FahrgastId = regular, Festnetznummer = "040 2", Handynummer = "0171 2", Hinweise = "neu" });
        var changed = Edit(ride) with { Teilnehmer = [Edit(ride.Teilnehmer[0]) with { Hinweise = "nur heute" }] };
        var passenger = (await SaveAsync(changed, ride.Id)).Teilnehmer[0];

        Assert.Equal(("040 2", "0171 2", "nur heute"), (passenger.Festnetznummer, passenger.Handynummer, passenger.Hinweise));
        var master = await api.WithDbAsync(db => db.Fahrgaeste.AsNoTracking().SingleAsync(item => item.Id == regular));
        Assert.Equal(("040 1", "0171 1", "alt"), (master.Festnetznummer, master.Handynummer, master.Hinweise));
    }

    [MariaDbFact]
    public async Task SavedAsARegularPassengerTheyGoIntoTheMasterDataToo()
    {
        var lastName = $"Neu {Guid.NewGuid():N}";
        var ride = await CreateRideAsync(Passenger("Anna") with { Nachname = lastName, AlsStammgastSpeichern = true, Festnetznummer = "040 3", Handynummer = "0171 3", Hinweise = "Klingel defekt" });

        var passenger = ride.Teilnehmer[0];
        Assert.NotNull(passenger.FahrgastId);
        Assert.Equal(("040 3", "0171 3", "Klingel defekt"), (passenger.Festnetznummer, passenger.Handynummer, passenger.Hinweise));
        var master = await api.WithDbAsync(db => db.Fahrgaeste.AsNoTracking().SingleAsync(item => item.Id == passenger.FahrgastId));
        Assert.Equal(("040 3", "0171 3", "Klingel defekt"), (master.Festnetznummer, master.Handynummer, master.Hinweise));
    }

    [MariaDbFact]
    public async Task ADriverSeesThemOnlyOnTheOwnRide()
    {
        var withNotes = Passenger("Anna") with { Festnetznummer = "040 4", Handynummer = "0171 4", Hinweise = "Hund im Haus" };
        var start = NextStart();
        var request = Request(start, withNotes);
        using var created = await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides",
            request with { Fahrt = request.Fahrt with { FahrerId = api.Data.DriverIds[TestAccounts.FahrerA.Key] } });
        await ApiAssert.StatusAsync(HttpStatusCode.OK, created);
        var own = (await created.Content.ReadFromJsonAsync<FahrtenDto>())!.Id;
        var other = (await CreateRideAsync(withNotes)).Id;

        var driver = await api.ClientAsync(TestAccounts.FahrerA);
        var ownRide = (await driver.GetFromJsonAsync<FahrtenDto>($"/api/v1/rides/{own}"))!;
        var passenger = Assert.Single(ownRide.Teilnehmer);
        Assert.Equal(("040 4", "0171 4", "Hund im Haus"), (passenger.Festnetznummer, passenger.Handynummer, passenger.Hinweise));

        var otherRide = (await driver.GetFromJsonAsync<FahrtenDto>($"/api/v1/rides/{other}"))!;
        Assert.True(otherRide.NurUebersicht);
        Assert.Empty(otherRide.Teilnehmer);
    }

    [MariaDbFact]
    public async Task NotesLongerThan1000CharactersAreRefused()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "höchstens 1000 Zeichen",
            await AddAsync(ride.Id, Passenger("Bert") with { Hinweise = new string('x', 1001) }));
    }

    [MariaDbFact]
    public async Task DeletingTheRegularPassengerEmptiesThemInTheRides()
    {
        var regular = await AddRegularPassengerAsync();
        var ride = await CreateRideAsync(Passenger("Anna") with { FahrgastId = regular, Festnetznummer = "040 5", Handynummer = "0171 5", Hinweise = "Pflegedienst" });

        using var deleted = await (await DispatcherAsync()).DeleteAsync($"/api/v1/passengers/{regular}?confirmPlannedRides=true");
        await ApiAssert.StatusAsync(HttpStatusCode.OK, deleted);

        var stored = await api.WithDbAsync(db => db.FahrtTeilnehmer.AsNoTracking().SingleAsync(item => item.Id == ride.Teilnehmer[0].Id));
        Assert.Equal((null, null, null), (stored.Festnetznummer, stored.Handynummer, stored.Hinweise));
    }
}
