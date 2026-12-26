namespace BuergerbusAPI.DTOs;

/// <summary>What an initiative decides for itself. Without a value when saving, the request is refused.</summary>
public sealed record InitiativeEinstellungenDto(bool? FahrerDuerfenUebernehmen);
