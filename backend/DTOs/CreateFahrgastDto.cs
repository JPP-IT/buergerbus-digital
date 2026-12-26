namespace BuergerbusAPI.DTOs;
public record CreateFahrgastDto(string Vorname,string Nachname,string Adresse,string? Email,string? Telefonnummer,string? Bemerkung,string? Festnetznummer,string? Handynummer,string? Hinweise,DateTime? LetzteNutzung,bool Aktiv,int? InitiativeId,string? Version = null);
