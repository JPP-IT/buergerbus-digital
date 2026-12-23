namespace BuergerbusAPI.Tests;

// Calendar lists are always asked for with the days they are for, both included.
internal static class CalendarPaths
{
    internal static string Rides(DateTime from, DateTime? to = null)
        => $"/api/v1/rides?{Days(from, to ?? from)}";

    internal static string Occupancy(DateTime from, DateTime? to = null)
        => $"/api/v1/vehicles/occupancy?{Days(from, to ?? from)}";

    internal static string Days(DateTime from, DateTime to) => $"from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}";
}
