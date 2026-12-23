using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>What a ride may contain, whoever sends it.</summary>
[Trait("Bereich", "Fahrten")]
[Trait("Anforderung", "P6")]
public sealed class RideInputApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    private const string TooMany = "Eine Fahrt kann höchstens 50 Fahrgäste haben.";

    [MariaDbTheory]
    [InlineData("Offen")]
    [InlineData("Gespeichert")]
    public async Task ARideHasAtMostFiftyPassengers(string status)
    {
        var dispatcher = await DispatcherAsync();
        var draft = await ReadAnswerAsync(await dispatcher.PostAsJsonAsync("/api/v1/rides", Draft(NextStart(), 50)));
        Assert.Equal(50, draft.Teilnehmer.Count);

        var request = Draft(NextStart(), 51, status);
        var series = new CreateFahrtSerieRequest(request.Fahrt, request.Teilnehmer, new SerienRegelDto(SerienRegel.Taeglich, Anzahl: 2));
        var edit = Edit(draft);
        edit = edit with { Teilnehmer = [.. edit.Teilnehmer, Passenger("Zuviel")] };
        await AssertRefusedAsync(HttpStatusCode.BadRequest, TooMany, await dispatcher.PostAsJsonAsync("/api/v1/rides", request));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, TooMany, await dispatcher.PostAsJsonAsync("/api/v1/ride-series", series));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, TooMany, await PutAsync(edit with { Fahrt = edit.Fahrt with { Status = status } }, draft.Id));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, TooMany, await AddAsync(draft.Id, Passenger("Zuviel")));
        Assert.Equal(50, (await ReadRideAsync(draft.Id)).Teilnehmer.Count);
    }

    // The passenger is new to all dates. One of them has no place left.
    [MariaDbFact]
    public async Task NoDateOfASeriesGetsMoreThanFiftyPassengers()
    {
        var dispatcher = await DispatcherAsync();
        var request = Draft(NextStart(), 1);
        using var created = await dispatcher.PostAsJsonAsync("/api/v1/ride-series", new CreateFahrtSerieRequest(request.Fahrt, request.Teilnehmer, new SerienRegelDto(SerienRegel.Taeglich, Anzahl: 2)));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, created);
        var dates = (await created.Content.ReadFromJsonAsync<FahrtSerieDto>())!.Fahrten.OrderBy(ride => ride.Datum).ToList();
        await FillAsync(dates[1].Id, 50);

        var (first, second) = (await ReadRideAsync(dates[0].Id), await ReadRideAsync(dates[1].Id));
        var refused = await dispatcher.PutAsJsonAsync($"/api/v1/rides/{first.Id}/series",
            new UpdateFahrtSerieRequest(Edit(first).Fahrt, [.. Edit(first).Teilnehmer, Passenger("Zuviel")], true));

        await AssertRefusedAsync(HttpStatusCode.BadRequest, TooMany, refused);
        AssertSame(first, await ReadRideAsync(first.Id));
        AssertSame(second, await ReadRideAsync(second.Id));
    }

    // From before the limit.
    [MariaDbFact]
    public async Task ARideWithMorePassengersCanBeReadAndChangedButNotGrow()
    {
        var ride = await ReadAnswerAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", Draft(NextStart(), 1)));
        await FillAsync(ride.Id, 60);
        ride = await ReadRideAsync(ride.Id);
        Assert.Equal(60, ride.Teilnehmer.Count);

        var edit = Edit(ride) with { Fahrt = Edit(ride).Fahrt with { Bemerkung = "Neu" } };
        Assert.Equal("Neu", (await SaveAsync(edit, ride.Id)).Bemerkung);
        await AssertRefusedAsync(HttpStatusCode.BadRequest, TooMany, await PutAsync(edit with { Teilnehmer = [.. edit.Teilnehmer, Passenger("Zuviel")] }, ride.Id));
        Assert.Equal(59, (await SaveAsync(edit with { Teilnehmer = edit.Teilnehmer[1..] }, ride.Id)).Teilnehmer.Count);
    }

    // Joined with each other, 60 passengers and their 60 route segments would be 3600 rows.
    [MariaDbFact]
    public async Task EveryPassengerIsReadOnlyOnce()
    {
        var dispatcher = await DispatcherAsync();
        var ride = await ReadAnswerAsync(await dispatcher.PostAsJsonAsync("/api/v1/rides", Draft(NextStart(), 1)));
        await FillAsync(ride.Id, 60);
        var everything = await api.WithDbAsync(async db => await db.Fahrten.CountAsync() + await db.Teilstrecken.CountAsync());
        using var rows = new RowsPerQuery(await api.WithDbAsync(db => Task.FromResult(db.Database.GetDbConnection().Database)));

        var list = (await dispatcher.GetFromJsonAsync<List<FahrtenDto>>(CalendarPaths.Rides(ride.Datum)))!;
        var single = await ReadRideAsync(ride.Id);

        Assert.Equal(60, single.Teilnehmer.Count);
        AssertSame(single, list.Single(item => item.Id == ride.Id));
        Assert.InRange(rows.Most, 60, everything + 1);
    }

    [MariaDbFact]
    public async Task IncompleteRequestsAreRefused()
    {
        var dispatcher = await DispatcherAsync();
        var ride = await CreateRideAsync(Passenger("Anna"));
        var series = (await CreateSeriesAsync(2))[0];
        var complete = Request(NextStart(), Passenger("Anna"));

        foreach (var body in new object[]
        {
            new { }, new { teilnehmer = complete.Teilnehmer }, new { fahrt = complete.Fahrt }, new { fahrt = complete.Fahrt, teilnehmer = new object?[] { null } }
        })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "Die Angaben sind unvollständig.", await dispatcher.PostAsJsonAsync("/api/v1/rides", body));
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "Die Angaben sind unvollständig.", await dispatcher.PutAsJsonAsync($"/api/v1/rides/{ride.Id}", body));
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "Die Angaben sind unvollständig.", await dispatcher.PostAsJsonAsync("/api/v1/ride-series", body));
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "Die Angaben sind unvollständig.", await dispatcher.PutAsJsonAsync($"/api/v1/rides/{series.Id}/series", body));
        }

        // A series without its rule, then a passenger without anything.
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "Die Angaben sind unvollständig.", await dispatcher.PostAsJsonAsync("/api/v1/ride-series", complete));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "Vorname und Nachname", await dispatcher.PostAsJsonAsync($"/api/v1/rides/{ride.Id}/participants", new { }));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "Vorname und Nachname", await dispatcher.PutAsJsonAsync($"/api/v1/participants/{ride.Teilnehmer[0].Id}", new { }));
        AssertSame(ride, await ReadRideAsync(ride.Id));
    }

    // What is still missing in a draft may be left out as well as sent empty.
    [MariaDbFact]
    public async Task ADraftNeedsOnlyTitleAndDate()
    {
        var dispatcher = await DispatcherAsync();

        var draft = await ReadAnswerAsync(await dispatcher.PostAsJsonAsync("/api/v1/rides",
            new { fahrt = new { titel = "Entwurf", datum = NextStart().Date, status = "Gespeichert" }, teilnehmer = new[] { new { } } }));
        Assert.Equal(("", "", ""), (draft.Zielort, draft.Teilnehmer.Single().Vorname, draft.Teilnehmer.Single().Teilstrecken.Single().Abholadresse));

        draft = await ReadAnswerAsync(await dispatcher.PostAsJsonAsync($"/api/v1/rides/{draft.Id}/participants", new { }));
        Assert.Equal(2, draft.Teilnehmer.Count);
    }

    [MariaDbTheory]
    [InlineData("2019-12-31")]
    [InlineData("2101-01-01")]
    [InlineData("9999-12-31")]
    public async Task DatesFarAwayAreRefused(string day)
    {
        const string reason = "zwischen 2020 und 2100";
        var dispatcher = await DispatcherAsync();
        var date = DateTime.Parse(day, CultureInfo.InvariantCulture);
        var ride = await CreateRideAsync(Passenger("Anna"));
        var request = Request(date.AddHours(9), Passenger("Anna"));
        request = request with { Fahrt = request.Fahrt with { Endzeit = null } };
        var usual = Request(NextStart(), Passenger("Anna"));
        var late = usual.Teilnehmer[0] with { Startzeit = date.AddHours(23) };

        await AssertRefusedAsync(HttpStatusCode.BadRequest, reason, await dispatcher.PostAsJsonAsync("/api/v1/rides", request));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, reason, await dispatcher.PostAsJsonAsync("/api/v1/rides",
            request with { Fahrt = request.Fahrt with { Status = "Gespeichert", Startzeit = default } }));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, reason, await dispatcher.PostAsJsonAsync("/api/v1/rides",
            usual with { Fahrt = usual.Fahrt with { Fahrttyp = "rental", Endzeit = date, DatumBis = date }, Teilnehmer = [] }));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, reason, await dispatcher.PostAsJsonAsync("/api/v1/rides",
            usual with { Fahrt = usual.Fahrt with { Endzeit = null }, Teilnehmer = [late] }));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, reason, await PutAsync(new(request.Fahrt, Edit(ride).Teilnehmer), ride.Id));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, reason, await AddAsync(ride.Id, late));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, reason, await dispatcher.PostAsJsonAsync("/api/v1/ride-series",
            new CreateFahrtSerieRequest(request.Fahrt, request.Teilnehmer, new SerienRegelDto(SerienRegel.Taeglich, Anzahl: 2))));
    }

    [MariaDbFact]
    public async Task ASeriesEndsWithTheYear2100()
    {
        var request = Request(NextStart(), Passenger("Anna"));

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "zwischen 2020 und 2100", await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/ride-series",
            new CreateFahrtSerieRequest(request.Fahrt, request.Teilnehmer, new SerienRegelDto(SerienRegel.Monatlich, Intervall: 99, Ende: new DateTime(2101, 1, 1)))));
    }

    [MariaDbFact]
    public async Task TextsAreLimited()
    {
        var dispatcher = await DispatcherAsync();
        var request = Request(NextStart(), Passenger("Anna"));
        var (ride, passenger) = (request.Fahrt, request.Teilnehmer[0]);
        var (line, text) = (new string('x', 201), new string('x', 1001));
        var stored = await CreateRideAsync(Passenger("Berta"));

        foreach (var (field, tooLong) in new[]
        {
            ("Titel", ride with { Titel = line }), ("Ziel", ride with { Zielort = line }), ("Fahrttyp", ride with { Fahrttyp = line }), ("Bemerkungen", ride with { Bemerkung = text })
        })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, $"„{field}“ darf höchstens", await dispatcher.PostAsJsonAsync("/api/v1/rides", request with { Fahrt = tooLong }));
            await AssertRefusedAsync(HttpStatusCode.BadRequest, $"„{field}“ darf höchstens", await dispatcher.PostAsJsonAsync("/api/v1/ride-series",
                new CreateFahrtSerieRequest(tooLong, request.Teilnehmer, new SerienRegelDto(SerienRegel.Taeglich, Anzahl: 2))));
        }

        foreach (var (field, tooLong) in new[]
        {
            ("Vorname", passenger with { Vorname = line }), ("Nachname", passenger with { Nachname = line }), ("Adresse", passenger with { Adresse = line }),
            ("Telefonnummer", passenger with { Telefonnummer = line }), ("Festnetznummer", passenger with { Festnetznummer = line }), ("Handynummer", passenger with { Handynummer = line }),
            ("Abholadresse", passenger with { Abholadresse = line }), ("Zieladresse", passenger with { Zieladresse = line }), ("Status", passenger with { Status = line }),
            ("Abholadresse der Rückfahrt", passenger with { Rueckfahrt = new(line, "Testziel", null, null) }),
            ("Zieladresse der Rückfahrt", passenger with { Rueckfahrt = new("Abholstelle", line, null, null) })
        })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, $"„{field}“ darf höchstens", await dispatcher.PostAsJsonAsync("/api/v1/rides",
                request with { Fahrt = ride with { Status = "Gespeichert" }, Teilnehmer = [tooLong] }));
            await AssertRefusedAsync(HttpStatusCode.BadRequest, $"„{field}“ darf höchstens", await AddAsync(stored.Id, tooLong with { Startzeit = stored.Startzeit, Rueckfahrt = tooLong.Rueckfahrt is { } back ? back with { Startzeit = stored.Startzeit.AddHours(1) } : null }));
        }

        var longest = await ReadAnswerAsync(await dispatcher.PostAsJsonAsync("/api/v1/rides", request with { Fahrt = ride with { Titel = line[1..], Bemerkung = text[1..] } }));
        Assert.Equal((200, 1000), (longest.Titel.Length, longest.Bemerkung?.Length));
    }

    // Dates and texts from before these limits.
    [MariaDbFact]
    public async Task WhatAnOlderRideAlreadyHasCanStay()
    {
        var ride = await CreateRideAsync(Passenger("Anna"));
        var (line, start) = (new string('x', 300), new DateTime(2019, 5, 6, 9, 0, 0));
        await api.WithDbAsync(async db =>
        {
            var stored = await db.Fahrten.Include(item => item.Teilnehmer).ThenInclude(item => item.Teilstrecken).SingleAsync(item => item.Id == ride.Id);
            (stored.Titel, stored.Zielort, stored.Bemerkung) = (line, line, new string('x', 2000));
            (stored.Datum, stored.Startzeit, stored.Endzeit) = (start.Date, start, null);
            var passenger = stored.Teilnehmer.Single();
            (passenger.Vorname, passenger.Telefonnummer) = (line, line);
            (passenger.Teilstrecken[0].Abholadresse, passenger.Teilstrecken[0].Startzeit) = (line, start);
            return await db.SaveChangesAsync();
        });
        ride = await ReadRideAsync(ride.Id);
        var edit = Edit(ride);

        var saved = await SaveAsync(edit with { Fahrt = edit.Fahrt with { Endzeit = start.AddHours(3) }, Teilnehmer = [edit.Teilnehmer[0] with { Startzeit = start.AddMinutes(5) }] }, ride.Id);
        Assert.Equal((start.AddHours(3), start.AddMinutes(5)), (saved.Endzeit, saved.Teilnehmer[0].Teilstrecken[0].Startzeit));
        saved = await ReadAnswerAsync(await ChangeAsync(ride.Teilnehmer[0].Id, edit.Teilnehmer[0] with { Handynummer = "+49 000 333" }));
        Assert.Equal("+49 000 333", saved.Teilnehmer[0].Handynummer);

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "„Titel“ darf höchstens", await PutAsync(edit with { Fahrt = edit.Fahrt with { Titel = line + "x" } }, ride.Id));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "„Vorname“ darf höchstens", await ChangeAsync(ride.Teilnehmer[0].Id, edit.Teilnehmer[0] with { Vorname = line + "x" }));
    }

    // Earlier a draft could have any date, also the last one there is.
    [MariaDbFact]
    public async Task AnImpossibleDateOfAnOlderDraftCanBeCorrected()
    {
        var start = NextStart();
        var draft = await ReadAnswerAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", Draft(start, 1)));
        var last = DateTime.MaxValue.Date;
        await api.WithDbAsync(db => db.Fahrten.Where(ride => ride.Id == draft.Id).ExecuteUpdateAsync(set => set
            .SetProperty(ride => ride.Datum, last).SetProperty(ride => ride.Startzeit, last).SetProperty(ride => ride.Endzeit, (DateTime?)null)));
        var edit = Edit(await ReadRideAsync(draft.Id));

        var saved = await SaveAsync(edit with { Fahrt = edit.Fahrt with { Datum = start.Date, Startzeit = start } }, draft.Id);

        Assert.Equal(start.Date, saved.Datum);
    }

    [MariaDbTheory]
    [InlineData(1)]
    [InlineData(0)]
    public async Task AnOlderDraftOnTheLastDatesThereAreCanBeChanged(int daysBefore)
    {
        var last = DateTime.MaxValue.Date.AddDays(-daysBefore);
        var draft = await ReadAnswerAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", Draft(NextStart(), 1)));
        await api.WithDbAsync(async db =>
        {
            await db.Teilstrecken.Where(leg => leg.FahrtId == draft.Id).ExecuteUpdateAsync(set => set.SetProperty(leg => leg.Startzeit, (DateTime?)null));
            return await db.Fahrten.Where(ride => ride.Id == draft.Id).ExecuteUpdateAsync(set => set
                .SetProperty(ride => ride.Datum, last).SetProperty(ride => ride.Startzeit, last).SetProperty(ride => ride.Endzeit, (DateTime?)null));
        });
        var edit = Edit(await ReadRideAsync(draft.Id));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, await PutAsync(edit with { Fahrt = edit.Fahrt with { Startzeit = last.AddHours(9) } }, draft.Id));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, await ChangeAsync(draft.Teilnehmer[0].Id, edit.Teilnehmer[0] with { Handynummer = "+49 000 333" }));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, await AddAsync(draft.Id, Passenger("Berta")));
    }

    // Without a vehicle, so the seats do not matter.
    private CreateFahrtRequest Draft(DateTime start, int passengers, string status = "Gespeichert")
    {
        var request = Request(start, [.. Enumerable.Range(1, passengers).Select(number => Passenger($"Nummer {number:00}"))]);
        return request with
        {
            Fahrt = request.Fahrt with { Status = status, FahrzeugId = null },
            Teilnehmer = [.. request.Teilnehmer.Select(passenger => passenger with { Startzeit = start })]
        };
    }

    private Task<int> FillAsync(int rideId, int passengers) => api.WithDbAsync(async db =>
    {
        var ride = await db.Fahrten.Include(item => item.Teilnehmer).SingleAsync(item => item.Id == rideId);
        while (ride.Teilnehmer.Count < passengers)
        {
            ride.Teilnehmer.Add(new FahrtTeilnehmer
            {
                Vorname = $"Weitere {ride.Teilnehmer.Count:00}", Nachname = "Testgast", IstTemporaer = true,
                Teilstrecken = [new Teilstrecke { Fahrt = ride, Abholadresse = "Abholstelle", Zieladresse = "Testziel", Startzeit = ride.Startzeit }]
            });
        }

        return await db.SaveChangesAsync();
    });

    /// <summary>How many rows the server reads from one database with a single query.</summary>
    private sealed class RowsPerQuery : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private readonly string database;
        private readonly ConcurrentBag<IDisposable> subscriptions = [];
        private int most;

        public RowsPerQuery(string database)
        {
            this.database = database;
            subscriptions.Add(DiagnosticListener.AllListeners.Subscribe(this));
        }

        public int Most => most;

        public void OnNext(DiagnosticListener listener)
        {
            if (listener.Name == DbLoggerCategory.Name)
                subscriptions.Add(listener.Subscribe(this));
        }

        public void OnNext(KeyValuePair<string, object?> entry)
        {
            if (entry.Value is DataReaderDisposingEventData reader && reader.Command.Connection?.Database == database)
                most = Math.Max(most, reader.ReadCount);
        }

        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void Dispose()
        {
            foreach (var subscription in subscriptions)
                subscription.Dispose();
        }
    }
}
