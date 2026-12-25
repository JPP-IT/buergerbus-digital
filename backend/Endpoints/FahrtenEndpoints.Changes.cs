using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BuergerbusAPI.Endpoints;

// What has changed in a ride (F13), for its version and for its history in the audit log. The log is kept longer than
// the passengers are, so it has no names, addresses, phone numbers or notes: of those only that they were changed.
public static partial class FahrtenEndpoints
{
    private const string PassengerReplaced = "Fahrgast ersetzt";

    // Without values only the change itself is kept. People are kept by their id and named when somebody reads it.
    internal sealed record RideChange(
        [property: JsonPropertyName("feld")] string Feld,
        [property: JsonPropertyName("alt")] string? Alt = null,
        [property: JsonPropertyName("neu")] string? Neu = null,
        [property: JsonPropertyName("teilnehmerId")] int? TeilnehmerId = null,
        [property: JsonPropertyName("altFahrerId")] int? AltFahrerId = null,
        [property: JsonPropertyName("neuFahrerId")] int? NeuFahrerId = null);

    private static readonly JsonSerializerOptions WithoutNulls = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    internal sealed record RideState(FahrtMetaDto Fahrt, List<CreateFahrtTeilnehmerDto> Teilnehmer, HashSet<int> Abgehakt, HashSet<int> HierGespeichert);

    private static RideState StateOf(Fahrten ride) => new(
        MetaOf(ride),
        [.. ride.Teilnehmer.OrderBy(passenger => passenger.Id).Select(RequestOf)],
        CheckMarksOf(ride),
        [.. ride.Teilnehmer.Where(passenger => passenger.AlsStammgastGespeichert).Select(passenger => passenger.Id)]);

    private static HashSet<int> CheckMarksOf(Fahrten ride)
        => [.. ride.Teilnehmer.Where(passenger => passenger.IstAbgehakt).Select(passenger => passenger.Id)];

    /// <summary>
    /// Everything that is different. Whatever is missing here does not count as a change, so somebody else could
    /// overwrite it unnoticed. RideHistoryApiTests goes through every detail a form can send.
    /// </summary>
    private static List<RideChange> ChangesOf(RideState before, RideState after, IReadOnlyDictionary<int, string> vehicles)
    {
        var (was, now) = (before.Fahrt, after.Fahrt);
        var changes = new List<RideChange>();
        void Value(string field, string? old, string? current)
        {
            if (old != current) changes.Add(new RideChange(field, old, current));
        }

        Value("Status", PhaseOf(was.Status), PhaseOf(now.Status));
        Value("Datum", DateText(was.Datum), DateText(now.Datum));
        // Except for rentals the last day follows from the end.
        if (IsRentalRide(now.Fahrttyp) || (IsSameClock(was.Endzeit, was.Datum, now.Endzeit, now.Datum) && was.DatumBis - was.Datum != now.DatumBis - now.Datum))
            Value("Enddatum", DateText(was.DatumBis), DateText(now.DatumBis));
        Value("Fahrtart", KindOf(was.Fahrttyp), KindOf(now.Fahrttyp));
        if (!IsSameText(was.Titel, now.Titel)) changes.Add(new RideChange("Titel"));

        // In a theme ride everybody goes to the destination of the ride. In other rides it follows from the passengers.
        var passengers = PassengerChanges(before, after, IsThemeRide(now.Fahrttyp) && !IsSameText(was.Zielort, now.Zielort) ? now.Zielort : null);
        if (!IsSameText(was.Zielort, now.Zielort) && (IsThemeRide(now.Fahrttyp) || !passengers.Any(change => change.Feld.StartsWith("Fahrgast") || change.Feld == "Ziel")))
            changes.Add(new RideChange("Fahrtziel"));

        if (was.FahrzeugId != now.FahrzeugId)
        {
            string? NameOf(int? id) => id is int known ? vehicles.GetValueOrDefault(known, "unbekanntes Fahrzeug") : null;
            changes.Add(new RideChange("Fahrzeug", NameOf(was.FahrzeugId), NameOf(now.FahrzeugId)));
        }

        Value("Fahrzeugtour", was.Tour, now.Tour);
        if (was.FahrerId != now.FahrerId) changes.Add(new RideChange("Fahrer", AltFahrerId: was.FahrerId, NeuFahrerId: now.FahrerId));
        AddTime(changes, "Abfahrt", was.Startzeit, was.Datum, now.Startzeit, now.Datum);
        AddTime(changes, "Endzeit", was.Endzeit, was.Datum, now.Endzeit, now.Datum);
        if (!IsSameText(was.Bemerkung, now.Bemerkung)) changes.Add(new RideChange("Bemerkungen"));
        changes.AddRange(passengers);

        return changes;
    }

    private static List<RideChange> PassengerChanges(RideState before, RideState after, string? newDestination)
    {
        var earlier = before.Teilnehmer.ToDictionary(passenger => passenger.Id!.Value);
        var present = after.Teilnehmer.Select(passenger => passenger.Id!.Value).ToHashSet();
        var changes = new List<RideChange>();
        foreach (var id in earlier.Keys.Where(id => !present.Contains(id)))
            changes.Add(new RideChange("Fahrgast entfernt", TeilnehmerId: id));

        var isReordered = false;
        foreach (var passenger in after.Teilnehmer)
        {
            var id = passenger.Id!.Value;
            if (!earlier.TryGetValue(id, out var was))
            {
                changes.Add(new RideChange("Fahrgast hinzugefügt", TeilnehmerId: id));
                continue;
            }

            isReordered |= was.Reihenfolge != passenger.Reihenfolge;
            // Somebody saved as a regular passenger here was typed, not chosen from the list, so a corrected name is the same person.
            var isTyped = after.HierGespeichert.Contains(id) && was.FahrgastId != passenger.FahrgastId;
            var isReplaced = SeriesChange.IsSomebodyElse(was, isTyped ? passenger with { FahrgastId = null } : passenger);
            if (isReplaced)
                changes.Add(new RideChange(PassengerReplaced, TeilnehmerId: id));
            else
                AddPassengerChanges(changes, was, before.Fahrt.Datum, passenger, after.Fahrt.Datum, newDestination);

            // The check mark was the one of the passenger before.
            if (before.Abgehakt.Contains(id) && !after.Abgehakt.Contains(id))
                changes.Add(new RideChange("Haken entfernt", TeilnehmerId: isReplaced ? null : id));
        }

        // Somebody new or gone gives the others new numbers, which is no change of its own while their order stays. Neither
        // is it if they lose their numbers because a pickup time has changed.
        IEnumerable<int> OrderOfThoseInBoth(RideState state) => state.Teilnehmer
            .Where(passenger => present.Contains(passenger.Id!.Value) && earlier.ContainsKey(passenger.Id.Value)).OrderBy(OrderKey).Select(passenger => passenger.Id!.Value);
        var isSameGroup = earlier.Count == present.Count && earlier.Keys.All(present.Contains);
        var isPutInOrder = isSameGroup && after.Teilnehmer.Any(passenger => passenger.Reihenfolge.HasValue);
        if (isReordered && (isPutInOrder || !OrderOfThoseInBoth(before).SequenceEqual(OrderOfThoseInBoth(after))))
            changes.Add(new RideChange("Reihenfolge"));

        return changes;
    }

    private static void AddPassengerChanges(
        List<RideChange> changes, CreateFahrtTeilnehmerDto was, DateTime wasOn, CreateFahrtTeilnehmerDto now, DateTime nowOn, string? newDestination)
    {
        var id = now.Id;
        void Changed(string field, params (string? Old, string? Current)[] texts)
        {
            if (texts.Any(text => !IsSameText(text.Old, text.Current))) changes.Add(new RideChange(field, TeilnehmerId: id));
        }

        bool GoesAlong(string? place) => newDestination is not null && IsSameText(place, newDestination);

        Changed("Name", (was.Vorname, now.Vorname), (was.Nachname, now.Nachname));
        if (was.FahrgastId != now.FahrgastId) changes.Add(new RideChange("Stammgast", TeilnehmerId: id));
        Changed("Anschrift", (was.Adresse, now.Adresse));
        Changed("Telefon", (was.Telefonnummer, now.Telefonnummer), (was.Festnetznummer, now.Festnetznummer), (was.Handynummer, now.Handynummer));
        Changed("Abholort", (was.Abholadresse, now.Abholadresse));
        if (!GoesAlong(now.Zieladresse)) Changed("Ziel", (was.Zieladresse, now.Zieladresse));
        AddTime(changes, "Abholung", was.Startzeit, wasOn, now.Startzeit, nowOn, id);
        AddTime(changes, "Termin/Ankunft", was.Terminzeit, wasOn, now.Terminzeit, nowOn, id);
        AddTime(changes, "Ausstieg", was.Endzeit, wasOn, now.Endzeit, nowOn, id);
        if (was.HatBegleitperson != now.HatBegleitperson) changes.Add(new RideChange("Begleitperson", TeilnehmerId: id));
        Changed("Hinweise für die Fahrt", (was.Hilfsmittel, now.Hilfsmittel), (was.Hinweise, now.Hinweise));
        Changed("Streckenstatus", (was.Status, now.Status));

        if (was.Rueckfahrt is { } wasBack && now.Rueckfahrt is { } back)
        {
            if (!GoesAlong(back.Abholadresse)) Changed("Abholort Rückfahrt", (wasBack.Abholadresse, back.Abholadresse));
            Changed("Ziel Rückfahrt", (wasBack.Zieladresse, back.Zieladresse));
            AddTime(changes, "Abholung Rückfahrt", wasBack.Startzeit, wasOn, back.Startzeit, nowOn, id);
            AddTime(changes, "Ankunft Rückfahrt", wasBack.Endzeit, wasOn, back.Endzeit, nowOn, id);
        }
        else if ((was.Rueckfahrt is null) != (now.Rueckfahrt is null))
        {
            changes.Add(new RideChange("Rückfahrt", was.Rueckfahrt is null ? "nein" : "ja", now.Rueckfahrt is null ? "nein" : "ja", id));
        }
    }

    // Times have a date too. If only the day of the ride changes, they are still the same.
    private static bool IsSameClock(DateTime? was, DateTime wasOn, DateTime? now, DateTime nowOn)
        => SeriesChange.ClockOf(was, wasOn) == SeriesChange.ClockOf(now, nowOn);

    private static void AddTime(List<RideChange> changes, string field, DateTime? was, DateTime wasOn, DateTime? now, DateTime nowOn, int? passengerId = null)
    {
        if (!IsSameClock(was, wasOn, now, nowOn))
            changes.Add(new RideChange(field, TimeText(was, wasOn), TimeText(now, nowOn), passengerId));
    }

    private static string? TimeText(DateTime? time, DateTime date)
        => time is not { } value || value == default ? null
            : value.ToString(value.Date == date.Date ? "HH:mm" : "dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

    private static string? DateText(DateTime? date) => date?.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    private static string PhaseOf(string status)
        => IsDraft(status) ? "Entwurf" : IsCancelledRideStatus(status) ? "Storniert" : IsCompleted(status) ? "Abgeschlossen" : "Geplant";

    private static string KindOf(string type) => IsRentalRide(type) ? "Vermietung" : IsThemeRide(type) ? "Themenfahrt" : "Standardfahrt";

    internal static string VehicleName(Fahrzeug vehicle) => $"{vehicle.Bezeichnung} ({vehicle.Kennzeichen})";

    /// <summary>Counts and logs what has changed in rides that are locked. Rides that are as they were stay out of it.</summary>
    private static async Task RecordChangesAsync(
        AppDbContext db, AuditService audit, string action, int? userId, IReadOnlyCollection<(Fahrten Ride, RideState Before)> rides, Func<Fahrten, object>? details = null)
    {
        var vehicleIds = rides.SelectMany(item => new[] { item.Before.Fahrt.FahrzeugId, item.Ride.FahrzeugId }).Distinct().ToList();
        var vehicles = (await db.Fahrzeuge.AsNoTracking().Where(vehicle => vehicleIds.Contains(vehicle.Id)).ToListAsync()).ToDictionary(vehicle => vehicle.Id, VehicleName);
        var changed = rides.Select(item => (item.Ride, Changes: ChangesOf(item.Before, StateOf(item.Ride), vehicles))).Where(item => item.Changes.Count > 0).ToList();

        await CountChangeAsync(db, userId, [.. changed.Select(item => item.Ride)]);
        foreach (var (ride, changes) in changed)
            AddRideEntry(audit, action, userId, ride, details?.Invoke(ride), changes);

        await db.SaveChangesAsync();
    }

    /// <summary>Changes, counts and logs the rides that <see cref="LockRidesAsync"/> has locked.</summary>
    // A vehicle or a passenger can have moved to another initiative. Its rides there change too, with an entry there.
    /// <returns>What to tell the drivers and the disposition after the commit, see <see cref="TellAboutAsync"/>.</returns>
    internal static async Task<List<StoredChange>> ChangeRidesAsync(
        AppDbContext db, AuditService audit, string action, int? userId, Expression<Func<Fahrten, bool>> concerned, RideChange description, Action<Fahrten>? change = null)
    {
        var stored = new List<StoredChange>();
        await db.AcrossInitiativesAsync(async () =>
        {
            var rides = await db.Fahrten.Include(ride => ride.Teilnehmer).Where(concerned).ToListAsync();
            if (change is not null)
            {
                // Without an end of its own a ride lasts until the last passenger is out.
                var ids = rides.Select(ride => ride.Id).ToList();
                await db.Teilstrecken.Where(leg => ids.Contains(leg.FahrtId)).LoadAsync();
                foreach (var ride in rides)
                {
                    var before = StateOf(ride);
                    change(ride);
                    // Completing it once more would keep the names of its passengers longer.
                    if (!IsCompleted(ride.Status))
                        ApplyStatus(ride);
                    stored.Add(new StoredChange(ride.Id, before, StateOf(ride)));
                }
            }

            await CountChangeAsync(db, userId, rides);
            foreach (var ride in rides)
                AddRideEntry(audit, action, userId, ride, null, [description]);

            await db.SaveChangesAsync();
        });
        return stored;
    }

    /// <summary>
    /// Before an initiative is deleted: vehicles and passengers that have moved there can still be entered in rides of
    /// their former initiative. These rides, locked by <see cref="LockRidesAsync"/>, keep the names, but not the link.
    /// </summary>
    internal static async Task ReleaseFromInitiativeAsync(AppDbContext db, AuditService audit, int? userId, int initiativeId)
    {
        var vehicles = await db.Fahrzeuge.Where(vehicle => vehicle.InitiativeId == initiativeId).Select(vehicle => (int?)vehicle.Id).ToListAsync();
        var regulars = await db.Fahrgaeste.Where(regular => regular.InitiativeId == initiativeId).Select(regular => (int?)regular.Id).ToListAsync();
        var rides = await db.Fahrten.Include(ride => ride.Teilnehmer).ThenInclude(passenger => passenger.Teilstrecken)
            .Where(ride => ride.InitiativeId != initiativeId && (ride.Fahrzeug!.InitiativeId == initiativeId || ride.Teilnehmer.Any(passenger => passenger.Fahrgast!.InitiativeId == initiativeId)))
            .ToListAsync();
        var changed = rides.Select(ride => (ride, StateOf(ride))).ToList();
        foreach (var ride in rides)
        {
            if (vehicles.Contains(ride.FahrzeugId))
                ride.FahrzeugId = null;

            foreach (var passenger in ride.Teilnehmer.Where(passenger => passenger.FahrgastId.HasValue && regulars.Contains(passenger.FahrgastId)))
            {
                passenger.FahrgastId = null;
                // Like everybody who is not in the list, so the data is deleted some time after the ride.
                passenger.IstTemporaer = true;
                passenger.AlsStammgastGespeichert = false;
                foreach (var leg in passenger.Teilstrecken)
                    leg.FahrgastId = null;
            }
        }

        await RecordChangesAsync(db, audit, "InitiativeDeleted", userId, changed);
    }

    private static void AddRideEntry(AuditService audit, string action, int? userId, Fahrten ride, object? details, List<RideChange>? changes = null)
    {
        var metadata = JsonSerializer.SerializeToNode(details ?? new { })!.AsObject();
        metadata["version"] = ride.Version;
        metadata["checks"] = ride.HakenStand;
        if (changes is not null)
            metadata["changes"] = JsonSerializer.SerializeToNode(changes, WithoutNulls);

        audit.Add(action, "Ride", "Success", userId, ride.Id.ToString(), ride.InitiativeId, metadata);
    }

    // What describes a ride that is new or gone. Its title and destination can name people.
    private static object FactsOf(Fahrten ride) => new
    {
        date = ride.Datum.ToString("yyyy-MM-dd"),
        start = TimeText(ride.Startzeit, ride.Datum),
        type = KindOf(ride.Fahrttyp),
        status = ride.Status,
        driverId = ride.FahrerId,
        vehicleId = ride.FahrzeugId,
        participantCount = ride.Teilnehmer.Count
    };
}
