using System.Text.Json.Serialization;

namespace BuergerbusAPI.DTOs;

public class CreateFahrgastDto
{
    public CreateFahrgastDto()
    {
        Vorname = string.Empty;
        Nachname = string.Empty;
        Adresse = string.Empty;
    }

    public CreateFahrgastDto(
        string Vorname,
        string Nachname,
        string Adresse,
        string? Email,
        string? Telefonnummer,
        string? Bemerkung,
        string? Festnetznummer,
        string? Handynummer,
        string? Hinweise,
        DateTime? LetzteNutzung,
        bool Aktiv,
        int? InitiativeId)
    {
        this.Vorname = Vorname;
        this.Nachname = Nachname;
        this.Adresse = Adresse;
        this.Email = Email;
        this.Telefonnummer = Telefonnummer;
        this.Bemerkung = Bemerkung;
        this.Festnetznummer = Festnetznummer;
        this.Handynummer = Handynummer;
        this.Hinweise = Hinweise;
        this.LetzteNutzung = LetzteNutzung;
        this.Aktiv = Aktiv;
        this.InitiativeId = InitiativeId;
    }

    [JsonPropertyName("vorname")] public string Vorname { get; init; }
    [JsonPropertyName("nachname")] public string Nachname { get; init; }
    [JsonPropertyName("adresse")] public string Adresse { get; init; }
    [JsonPropertyName("email")] public string? Email { get; init; }
    [JsonPropertyName("telefonnummer")] public string? Telefonnummer { get; init; }
    [JsonPropertyName("bemerkung")] public string? Bemerkung { get; init; }
    [JsonPropertyName("festnetznummer")] public string? Festnetznummer { get; init; }
    [JsonPropertyName("handynummer")] public string? Handynummer { get; init; }
    [JsonPropertyName("hinweise")] public string? Hinweise { get; init; }
    [JsonPropertyName("letzteNutzung")] public DateTime? LetzteNutzung { get; init; }
    [JsonPropertyName("aktiv")] public bool Aktiv { get; init; }
    [JsonPropertyName("initiativeId")] public int? InitiativeId { get; init; }
}
