using BuergerbusAPI.DTOs;

namespace BuergerbusAPI.Services;

/// <summary>What an absence of a driver has to fulfil (F04), apart from what needs the database.</summary>
public static class AbsenceRules
{
    public const int MaxYears = 2;

    public static string? Validate(SaveAbwesenheitRequest request, DateTime localNow, bool isChange = false)
    {
        if (request.Art is not { } kind || !Enum.IsDefined(kind))
            return "Bitte wähle eine Art aus.";

        if (request.Von == default || request.Bis == default)
            return "Bitte gib an, von wann bis wann die Abwesenheit dauert.";

        foreach (var time in new[] { request.Von, request.Bis })
        {
            if (RideTimes.IsSkippedByClockChange(time))
                return $"Die Uhrzeit {time:HH\\:mm} gibt es am {time:dd.MM.yyyy} wegen der Umstellung auf Sommerzeit nicht.";
        }

        if (request.Bis <= request.Von)
            return "Das Ende muss nach dem Beginn liegen.";

        // It may have started already, for example when somebody falls ill.
        if (request.Bis <= localNow)
            return "Der Zeitraum ist schon vorbei." + (isChange ? " Ist die Abwesenheit früher zu Ende, lösche sie." : "");

        // Mostly a mistyped year.
        return request.Von < localNow.AddYears(-MaxYears) || request.Bis > localNow.AddYears(MaxYears)
            ? "Eine Abwesenheit darf höchstens zwei Jahre zurück und zwei Jahre voraus reichen."
            : null;
    }

    // The list leaves out what is over, so nobody can change it.
    public static string OverlapError(DateTime from, DateTime to, DateTime localNow)
        => $"In dieser Zeit ist schon eine Abwesenheit eingetragen, und zwar {RideConflictService.Period(from, to)}. "
            + (to > localNow
                ? "Bitte ändere sie oder wähle einen anderen Zeitraum."
                : "Sie ist schon vorbei und steht deshalb nicht mehr in der Liste. Bitte wähle einen späteren Beginn.");
}
