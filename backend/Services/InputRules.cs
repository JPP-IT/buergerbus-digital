using System.Net.Mail;

namespace BuergerbusAPI.Services;

/// <summary>
/// Regeln für Eingaben an einer Stelle: wie lang Texte sein dürfen, was als E-Mail-Adresse gilt und welche Jahre
/// möglich sind.
/// Die Oberfläche kennt dieselben Längen (frontend/src/config/inputLimits.ts).
/// </summary>
public static class InputRules
{
    public const int UsernameLength = 100;
    public const int EmailLength = 254;
    public const int RemarkLength = 1000;
    public const int ShortTextLength = 50;
    public const int TextLength = 200;

    private const int FirstYear = 2020;
    // A vehicle can have been in use for a long time.
    public const int FirstYearOfVehicle = 1990;
    private const int LastYear = 2100;

    public const string Incomplete = "Die Angaben sind unvollständig. Bitte lade die Seite neu.";
    public const int TitleLength = 150;
    public const int SubjectLength = 250;
    public const int MessageLength = 4000;
    public const int UrlLength = 2000;
    public const int PageContentLength = 100_000;

    /// <summary>
    /// Liefert den Grund der Ablehnung oder null, wenn der Text gelten darf. Was schon gespeichert ist, darf
    /// bleiben, damit sich ältere Einträge weiter ändern lassen, auch ohne die Leerzeichen am Rand, die die
    /// Oberfläche entfernt. Länger werden darf es nicht.
    /// </summary>
    public static string? RejectLength(string field, string? value, int maxLength, params string?[] stored)
        => value?.Length > maxLength && !stored.Any(item => item?.Length >= value.Length && item.Trim() == value.Trim())
            ? $"Das Feld „{field}“ darf höchstens {maxLength} Zeichen lang sein."
            : null;

    /// <summary>Liefert den Grund der Ablehnung oder null, wenn die Eingabe genau eine E-Mail-Adresse ist.</summary>
    public static string? RejectEmail(string? email)
        // The parser also accepts a name in front of the address, so the result has to be what was entered.
        => RejectLength("E-Mail", email, EmailLength)
            ?? (MailAddress.TryCreate(email, out var parsed) && parsed.Address == email ? null : "E-Mail ist ungültig.");

    /// <summary>Begrenzt die Nummer der gewünschten Seite einer Liste, damit sich daraus noch rechnen lässt.</summary>
    public static int PageNumber(int page) => Math.Clamp(page, 1, 1_000_000);

    /// <summary>
    /// Liefert den Grund der Ablehnung oder null, wenn der Tag gelten darf. Fehlt er, entscheidet der Aufruf. Ein
    /// schon gespeicherter Tag darf bleiben, die Uhrzeit spielt keine Rolle.
    /// </summary>
    public static string? RejectDate(string field, DateTime? value, DateTime? stored, int firstYear = FirstYear)
        => IsFarAway(value, firstYear) && value!.Value.Date != stored?.Date
            ? $"Das Datum im Feld „{field}“ muss zwischen {firstYear} und {LastYear} liegen."
            : null;

    public static bool IsFarAway(DateTime? date, int firstYear = FirstYear)
        => date is { } value && value != default && (value.Year < firstYear || value.Year > LastYear);

    /// <summary>Kürzt einen Text auf höchstens die angegebene Länge und zeigt das Kürzen am Ende an.</summary>
    public static string Shorten(string text, int maxLength)
    {
        if (text.Length <= maxLength)
            return text;

        // Some characters consist of two parts that belong together.
        var end = char.IsHighSurrogate(text[maxLength - 2]) ? maxLength - 2 : maxLength - 1;
        return text[..end] + "…";
    }
}
