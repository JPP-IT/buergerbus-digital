namespace BuergerbusAPI.DTOs;

/// <summary>Time in which a vehicle is taken. Guests see it, so it must not tell anything about the ride.</summary>
public record FahrzeugBelegungDto(int FahrzeugId, DateTime Von, DateTime Bis);
