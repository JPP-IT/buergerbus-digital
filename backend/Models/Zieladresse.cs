namespace BuergerbusAPI.Models;

/// <summary>
/// Wiederverwendbare Zieladresse einer Initiative, z. B. Krankenhaus oder Bahnhof.
/// </summary>
public class Zieladresse
{
    // Size of the columns. How long an entry may be is up to InputRules.
    public const int MaxBezeichnungLength = 200;
    public const int MaxAdresseLength = 500;
    public const int MaxHinweiseLength = 1000;

    public int Id { get; set; }
    public required string Bezeichnung { get; set; }
    public required string Adresse { get; set; }
    public string? Hinweise { get; set; }

    // Initiative muss in jeder Tabelle sein (Multi-Tenant System) => Landkreis als Datengrenze
    public int InitiativeId { get; set; }
    public Initiativen? Initiative { get; set; }
}
