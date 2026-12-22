namespace BuergerbusAPI.DTOs;

// One step in the history of a ride, in UTC. Without a person the account has been deleted. Art is "Angelegt" or "Geaendert".
public record FahrtVerlaufDto(DateTime Zeitpunkt, string? Person, string Art, List<FahrtAenderungDto> Aenderungen);

// Without both values only the change itself is kept, because the value is personal data. Fahrgast is the passenger concerned.
public record FahrtAenderungDto(string Feld, string? Alt, string? Neu, string? Fahrgast);
