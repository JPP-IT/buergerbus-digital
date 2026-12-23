namespace BuergerbusAPI.DTOs;

/// <summary>For a new blocked period and for changing one. It always belongs to the vehicle it was created for.</summary>
public record SperrzeitRequest(DateTime Von, DateTime Bis, string? Grund);

/// <summary>A driver gets it without the reason, which is for planning.</summary>
public record SperrzeitDto(int Id, int FahrzeugId, DateTime Von, DateTime Bis, string? Grund);
