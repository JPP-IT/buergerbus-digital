using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Services;

public readonly record struct RideOccupancyInterval(DateTime? Startzeit, DateTime? Endzeit, bool HatBegleitperson);

public static class RideOccupancyService
{
    public static FahrtBelegungDto Calculate(
        DateTime rideStart, DateTime rideEnd, int capacity, IEnumerable<RideOccupancyInterval> participants)
    {
        if (rideEnd <= rideStart)
            throw new ArgumentException("Das Fahrtende muss nach der Startzeit liegen.", nameof(rideEnd));

        var changes = new SortedDictionary<DateTime, int> { [rideStart] = 0, [rideEnd] = 0 };
        foreach (var participant in participants)
        {
            var start = participant.Startzeit ?? rideStart;
            var end = participant.Endzeit ?? rideEnd;
            if (start < rideStart || end > rideEnd || end <= start)
                throw new ArgumentException("Ein- und Ausstieg müssen in dieser Reihenfolge innerhalb der Fahrt liegen.", nameof(participants));

            var seats = participant.HatBegleitperson ? 2 : 1;
            changes[start] = changes.GetValueOrDefault(start) + seats;
            changes[end] = changes.GetValueOrDefault(end) - seats;
        }

        var sections = new List<FahrtAbschnittDto>(changes.Count - 1);
        var lastTime = rideStart;
        var occupied = 0;
        var maximum = 0;
        foreach (var (time, change) in changes)
        {
            if (time > lastTime)
                sections.Add(new(lastTime, time, occupied, Math.Max(0, capacity - occupied)));

            // All boarding and alighting events at a stop take effect together.
            occupied += change;
            maximum = Math.Max(maximum, occupied);
            lastTime = time;
        }

        return new(capacity, sections, maximum);
    }

    public static FahrtBelegungDto? ForRide(Fahrten ride, int capacity, int defaultDurationMinutes)
    {
        if (ride.Startzeit == default ||
            string.Equals(ride.Fahrttyp, "Vermietung", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(ride.Fahrttyp, "rental", StringComparison.OrdinalIgnoreCase))
            return null;

        var legs = ride.Teilnehmer.SelectMany(p => p.Teilstrecken).ToList();
        var end = RideTimes.PlannedEnd(ride, legs, defaultDurationMinutes);
        if (end <= ride.Startzeit)
            return null;

        return Calculate(ride.Startzeit, end, capacity, ride.Teilnehmer.SelectMany(p =>
            SeatIntervals(p.Teilstrecken.Select(RideLegTimes.Of), p.HatBegleitperson, ride.Startzeit, end)));
    }

    /// <summary>
    /// The times one passenger takes a seat, on the way there and back. A seat is taken from the pickup until the
    /// drop-off or the appointment. Without them it stays taken until the way back begins or the ride ends.
    /// Overlapping legs use only one seat.
    /// </summary>
    public static IEnumerable<RideOccupancyInterval> SeatIntervals(
        IEnumerable<RideLegTimes> legs, bool hatBegleitperson, DateTime rideStart, DateTime rideEnd)
    {
        var known = legs
            .Select(leg => (Start: leg.Abholung ?? rideStart, End: leg.Ausstieg ?? leg.Termin))
            .OrderBy(t => t.Start)
            .ToList();
        var intervals = known
            .Select((leg, index) => (leg.Start, End: leg.End ?? (index + 1 < known.Count ? known[index + 1].Start : rideEnd)))
            .ToList();

        // Unknown or contradictory historical times reserve the seat for the whole ride.
        if (intervals.Count == 0 || intervals.Any(t => t.Start < rideStart || t.End > rideEnd || t.End <= t.Start))
        {
            yield return new(rideStart, rideEnd, hatBegleitperson);
            yield break;
        }

        var (start, end) = intervals[0];
        foreach (var next in intervals.Skip(1))
        {
            if (next.Start <= end)
            {
                if (next.End > end)
                    end = next.End;
                continue;
            }

            yield return new(start, end, hatBegleitperson);
            (start, end) = next;
        }
        yield return new(start, end, hatBegleitperson);
    }

    // Both ride writes and vehicle capacity changes hold this lock until they complete validation and save.
    public static async Task LockVehicleAsync(AppDbContext db, int vehicleId)
    {
        await db.Database.SqlQuery<int>($"SELECT Id FROM Fahrzeuge WHERE Id = {vehicleId} FOR UPDATE").ToListAsync();
    }

    public static async Task LockRideAsync(AppDbContext db, int rideId)
    {
        await db.Database.SqlQuery<int>($"SELECT Id FROM Fahrten WHERE Id = {rideId} FOR UPDATE").ToListAsync();
    }

    // Whoever plans a driver holds this lock, so the account does not move to another initiative meanwhile. Several
    // rides can be planned with the same driver at the same time, but none while the driver takes one: they are asked
    // about their other rides (F18), also about one that they take on a second device.
    public static async Task LockDriverAsync(AppDbContext db, int driverId, bool isTaking = false)
    {
        await db.Database.SqlQuery<int>($"SELECT Id FROM Benutzer WHERE Id = (SELECT BenutzerId FROM Fahrer WHERE Id = {driverId}) LOCK IN SHARE MODE").ToListAsync();
        await (isTaking
            ? db.Database.SqlQuery<int>($"SELECT Id FROM Fahrer WHERE Id = {driverId} FOR UPDATE")
            : db.Database.SqlQuery<int>($"SELECT Id FROM Fahrer WHERE Id = {driverId} LOCK IN SHARE MODE")).ToListAsync();
    }
}
