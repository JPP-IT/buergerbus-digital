using System.Text.Json.Serialization;

namespace BuergerbusAPI.Models;

/// <summary>
/// A series of recurring rides. It keeps only the rule; every date is a ride of its own (Fahrten.SerieId), so a
/// single date can be changed or removed without the others.
/// </summary>
public class FahrtSerie
{
    public int Id { get; set; }

    public SerienRegel Regel { get; set; }

    // Every n days, weeks or months.
    public int Intervall { get; set; } = 1;

    // Weekly only: the days of the week as a bit mask, Monday = 1 up to Sunday = 64.
    public int Wochentage { get; set; }

    // The day of the first ride. A monthly series keeps its day of the month.
    public DateTime Beginn { get; set; }

    // Either the last possible day or the number of rides.
    public DateTime? Ende { get; set; }
    public int? Anzahl { get; set; }

    public DateTime AngelegtAm { get; set; }
    public int AngelegtVonUserId { get; set; }

    // Counts the changes of its rides, see Fahrten.SerieStand.
    public int Version { get; set; }

    // Every table carries its initiative, the boundary of the data.
    public int InitiativeId { get; set; }
    public Initiativen? Initiative { get; set; }

    public List<Fahrten> Fahrten { get; set; } = new();
}

[JsonConverter(typeof(JsonStringEnumConverter<SerienRegel>))]
public enum SerienRegel
{
    Taeglich,
    Woechentlich,
    Monatlich
}
