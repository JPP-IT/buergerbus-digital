namespace BuergerbusAPI.DTOs;

/// <summary>Stand der laufenden Anwendung. Ohne Angabe beim Start ist er leer.</summary>
public sealed record VersionDto(string? Version);
