using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;

namespace BuergerbusAPI.Services;

/// <summary>What a blocked period of a vehicle has to fulfil (F19), apart from what needs the database.</summary>
public static class BlockedPeriodRules
{
    // Without a limit into the past, so that a repair can still be entered afterwards.
    public static string? Validate(SperrzeitRequest request)
    {
        if (request.Von == default || request.Bis == default)
            return "Bitte gib an, von wann bis wann das Fahrzeug gesperrt ist.";

        if ((InputRules.RejectDate("Beginn", request.Von, null) ?? InputRules.RejectDate("Ende", request.Bis, null)) is { } error)
            return error;

        foreach (var time in new[] { request.Von, request.Bis })
        {
            if (RideTimes.IsSkippedByClockChange(time))
                return $"Die Uhrzeit {time:HH\\:mm} gibt es am {time:dd.MM.yyyy} wegen der Umstellung auf Sommerzeit nicht.";
        }

        if (request.Bis <= request.Von)
            return "Das Ende muss nach dem Beginn liegen.";

        return string.IsNullOrWhiteSpace(request.Grund)
            ? "Bitte gib an, warum das Fahrzeug gesperrt ist."
            : InputRules.RejectLength("Grund", request.Grund.Trim(), Sperrzeit.MaxGrundLength);
    }
}
