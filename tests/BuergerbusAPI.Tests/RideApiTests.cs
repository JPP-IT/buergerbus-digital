using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>What the tests of rides have in common: creating, changing and comparing them.</summary>
public abstract class RideApiTests(SeededApiFixture fixture) : IClassFixture<SeededApiFixture>
{
    private static int lastDay;
    protected readonly SeededApiFixture api = fixture;

    protected static async Task<List<HttpStatusCode>> TogetherAsync(params Task<HttpResponseMessage>[] requests)
    {
        var responses = await Task.WhenAll(requests);
        var codes = responses.Select(response => response.StatusCode).Order().ToList();
        foreach (var response in responses)
            response.Dispose();
        return codes;
    }

    protected static DateTime NextStart() => new DateTime(2033, 1, 1, 9, 0, 0).AddDays(Interlocked.Increment(ref lastDay));

    protected static CreateFahrtTeilnehmerDto Passenger(string firstName)
        => new(null, firstName, "Testgast", null, "+49 000 100", false, $"Abholstelle {firstName}", "Testziel", null, null, null, null);

    protected CreateFahrtRequest Request(DateTime start, params CreateFahrtTeilnehmerDto[] passengers) => new(
        new FahrtMetaDto("Testfahrt", start.Date, null, "Testziel", "standard", start, start.AddHours(2), "Testbemerkung", "Offen", null, api.Data.VehicleA, null),
        [.. passengers.Select((passenger, index) => passenger with { Startzeit = start.AddMinutes(10 * index) })]);

    // The same ride again, as the form sends it when nothing was changed.
    protected static UpdateFahrtRequest Edit(FahrtenDto ride) => new(
        new FahrtMetaDto(ride.Titel, ride.Datum, ride.DatumBis, ride.Zielort, ride.Fahrttyp, ride.Startzeit, ride.Endzeit, ride.Bemerkung, ride.Status, ride.FahrerId, ride.FahrzeugId, null, ride.Tour),
        [.. ride.Teilnehmer.Select(Edit)]);

    protected static CreateFahrtTeilnehmerDto Edit(FahrtTeilnehmerDto passenger)
    {
        var segment = passenger.Teilstrecken[0];
        var wayBack = passenger.Teilstrecken.SingleOrDefault(leg => leg.Art == "Rueckfahrt");
        return new CreateFahrtTeilnehmerDto(passenger.FahrgastId, passenger.Vorname, passenger.Nachname, null, passenger.Telefonnummer, false,
            segment.Abholadresse, segment.Zieladresse, segment.Startzeit, segment.Endzeit, null, null, passenger.HatBegleitperson, passenger.Hilfsmittel,
            segment.Terminzeit, wayBack is null ? null : new CreateRueckfahrtDto(wayBack.Abholadresse, wayBack.Zieladresse, wayBack.Startzeit, wayBack.Endzeit),
            passenger.Id, passenger.Festnetznummer, passenger.Handynummer, passenger.Hinweise);
    }

    protected Task<HttpClient> DispatcherAsync() => api.ClientAsync(TestAccounts.DisponentA);

    protected async Task<FahrtenDto> CreateRideAsync(params CreateFahrtTeilnehmerDto[] passengers)
    {
        using var response = await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides", Request(NextStart(), passengers));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return await ReadRideAsync((await response.Content.ReadFromJsonAsync<FahrtenDto>())!.Id);
    }

    protected async Task<List<FahrtenDto>> CreateSeriesAsync(int count)
    {
        var start = NextStart();
        // Far away from the single rides, which follow each other day by day.
        start = start.AddYears(20);
        var request = Request(start, Passenger("Anna"));
        using var response = await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/ride-series?confirmOverlaps=true",
            new CreateFahrtSerieRequest(request.Fahrt, request.Teilnehmer, new SerienRegelDto(SerienRegel.Taeglich, Anzahl: count)));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        var ids = (await response.Content.ReadFromJsonAsync<FahrtSerieDto>())!.Fahrten.OrderBy(ride => ride.Datum).Select(ride => ride.Id);
        var rides = new List<FahrtenDto>();
        foreach (var id in ids)
            rides.Add(await ReadRideAsync(id));
        return rides;
    }

    protected async Task<FahrtenDto> ReadRideAsync(int id)
        => (await (await DispatcherAsync()).GetFromJsonAsync<FahrtenDto>($"/api/v1/rides/{id}"))!;

    // Without a version the client adds the current one, see CurrentRideVersionHandler.
    private protected async Task<HttpResponseMessage> PutAsync(UpdateFahrtRequest request, int rideId, TestAccount? account = null, string? version = null)
        => await (await api.ClientAsync(account ?? TestAccounts.DisponentA)).PutAsJsonAsync(BasedOn(version, $"/api/v1/rides/{rideId}"), request);

    private static string BasedOn(string? version, string path) => version is null ? path : $"{path}?version={version}";

    private protected async Task<FahrtenDto> SaveAsync(UpdateFahrtRequest request, int rideId, TestAccount? account = null)
        => await ReadAnswerAsync(await PutAsync(request, rideId, account));

    protected async Task<HttpResponseMessage> AddAsync(int rideId, CreateFahrtTeilnehmerDto passenger, string? version = null)
        => await (await DispatcherAsync()).PostAsJsonAsync(BasedOn(version, $"/api/v1/rides/{rideId}/participants"), passenger);

    protected async Task<HttpResponseMessage> ChangeAsync(int passengerId, CreateFahrtTeilnehmerDto passenger)
        => await (await DispatcherAsync()).PutAsJsonAsync($"/api/v1/participants/{passengerId}", passenger);

    protected async Task<HttpResponseMessage> RemoveAsync(int passengerId, string? version = null)
        => await (await DispatcherAsync()).DeleteAsync(BasedOn(version, $"/api/v1/participants/{passengerId}"));

    protected async Task<HttpResponseMessage> AssignAsync(int rideId, string what)
        => await (await DispatcherAsync()).PatchAsync($"/api/v1/rides/{rideId}/{what}", null);

    protected async Task<HttpResponseMessage> RegisterAsync(int rideId)
        => await (await api.ClientAsync(TestAccounts.FahrerA)).PostAsync($"/api/v1/rides/{rideId}/self-registration", null);

    protected async Task<HttpResponseMessage> DeleteAsync(int rideId)
        => await (await DispatcherAsync()).DeleteAsync($"/api/v1/rides/{rideId}");

    protected static async Task<FahrtenDto> ReadAnswerAsync(HttpResponseMessage response)
    {
        using (response)
        {
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
            return (await response.Content.ReadFromJsonAsync<FahrtenDto>())!;
        }
    }

    protected async Task<HttpResponseMessage> CheckAsync(int passengerId, bool isChecked = true)
        => await (await DispatcherAsync()).PatchAsJsonAsync($"/api/v1/participants/{passengerId}/completion", new FahrtTeilnehmerCheckDto(isChecked));

    protected async Task CheckOffAsync(int passengerId, bool isChecked = true)
    {
        using var response = await CheckAsync(passengerId, isChecked);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
    }

    protected Task<int> AddRegularPassengerAsync(string? firstName = null, string? lastName = null) => api.WithDbAsync(async db =>
    {
        var passenger = new Fahrgast
        {
            InitiativeId = api.Data.InitiativeA, Vorname = firstName ?? "Testgast", Nachname = lastName ?? $"Stamm {Guid.NewGuid():N}", Adresse = "Teststraße 1, 00000 Testort",
            Telefonnummer = "+49 000 111", Aktiv = true, AngelegtAm = DateTime.UtcNow
        };
        db.Fahrgaeste.Add(passenger);
        await db.SaveChangesAsync();
        return passenger.Id;
    });

    // Each of them once, with what the log also says about somebody added under /api/v1/passengers.
    protected async Task AssertAddedInTheLogAsync(IEnumerable<int?> regulars)
    {
        var ids = regulars.Select(id => id!.Value.ToString()).Distinct().Order().ToList();
        var userId = await api.WithDbAsync(db => db.Benutzer.Where(user => user.Email == TestAccounts.DisponentA.Email).Select(user => user.Id).SingleAsync());
        var entries = await api.WithDbAsync(db => db.AuditLogs.AsNoTracking().Where(entry => entry.EntityType == "Passenger" && ids.Contains(entry.EntityId!)).ToListAsync());
        Assert.Equal(ids, entries.Select(entry => entry.EntityId!).Order());
        Assert.All(entries, entry => Assert.Equal(("Created", "Success", (int?)userId, (int?)api.Data.InitiativeA, null),
            (entry.Action, entry.Result, entry.UserId, entry.InitiativeId, entry.MetadataJson)));
    }

    // Sends the requests while something else has begun but is not finished, and goes on with that as soon as they wait.
    protected async Task<List<HttpStatusCode>> DuringAsync(Func<AppDbContext, Task> begin, Func<HttpClient, Task<HttpResponseMessage>[]> send, Func<AppDbContext, Task>? goOn = null)
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        return await api.WithDbAsync(async db =>
        {
            await using var other = await db.Database.BeginTransactionAsync();
            await begin(db);
            var answers = TogetherAsync(send(admin));
            await Task.WhenAny(answers, Task.Delay(500));
            if (goOn is not null)
                await goOn(db);
            await other.CommitAsync();
            return await answers;
        });
    }

    protected async Task<(int User, int Driver)> AddDriverAsync()
    {
        var (user, _) = await api.CreateExtraAccountAsync(AuthUtils.FahrerRole);
        return (user, await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == user).Select(item => item.Id).SingleAsync()));
    }

    protected Task<int> AddVehicleAsync(byte capacity, bool isActive = true) => api.WithDbAsync(async db =>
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

    protected static async Task AssertRefusedAsync(HttpStatusCode status, string reason, HttpResponseMessage response)
    {
        using (response)
        {
            await ApiAssert.StatusAsync(status, response);
            Assert.Contains(reason, await response.Content.ReadAsStringAsync());
        }
    }

    // The hint about overlaps that a write gets until it is confirmed: one sentence and every other ride concerned.
    protected static async Task<List<RideOverlapDto>> ReadOverlapsAsync(HttpResponseMessage response, string? summary = null)
    {
        using (response)
        {
            await ApiAssert.StatusAsync(HttpStatusCode.Conflict, response);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("Mögliche Überschneidung", body.RootElement.GetProperty("title").GetString());
            if (summary is not null)
                Assert.Equal(summary, body.RootElement.GetProperty("detail").GetString());
            return body.RootElement.GetProperty("ueberschneidungen").Deserialize<List<RideOverlapDto>>(JsonSerializerOptions.Web)!;
        }
    }

    // Compares every field, also of the passengers and their route segments.
    protected static void AssertSame<T>(T expected, T actual)
        => Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(actual));

    // The ride was changed in between, so it has another version. Everything else is compared.
    protected static void AssertSameContent(FahrtenDto expected, FahrtenDto actual)
        => AssertSame(expected with { Version = actual.Version, GeaendertAm = actual.GeaendertAm, GeaendertVon = actual.GeaendertVon }, actual);
}
