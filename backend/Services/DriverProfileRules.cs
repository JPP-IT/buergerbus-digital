using System.Text.RegularExpressions;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;

namespace BuergerbusAPI.Services;

/// <summary>What the contact data and the remark of a driver have to fulfil when the disposition changes them (F04).</summary>
public static partial class DriverProfileRules
{
    /// <summary>
    /// The same lengths as in the own profile. What is stored already may stay, so that an older entry does not keep
    /// the disposition from changing the others.
    /// </summary>
    public static string? Validate(UpdateFahrerRequest request, Fahrer driver)
    {
        var user = driver.Benutzer!;
        var phone = Clean(request.Telefonnummer);
        return InputRules.RejectLength("Telefonnummer", phone, InputRules.ShortTextLength, user.Telefonnummer)
            ?? (phone == Clean(user.Telefonnummer) || PhoneNumber().IsMatch(phone ?? "") ? null
                : "Die Telefonnummer darf nur Ziffern, Leerzeichen und die Zeichen + ( ) / - enthalten.")
            ?? InputRules.RejectLength("Straße", Clean(request.Strasse), InputRules.TextLength, user.Strasse)
            ?? InputRules.RejectLength("Postleitzahl", Clean(request.Postleitzahl), InputRules.ShortTextLength, user.Postleitzahl)
            ?? InputRules.RejectLength("Ort", Clean(request.Ort), InputRules.TextLength, user.Ort)
            // The dialog shows the one of the account if the driver has none.
            ?? InputRules.RejectLength("Bemerkung", Clean(request.Bemerkung), InputRules.RemarkLength, driver.Bemerkung, user.Bemerkung);
    }

    public static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    // As in the profile pages.
    [GeneratedRegex(@"^[0-9\s+()/-]*$")]
    private static partial Regex PhoneNumber();
}
