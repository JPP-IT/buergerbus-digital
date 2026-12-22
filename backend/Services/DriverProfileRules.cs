using System.Text.RegularExpressions;
using BuergerbusAPI.DTOs;

namespace BuergerbusAPI.Services;

/// <summary>What the contact data and the remark of a driver have to fulfil when the disposition changes them (F04).</summary>
public static partial class DriverProfileRules
{
    public const int MaxTelefonLength = 50;
    public const int MaxStrasseLength = 200;
    public const int MaxPostleitzahlLength = 10;
    public const int MaxOrtLength = 100;
    public const int MaxBemerkungLength = 1000;

    public static string? Validate(UpdateFahrerRequest request)
        => TooLong(request.Telefonnummer, MaxTelefonLength, "Die Telefonnummer")
            ?? (PhoneNumber().IsMatch(request.Telefonnummer ?? "") ? null
                : "Die Telefonnummer darf nur Ziffern, Leerzeichen und die Zeichen + ( ) / - enthalten.")
            ?? TooLong(request.Strasse, MaxStrasseLength, "Die Straße")
            ?? TooLong(request.Postleitzahl, MaxPostleitzahlLength, "Die Postleitzahl")
            ?? TooLong(request.Ort, MaxOrtLength, "Der Ort")
            ?? TooLong(request.Bemerkung, MaxBemerkungLength, "Die Bemerkung");

    public static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string? TooLong(string? value, int maxLength, string name)
        => Clean(value)?.Length > maxLength ? $"{name} darf höchstens {maxLength} Zeichen lang sein." : null;

    // As in the profile pages.
    [GeneratedRegex(@"^[0-9\s+()/-]*$")]
    private static partial Regex PhoneNumber();
}
