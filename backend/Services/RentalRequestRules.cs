using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;

namespace BuergerbusAPI.Services;

/// <summary>What a rental request of a guest has to fulfil (F16), apart from what needs the database.</summary>
public static class RentalRequestRules
{
    public const int MaxPersons = 100;
    public const int MaxYearsAhead = 2;

    // Together with purpose, persons and contact it becomes the remark of the rental, see RideRemark. That may have
    // InputRules.RemarkLength.
    public const int MaxRemarkLength = 600;

    // Every request sends a mail to the disposition.
    public const int MaxOpenRequests = 10;

    public static string? Validate(CreateMietanfrageRequest request, DateTime localNow)
    {
        if (ValidatePeriod(request.Von, request.Bis, localNow) is { } error)
            return error;

        if (request.Von <= localNow)
            return "Der Beginn muss in der Zukunft liegen.";

        if (request.Personenzahl is < 1 or > MaxPersons)
            return $"Die Personenzahl muss zwischen 1 und {MaxPersons} liegen.";

        return Text(request.Zweck, Mietanfrage.MaxZweckLength, "Der Zweck", "Bitte gib an, wofür du das Fahrzeug brauchst.")
            ?? Text(request.Mieter, Mietanfrage.MaxMieterLength, "Der Name", "Bitte gib deinen Namen oder den Namen des Vereins an.")
            ?? Text(request.Ansprechperson, Mietanfrage.MaxAnsprechpersonLength, "Der Name der verantwortlichen Person")
            ?? Text(request.Telefon, Mietanfrage.MaxTelefonLength, "Die Telefonnummer", "Bitte gib eine Telefonnummer für Rückfragen an.")
            ?? (request.Telefon!.Any(char.IsDigit) ? null : "Bitte gib eine gültige Telefonnummer an.")
            ?? Text(request.Bemerkung, MaxRemarkLength, "Die Bemerkung");
    }

    /// <summary>For the period a guest asks for and for the one the disposition accepts.</summary>
    public static string? ValidatePeriod(DateTime from, DateTime to, DateTime localNow)
    {
        if (from == default || to == default)
            return "Bitte gib an, von wann bis wann das Fahrzeug gebraucht wird.";

        foreach (var time in new[] { from, to })
        {
            if (RideTimes.IsSkippedByClockChange(time))
                return $"Die Uhrzeit {time:HH\\:mm} gibt es am {time:dd.MM.yyyy} wegen der Umstellung auf Sommerzeit nicht.";
        }

        if (to <= from)
            return "Das Ende muss nach dem Beginn liegen.";

        if (to <= localNow)
            return "Der Zeitraum ist schon vorbei.";

        return to > localNow.AddYears(MaxYearsAhead) ? "Eine Vermietung auf Anfrage ist höchstens zwei Jahre im Voraus möglich." : null;
    }

    public static string? ValidateAnswer(string? answer) => Text(answer, Mietanfrage.MaxAntwortLength, "Die Nachricht");

    // Names only the times, as the calendar of the guests does, and nothing about the rides behind them.
    public static string TakenError(IEnumerable<(DateTime Von, DateTime Bis)> occupancy)
    {
        const int named = 3;
        var periods = occupancy.Distinct().Select(item => RideConflictService.Period(item.Von, item.Bis)).ToList();
        var text = string.Join("; ", periods.Take(named)) + (periods.Count > named ? " und zu weiteren Zeiten" : "");
        return $"Das Fahrzeug ist in dieser Zeit schon belegt: {text}. Bitte wähle eine andere Zeit oder ein anderes Fahrzeug.";
    }

    /// <summary>The remark of the rental in the calendar, so that everything needed for handing over is there.</summary>
    public static string RideRemark(Mietanfrage request) => string.Join("\n", new[]
    {
        $"Zweck: {request.Zweck}",
        $"Personen: {request.Personenzahl}",
        request.Ansprechperson is null ? null : $"Verantwortlich: {request.Ansprechperson}",
        $"Telefon: {request.Telefon}",
        request.Bemerkung
    }.Where(line => !string.IsNullOrWhiteSpace(line)));

    public static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string? Text(string? value, int maxLength, string name, string? missing = null)
        => Clean(value) is not { } text ? missing
            : text.Length > maxLength ? $"{name} darf höchstens {maxLength} Zeichen lang sein."
            : null;
}
