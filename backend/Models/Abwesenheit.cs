using System.Text.Json.Serialization;

namespace BuergerbusAPI.Models;

/// <summary>
/// Zeitraum, in dem ein Fahrer nicht fahren kann, z. B. wegen Urlaub (F04).
/// </summary>
public class Abwesenheit
{
    public int Id { get; set; }

    // 1..n - Fahrer..Abwesenheiten
    public int FahrerId { get; set; }
    public Fahrer? Fahrer { get; set; }

    // Local time Europe/Berlin like all times of a ride. A whole day ends at midnight of the next day.
    public DateTime Von { get; set; }
    public DateTime Bis { get; set; }

    public AbwesenheitsArt Art { get; set; }

    // Every table carries its initiative, the boundary of the data. It is always the one of the driver's account.
    public int InitiativeId { get; set; }
    public Initiativen? Initiative { get; set; }
}

[JsonConverter(typeof(JsonStringEnumConverter<AbwesenheitsArt>))]
public enum AbwesenheitsArt
{
    Urlaub,
    Krank,
    Fortbildung,
    Sonstiges
}
