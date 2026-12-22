using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;

namespace BuergerbusAPI.Services;

/// <summary>What the weekly duty times of a driver have to fulfil (F04).</summary>
public static class DutyTimeRules
{
    private static readonly string[] Days = ["Montag", "Dienstag", "Mittwoch", "Donnerstag", "Freitag", "Samstag", "Sonntag"];

    public static string? Validate(CreateDienstzeitenRequest request)
    {
        if (request.Wochentage is not { Length: > 0 } days || days.Any(day => day is < 1 or > 7))
            return "Bitte wähle mindestens einen Wochentag aus.";

        return request.Bis <= request.Von ? "Das Ende muss nach dem Beginn liegen." : null;
    }

    /// <summary>Times are half-open: one may start when the other ends.</summary>
    public static string? FindOverlap(CreateDienstzeitenRequest request, IEnumerable<Dienstzeit> existing)
        => existing
            .Where(item => request.Wochentage!.Contains(item.Wochentag) && item.Von < request.Bis && item.Bis > request.Von)
            .OrderBy(item => item.Wochentag).ThenBy(item => item.Von)
            .Select(item => $"Am {Days[item.Wochentag - 1]} ist schon {item.Von:HH\\:mm} bis {item.Bis:HH\\:mm} Uhr eingetragen. Bitte lösche diese Zeit oder wähle eine andere.")
            .FirstOrDefault();
}
