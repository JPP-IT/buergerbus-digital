using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

// F16: a guest asks for a vehicle, the disposition decides, and an accepted request is a rental in the calendar.
// Who may call which endpoint is in EndpointRulesApiTests.
[Trait("Bereich", "Mietanfragen")]
[Trait("Anforderung", "F16")]
public sealed class RentalRequestApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string Requests = "/api/v1/rental-requests";

    // Requests are only possible for the next two years, so the days depend on today.
    private static readonly DateTime Day = RideTimes.LocalNow().Date.AddDays(60);

    [MariaDbFact]
    public async Task AnAcceptedRequestIsARentalInTheCalendar()
    {
        var vehicle = await AddVehicleAsync();
        var (guest, email) = await GuestAsync();
        var (disposition, dispositionEmail) = await AccountAsync(AuthUtils.DisponentRole);

        var asked = await AskAsync(guest, RequestFor(vehicle) with { Mieter = "  Testverein Süd ", Ansprechperson = "Erika Beispiel" });

        Assert.Equal(("Testverein Süd", MietanfrageStatus.Offen, api.Data.InitiativeA), (asked.Mieter, asked.Status, asked.InitiativeId));
        Assert.Empty(await RidesOfAsync(vehicle));
        // The mail says that there is something to do, but not who asks and for what.
        var news = await api.ReadLatestMailAsync(dispositionEmail);
        Assert.Contains($"am {Day:dd.MM.yyyy} von 09:00 bis 17:00 Uhr", news);
        Assert.Contains("Personen: 8", news);
        Assert.DoesNotMatch("Testverein|Erika|Vereinsausflug|0170", news);

        var listed = Assert.Single(await ListAsync(disposition), item => item.Id == asked.Id);
        Assert.Equal(("Vereinsausflug", 8, "Erika Beispiel", "0170 0000000", email), (listed.Zweck, listed.Personenzahl, listed.Ansprechperson, listed.Telefon, listed.Email));

        var accepted = await DecideAsync(disposition, asked.Id, "accept", new AcceptMietanfrageRequest(null, "Schlüssel liegt im Rathaus."));

        Assert.Equal(MietanfrageStatus.Angenommen, accepted.Status);
        Assert.NotNull(accepted.BearbeitetVon);
        var rides = await disposition.GetFromJsonAsync<List<FahrtenDto>>("/api/v1/rides");
        var rental = Assert.Single(rides!, ride => ride.FahrzeugId == vehicle);
        Assert.Equal(accepted.FahrtId, rental.Id);
        Assert.Equal(("Testverein Süd", "Vermietung", "Vermietung"), (rental.Titel, rental.Fahrttyp, rental.Status));
        Assert.Equal((Day, Day, Day.AddHours(9), Day.AddHours(17)), (rental.Datum, rental.DatumBis, rental.Startzeit, rental.Endzeit));
        Assert.Contains("Telefon: 0170 0000000", rental.Bemerkung);
        var occupancy = await guest.GetFromJsonAsync<List<FahrzeugBelegungDto>>("/api/v1/vehicles/occupancy");
        Assert.Contains(new FahrzeugBelegungDto(vehicle, Day.AddHours(9), Day.AddHours(17)), occupancy!);

        var answer = await api.ReadLatestMailAsync(email);
        Assert.Contains("angenommen", answer);
        Assert.Contains("Nachricht der Disposition: Schlüssel liegt im Rathaus.", WebUtility.HtmlDecode(answer));
        // Who decided and the ride itself are for planning.
        var own = Assert.Single(await MineAsync(guest));
        Assert.Equal((MietanfrageStatus.Angenommen, "Schlüssel liegt im Rathaus.", null, null), (own.Status, own.Antwort, own.BearbeitetVon, own.FahrtId));
    }

    [MariaDbFact]
    public async Task ARejectedRequestLeavesTheCalendarAsItIs()
    {
        var vehicle = await AddVehicleAsync();
        var (guest, email) = await GuestAsync();
        var disposition = await api.ClientAsync(TestAccounts.DisponentA);
        var asked = await AskAsync(guest, RequestFor(vehicle));

        await DecideAsync(disposition, asked.Id, "reject", new RejectMietanfrageRequest(null));

        Assert.Empty(await RidesOfAsync(vehicle));
        Assert.Equal(MietanfrageStatus.Abgelehnt, Assert.Single(await MineAsync(guest)).Status);
        var answer = WebUtility.HtmlDecode(await api.ReadLatestMailAsync(email));
        Assert.Contains("abgelehnt", answer);
        Assert.Contains("Bei Fragen wende dich bitte an deine Bürgerbus-Initiative.", answer);

        // A decision is final.
        foreach (var decision in new[] { "accept", "reject" })
        {
            using var again = await disposition.PostAsJsonAsync($"{Requests}/{asked.Id}/{decision}", new { });
            await ApiAssert.StatusAsync(HttpStatusCode.Conflict, again);
            Assert.Contains("inzwischen schon abgelehnt", await again.Content.ReadAsStringAsync());
        }
    }

    [MariaDbFact]
    public async Task GuestsAskOnlyForDaysOnWhichTheVehicleIsFree()
    {
        var vehicle = await AddVehicleAsync();
        var (guest, _) = await GuestAsync();
        await PlanAsync(vehicle, Day.AddHours(8));
        // A draft plans nothing yet.
        await PlanAsync(vehicle, Day.AddDays(1).AddHours(8), "Gespeichert");

        // The ride is over at 08:30, but the day is taken.
        using var sameDay = await guest.PostAsJsonAsync(Requests, RequestFor(vehicle));
        await ApiAssert.StatusAsync(HttpStatusCode.Conflict, sameDay);
        Assert.Equal($"\"Das Fahrzeug ist am {Day:dd.MM.yyyy} schon belegt. Bitte wähle andere Tage oder ein anderes Fahrzeug.\"",
            System.Text.RegularExpressions.Regex.Unescape(await sameDay.Content.ReadAsStringAsync()));
        using var overIt = await guest.PostAsJsonAsync(Requests, RequestFor(vehicle, Day.AddDays(-2)) with { Bis = Day.AddDays(2) });
        await ApiAssert.StatusAsync(HttpStatusCode.Conflict, overIt);
        Assert.Empty(await MineAsync(guest));

        await AskAsync(guest, RequestFor(vehicle, Day.AddDays(1)));
        // Until midnight before the ride. Another vehicle is free on the same day.
        await AskAsync(guest, RequestFor(vehicle, Day.AddDays(-1)) with { Bis = Day });
        await AskAsync(guest, RequestFor(await AddVehicleAsync()));
    }

    [MariaDbFact]
    public async Task AnOpenRequestTakesNoVehicleButCountsOnce()
    {
        var vehicle = await AddVehicleAsync();
        var (guest, _) = await GuestAsync();
        var (other, _) = await GuestAsync();
        await AskAsync(guest, RequestFor(vehicle));

        await AskAsync(other, RequestFor(vehicle));

        using var again = await guest.PostAsJsonAsync(Requests, RequestFor(vehicle));
        await ApiAssert.StatusAsync(HttpStatusCode.Conflict, again);
        Assert.Contains("schon gestellt", await again.Content.ReadAsStringAsync());
        Assert.Single(await MineAsync(guest));
        Assert.Single(await MineAsync(other));

        for (var day = 1; day < RentalRequestRules.MaxOpenRequests; day++)
            await AskAsync(guest, RequestFor(vehicle, Day.AddDays(day)));
        using var tooMany = await guest.PostAsJsonAsync(Requests, RequestFor(vehicle, Day.AddDays(20)));
        await ApiAssert.StatusAsync(HttpStatusCode.Conflict, tooMany);
        Assert.Contains("schon 10 offene Mietanfragen", await tooMany.Content.ReadAsStringAsync());
    }

    [MariaDbFact]
    public async Task AVehicleOutOfServiceCannotBeAskedFor()
    {
        var vehicle = await AddVehicleAsync();
        await api.WithDbAsync(db => db.Fahrzeuge.Where(item => item.Id == vehicle).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Aktiv, false)));
        var (guest, _) = await GuestAsync();

        using var refused = await guest.PostAsJsonAsync(Requests, RequestFor(vehicle));
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, refused);
        using var incomplete = await guest.PostAsJsonAsync(Requests, RequestFor(await AddVehicleAsync()) with { Telefon = null });
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, incomplete);

        Assert.Empty(await MineAsync(guest));
    }

    [MariaDbFact]
    public async Task AcceptingAsksBeforeItOverlaps()
    {
        var vehicle = await AddVehicleAsync();
        var (guest, _) = await GuestAsync();
        var disposition = await api.ClientAsync(TestAccounts.DisponentA);
        var asked = await AskAsync(guest, RequestFor(vehicle));
        // Planned after the guest has asked.
        await PlanAsync(vehicle, Day.AddHours(10));

        using var question = await disposition.PostAsJsonAsync($"{Requests}/{asked.Id}/accept", new { });
        await ApiAssert.StatusAsync(HttpStatusCode.Conflict, question);
        var overlap = Assert.Single(JsonNode.Parse(await question.Content.ReadAsStringAsync())!["ueberschneidungen"]!.AsArray())!;
        Assert.Contains("10:00 bis 10:30 Uhr", (string)overlap["hinweis"]!);
        Assert.Single(await RidesOfAsync(vehicle));
        Assert.Equal(MietanfrageStatus.Offen, Assert.Single(await MineAsync(guest)).Status);

        await DecideAsync(disposition, asked.Id, "accept?confirmOverlaps=true", new { });
        Assert.Equal(2, (await RidesOfAsync(vehicle)).Count);
    }

    [MariaDbFact]
    public async Task TheDispositionMayGiveAnotherVehicle()
    {
        var (vehicle, other) = (await AddVehicleAsync(), await AddVehicleAsync());
        var (guest, email) = await GuestAsync();
        var disposition = await api.ClientAsync(TestAccounts.DisponentA);
        var asked = await AskAsync(guest, RequestFor(vehicle));

        using var foreign = await disposition.PostAsJsonAsync($"{Requests}/{asked.Id}/accept", new AcceptMietanfrageRequest(api.Data.VehicleB, null));
        await ApiAssert.StatusAsync(HttpStatusCode.NotFound, foreign);
        await DecideAsync(disposition, asked.Id, "accept", new AcceptMietanfrageRequest(other, null));

        Assert.Empty(await RidesOfAsync(vehicle));
        Assert.Single(await RidesOfAsync(other));
        var own = Assert.Single(await MineAsync(guest));
        Assert.Equal(other, own.FahrzeugId);
        Assert.Contains(own.Fahrzeug!, WebUtility.HtmlDecode(await api.ReadLatestMailAsync(email)));
    }

    [MariaDbFact]
    public async Task OnlyOneOfTwoDecisionsAtTheSameTimeCounts()
    {
        var vehicle = await AddVehicleAsync();
        var (guest, email) = await GuestAsync();
        var asked = await AskAsync(guest, RequestFor(vehicle));
        var first = await api.ClientAsync(TestAccounts.DisponentA);
        var second = await api.ClientAsync(TestAccounts.DisponentFahrerA);

        var answers = await Task.WhenAll(
            first.PostAsJsonAsync($"{Requests}/{asked.Id}/accept", new { }), second.PostAsJsonAsync($"{Requests}/{asked.Id}/accept", new { }),
            first.PostAsJsonAsync($"{Requests}/{asked.Id}/reject", new { }), second.PostAsJsonAsync($"{Requests}/{asked.Id}/reject", new { }));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict, HttpStatusCode.Conflict, HttpStatusCode.Conflict], answers.Select(answer => answer.StatusCode).Order());
        var isAccepted = Assert.Single(await MineAsync(guest)).Status == MietanfrageStatus.Angenommen;
        Assert.Equal(isAccepted ? 1 : 0, (await RidesOfAsync(vehicle)).Count);
        Assert.Equal(1, await api.WithDbAsync(db => db.EmailOutbox.CountAsync(mail => mail.Recipient == email)));
        foreach (var answer in answers)
            answer.Dispose();
    }

    [MariaDbFact]
    public async Task TheRentalAndTheDecisionAreStoredTogetherOrNotAtAll()
    {
        var vehicle = await AddVehicleAsync();
        var (guest, _) = await GuestAsync();
        var disposition = await api.ClientAsync(TestAccounts.DisponentA);
        var asked = await AskAsync(guest, RequestFor(vehicle));

        using var failed = await api.WithoutLogEntryAsync("Accepted", () => disposition.PostAsJsonAsync($"{Requests}/{asked.Id}/accept", new { }));

        await ApiAssert.StatusAsync(HttpStatusCode.InternalServerError, failed);
        Assert.Empty(await RidesOfAsync(vehicle));
        Assert.Equal(MietanfrageStatus.Offen, Assert.Single(await MineAsync(guest)).Status);
    }

    [MariaDbFact]
    public async Task ARequestCountsAlsoWhenTheMailCannotBeQueued()
    {
        var (guest, _) = await GuestAsync();
        var vehicle = await AddVehicleAsync();

        var asked = await api.WithoutLogEntryAsync("EMAIL_QUEUED", () => AskAsync(guest, RequestFor(vehicle)));

        Assert.Equal(asked.Id, Assert.Single(await MineAsync(guest)).Id);
    }

    [MariaDbFact]
    public async Task ThoseWhoPlanForTheInitiativeGetTheNews()
    {
        var (guest, email) = await GuestAsync();
        var asked = await AskAsync(guest, RequestFor(await AddVehicleAsync()) with { Personenzahl = 77 });

        var recipients = await RecipientsAsync("Personen: 77");
        Assert.Superset(new HashSet<string> { TestAccounts.DisponentA.Email, TestAccounts.DisponentFahrerA.Email, TestAccounts.DisponentGastA.Email }, recipients);
        Assert.Empty(recipients.Intersect([TestAccounts.DisponentB.Email, TestAccounts.InaktivA.Email, TestAccounts.FahrerA.Email, TestAccounts.AdminA.Email, email]));

        // The log is kept longer than the request, so it does not say who asks.
        var entries = await api.WithDbAsync(db => db.AuditLogs.Where(log => log.EntityType == "RentalRequest" && log.EntityId == asked.Id.ToString()).Select(log => log.MetadataJson).ToListAsync());
        Assert.DoesNotMatch("Testverein|Vereinsausflug|0170", Assert.Single(entries));
    }

    [MariaDbFact]
    public async Task WithoutADispositionTheAdministrationGetsTheNews()
    {
        // Initiative C with one guest and somebody who has not accepted the invitation to the disposition yet.
        var (vehicle, email) = await api.WithDbAsync(async db =>
        {
            var vehicle = NewVehicle();
            vehicle.Initiative = new Initiativen { Name = "Testinitiative ohne Disposition", AngelegtAm = DateTime.UtcNow };
            db.Fahrzeuge.Add(vehicle);
            await db.SaveChangesAsync();
            var guest = (await api.CreateExtraAccountAsync(AuthUtils.GastRole)).Email;
            var invited = (await api.CreateExtraAccountAsync(AuthUtils.DisponentRole)).Email;
            await db.Benutzer.Where(user => user.Email == guest || user.Email == invited)
                .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.InitiativeId, vehicle.InitiativeId));
            await db.Benutzer.Where(user => user.Email == invited).ExecuteUpdateAsync(setters => setters.SetProperty(user => user.AktiviertAm, (DateTime?)null));
            return (vehicle.Id, guest);
        });

        await AskAsync(await api.LoginAsync(email, SeededApiFixture.Password), RequestFor(vehicle) with { Personenzahl = 78 });

        Assert.Contains(TestAccounts.AdminA.Email, await RecipientsAsync("Personen: 78"));
        Assert.DoesNotContain(TestAccounts.DisponentA.Email, await RecipientsAsync("Personen: 78"));
    }

    [MariaDbFact]
    public async Task EverybodySeesOnlyWhatConcernsThem()
    {
        var (guest, _) = await GuestAsync();
        var (other, _) = await GuestAsync();
        var asked = await AskAsync(guest, RequestFor(await AddVehicleAsync()));
        var foreign = await AskAsync(await api.ClientAsync(TestAccounts.GastB), RequestFor(api.Data.VehicleB));

        Assert.Empty(await MineAsync(other));
        var seen = (await ListAsync(await api.ClientAsync(TestAccounts.DisponentA))).Select(item => item.Id).ToList();
        Assert.Contains(asked.Id, seen);
        Assert.DoesNotContain(foreign.Id, seen);
        Assert.Contains(foreign.Id, (await ListAsync(await api.ClientAsync(TestAccounts.AdminA))).Select(item => item.Id));
    }

    [MariaDbFact]
    public async Task OpenRequestsComeFirst()
    {
        var vehicle = await AddVehicleAsync();
        var (guest, _) = await GuestAsync();
        var disposition = await api.ClientAsync(TestAccounts.DisponentA);
        var decided = new List<int>();
        foreach (var day in new[] { 1, 2 })
            decided.Add((await AskAsync(guest, RequestFor(vehicle, Day.AddDays(day)))).Id);
        var late = await AskAsync(guest, RequestFor(vehicle, Day.AddDays(9)));
        var soon = await AskAsync(guest, RequestFor(vehicle, Day.AddDays(8)));
        foreach (var id in decided)
            await DecideAsync(disposition, id, "reject", new { });

        Assert.Equal([soon.Id, late.Id, decided[1], decided[0]], (await MineAsync(guest)).Select(item => item.Id));
    }

    [MariaDbFact]
    public async Task DeletingTheAccountDeletesTheRequestButNotTheRental()
    {
        var vehicle = await AddVehicleAsync();
        var (guest, email) = await GuestAsync();
        var asked = await AskAsync(guest, RequestFor(vehicle));
        await DecideAsync(await api.ClientAsync(TestAccounts.DisponentA), asked.Id, "accept", new { });
        var id = await api.WithDbAsync(db => db.Benutzer.Where(user => user.Email == email).Select(user => user.Id).SingleAsync());

        using var deleted = await (await api.ClientAsync(TestAccounts.AdminA)).DeleteAsync($"/api/v1/users/{id}");

        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, deleted);
        Assert.False(await api.WithDbAsync(db => db.Mietanfragen.AnyAsync(item => item.Id == asked.Id)));
        Assert.Single(await RidesOfAsync(vehicle));
    }

    [MariaDbFact]
    public async Task ARequestOutlivesItsVehicleAndItsRental()
    {
        var (vehicle, other) = (await AddVehicleAsync(), await AddVehicleAsync());
        var (guest, _) = await GuestAsync();
        var disposition = await api.ClientAsync(TestAccounts.DisponentA);
        var asked = await AskAsync(guest, RequestFor(vehicle));

        using var vehicleDeleted = await disposition.DeleteAsync($"/api/v1/vehicles/{vehicle}");
        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, vehicleDeleted);
        using var withoutVehicle = await disposition.PostAsJsonAsync($"{Requests}/{asked.Id}/accept", new { });
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, withoutVehicle);
        var accepted = await DecideAsync(disposition, asked.Id, "accept", new AcceptMietanfrageRequest(other, null));

        using var rideDeleted = await disposition.DeleteAsync($"/api/v1/rides/{accepted.FahrtId}");
        await ApiAssert.StatusAsync(HttpStatusCode.OK, rideDeleted);
        var kept = Assert.Single(await ListAsync(disposition), item => item.Id == asked.Id);
        Assert.Equal((MietanfrageStatus.Angenommen, null), (kept.Status, kept.FahrtId));
    }

    [MariaDbFact]
    public async Task DeletingAnInitiativeDeletesItsRequests()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var initiative = await api.AddDeletableInitiativeAsync();
        var vehicle = await api.WithDbAsync(async db =>
        {
            var vehicle = NewVehicle();
            vehicle.InitiativeId = initiative;
            db.Fahrzeuge.Add(vehicle);
            await db.SaveChangesAsync();
            return vehicle.Id;
        });
        var asked = await AskAsync(admin, RequestFor(vehicle));

        var preview = await admin.GetFromJsonAsync<InitiativeDeletePreviewDto>($"/api/v1/admin/initiatives/{initiative}/delete-preview");
        using var deleted = await admin.DeleteAsync($"/api/v1/admin/initiatives/{initiative}");

        Assert.Equal(1, preview!.Affected.RentalRequests);
        Assert.True(deleted.IsSuccessStatusCode);
        Assert.False(await api.WithDbAsync(db => db.Mietanfragen.AnyAsync(item => item.Id == asked.Id)));
    }

    private static CreateMietanfrageRequest RequestFor(int vehicle, DateTime? day = null)
        => new(vehicle, (day ?? Day).AddHours(9), (day ?? Day).AddHours(17), "Vereinsausflug", 8, "Testverein", null, "0170 0000000", null);

    private static async Task<MietanfrageDto> AskAsync(HttpClient client, CreateMietanfrageRequest request)
    {
        using var response = await client.PostAsJsonAsync(Requests, request);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return (await response.Content.ReadFromJsonAsync<MietanfrageDto>())!;
    }

    private static async Task<MietanfrageDto> DecideAsync(HttpClient client, int id, string decision, object body)
    {
        using var response = await client.PostAsJsonAsync($"{Requests}/{id}/{decision}", body);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return (await response.Content.ReadFromJsonAsync<MietanfrageDto>())!;
    }

    private static async Task<List<MietanfrageDto>> MineAsync(HttpClient client) => (await client.GetFromJsonAsync<List<MietanfrageDto>>($"{Requests}/mine"))!;

    private static async Task<List<MietanfrageDto>> ListAsync(HttpClient client) => (await client.GetFromJsonAsync<List<MietanfrageDto>>(Requests))!;

    private Task<(HttpClient Client, string Email)> GuestAsync() => AccountAsync(AuthUtils.GastRole);

    private async Task<(HttpClient Client, string Email)> AccountAsync(string role)
    {
        var (_, email) = await api.CreateExtraAccountAsync(role);
        return (await api.LoginAsync(email, SeededApiFixture.Password), email);
    }

    private async Task PlanAsync(int vehicle, DateTime start, string status = "Offen")
    {
        using var response = await (await api.ClientAsync(TestAccounts.DisponentA)).PostAsJsonAsync("/api/v1/rides", TestData.RideRequest("Testfahrt", start, status, vehicleId: vehicle));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
    }

    private Task<List<int>> RidesOfAsync(int vehicle)
        => api.WithDbAsync(db => db.Fahrten.Where(ride => ride.FahrzeugId == vehicle).Select(ride => ride.Id).ToListAsync());

    private async Task<HashSet<string>> RecipientsAsync(string text)
        => [.. await api.WithDbAsync(db => db.EmailOutbox.Where(mail => mail.EmailType == "RentalRequestReceived" && mail.TemplateDataJson!.Contains(text)).Select(mail => mail.Recipient).ToListAsync())];

    private Task<int> AddVehicleAsync() => api.WithDbAsync(async db =>
    {
        var vehicle = NewVehicle();
        vehicle.InitiativeId = api.Data.InitiativeA;
        db.Fahrzeuge.Add(vehicle);
        await db.SaveChangesAsync();
        return vehicle.Id;
    });

    private static Fahrzeug NewVehicle() => new()
    {
        Kennzeichen = $"T-{Guid.NewGuid():N}"[..10], Bezeichnung = "Testbus Miete", Kapazitaet = 8, Status = "Einsatzbereit", Aktiv = true, Betriebsaufnahme = new DateTime(2026, 1, 1)
    };
}
