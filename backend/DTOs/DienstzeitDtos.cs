using BuergerbusAPI.Models;

namespace BuergerbusAPI.DTOs;

public record DienstzeitDto(int Id, int Wochentag, TimeOnly Von, TimeOnly Bis)
{
    /// <summary>In der Reihenfolge der Woche.</summary>
    public static List<DienstzeitDto> ListOf(IEnumerable<Dienstzeit> times)
        => times.OrderBy(item => item.Wochentag).ThenBy(item => item.Von)
            .Select(item => new DienstzeitDto(item.Id, item.Wochentag, item.Von, item.Bis))
            .ToList();
}

/// <summary>Dieselbe Uhrzeit für einen oder mehrere Wochentage, von 1 (Montag) bis 7 (Sonntag).</summary>
public record CreateDienstzeitenRequest(int[]? Wochentage, TimeOnly Von, TimeOnly Bis);
