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
        var rides = await disposition.GetFromJsonAsync<List<FahrtenDto>>(CalendarPaths.Rides(Day));
        var rental = Assert.Single(rides!, ride => ride.FahrzeugId == vehicle);
        Assert.Equal(accepted.FahrtId, rental.Id);
        Assert.Equal(("Testverein Süd", "Vermietung", "Vermietung"), (rental.Titel, rental.Fahrttyp, rental.Status));
        Assert.Equal((Day, Day, Day.AddHours(9), Day.AddHours(17)), (rental.Datum, rental.DatumBis, rental.Startzeit, rental.Endzeit));
        Assert.Contains("Telefon: 0170 0000000", rental.Bemerkung);
        var occupancy = await guest.GetFromJsonAsync<List<FahrzeugBelegungDto>>(CalendarPaths.Occupancy(Day));
        Assert.Contains(new FahrzeugBelegungDto(vehicle, Day.AddHours(9), Day.AddHours(17)), occupancy!);

        var answer = await api.ReadLatestMailAsync(email);
        Assert.Contains("angenommen", answer);
        Assert.DoesNotContain("Angefragt hattest du", answer);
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
    public async Task GuestsAskOnlyForTimesInWhichTheVehicleIsFree()
    {
        var vehicle = await AddVehicleAsync();
        var (guest, _) = await GuestAsync();
        // From 10:00 to 10:30.
        await PlanAsync(vehicle, Day.AddHours(10));
        // A draft plans nothing yet.
        await PlanAsync(vehicle, Day.AddHours(14), "Gespeichert");

        using var overIt = await guest.PostAsJsonAsync(Requests, RequestFor(vehicle));
        await ApiAssert.StatusAsync(HttpStatusCode.Conflict, overIt);
        Assert.Equal($"\"Das Fahrzeug ist in dieser Zeit schon belegt: am {Day:dd.MM.yyyy} von 10:00 bis 10:30 Uhr. Bitte wähle eine andere Zeit oder ein anderes Fahrzeug.\"",
            System.Text.RegularExpressions.Regex.Unescape(await overIt.Content.ReadAsStringAsync()));
        using var overDays = await guest.PostAsJsonAsync(Requests, RequestFor(vehicle, Day.AddDays(-2)) with { Bis = Day.AddDays(2) });
        await ApiAssert.StatusAsync(HttpStatusCode.Conflict, overDays);
        Assert.Empty(await MineAsync(guest));

        // The rest of the day stays free, up to the minute.
        await AskAsync(guest, RequestFor(vehicle) with { Bis = Day.AddHours(10) });
        var after = await AskAsync(guest, RequestFor(vehicle) with { Von = Day.AddHours(10.5) });
        await AskAsync(guest, RequestFor(await AddVehicleAsync()));

        // An accepted request takes the vehicle for its own time only.
        await DecideAsync(await api.ClientAsync(TestAccounts.DisponentA), after.Id, "accept", new { });
        var (other, _) = await GuestAsync();
        using var duringRental = await other.PostAsJsonAsync(Requests, RequestFor(vehicle) with { Von = Day.AddHours(16), Bis = Day.AddHours(18) });
        await ApiAssert.StatusAsync(HttpStatusCode.Conflict, duringRental);
        await AskAsync(other, RequestFor(vehicle) with { Von = Day.AddHours(17), Bis = Day.AddHours(18) });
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
    public async Task TheDispositionMayChangeThePeriod()
    {
        var vehicle = await AddVehicleAsync();
        var (guest, email) = await GuestAsync();
        var disposition = await api.ClientAsync(TestAccounts.DisponentA);
        var asked = await AskAsync(guest, RequestFor(vehicle));
        var changed = new AcceptMietanfrageRequest(null, "Vorher ist die Werkstatt dran.", Day.AddHours(11), Day.AddDays(1));

        foreach (var wrong in new[] { changed with { Bis = Day.AddHours(11) }, changed with { Bis = Day.AddYears(3) }, changed with { Von = Day.AddYears(-1), Bis = Day.AddDays(-90) } })
        {
            using var refused = await disposition.PostAsJsonAsync($"{Requests}/{asked.Id}/accept", wrong);
            await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, refused);
        }

        Assert.Empty(await RidesOfAsync(vehicle));
        // The changed period is the one that is checked: the ride at nine does not matter any more.
        await PlanAsync(vehicle, Day.AddHours(9));
        var accepted = await DecideAsync(disposition, asked.Id, "accept", changed);

        Assert.Equal((Day.AddHours(11), Day.AddDays(1)), (accepted.Von, accepted.Bis));
        var rental = await api.WithDbAsync(db => db.Fahrten.AsNoTracking().SingleAsync(ride => ride.Id == accepted.FahrtId));
        Assert.Equal((Day, Day.AddDays(1), Day.AddHours(11), Day.AddDays(1)), (rental.Datum, rental.DatumBis, rental.Startzeit, rental.Endzeit));
        var own = Assert.Single(await MineAsync(guest));
        Assert.Equal((Day.AddHours(11), Day.AddDays(1)), (own.Von, own.Bis));
        // The guest is told that it is not what was asked for.
        var answer = WebUtility.HtmlDecode(await api.ReadLatestMailAsync(email));
        Assert.Contains($"Zeitraum: am {Day:dd.MM.yyyy} von 11:00 bis 00:00 Uhr", answer);
        Assert.Contains($"Angefragt hattest du das Fahrzeug am {Day:dd.MM.yyyy} von 09:00 bis 17:00 Uhr. Nachricht der Disposition: Vorher ist die Werkstatt dran.", answer);
    }

    // Everything the guest wrote goes into the remark of the rental.
    [MariaDbFact]
    public async Task ARequestWithTheLongestTextsCanBeAccepted()
    {
        var vehicle = await AddVehicleAsync();
        var (guest, _) = await GuestAsync();
        var disposition = await api.ClientAsync(TestAccounts.DisponentA);
        var asked = await AskAsync(guest, RequestFor(vehicle) with
        {
            Zweck = new string('Z', Mietanfrage.MaxZweckLength),
            Personenzahl = RentalRequestRules.MaxPersons,
            Mieter = new string('M', Mietanfrage.MaxMieterLength),
            Ansprechperson = new string('A', Mietanfrage.MaxAnsprechpersonLength),
            Telefon = new string('1', Mietanfrage.MaxTelefonLength),
            Bemerkung = new string('B', RentalRequestRules.MaxRemarkLength)
        });

        var accepted = await DecideAsync(disposition, asked.Id, "accept", new { });

        Assert.Equal(MietanfrageStatus.Angenommen, accepted.Status);
    }

    // The ride form puts the end together from the last day and the clock time, see dashboardState.ts.
    [MariaDbTheory]
    [InlineData(18, 3)]
    [InlineData(9, 1)]
    [InlineData(0, 1)]
    public async Task ARentalUntilMidnightKeepsItsEndWhenItIsSavedAgain(int fromHour, int days)
    {
        var vehicle = await AddVehicleAsync();
        var (guest, _) = await GuestAsync();
        var disposition = await api.ClientAsync(TestAccounts.DisponentA);
        var asked = await AskAsync(guest, RequestFor(vehicle) with { Von = Day.AddHours(fromHour), Bis = Day.AddDays(days) });
        var accepted = await DecideAsync(disposition, asked.Id, "accept", new { });
        var ride = (await disposition.GetFromJsonAsync<FahrtenDto>($"/api/v1/rides/{accepted.FahrtId}"))!;

        var saved = await SaveRideAsync(disposition, ride.Id, form => form with { Endzeit = ride.DatumBis!.Value.Date + ride.Endzeit!.Value.TimeOfDay, Bemerkung = "Kaution bezahlt" });

        Assert.Equal(Day.AddDays(days), saved.Endzeit);
        // The day after is still free.
        await AskAsync(guest, RequestFor(vehicle) with { Von = Day.AddDays(days), Bis = Day.AddDays(days).AddHours(8) });
    }

    // Guest and disposition see the same as the calendar, whatever happens to the rental after it was accepted.
    [MariaDbFact]
    public async Task AnAcceptedRequestFollowsItsRentalInTheCalendar()
    {
        var (vehicle, other) = (await AddVehicleAsync(), await AddVehicleAsync());
        var (guest, _) = await GuestAsync();
        var disposition = await api.ClientAsync(TestAccounts.DisponentA);
        var asked = await AskAsync(guest, RequestFor(vehicle));
        var accepted = await DecideAsync(disposition, asked.Id, "accept", new { });
        var ride = accepted.FahrtId!.Value;

        async Task AssertBothSeeAsync(MietanfrageStatus status, DateTime from, DateTime to)
        {
            var planned = Assert.Single(await ListAsync(disposition), item => item.Id == asked.Id);
            var own = Assert.Single(await MineAsync(guest));
            Assert.All([planned, own], seen => Assert.Equal((status, other, from, to), (seen.Status, seen.FahrzeugId, seen.Von, seen.Bis)));
            Assert.NotEqual(accepted.Fahrzeug, own.Fahrzeug);
            Assert.Null(own.FahrtId);
        }

        var next = Day.AddDays(1);
        await SaveRideAsync(disposition, ride, form => form with { Datum = next, DatumBis = next, Startzeit = next.AddHours(10), Endzeit = next.AddHours(12), FahrzeugId = other });
        await AssertBothSeeAsync(MietanfrageStatus.Angenommen, next.AddHours(10), next.AddHours(12));

        // Without an end it lasts until the end of its last day.
        await SaveRideAsync(disposition, ride, form => form with { Endzeit = null });
        await AssertBothSeeAsync(MietanfrageStatus.Angenommen, next.AddHours(10), next.AddDays(1));

        // A draft plans nothing, also when it is changed. The request keeps what was planned last.
        await SaveRideAsync(disposition, ride, form => form with { Status = "Gespeichert" });
        await SaveRideAsync(disposition, ride, form => form with { Status = "Gespeichert", Startzeit = next.AddHours(14), Endzeit = next.AddHours(15), FahrzeugId = vehicle });
        await AssertBothSeeAsync(MietanfrageStatus.Entfallen, next.AddHours(10), next.AddDays(1));
        using var decidedAgain = await disposition.PostAsJsonAsync($"{Requests}/{asked.Id}/accept", new { });
        await ApiAssert.StatusAsync(HttpStatusCode.Conflict, decidedAgain);
        Assert.Contains("inzwischen schon angenommen", await decidedAgain.Content.ReadAsStringAsync());

        await SaveRideAsync(disposition, ride, form => form with { FahrzeugId = other });
        await AssertBothSeeAsync(MietanfrageStatus.Angenommen, next.AddHours(14), next.AddHours(15));

        using var deleted = await disposition.DeleteAsync($"/api/v1/rides/{ride}");
        await ApiAssert.StatusAsync(HttpStatusCode.OK, deleted);
        await AssertBothSeeAsync(MietanfrageStatus.Entfallen, next.AddHours(14), next.AddHours(15));
    }

    [MariaDbFact]
    public async Task AnAcceptedRequestFollowsAVehicleAssignedOnItsOwn()
    {
        var (vehicle, other) = (await AddVehicleAsync(), await AddVehicleAsync());
        var (guest, _) = await GuestAsync();
        var disposition = await api.ClientAsync(TestAccounts.DisponentA);
        var asked = await AskAsync(guest, RequestFor(vehicle));
        var accepted = await DecideAsync(disposition, asked.Id, "accept", new { });

        using var assigned = await disposition.PatchAsync($"/api/v1/rides/{accepted.FahrtId}/vehicle/{other}", null);

        await ApiAssert.StatusAsync(HttpStatusCode.OK, assigned);
        var own = Assert.Single(await MineAsync(guest));
        Assert.Equal((MietanfrageStatus.Angenommen, other, asked.Von, asked.Bis), (own.Status, own.FahrzeugId, own.Von, own.Bis));
    }

    // Clearing the calendar of what has taken place does not cancel it afterwards.
    [MariaDbTheory]
    [InlineData(-10, MietanfrageStatus.Angenommen)]
    [InlineData(10, MietanfrageStatus.Entfallen)]
    public async Task OnlyARentalThatIsNotOverIsCancelledByDeletingIt(int daysFromToday, MietanfrageStatus expected)
    {
        var vehicle = await AddVehicleAsync();
        var (guest, _) = await GuestAsync();
        var disposition = await api.ClientAsync(TestAccounts.DisponentA);
        var asked = await AskAsync(guest, RequestFor(vehicle));
        var accepted = await DecideAsync(disposition, asked.Id, "accept", new { });
        var day = RideTimes.LocalNow().Date.AddDays(daysFromToday);
        await SaveRideAsync(disposition, accepted.FahrtId!.Value, form => form with { Datum = day, DatumBis = day, Startzeit = day.AddHours(9), Endzeit = day.AddHours(17) });

        using var deleted = await disposition.DeleteAsync($"/api/v1/rides/{accepted.FahrtId}");

        await ApiAssert.StatusAsync(HttpStatusCode.OK, deleted);
        var own = Assert.Single(await MineAsync(guest));
        Assert.Equal((expected, day.AddHours(9), day.AddHours(17)), (own.Status, own.Von, own.Bis));
    }

    // Every way on which a rental leaves the calendar. By then the guest counts on it.
    [MariaDbTheory]
    [InlineData("deleted")]
    [InlineData("draft")]
    [InlineData("another type of ride")]
    public async Task TheGuestIsToldOnceThatTheRentalIsCancelled(string way)
    {
        var (guest, email, disposition, accepted) = await AcceptedAsync();
        var ride = accepted.FahrtId!.Value;

        if (way == "deleted")
            await DeleteRideAsync(disposition, ride);
        else if (way == "draft")
            await SaveRideAsync(disposition, ride, form => form with { Status = "Gespeichert" });
        else
            await SaveRideAsync(disposition, ride, form => form with { Fahrttyp = "standard", Zielort = "Testziel" },
                new CreateFahrtTeilnehmerDto(null, "Anna", "Testgast", null, "+49 000 100", false, "Abholstelle", "Testziel", Day.AddHours(9), null, null, null));

        Assert.Equal(["RentalRequestAccepted", "RentalRequestCancelled"], await MailsAsync(email));
        Assert.Equal(MietanfrageStatus.Entfallen, Assert.Single(await MineAsync(guest)).Status);
        var mail = WebUtility.HtmlDecode(await api.ReadLatestMailAsync(email));
        Assert.Contains("die Vermietung findet aber leider nicht mehr statt", mail);
        Assert.Contains($"Fahrzeug: {accepted.Fahrzeug}", mail);
        Assert.Contains($"Zeitraum: am {Day:dd.MM.yyyy} von 09:00 bis 17:00 Uhr", mail);
        // What was written with the acceptance is out of date, and the rest stands in the application.
        Assert.DoesNotMatch("Schlüssel|Vereinsausflug|Testverein|0170", mail);

        // They know it already.
        if (way != "deleted")
        {
            await SaveRideAsync(disposition, ride, form => form with { Status = "Gespeichert", Bemerkung = "Geändert" });
            await DeleteRideAsync(disposition, ride);
            Assert.Equal(2, (await MailsAsync(email)).Length);
        }
    }

    // Otherwise they would stay at home although the vehicle is waiting for them.
    [MariaDbFact]
    public async Task TheGuestIsToldThatACancelledRentalIsPlannedAgain()
    {
        var (_, email, disposition, accepted) = await AcceptedAsync();
        var (ride, next) = (accepted.FahrtId!.Value, Day.AddDays(1));

        await SaveRideAsync(disposition, ride, form => form with { Status = "Gespeichert" });
        await SaveRideAsync(disposition, ride, form => form with { Datum = next, DatumBis = next, Startzeit = next.AddHours(10), Endzeit = next.AddHours(12) });

        Assert.Equal(["RentalRequestAccepted", "RentalRequestCancelled", "RentalRequestAccepted"], await MailsAsync(email));
        var mail = WebUtility.HtmlDecode(await api.ReadLatestMailAsync(email));
        Assert.Contains($"am {next:dd.MM.yyyy} von 10:00 bis 12:00 Uhr", mail);
        Assert.Contains("Die Vermietung war entfallen und ist jetzt wieder eingeplant. Nachricht der Disposition: Schlüssel liegt im Rathaus.", mail);
    }

    // The guest sees the new state in the application, and the disposition tells them.
    [MariaDbFact]
    public async Task AnotherPeriodOrVehicleSendsNoMail()
    {
        var (guest, email, disposition, accepted) = await AcceptedAsync();
        var (ride, next, other) = (accepted.FahrtId!.Value, Day.AddDays(1), await AddVehicleAsync());

        await SaveRideAsync(disposition, ride, form => form with { Datum = next, DatumBis = next, Startzeit = next.AddHours(10), Endzeit = next.AddHours(12) });
        using var assigned = await disposition.PatchAsync($"/api/v1/rides/{ride}/vehicle/{other}", null);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, assigned);
        // The rental stays in the calendar and needs another vehicle.
        using var vehicleDeleted = await disposition.DeleteAsync($"/api/v1/vehicles/{other}?confirmPlannedRides=true");
        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, vehicleDeleted);
        var own = Assert.Single(await MineAsync(guest));
        Assert.Equal((MietanfrageStatus.Angenommen, null, next.AddHours(10)), (own.Status, own.FahrzeugId, own.Von));

        Assert.Equal(["RentalRequestAccepted"], await MailsAsync(email));
    }

    [MariaDbFact]
    public async Task NobodyIsToldAboutARentalThatIsOver()
    {
        var (_, email, disposition, accepted) = await AcceptedAsync();
        var (ride, past) = (accepted.FahrtId!.Value, RideTimes.LocalNow().Date.AddDays(-10));

        await SaveRideAsync(disposition, ride, form => form with { Status = "Gespeichert" });
        await SaveRideAsync(disposition, ride, form => form with { Datum = past, DatumBis = past, Startzeit = past.AddHours(9), Endzeit = past.AddHours(17) });
        await DeleteRideAsync(disposition, ride);

        Assert.Equal(["RentalRequestAccepted", "RentalRequestCancelled"], await MailsAsync(email));
    }

    // Deleted by an admin: they see the accounts of all initiatives, so nothing else keeps the mail back.
    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABlockedOrMovedAccountIsNotToldAboutTheRental(bool isBlocked)
    {
        var (_, email, _, accepted) = await AcceptedAsync();
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Email == email).ExecuteUpdateAsync(set => set
            .SetProperty(user => user.Aktiv, !isBlocked)
            .SetProperty(user => user.InitiativeId, isBlocked ? api.Data.InitiativeA : api.Data.InitiativeB)));

        await DeleteRideAsync(await api.ClientAsync(TestAccounts.AdminA), accepted.FahrtId!.Value);

        Assert.Equal(["RentalRequestAccepted"], await MailsAsync(email));
    }

    // Entered by the disposition itself, without anybody who has asked for it.
    [MariaDbFact]
    public async Task ARentalWithoutARequestTellsNobody()
    {
        var disposition = await api.ClientAsync(TestAccounts.DisponentA);
        var vehicle = await AddVehicleAsync();
        var form = new FahrtMetaDto("Testverein", Day, Day, "", "rental", Day.AddHours(9), Day.AddHours(17), null, "Vermietung", null, vehicle, null);
        using var created = await disposition.PostAsJsonAsync("/api/v1/rides", new CreateFahrtRequest(form, []));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, created);
        var before = await api.WithDbAsync(db => db.EmailOutbox.CountAsync());

        await DeleteRideAsync(disposition, Assert.Single(await RidesOfAsync(vehicle)));

        Assert.Equal(before, await api.WithDbAsync(db => db.EmailOutbox.CountAsync()));
    }

    [MariaDbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheRentalIsCancelledAlsoWhenTheGuestCannotBeTold(bool isDeleted)
    {
        var (guest, email, disposition, accepted) = await AcceptedAsync();
        var ride = accepted.FahrtId!.Value;

        // Both check that the request has succeeded.
        await api.WithoutMailToAsync(email, async () =>
        {
            if (isDeleted)
                await DeleteRideAsync(disposition, ride);
            else
                await SaveRideAsync(disposition, ride, form => form with { Status = "Gespeichert" });
            return true;
        });

        Assert.Equal(["RentalRequestAccepted"], await MailsAsync(email));
        Assert.Equal(MietanfrageStatus.Entfallen, Assert.Single(await MineAsync(guest)).Status);
        Assert.Equal(isDeleted ? 0 : 1, (await RidesOfAsync(accepted.FahrzeugId!.Value)).Count);
    }

    [MariaDbFact]
    public async Task TwoDeletionsAtTheSameTimeSendOneMail()
    {
        var (_, email, disposition, accepted) = await AcceptedAsync();
        var other = await api.ClientAsync(TestAccounts.DisponentFahrerA);

        var answers = await Task.WhenAll(new[] { disposition, other, disposition, other }.Select(client => client.DeleteAsync($"/api/v1/rides/{accepted.FahrtId}")));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.NotFound], answers.Select(answer => answer.StatusCode).Order());
        Assert.Equal(["RentalRequestAccepted", "RentalRequestCancelled"], await MailsAsync(email));
        foreach (var answer in answers)
            answer.Dispose();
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

        var asked = await api.WithoutNewsAsync(() => AskAsync(guest, RequestFor(vehicle) with { Personenzahl = 76 }));

        Assert.Equal(asked.Id, Assert.Single(await MineAsync(guest)).Id);
        Assert.Empty(await RecipientsAsync("Personen: 76"));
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
        Assert.Equal((MietanfrageStatus.Entfallen, null), (kept.Status, kept.FahrtId));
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

    private async Task<(HttpClient Guest, string Email, HttpClient Disposition, MietanfrageDto Accepted)> AcceptedAsync()
    {
        var (guest, email) = await GuestAsync();
        var disposition = await api.ClientAsync(TestAccounts.DisponentA);
        var asked = await AskAsync(guest, RequestFor(await AddVehicleAsync()));
        return (guest, email, disposition, await DecideAsync(disposition, asked.Id, "accept", new AcceptMietanfrageRequest(null, "Schlüssel liegt im Rathaus.")));
    }

    private static async Task DeleteRideAsync(HttpClient client, int id)
    {
        using var deleted = await client.DeleteAsync($"/api/v1/rides/{id}");
        await ApiAssert.StatusAsync(HttpStatusCode.OK, deleted);
    }

    private async Task<string[]> MailsAsync(string email)
        => [.. await api.WithDbAsync(db => db.EmailOutbox.Where(mail => mail.Recipient == email).OrderBy(mail => mail.CreatedAtUtc).Select(mail => mail.EmailType).ToListAsync())];

    // Opens the rental in the ride form, changes something and saves it.
    private static async Task<FahrtenDto> SaveRideAsync(HttpClient client, int id, Func<FahrtMetaDto, FahrtMetaDto> change, params CreateFahrtTeilnehmerDto[] passengers)
    {
        var ride = (await client.GetFromJsonAsync<FahrtenDto>($"/api/v1/rides/{id}"))!;
        var form = change(new FahrtMetaDto(ride.Titel, ride.Datum, ride.DatumBis, "", "rental", ride.Startzeit, ride.Endzeit, ride.Bemerkung, "Vermietung", null, ride.FahrzeugId, ride.InitiativeId));
        using var saved = await client.PutAsJsonAsync($"/api/v1/rides/{id}?version={ride.Version}", new UpdateFahrtRequest(form, [.. passengers]));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);
        return (await saved.Content.ReadFromJsonAsync<FahrtenDto>())!;
    }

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
