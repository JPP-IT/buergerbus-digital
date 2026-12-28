using System.Security.Cryptography;
using System.Text.Json;
using BuergerbusAPI.Models;

namespace BuergerbusAPI.Services;

/// <summary>
/// What somebody has seen of a regular passenger, a target address, a vehicle, a driver, an account or an absence (F13):
/// a checksum of everything their forms save. The form gets it with the entry, and whoever saves sends it back unchanged.
/// So it is another one after every change, also one by the application itself, but not after something that the form
/// does not save, such as the last use of a passenger. Rides count their changes instead, see <see cref="RideVersion"/>.
/// </summary>
public static class DataVersion
{
    private const int Length = 32;

    public static string Of(Fahrgast passenger) => Checksum(passenger.InitiativeId, passenger.Aktiv, passenger.Vorname, passenger.Nachname,
        passenger.Adresse, passenger.Email, passenger.Telefonnummer, passenger.Festnetznummer, passenger.Handynummer, passenger.Hinweise, passenger.Bemerkung);

    public static string Of(Zieladresse address) => Checksum(address.InitiativeId, address.Bezeichnung, address.Adresse, address.Hinweise);

    public static string Of(Fahrzeug vehicle) => Checksum(vehicle.InitiativeId, vehicle.Kennzeichen, vehicle.Bezeichnung, vehicle.Kapazitaet,
        vehicle.Kilometerstand, $"{vehicle.Betriebsaufnahme:yyyy-MM-dd}", vehicle.Status, vehicle.Bemerkung);

    // What the disposition changes about a driver. The remark is with the account too, see FahrerEndpoints. If it is only
    // there, the form shows it and saving copies it, which is no change.
    public static string Of(Fahrer driver, Benutzer account) => Checksum(account.Telefonnummer, account.Strasse, account.Postleitzahl,
        account.Ort, account.Bemerkung, driver.Bemerkung ?? account.Bemerkung);

    // The own profile and the one in the administration, with the remark as for a driver. Fahrer has to be loaded. Whether
    // the driver profile is active follows the account and the roles, the form does not show it.
    public static string Of(Benutzer account) => Checksum(account.Nutzername, account.Vorname, account.Nachname, account.Telefonnummer,
        account.Strasse, account.Postleitzahl, account.Ort, account.Fuehrerscheinklasse, $"{account.LetzteG25:yyyy-MM-dd}",
        $"{account.NaechsteG25:yyyy-MM-dd}", account.Bemerkung, account.Fahrer?.Bemerkung ?? account.Bemerkung, account.Aktiv);

    public static string Of(Abwesenheit absence) => Checksum($"{absence.Von:s}", $"{absence.Bis:s}", absence.Art);

    /// <summary>
    /// The refusal of a form that was opened before the last change. To be asked once the entry is locked and the
    /// access has been checked, but before the input, so an older form is not refused for another reason. Only target
    /// addresses check the input together with the access.
    /// </summary>
    public static IResult? RefuseOutdated(string? seen, string current, string changedMessage)
    {
        if (seen?.Length != Length)
        {
            return Results.Problem(
                detail: "Bitte lade die Seite neu und versuche es noch einmal.",
                statusCode: StatusCodes.Status428PreconditionRequired,
                title: "Stand der Angaben fehlt");
        }

        // As for rides, it says neither who made the change nor what it was.
        return seen == current ? null : Results.Problem(
            detail: changedMessage,
            statusCode: StatusCodes.Status409Conflict,
            title: "Angaben inzwischen geändert",
            extensions: new Dictionary<string, object?> { ["inzwischenGeaendert"] = true });
    }

    // An empty field is the same as none, the form does not show a difference.
    private static string Checksum(params object?[] values)
        => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(values.Select(value => value ?? string.Empty))))[..Length];
}
