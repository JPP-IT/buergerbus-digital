namespace BuergerbusAPI.DTOs;

/// <summary>Somebody a broadcast can be sent to. Without the address, which nobody needs for the choice.</summary>
public sealed record BroadcastRecipientDto(int Id, string Name, int InitiativeId, string? InitiativeName, IReadOnlyList<string> Roles);
