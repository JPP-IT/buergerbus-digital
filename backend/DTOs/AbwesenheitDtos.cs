using BuergerbusAPI.Models;

namespace BuergerbusAPI.DTOs;

/// <summary>Only for the driver and the disposition: the kind can say something about the health of a person.</summary>
public record AbwesenheitDto(int Id, int FahrerId, DateTime Von, DateTime Bis, AbwesenheitsArt Art, string Version);

public record SaveAbwesenheitRequest(DateTime Von, DateTime Bis, AbwesenheitsArt? Art, string? Version = null);
