namespace BuergerbusAPI.Services;

/// <summary>
/// The order in which the passengers of a ride are shown: the one somebody has put them in, then those without a place
/// by pickup time. So a ride nobody has sorted is in the order of the pickup times, and somebody new comes last in one
/// that is sorted. IDs reflect insertion order and must not determine the order shown to staff.
/// </summary>
public static class PassengerOrder
{
    public static (int Place, DateTime Pickup, string LastName, string FirstName, int Id) Of(int? place, DateTime? pickup, string? lastName, string? firstName, int? id)
        => (place ?? int.MaxValue, pickup ?? DateTime.MaxValue, lastName ?? string.Empty, firstName ?? string.Empty, id ?? int.MaxValue);
}
