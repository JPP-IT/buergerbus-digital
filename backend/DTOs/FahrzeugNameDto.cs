namespace BuergerbusAPI.DTOs;

/// <summary>Vehicle as guests see it, without the other master data.</summary>
public record FahrzeugNameDto(int Id, string Kennzeichen, string Bezeichnung, bool Aktiv);
