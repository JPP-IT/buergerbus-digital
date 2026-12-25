namespace BuergerbusAPI.DTOs;

/// <summary>
/// DTOs für Fahrer-Übersicht. Aktiv ist, wer Fahrten übernehmen kann (siehe docs/driver-role-coupling.md).
/// </summary>
public record FahrerListItemDto(
    int FahrerId,
    int BenutzerId,
    string Name,
    string? Telefonnummer,
    string Status,
    bool Aktiv,
    string? Bemerkung,
    string? Nachname,
    DateOnly FahrerSeit,
    IReadOnlyList<DienstzeitDto> Dienstzeiten
);

/// <summary>Was die Disposition am Profil eines Fahrers ändert (F04). Die übrigen Angaben ändern er selbst und Admins.</summary>
public record UpdateFahrerRequest(
    string? Telefonnummer,
    string? Strasse,
    string? Postleitzahl,
    string? Ort,
    string? Bemerkung,
    string? Version = null
);
