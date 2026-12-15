using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Services;

/// <summary>Checks half-open ride intervals. Adjacent rides are allowed.</summary>
public sealed class RideConflictService(AppDbContext db, SystemSettingsService settings)
{
    public async Task<string?> ValidateAsync(
        FahrtMetaDto ride, int initiativeId, int? ignoreRideId, bool isRental,
        IEnumerable<RideLegTimes>? passengerLegs = null)
    {
        if (!ride.FahrzeugId.HasValue || ride.Startzeit == default)
            return null;

        var defaultDurationMinutes = (await settings.GetAsync()).DefaultRideDurationMinutes;
        var exclusiveEnd = isRental
            ? ride.Endzeit ?? (ride.DatumBis ?? ride.Startzeit).Date.AddDays(1)
            : RideTimes.PlannedEnd(ride.Startzeit, ride.Endzeit,
                passengerLegs ?? [], defaultDurationMinutes);
        if (exclusiveEnd <= ride.Startzeit)
            return null; // Time validation reports this more clearly.

        var vehicleId = ride.FahrzeugId.Value;
        var driverId = isRental ? null : ride.FahrerId;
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
            .Select(f => new
            {
                f.FahrzeugId,
                f.FahrerId,
                f.Fahrttyp,
                f.Startzeit,
                f.Endzeit,
                f.DatumBis,
                Legs = f.Teilstrecken.Select(t => new { t.Startzeit, t.Terminzeit, t.Endzeit }).ToList()
            })
            .ToListAsync();

        // A rental without a clock end still occupies the last rental day.
        var occupied = candidates.Where(f =>
            (f.Endzeit ?? (IsRental(f.Fahrttyp)
                ? (f.DatumBis ?? f.Startzeit).Date.AddDays(1)
                : RideTimes.PlannedEnd(f.Startzeit, null,
                    f.Legs.Select(t => new RideLegTimes(t.Startzeit, t.Terminzeit, t.Endzeit)), defaultDurationMinutes)))
            > ride.Startzeit).ToList();

        if (occupied.Any(f => f.FahrzeugId == vehicleId))
            return isRental ? "Das ausgewählte Fahrzeug ist in diesem Zeitraum bereits vermietet." : "Das ausgewählte Fahrzeug ist in diesem Zeitraum bereits belegt.";

        if (driverId.HasValue && occupied.Any(f => f.FahrerId == driverId.Value))
            return "Der ausgewählte Fahrer ist in diesem Zeitraum bereits eingeplant.";

        return null;
    }

    private static bool IsRental(string? rideType)
        => string.Equals(rideType, "Vermietung", StringComparison.OrdinalIgnoreCase)
           || string.Equals(rideType, "rental", StringComparison.OrdinalIgnoreCase);
}
