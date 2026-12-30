using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Endpoints;

public static partial class FahrtenEndpoints
{
    // Passengers keep their id, so everything that belongs to them stays, for example the check mark. Returns the
    // passengers in the order of the requests.
    private static async Task<List<FahrtTeilnehmer>> ApplyPassengersAsync(AppDbContext db, Fahrten ride, List<CreateFahrtTeilnehmerDto> requests)
    {
        var pickups = PickupsOf(db, ride);
        var known = requests.Where(request => request.Id.HasValue).ToDictionary(request => request.Id!.Value);
        var former = ride.Teilnehmer.Select(passenger => passenger.Fahrgast).OfType<Fahrgast>()
            .Where(regular => requests.All(request => request.FahrgastId != regular.Id)).ToList();

        var removed = ride.Teilnehmer.Where(passenger => !known.ContainsKey(passenger.Id)).ToList();
        db.FahrtTeilnehmer.RemoveRange(removed);

        // The database allows a regular passenger only once per ride. Two of them can only change places
        // if both leave their old place first.
        var moving = ride.Teilnehmer.Where(passenger => known.TryGetValue(passenger.Id, out var request) && request.FahrgastId != passenger.FahrgastId).ToList();
        foreach (var segment in moving.SelectMany(passenger => passenger.Teilstrecken))
        {
            segment.Fahrgast = null;
            segment.FahrgastId = null;
        }

        // Only then, so that the many new rides of a series are written together.
        if (removed.Count > 0 || moving.Count > 0)
        {
            await db.SaveChangesAsync();
        }

        var applied = new List<FahrtTeilnehmer>(requests.Count);
        foreach (var request in requests)
        {
            var passenger = ride.Teilnehmer.SingleOrDefault(item => request.Id.HasValue && item.Id == request.Id) ?? new FahrtTeilnehmer();
            await ApplyPassengerAsync(db, ride, passenger, request, former);
            applied.Add(passenger);
        }

        SortByPickupAgain(ride, pickups, requests);
        return applied;
    }

    private static async Task ApplyOnePassengerAsync(AppDbContext db, Fahrten ride, FahrtTeilnehmer passenger, CreateFahrtTeilnehmerDto request, List<Fahrgast> former)
    {
        var pickups = PickupsOf(db, ride);
        await ApplyPassengerAsync(db, ride, passenger, request, former);
        SortByPickupAgain(ride, pickups, [request]);
    }

    // When each passenger was picked up before the change, as a clock time, so that another day of the ride is no change.
    // The ride itself can have its new date already.
    private static Dictionary<int, TimeSpan?> PickupsOf(AppDbContext db, Fahrten ride)
    {
        var date = db.Entry(ride).Property(item => item.Datum).OriginalValue;
        return ride.Teilnehmer.ToDictionary(passenger => passenger.Id, passenger => SeriesChange.ClockOf(FirstSegment(passenger)?.Startzeit, date));
    }

    // The order somebody has put the passengers in counts until a pickup time changes or somebody joins. Then they are in
    // the order of the pickup times again (F07), unless the same request puts them in order.
    private static void SortByPickupAgain(Fahrten ride, Dictionary<int, TimeSpan?> before, List<CreateFahrtTeilnehmerDto> requests)
    {
        if (requests.Any(request => request.Reihenfolge.HasValue)
            || ride.Teilnehmer.All(passenger => before.TryGetValue(passenger.Id, out var pickup)
                && pickup == SeriesChange.ClockOf(FirstSegment(passenger)?.Startzeit, ride.Datum)))
        {
            return;
        }

        foreach (var segment in ride.Teilnehmer.SelectMany(passenger => passenger.Teilstrecken))
        {
            segment.Reihenfolge = null;
        }
    }

    private static async Task ApplyPassengerAsync(AppDbContext db, Fahrten ride, FahrtTeilnehmer passenger, CreateFahrtTeilnehmerDto request, List<Fahrgast> former)
    {
        var segment = FirstSegment(passenger);
        if (segment is null)
        {
            segment = new Teilstrecke
            {
                Fahrt = ride,
                Abholadresse = string.Empty,
                Zieladresse = string.Empty,
                FahrgastId = passenger.FahrgastId
            };
            passenger.Teilstrecken.Add(segment);
        }

        if (passenger.Id == 0)
        {
            ride.Teilnehmer.Add(passenger);
        }

        var phone = string.IsNullOrWhiteSpace(request.Telefonnummer) ? null : request.Telefonnummer.Trim();
        var landline = string.IsNullOrWhiteSpace(request.Festnetznummer) ? null : request.Festnetznummer.Trim();
        var mobile = string.IsNullOrWhiteSpace(request.Handynummer) ? null : request.Handynummer.Trim();
        var notes = string.IsNullOrWhiteSpace(request.Hinweise) ? null : request.Hinweise.Trim();

        // The ride keeps the name as it was when the passenger was entered, also if the master data changes later.
        if (passenger.Id == 0 || !IsSamePerson(passenger, request))
        {
            var isSameRegular = request.FahrgastId.HasValue && request.FahrgastId == passenger.FahrgastId;
            var regular = request.FahrgastId.HasValue
                ? await db.Fahrgaeste.SingleAsync(item => item.Id == request.FahrgastId.Value)
                : request.AlsStammgastSpeichern && HasName(request)
                    ? TakeSameOrNew(former, NewRegularPassenger(ride, request, phone, landline, mobile, notes))
                    : null;

            if (IsSomebodyElse(passenger, request, regular))
            {
                passenger.IstAbgehakt = false;
                passenger.AbgehaktAm = null;
            }

            // A new one has no id yet.
            int? regularId = regular is { Id: > 0 } ? regular.Id : null;
            passenger.FahrgastId = regularId;
            passenger.Fahrgast = regular;
            passenger.Vorname = regular?.Vorname ?? request.Vorname?.Trim() ?? string.Empty;
            passenger.Nachname = regular?.Nachname ?? request.Nachname?.Trim() ?? string.Empty;
            passenger.Adresse = regular?.Adresse ?? (string.IsNullOrWhiteSpace(request.Adresse) ? null : request.Adresse.Trim());
            passenger.IstTemporaer = regular is null;
            passenger.AlsStammgastGespeichert = isSameRegular ? passenger.AlsStammgastGespeichert : regular is not null && !request.FahrgastId.HasValue;
            phone ??= isSameRegular ? null : regular?.Telefonnummer;
            segment.FahrgastId = regularId;
            segment.Fahrgast = regular;
        }

        passenger.Telefonnummer = phone;
        // What the driver needs of the passenger belongs to the ride. The form fills it in from the master data when
        // a regular passenger is chosen; a change here does not change the master data.
        passenger.Festnetznummer = landline;
        passenger.Handynummer = mobile;
        passenger.Hinweise = notes;
        passenger.HatBegleitperson = request.HatBegleitperson;
        passenger.Hilfsmittel = string.IsNullOrWhiteSpace(request.Hilfsmittel) ? null : request.Hilfsmittel.Trim();
        segment.Abholadresse = request.Abholadresse?.Trim() ?? string.Empty;
        segment.Zieladresse = request.Zieladresse?.Trim() ?? string.Empty;
        segment.Startzeit = request.Startzeit;
        segment.Terminzeit = request.Terminzeit;
        segment.Endzeit = request.Endzeit;
        segment.Reihenfolge = request.Reihenfolge ?? segment.Reihenfolge;
        segment.Status = request.Status ?? segment.Status;
        var wayBack = ApplyWayBack(db, ride, passenger, segment, request);

        // Regular passengers are deactivated when their last ride is long ago, so an old ride must not set this back.
        // The last use is a moment, like the time at which somebody is added.
        if (passenger.Fahrgast is { } travelling && RideTimes.MomentOf(ride.Startzeit) is var departure && !(travelling.LetzteNutzung >= departure))
        {
            travelling.LetzteNutzung = departure;
        }

        // The cleanup skips passengers it has already made anonymous. It has to look at new data again.
        if (passenger.AnonymisiertAm.HasValue
            && (db.Entry(passenger).State != EntityState.Unchanged || db.Entry(segment).State != EntityState.Unchanged
                || (wayBack is not null && db.Entry(wayBack).State != EntityState.Unchanged)))
        {
            passenger.AnonymisiertAm = null;
        }
    }

    // Like the other details, a way back that is not sent is removed. It belongs to the same regular passenger as the way there.
    private static Teilstrecke? ApplyWayBack(AppDbContext db, Fahrten ride, FahrtTeilnehmer passenger, Teilstrecke wayThere, CreateFahrtTeilnehmerDto request)
    {
        var wayBack = WayBack(passenger);
        if (request.Rueckfahrt is not { } back)
        {
            if (wayBack is not null)
            {
                passenger.Teilstrecken.Remove(wayBack);
                db.Teilstrecken.Remove(wayBack);
            }

            return null;
        }

        if (wayBack is null)
        {
            wayBack = new Teilstrecke
            {
                Fahrt = ride,
                Art = TeilstreckenArt.Rueckfahrt,
                Abholadresse = string.Empty,
                Zieladresse = string.Empty
            };
            passenger.Teilstrecken.Add(wayBack);
        }

        wayBack.Abholadresse = back.Abholadresse?.Trim() ?? string.Empty;
        wayBack.Zieladresse = back.Zieladresse?.Trim() ?? string.Empty;
        wayBack.Startzeit = back.Startzeit;
        wayBack.Endzeit = back.Endzeit;
        wayBack.Reihenfolge = wayThere.Reihenfolge;
        wayBack.Status = request.Status ?? wayBack.Status;
        wayBack.FahrgastId = passenger.FahrgastId;
        wayBack.Fahrgast = passenger.Fahrgast;
        return wayBack;
    }

    // After a lost connection the form may be sent again. Then the regular passenger is already in the ride.
    private static Fahrgast TakeSameOrNew(List<Fahrgast> former, Fahrgast entered)
    {
        static (int, bool, string?, string?, string?, string?) Data(Fahrgast regular)
            => (regular.InitiativeId, regular.Aktiv, regular.Vorname, regular.Nachname, regular.Adresse, regular.Telefonnummer);

        // Taken, because a regular passenger can be in a ride only once.
        var same = former.FirstOrDefault(regular => Data(regular) == Data(entered));
        return same is not null && former.Remove(same) ? same : entered;
    }

    private static Fahrgast NewRegularPassenger(
        Fahrten ride,
        CreateFahrtTeilnehmerDto request,
        string? phone,
        string? landline,
        string? mobile,
        string? notes) => new()
    {
        Vorname = request.Vorname.Trim(),
        Nachname = request.Nachname.Trim(),
        Adresse = (string.IsNullOrWhiteSpace(request.Adresse) ? request.Abholadresse : request.Adresse)?.Trim() ?? string.Empty,
        Telefonnummer = phone,
        Festnetznummer = landline,
        Handynummer = mobile,
        Hinweise = notes,
        AngelegtAm = DateTime.UtcNow,
        // The ride can be an old one. Then the cleanup would deactivate the passenger right away.
        LetzteNutzung = DateTime.UtcNow,
        Aktiv = true,
        InitiativeId = ride.InitiativeId
    };

    // With the same entry as for somebody added under /api/v1/passengers. It names the id, so it is written with the next save.
    private static async Task SaveWithNewRegularsAsync(AppDbContext db, AuditService audit, int? userId, int? seriesId = null)
    {
        var added = db.ChangeTracker.Entries<Fahrgast>().Where(entry => entry.State == EntityState.Added).Select(entry => entry.Entity).ToList();
        // A new regular passenger needs the initiative, which comes after the series, see MayDriversTakeRidesAsync.
        if (added.Count > 0 && seriesId is not null)
            await db.Database.ExecuteSqlAsync($"SELECT Id FROM FahrtSerien WHERE Id = {seriesId} FOR UPDATE");

        await db.SaveChangesAsync();
        foreach (var regular in added)
        {
            audit.Add("Created", "Passenger", "Success", userId, regular.Id.ToString(), regular.InitiativeId);
        }
    }

    // It can be missing in a draft.
    private static bool HasName(CreateFahrtTeilnehmerDto request)
        => !string.IsNullOrWhiteSpace(request.Vorname) && !string.IsNullOrWhiteSpace(request.Nachname);

    // The way there. Older rides can have further route segments, which stay as they are.
    private static Teilstrecke? FirstSegment(FahrtTeilnehmer passenger)
        => passenger.Teilstrecken.Where(segment => segment.Art == TeilstreckenArt.Hinfahrt).OrderBy(segment => segment.Startzeit).FirstOrDefault();

    private static Teilstrecke? WayBack(FahrtTeilnehmer passenger)
        => passenger.Teilstrecken.FirstOrDefault(segment => segment.Art == TeilstreckenArt.Rueckfahrt);

    private static IEnumerable<Teilstrecke> FurtherSegments(FahrtTeilnehmer passenger)
        => passenger.Teilstrecken.Where(segment => segment != FirstSegment(passenger) && segment != WayBack(passenger));

    private static bool IsSameText(string? first, string? second)
        => (first ?? string.Empty).Trim() == (second ?? string.Empty).Trim();

    // Neither the name nor the link to a regular passenger changes.
    private static bool IsSamePerson(FahrtTeilnehmer passenger, CreateFahrtTeilnehmerDto request)
        => passenger.FahrgastId == request.FahrgastId
            && (request.FahrgastId.HasValue || !request.AlsStammgastSpeichern)
            && IsSameText(passenger.Vorname, request.Vorname)
            && IsSameText(passenger.Nachname, request.Nachname);

    // A corrected name is still the same person, and so is somebody who becomes a regular passenger.
    // Somebody chosen from the list is not a correction. There the whole name counts, because a typed one
    // can be divided in another place.
    private static bool IsSomebodyElse(FahrtTeilnehmer passenger, CreateFahrtTeilnehmerDto request, Fahrgast? regular)
    {
        if (passenger.FahrgastId.HasValue && request.FahrgastId.HasValue)
            return passenger.FahrgastId != request.FahrgastId;

        if (request.FahrgastId.HasValue && regular is not null)
            return !string.Equals(FullName(passenger.Vorname, passenger.Nachname), FullName(regular.Vorname, regular.Nachname), StringComparison.OrdinalIgnoreCase);

        var was = FirstAndLastName(passenger.Vorname, passenger.Nachname);
        var now = FirstAndLastName(request.Vorname, request.Nachname);
        return !IsSameText(was.First, now.First) && !IsSameText(was.Last, now.Last);
    }

    // The only name of somebody in a draft can be either of the two.
    private static (string First, string Last) FirstAndLastName(string? firstName, string? lastName)
    {
        var (first, last) = ((firstName ?? string.Empty).Trim(), (lastName ?? string.Empty).Trim());
        return (first.Length > 0 ? first : last, last.Length > 0 ? last : first);
    }

    private static string FullName(string firstName, string lastName)
        => string.Join(' ', $"{firstName} {lastName}".Split(' ', StringSplitOptions.RemoveEmptyEntries));
}
