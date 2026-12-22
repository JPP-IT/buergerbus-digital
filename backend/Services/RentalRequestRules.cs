using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;

namespace BuergerbusAPI.Services;

/// <summary>What a rental request of a guest has to fulfil (F16), apart from what needs the database.</summary>
public static class RentalRequestRules
{
    public const int MaxPersons = 100;
    public const int MaxYearsAhead = 2;

    // Every request sends a mail to the disposition.
    public const int MaxOpenRequests = 10;

    public static string? Validate(CreateMietanfrageRequest request, DateTime localNow)
    {
        if (request.Von == default || request.Bis == default)
            return "Bitte gib an, von wann bis wann du das Fahrzeug brauchst.";

        foreach (var time in new[] { request.Von, request.Bis })
        {
            if (RideTimes.IsSkippedByClockChange(time))
                return $"Die Uhrzeit {time:HH\\:mm} gibt es am {time:dd.MM.yyyy} wegen der Umstellung auf Sommerzeit nicht.";
        }

        if (request.Bis <= request.Von)
            return "Das Ende muss nach dem Beginn liegen.";

        if (request.Von <= localNow)
            return "Der Beginn muss in der Zukunft liegen.";

        if (request.Bis > localNow.AddYears(MaxYearsAhead))
            return "Eine Mietanfrage ist höchstens zwei Jahre im Voraus möglich.";

        if (request.Personenzahl is < 1 or > MaxPersons)
            return $"Die Personenzahl muss zwischen 1 und {MaxPersons} liegen.";

        return Text(request.Zweck, Mietanfrage.MaxZweckLength, "Der Zweck", "Bitte gib an, wofür du das Fahrzeug brauchst.")
            ?? Text(request.Mieter, Mietanfrage.MaxMieterLength, "Der Name", "Bitte gib deinen Namen oder den Namen des Vereins an.")
            ?? Text(request.Ansprechperson, Mietanfrage.MaxAnsprechpersonLength, "Der Name der verantwortlichen Person")
            ?? Text(request.Telefon, Mietanfrage.MaxTelefonLength, "Die Telefonnummer", "Bitte gib eine Telefonnummer für Rückfragen an.")
            ?? (request.Telefon!.Any(char.IsDigit) ? null : "Bitte gib eine gültige Telefonnummer an.")
            ?? Text(request.Bemerkung, Mietanfrage.MaxBemerkungLength, "Die Bemerkung");
    }

    public static string? ValidateAnswer(string? answer) => Text(answer, Mietanfrage.MaxAntwortLength, "Die Nachricht");

    /// <summary>The days a rental touches. One that ends at midnight does not touch the day after.</summary>
    public static IEnumerable<DateTime> DaysOf(DateTime from, DateTime to)
    {
        for (var day = from.Date; day < to; day = day.AddDays(1))
            yield return day;
    }

    /// <summary>
    /// Guests ask only for days on which the vehicle is free. A day counts as taken as a whole, even if the vehicle is
    /// needed for one hour only.
    /// </summary>
    public static List<DateTime> TakenDays(DateTime from, DateTime to, IEnumerable<(DateTime Von, DateTime Bis)> occupancy)
    {
        var taken = occupancy.ToList();
        return [.. DaysOf(from, to).Where(day => taken.Any(item => item.Von < day.AddDays(1) && item.Bis > day))];
    }

    // Tells nothing about the rides behind it, as in the calendar of the guests.
    public static string TakenDaysError(IReadOnlyList<DateTime> days)
    {
        const int named = 3;
        var dates = days.Take(named).Select(day => day.ToString("dd.MM.yyyy")).ToList();
        var text = days.Count > named ? $"{string.Join(", ", dates)} und an weiteren Tagen"
            : dates.Count > 1 ? $"{string.Join(", ", dates[..^1])} und am {dates[^1]}"
            : dates[0];
        return $"Das Fahrzeug ist am {text} schon belegt. Bitte wähle andere Tage oder ein anderes Fahrzeug.";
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
