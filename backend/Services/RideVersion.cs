using System.Globalization;
using BuergerbusAPI.Models;

namespace BuergerbusAPI.Services;

/// <summary>
/// What somebody has seen of a ride (F13). Every answer has it as a text, and every change of the ride sends it back
/// unchanged. Clients never take it apart: only the server compares its parts.
/// </summary>
/// <param name="Ride">Counts the changes of the ride and its passengers.</param>
/// <param name="CheckMarks">Counts the check marks. They do not disturb an open form unless it would remove one.</param>
/// <param name="Series">Counts the changes of all dates of the series.</param>
public readonly record struct RideVersion(int Ride, int? CheckMarks, int? Series)
{
    public static string Of(Fahrten ride, FahrtSerie? series) => $"{ride.Version}.{ride.HakenStand}.{series?.Version ?? 0}";

    // Drivers neither plan the ride nor the series.
    public static string ForDrivers(string version) => version.Split('.')[0];

    public static RideVersion? Parse(string? text)
    {
        var parts = new List<int>();
        foreach (var part in (text ?? string.Empty).Split('.'))
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                return null;

            parts.Add(number);
        }

        return parts.Count switch
        {
            1 => new RideVersion(parts[0], null, null),
            3 => new RideVersion(parts[0], parts[1], parts[2]),
            _ => null
        };
    }
}
