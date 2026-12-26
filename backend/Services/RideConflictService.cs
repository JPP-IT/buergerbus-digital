using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Services;

/// <summary>
/// Finds other rides that need the same vehicle or driver at the same time, the times a vehicle is blocked (F19) and the
/// absences of the driver (F04). Overlaps are allowed; the planner is told about them before saving and decides.
/// Intervals are half-open, so a ride may start when the last one ends.
/// </summary>
public sealed class RideConflictService(AppDbContext db, SystemSettingsService settings)
{
    public const string Vehicle = "Fahrzeug";
    public const string Driver = "Fahrer";
    public const string Seats = "Plätze";
    public const string Blocked = "Sperrzeit";
    public const string Absence = "Abwesenheit";

    public async Task<List<RideOverlapDto>> FindAsync(
        FahrtMetaDto ride, int initiativeId, int? ignoreRideId, bool isRental,
        IEnumerable<RideLegTimes>? passengerLegs = null)
    {
        if (!ride.FahrzeugId.HasValue || ride.Startzeit == default)
            return [];

        var defaultDurationMinutes = (await settings.GetAsync()).DefaultRideDurationMinutes;
        var exclusiveEnd = isRental
            ? ride.Endzeit ?? RideTimes.EndOfDay(ride.DatumBis ?? ride.Startzeit)
            : RideTimes.PlannedEnd(ride.Startzeit, ride.Endzeit,
                passengerLegs ?? [], defaultDurationMinutes);
        if (exclusiveEnd <= ride.Startzeit)
            return []; // Time validation reports this more clearly.

        var vehicleId = ride.FahrzeugId.Value;
        var driverId = isRental ? null : ride.FahrerId;
        var tour = isRental ? null : NormalizeTour(ride.Tour);
        var others = await PlannedRidesAsync(initiativeId, ignoreRideId, vehicleId, driverId, ride.Startzeit, exclusiveEnd, defaultDurationMinutes);
        var blocks = await db.Sperrzeiten.AsNoTracking()
            .Where(block => block.FahrzeugId == vehicleId && block.Von < exclusiveEnd && block.Bis > ride.Startzeit)
            .OrderBy(block => block.Von)
            .ThenBy(block => block.Id)
            .ToListAsync();

        var overlaps = blocks
            .Select(block => new RideOverlapDto(Blocked, $"Das Fahrzeug ist {Period(block.Von, block.Bis)} gesperrt: {block.Grund}", null, block.Von, block.Bis))
            .ToList();
        foreach (var other in others)
        {
            // One trip of the vehicle: the rides share it on purpose, as long as nobody else drives it meanwhile.
            var isSameTour = IsInTour(other, vehicleId, ride.Datum, tour);
            var hasOtherDriver = driverId.HasValue && other.DriverId.HasValue && other.DriverId != driverId;

            if (other.VehicleId == vehicleId && !(isSameTour && !hasOtherDriver))
            {
                overlaps.Add(new RideOverlapDto(Vehicle,
                    isSameTour ? OtherDriverInTour(other)
                        : other.IsRental ? $"Das Fahrzeug ist {Period(other.Start, other.End)} vermietet."
                        : $"Das Fahrzeug ist {Period(other.Start, other.End)} schon für eine andere Fahrt eingeplant.",
                    other.Id, other.Start, other.End));
            }
            else if (driverId.HasValue && other.DriverId == driverId && !isSameTour)
            {
                overlaps.Add(new RideOverlapDto(Driver,
                    $"Der Fahrer ist {Period(other.Start, other.End)} schon für eine andere Fahrt eingeplant.",
                    other.Id, other.Start, other.End));
            }
        }

        if (driverId.HasValue)
            overlaps.AddRange(await FindAbsencesAsync(driverId.Value, ride.Startzeit, exclusiveEnd));

        return overlaps;
    }

    /// <summary>
    /// What stands against a driver for a ride that is already planned (F18): other rides of the driver at the same time,
    /// another driver in the same tour and absences. What else the vehicle does then was asked when the ride was planned
    /// and does not change with the driver. With <paramref name="isSelf"/> the hints speak to the driver.
    /// </summary>
    public async Task<List<RideOverlapDto>> FindForDriverAsync(Fahrten ride, int driverId, bool isSelf = false)
    {
        var defaultDurationMinutes = (await settings.GetAsync()).DefaultRideDurationMinutes;
        var end = RideTimes.PlannedEnd(ride, ride.Teilnehmer.SelectMany(passenger => passenger.Teilstrecken), defaultDurationMinutes);
        var tour = NormalizeTour(ride.Tour);
        var overlaps = new List<RideOverlapDto>();
        foreach (var other in await PlannedRidesAsync(ride.InitiativeId, ride.Id, tour is null ? null : ride.FahrzeugId, driverId, ride.Startzeit, end, defaultDurationMinutes))
        {
            var isSameTour = IsInTour(other, ride.FahrzeugId, ride.Datum, tour);
            if (other.DriverId == driverId && !isSameTour)
            {
                overlaps.Add(new RideOverlapDto(Driver,
                    $"{(isSelf ? "Du bist" : "Der Fahrer ist")} {Period(other.Start, other.End)} schon für eine andere Fahrt eingeplant.",
                    other.Id, other.Start, other.End));
            }
            else if (isSameTour && other.DriverId.HasValue && other.DriverId != driverId)
            {
                overlaps.Add(new RideOverlapDto(Vehicle, OtherDriverInTour(other), other.Id, other.Start, other.End));
            }
        }

        overlaps.AddRange(await FindAbsencesAsync(driverId, ride.Startzeit, end, isSelf));
        return overlaps;
    }

    /// <summary>One sentence for everything <see cref="FindForDriverAsync"/> has found.</summary>
    public static string SummaryForDriver(IReadOnlyCollection<RideOverlapDto> overlaps, bool isSelf = false)
    {
        var reason = overlaps.Any(overlap => overlap.Art == Driver) ? "bereits eingeplant"
            : overlaps.Any(overlap => overlap.Art == Absence) ? "abwesend"
            : null;
        return reason is null
            ? "In derselben Tour ist schon ein anderer Fahrer eingeplant."
            : $"{(isSelf ? "Du bist" : "Der ausgewählte Fahrer ist")} in diesem Zeitraum {reason}.";
    }

    /// <summary>
    /// The same for the mail to the disposition, once the driver has taken the ride. An absence is named without its kind,
    /// which can tell about the health of the driver.
    /// </summary>
    public static string NoteForDisposition(IReadOnlyCollection<RideOverlapDto> overlaps)
    {
        (string Art, string Text)[] kinds = [(Driver, "eine andere Fahrt dieses Fahrers"), (Absence, "eine Abwesenheit dieses Fahrers"), (Vehicle, "ein anderer Fahrer in derselben Tour")];
        string[] found = [.. kinds.Where(kind => overlaps.Any(overlap => overlap.Art == kind.Art)).Select(kind => kind.Text)];
        return found is []
            ? "Dabei wurde keine Überschneidung gefunden."
            : $"Achtung, in dieser Zeit war schon eingetragen: {string.Join(", ", found)}. Die Übernahme wurde trotzdem bestätigt. Bitte prüfe die Planung.";
    }

    /// <summary>
    /// What is planned with the vehicle while it is to be blocked (F19) and is not over yet, one hint for each ride.
    /// </summary>
    public async Task<List<RideOverlapDto>> FindRidesInBlockAsync(Sperrzeit block)
    {
        var defaultDurationMinutes = (await settings.GetAsync()).DefaultRideDurationMinutes;
        var localNow = RideTimes.LocalNow();
        return [.. (await PlannedRidesAsync(block.InitiativeId, null, block.FahrzeugId, null, block.Von, block.Bis, defaultDurationMinutes))
            .Where(ride => ride.End > localNow)
            .Select(ride => new RideOverlapDto(Vehicle,
                $"{(ride.IsRental ? "Vermietung" : "Fahrt")} „{ride.Title}“ {Period(ride.Start, ride.End)}",
                ride.Id, ride.Start, ride.End))];
    }

    private sealed record PlannedRide(
        int Id, string Title, DateTime Day, int? VehicleId, int? DriverId, bool IsRental, string? Tour, DateTime Start, DateTime End);

    // Whether the other ride belongs to this tour of the vehicle.
    private static bool IsInTour(PlannedRide other, int? vehicleId, DateTime day, string? tour)
        => tour is not null && !other.IsRental && other.VehicleId == vehicleId && other.Day.Date == day.Date
            && string.Equals(NormalizeTour(other.Tour), tour, StringComparison.OrdinalIgnoreCase);

    private static string OtherDriverInTour(PlannedRide other)
        => $"In derselben Tour ist {Period(other.Start, other.End)} ein anderer Fahrer eingeplant.";

    // The rides that need the vehicle or the driver between the two times, with their planned end.
    private async Task<List<PlannedRide>> PlannedRidesAsync(
        int initiativeId, int? ignoreRideId, int? vehicleId, int? driverId, DateTime start, DateTime exclusiveEnd, int defaultDurationMinutes)
    {
        // Every time of a ride lies before the end of the day after its date, so older rides without an end
        // cannot reach this one. The exact planned end needs the passengers and is checked below.
        var earliestOpenStart = start.Date.AddDays(-3);
        var candidates = await db.Fahrten.AsNoTracking()
            .Where(f =>
                f.InitiativeId == initiativeId &&
                (!ignoreRideId.HasValue || f.Id != ignoreRideId.Value) &&
                f.Status != "Storniert" && f.Status != "Cancelled" &&
                f.Status != "Gelöscht" && f.Status != "Deleted" &&
                // A draft plans nothing yet, as in the occupancy of the vehicles; one without departure is
                // kept at midnight and must not block the day from 00:00.
                f.Status != "Gespeichert" && f.Status != "Saved" &&
                f.Status != "Entwurf" && f.Status != "Draft" &&
                ((vehicleId.HasValue && f.FahrzeugId == vehicleId.Value) || (driverId.HasValue && f.FahrerId == driverId.Value)) &&
                f.Startzeit < exclusiveEnd &&
                ((f.Endzeit != null && f.Endzeit > start) ||
                 (f.Endzeit == null && (f.Fahrttyp.ToLower() == "vermietung" || f.Fahrttyp.ToLower() == "rental") &&
                    (f.DatumBis ?? f.Startzeit) >= start.Date) ||
                 (f.Endzeit == null && f.Fahrttyp.ToLower() != "vermietung" && f.Fahrttyp.ToLower() != "rental" &&
                    f.Startzeit >= earliestOpenStart)))
            .OrderBy(f => f.Startzeit)
            .ThenBy(f => f.Id)
            .Select(f => new
            {
                f.Id,
                f.Titel,
                f.Datum,
                f.FahrzeugId,
                f.FahrerId,
                f.Fahrttyp,
                f.Startzeit,
                f.Endzeit,
                f.DatumBis,
                f.Tour,
                Legs = f.Teilstrecken.Select(t => new { t.Startzeit, t.Terminzeit, t.Endzeit }).ToList()
            })
            .ToListAsync();

        return [.. candidates
            .Select(f =>
            {
                var isRental = IsRental(f.Fahrttyp);
                // A rental without a clock end still occupies the last rental day.
                var end = f.Endzeit ?? (isRental
                    ? RideTimes.EndOfDay(f.DatumBis ?? f.Startzeit)
                    : RideTimes.PlannedEnd(f.Startzeit, null,
                        f.Legs.Select(t => new RideLegTimes(t.Startzeit, t.Terminzeit, t.Endzeit)), defaultDurationMinutes));
                return new PlannedRide(f.Id, f.Titel, f.Datum, f.FahrzeugId, f.FahrerId, isRental, f.Tour, f.Startzeit, end);
            })
            .Where(ride => ride.End > start)];
    }

    /// <summary>The absences of a driver in the time of a ride (F04), from its departure to its planned end.</summary>
    public async Task<List<RideOverlapDto>> FindAbsencesAsync(int driverId, DateTime start, DateTime end, bool isSelf = false)
    {
        var absences = await db.Abwesenheiten.AsNoTracking()
            .Where(absence => absence.FahrerId == driverId && absence.Von < end && absence.Bis > start)
            .OrderBy(absence => absence.Von)
            .Select(absence => new { absence.Von, absence.Bis, absence.Art })
            .ToListAsync();

        return [.. absences.Select(absence => new RideOverlapDto(Absence,
            $"{(isSelf ? "Du bist" : "Der Fahrer ist")} {Period(absence.Von, absence.Bis)} abwesend ({absence.Art}).", null, absence.Von, absence.Bis))];
    }

    /// <summary>
    /// Rides of one tour share the vehicle, and so its seats (F09, E03): the seats taken at the same time in all of
    /// them together, with the passengers of this ride as planned now. More than the vehicle has is a hint like an
    /// overlap, one for each time it happens. Drafts, rentals and rides without departure take no part.
    /// </summary>
    public async Task<List<RideOverlapDto>> FindTourSeatsAsync(
        FahrtMetaDto ride, int initiativeId, int? ignoreRideId, IEnumerable<FahrtTeilnehmer> passengers, int capacity)
    {
        var tour = NormalizeTour(ride.Tour);
        if (tour is null || ride.FahrzeugId is not int vehicleId || ride.Startzeit == default || IsRental(ride.Fahrttyp))
            return [];

        passengers = [.. passengers];
        var defaultDurationMinutes = (await settings.GetAsync()).DefaultRideDurationMinutes;
        var end = RideTimes.PlannedEnd(ride.Startzeit, ride.Endzeit, passengers.SelectMany(p => p.Teilstrecken).Select(RideLegTimes.Of), defaultDurationMinutes);
        if (end <= ride.Startzeit)
            return [];

        var (day, nextDay) = (ride.Datum.Date, ride.Datum.Date.AddDays(1));
        var others = (await db.Fahrten.AsNoTracking()
            .Where(f =>
                f.InitiativeId == initiativeId &&
                (!ignoreRideId.HasValue || f.Id != ignoreRideId.Value) &&
                f.FahrzeugId == vehicleId && f.Datum >= day && f.Datum < nextDay && f.Tour != null &&
                f.Status != "Storniert" && f.Status != "Cancelled" &&
                f.Status != "Gelöscht" && f.Status != "Deleted" &&
                f.Status != "Gespeichert" && f.Status != "Saved" &&
                f.Status != "Entwurf" && f.Status != "Draft" &&
                f.Fahrttyp.ToLower() != "vermietung" && f.Fahrttyp.ToLower() != "rental")
            .OrderBy(f => f.Startzeit)
            .ThenBy(f => f.Id)
            .Select(f => new
            {
                f.Id,
                f.Startzeit,
                f.Endzeit,
                f.Tour,
                Passengers = f.Teilnehmer.Select(p => new
                {
                    p.HatBegleitperson,
                    Legs = p.Teilstrecken.Select(t => new { t.Startzeit, t.Terminzeit, t.Endzeit }).ToList()
                }).ToList()
            })
            .ToListAsync())
            .Where(other => string.Equals(NormalizeTour(other.Tour), tour, StringComparison.OrdinalIgnoreCase))
            .Select(other =>
            {
                var seats = other.Passengers
                    .Select(p => (Legs: p.Legs.Select(t => new RideLegTimes(t.Startzeit, t.Terminzeit, t.Endzeit)).ToList(), p.HatBegleitperson))
                    .ToList();
                return (other.Id, other.Startzeit, Passengers: seats,
                    End: RideTimes.PlannedEnd(other.Startzeit, other.Endzeit, seats.SelectMany(p => p.Legs), defaultDurationMinutes));
            })
            .Where(other => other.End > other.Startzeit && other.Startzeit < end && other.End > ride.Startzeit)
            .ToList();
        if (others.Count == 0)
            return [];

        var othersSeats = others
            .SelectMany(other => other.Passengers
                .SelectMany(p => RideOccupancyService.SeatIntervals(p.Legs, p.HatBegleitperson, other.Startzeit, other.End))
                .Select(seat => (other.Id, Seat: seat)))
            .ToList();
        var from = Min(ride.Startzeit, others.Min(other => other.Startzeit));
        var to = Max(end, others.Max(other => other.End));
        var seats = passengers
            .SelectMany(p => RideOccupancyService.SeatIntervals(RideLegTimes.Of(p), p.HatBegleitperson, ride.Startzeit, end))
            .Concat(othersSeats.Select(taken => taken.Seat));

        // Only while this ride runs: what the other rides had before is no news of this change. And only with somebody
        // from another ride: a ride that is overbooked on its own has nothing to do with the tour. Sections that follow
        // each other are one hint.
        var runs = new List<List<FahrtAbschnittDto>>();
        foreach (var section in RideOccupancyService.Calculate(from, to, capacity, seats).Abschnitte
            .Where(section => section.Belegt > capacity && section.Startzeit < end && section.Endzeit > ride.Startzeit
                && othersSeats.Any(taken => IsTakenBetween(taken.Seat, section.Startzeit, section.Endzeit))))
        {
            if (runs.Count > 0 && runs[^1][^1].Endzeit == section.Startzeit)
                runs[^1].Add(section);
            else
                runs.Add([section]);
        }

        return [.. runs.Select(run =>
        {
            var (start, stop) = (run[0].Startzeit, run[^1].Endzeit);
            var concerned = othersSeats.First(taken => IsTakenBetween(taken.Seat, start, stop));
            return new RideOverlapDto(Seats,
                $"In derselben Tour sind {Period(start, stop)} {run.Max(section => section.Belegt)} Plätze belegt, das Fahrzeug hat {capacity}.",
                concerned.Id, start, stop);
        })];

        static bool IsTakenBetween(RideOccupancyInterval seat, DateTime start, DateTime end) => seat.Startzeit < end && seat.Endzeit > start;
        static DateTime Min(DateTime first, DateTime second) => first < second ? first : second;
        static DateTime Max(DateTime first, DateTime second) => first > second ? first : second;
    }

    /// <summary>One sentence for all overlaps, the one earlier versions refused the ride with.</summary>
    public static string Summary(IEnumerable<RideOverlapDto> overlaps)
    {
        // A rental over a ride is no rental of the vehicle, so "taken" fits every case.
        if (overlaps.Any(overlap => overlap.Art == Vehicle))
            return "Das ausgewählte Fahrzeug ist in diesem Zeitraum bereits belegt.";

        if (overlaps.Any(overlap => overlap.Art == Blocked))
            return "Das ausgewählte Fahrzeug ist in diesem Zeitraum gesperrt.";

        if (overlaps.All(overlap => overlap.Art == Seats))
            return "In der Tour sind zeitweise mehr Plätze belegt, als das Fahrzeug hat.";

        return overlaps.Any(overlap => overlap.Art == Driver)
            ? "Der ausgewählte Fahrer ist in diesem Zeitraum bereits eingeplant."
            : "Der ausgewählte Fahrer ist in diesem Zeitraum abwesend.";
    }

    public static string? NormalizeTour(string? tour)
        => string.IsNullOrWhiteSpace(tour) ? null : tour.Trim();

    /// <summary>"am 05.01.2027 von 09:00 bis 10:30 Uhr"; whole days, as of a rental, without clock times.</summary>
    public static string Period(DateTime start, DateTime end)
    {
        if (start.TimeOfDay == TimeSpan.Zero && end.TimeOfDay == TimeSpan.Zero)
            return end == start.AddDays(1) ? $"am {start:dd.MM.yyyy}" : $"vom {start:dd.MM.yyyy} bis {end.AddDays(-1):dd.MM.yyyy}";

        return end <= start.Date.AddDays(1)
            ? $"am {start:dd.MM.yyyy} von {start:HH\\:mm} bis {end:HH\\:mm} Uhr"
            : $"vom {start:dd.MM.yyyy}, {start:HH\\:mm} Uhr, bis {end:dd.MM.yyyy}, {end:HH\\:mm} Uhr";
    }

    private static bool IsRental(string? rideType)
        => string.Equals(rideType, "Vermietung", StringComparison.OrdinalIgnoreCase)
           || string.Equals(rideType, "rental", StringComparison.OrdinalIgnoreCase);
}
