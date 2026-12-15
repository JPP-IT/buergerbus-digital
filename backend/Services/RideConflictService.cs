using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Services;

/// <summary>
/// Finds other rides that need the same vehicle or driver at the same time. Overlaps are allowed; the planner is
/// told about them before saving and decides. Intervals are half-open, so a ride may start when the last one ends.
/// </summary>
public sealed class RideConflictService(AppDbContext db, SystemSettingsService settings)
{
    public const string Vehicle = "Fahrzeug";
    public const string Driver = "Fahrer";

    public async Task<List<RideOverlapDto>> FindAsync(
        FahrtMetaDto ride, int initiativeId, int? ignoreRideId, bool isRental,
        IEnumerable<RideLegTimes>? passengerLegs = null)
    {
        if (!ride.FahrzeugId.HasValue || ride.Startzeit == default)
            return [];

        var defaultDurationMinutes = (await settings.GetAsync()).DefaultRideDurationMinutes;
        var exclusiveEnd = isRental
            ? ride.Endzeit ?? (ride.DatumBis ?? ride.Startzeit).Date.AddDays(1)
            : RideTimes.PlannedEnd(ride.Startzeit, ride.Endzeit,
                passengerLegs ?? [], defaultDurationMinutes);
        if (exclusiveEnd <= ride.Startzeit)
            return []; // Time validation reports this more clearly.

        var vehicleId = ride.FahrzeugId.Value;
        var driverId = isRental ? null : ride.FahrerId;
        var tour = isRental ? null : NormalizeTour(ride.Tour);
        // Every time of a ride lies before the end of the day after its date, so older rides without an end
        // cannot reach this one. The exact planned end needs the passengers and is checked below.
        var earliestOpenStart = ride.Startzeit.Date.AddDays(-3);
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
                (f.FahrzeugId == vehicleId || (driverId.HasValue && f.FahrerId == driverId.Value)) &&
                f.Startzeit < exclusiveEnd &&
                ((f.Endzeit != null && f.Endzeit > ride.Startzeit) ||
                 (f.Endzeit == null && (f.Fahrttyp.ToLower() == "vermietung" || f.Fahrttyp.ToLower() == "rental") &&
                    (f.DatumBis ?? f.Startzeit).Date.AddDays(1) > ride.Startzeit) ||
                 (f.Endzeit == null && f.Fahrttyp.ToLower() != "vermietung" && f.Fahrttyp.ToLower() != "rental" &&
                    f.Startzeit >= earliestOpenStart)))
            .OrderBy(f => f.Startzeit)
            .ThenBy(f => f.Id)
            .Select(f => new
            {
                f.Id,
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

        var overlaps = new List<RideOverlapDto>();
        foreach (var other in candidates)
        {
            var otherIsRental = IsRental(other.Fahrttyp);
            // A rental without a clock end still occupies the last rental day.
            var otherEnd = other.Endzeit ?? (otherIsRental
                ? (other.DatumBis ?? other.Startzeit).Date.AddDays(1)
                : RideTimes.PlannedEnd(other.Startzeit, null,
                    other.Legs.Select(t => new RideLegTimes(t.Startzeit, t.Terminzeit, t.Endzeit)), defaultDurationMinutes));
            if (otherEnd <= ride.Startzeit)
                continue;

            // One trip of the vehicle: the rides share it on purpose, as long as nobody else drives it meanwhile.
            var isSameTour = tour is not null && !otherIsRental && other.FahrzeugId == vehicleId && other.Datum.Date == ride.Datum.Date
                && string.Equals(NormalizeTour(other.Tour), tour, StringComparison.OrdinalIgnoreCase);
            var hasOtherDriver = driverId.HasValue && other.FahrerId.HasValue && other.FahrerId != driverId;

            if (other.FahrzeugId == vehicleId && !(isSameTour && !hasOtherDriver))
            {
                overlaps.Add(new RideOverlapDto(Vehicle,
                    isSameTour ? $"In derselben Tour ist {Period(other.Startzeit, otherEnd)} ein anderer Fahrer eingeplant."
                        : otherIsRental ? $"Das Fahrzeug ist {Period(other.Startzeit, otherEnd)} vermietet."
                        : $"Das Fahrzeug ist {Period(other.Startzeit, otherEnd)} schon für eine andere Fahrt eingeplant.",
                    other.Id, other.Startzeit, otherEnd));
            }
            else if (driverId.HasValue && other.FahrerId == driverId && !isSameTour)
            {
                overlaps.Add(new RideOverlapDto(Driver,
                    $"Der Fahrer ist {Period(other.Startzeit, otherEnd)} schon für eine andere Fahrt eingeplant.",
                    other.Id, other.Startzeit, otherEnd));
            }
        }

        return overlaps;
    }

    /// <summary>One sentence for all overlaps, the one earlier versions refused the ride with.</summary>
    public static string Summary(IEnumerable<RideOverlapDto> overlaps, bool isRental)
    {
        if (overlaps.Any(overlap => overlap.Art == Vehicle))
            return isRental ? "Das ausgewählte Fahrzeug ist in diesem Zeitraum bereits vermietet." : "Das ausgewählte Fahrzeug ist in diesem Zeitraum bereits belegt.";

        return "Der ausgewählte Fahrer ist in diesem Zeitraum bereits eingeplant.";
    }

    public static string? NormalizeTour(string? tour)
        => string.IsNullOrWhiteSpace(tour) ? null : tour.Trim();

    // "am 05.01.2027 von 09:00 bis 10:30 Uhr"; whole days, as of a rental, without clock times.
    private static string Period(DateTime start, DateTime end)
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
