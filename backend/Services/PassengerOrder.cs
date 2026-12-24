namespace BuergerbusAPI.Services;

/// <summary>
/// The order in which the passengers of a ride are shown: by pickup time, unless somebody has put them in another one.
/// That one counts until a pickup time changes or somebody joins, see FahrtenEndpoints.SortByPickupAgain. Whoever has no
/// place although others have one comes last. IDs reflect insertion order and must not determine the order shown to staff.
/// </summary>
public static class PassengerOrder
{
    public static (int Place, DateTime Pickup, string LastName, string FirstName, int Id) Of(int? place, DateTime? pickup, string? lastName, string? firstName, int? id)
        => (place ?? int.MaxValue, pickup ?? DateTime.MaxValue, lastName ?? string.Empty, firstName ?? string.Empty, id ?? int.MaxValue);
}
