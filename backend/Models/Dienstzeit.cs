namespace BuergerbusAPI.Models;

/// <summary>
/// Feste Zeit in der Woche, in der ein Fahrer üblicherweise fährt (F04). Nur eine Angabe für die Planung:
/// Fahrten außerhalb davon kann er trotzdem übernehmen und bekommen.
/// </summary>
public class Dienstzeit
{
    public int Id { get; set; }

    // 1..n - Fahrer..Dienstzeiten
    public int FahrerId { get; set; }
    public Fahrer? Fahrer { get; set; }

    // 1 is Monday and 7 is Sunday, as for a series of rides.
    public int Wochentag { get; set; }

    // Local time, both on the same day.
    public TimeOnly Von { get; set; }
    public TimeOnly Bis { get; set; }

    // Every table carries its initiative, the boundary of the data. It is always the one of the driver's account.
    public int InitiativeId { get; set; }
    public Initiativen? Initiative { get; set; }
}
