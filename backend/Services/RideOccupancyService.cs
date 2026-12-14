using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Services;

public readonly record struct RideOccupancyInterval(DateTime? Startzeit, DateTime? Endzeit, bool HatBegleitperson);

public static class RideOccupancyService
{
    public static DateTime EffectiveEnd(DateTime start, DateTime? end, int defaultDurationMinutes) =>
        end ?? start.AddMinutes(defaultDurationMinutes);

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

        var end = EffectiveEnd(ride.Startzeit, ride.Endzeit, defaultDurationMinutes);
        if (end <= ride.Startzeit)
            return null;

        return Calculate(ride.Startzeit, end, capacity, ride.Teilnehmer.SelectMany(p =>
            GetStoredIntervals(p, ride.Startzeit, end)));
    }

    private static IEnumerable<RideOccupancyInterval> GetStoredIntervals(
        FahrtTeilnehmer participant, DateTime rideStart, DateTime rideEnd)
    {
        var intervals = participant.Teilstrecken
            .Select(t => (Start: t.Startzeit ?? rideStart, End: t.Endzeit ?? rideEnd))
            .OrderBy(t => t.Start)
            .ToList();

        // Unknown or contradictory historical times reserve the seat for the whole ride.
        if (intervals.Count == 0 || intervals.Any(t => t.Start < rideStart || t.End > rideEnd || t.End <= t.Start))
        {
            yield return new(rideStart, rideEnd, participant.HatBegleitperson);
            yield break;
        }

        // Some historical participants have multiple legs. Overlapping legs still use only one seat per person.
        var (start, end) = intervals[0];
        foreach (var next in intervals.Skip(1))
        {
            if (next.Start <= end)
            {
                if (next.End > end)
                    end = next.End;
                continue;
            }

            yield return new(start, end, participant.HatBegleitperson);
            (start, end) = next;
        }
        yield return new(start, end, participant.HatBegleitperson);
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
}
