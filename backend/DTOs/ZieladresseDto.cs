namespace BuergerbusAPI.DTOs;

public record ZieladresseDto(int Id, string Bezeichnung, string Adresse, string? Hinweise, int InitiativeId, string? InitiativeName, string Version);

// Only admins choose the initiative. For everybody else it is the own one.
public record SaveZieladresseRequest(string? Bezeichnung, string? Adresse, string? Hinweise, int? InitiativeId, string? Version = null);
