namespace BuergerbusAPI.Models;

/// <summary>
/// A time in which a vehicle is not available, for example because of a repair (F19). Planning is warned, not
/// prevented: a ride with a blocked vehicle can be saved once the planner confirms it.
/// </summary>
public class Sperrzeit
{
    public const int MaxGrundLength = 200;

    public int Id { get; set; }

    public int FahrzeugId { get; set; }
    public Fahrzeug? Fahrzeug { get; set; }

    // Local time Europe/Berlin like all times of a ride. The end does not belong to the period any more, so a whole
    // day ends at midnight of the next one.
    public DateTime Von { get; set; }
    public DateTime Bis { get; set; }

    public required string Grund { get; set; }

    // Every table carries its initiative, the boundary of the data. It is the one of the vehicle.
    public int InitiativeId { get; set; }
    public Initiativen? Initiative { get; set; }
}
