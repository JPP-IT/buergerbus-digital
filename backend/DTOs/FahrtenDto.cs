namespace BuergerbusAPI.DTOs;
public record FahrtenDto(
    int Id,
    string Titel,
    DateTime Datum,
    DateTime? DatumBis,
    string Zielort,
    string Fahrttyp,
    DateTime Startzeit,
    DateTime? Endzeit,
    string? Bemerkung,
    string Status,
    DateTime AngelegtAm,
    int? AngelegtVonUserId,
    string AngelegtVonUserName,
    int? FahrerId,
    int? FahrzeugId,
    int InitiativeId,
    List<FahrtTeilnehmerDto> Teilnehmer,
    int AnzahlFahrgaeste,
    bool FahrerEingetragen,
    bool NurUebersicht,
    FahrtBelegungDto? Belegung = null,
    // Endzeit if stated, otherwise the end assumed for planning vehicle and driver.
    DateTime? GeplantesEnde = null,
    string? Tour = null,
    // The series this ride is a date of, with its rule.
    int? SerieId = null,
    bool SerieEinzelnGeaendert = false,
    SerienRegelDto? Serie = null,
    // What the client has seen of the ride. Every change of it sends this back unchanged, see RideVersion.
    string Version = "",
    // The last change in UTC and who made it, only for planning. Without a name the account has been deleted.
    DateTime? GeaendertAm = null,
    string? GeaendertVon = null,
    // The driver of a planned ride cannot drive anymore, only for planning. The ride keeps them, see docs/driver-role-coupling.md.
    bool FahrerNichtMehrVerfuegbar = false);
