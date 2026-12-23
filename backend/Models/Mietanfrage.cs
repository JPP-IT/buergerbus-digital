using System.Text.Json.Serialization;

namespace BuergerbusAPI.Models;

/// <summary>
/// A guest asks to rent a vehicle (F16). It plans nothing until the disposition accepts it, which creates the
/// rental in the calendar (<see cref="FahrtId"/>).
/// </summary>
public class Mietanfrage
{
    public const int MaxMieterLength = 100;
    public const int MaxAnsprechpersonLength = 100;
    public const int MaxTelefonLength = 50;
    public const int MaxZweckLength = 200;
    public const int MaxBemerkungLength = 1000;
    public const int MaxAntwortLength = 1000;

    public int Id { get; set; }

    // The account that asks. Its e-mail address gets the answer. The request goes when the account goes.
    public int GastId { get; set; }
    public Benutzer? Gast { get; set; }

    // Vehicle and period follow the rental in the calendar once the request is accepted.
    // Missing only when the vehicle has been deleted since.
    public int? FahrzeugId { get; set; }
    public Fahrzeug? Fahrzeug { get; set; }

    // Local time Europe/Berlin like all times of a ride.
    public DateTime Von { get; set; }
    public DateTime Bis { get; set; }

    public required string Zweck { get; set; }
    public int Personenzahl { get; set; }

    // Name of the person or the club. It becomes the title of the rental.
    public required string Mieter { get; set; }
    public string? Ansprechperson { get; set; }
    public required string Telefon { get; set; }
    public string? Bemerkung { get; set; }

    public MietanfrageStatus Status { get; set; }

    // What the disposition writes to the guest with the decision.
    public string? Antwort { get; set; }

    // Both in UTC. Without a user, the account has been deleted since.
    public DateTime AngelegtAm { get; set; }
    public DateTime? BearbeitetAm { get; set; }
    public int? BearbeitetVonUserId { get; set; }

    // The rental in the calendar. Missing again when that has been deleted.
    public int? FahrtId { get; set; }
    public Fahrten? Fahrt { get; set; }

    // Every table carries its initiative, the boundary of the data. It is the one of the vehicle.
    public int InitiativeId { get; set; }
    public Initiativen? Initiative { get; set; }
}

[JsonConverter(typeof(JsonStringEnumConverter<MietanfrageStatus>))]
public enum MietanfrageStatus
{
    Offen,
    Angenommen,
    Abgelehnt,

    // Accepted, but the disposition has taken the rental out of the calendar before it was over.
    Entfallen
}
