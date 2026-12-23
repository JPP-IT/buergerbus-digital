using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;

namespace BuergerbusAPI.Mappers;

public static class FahrtenMapper
{
    public static FahrtenDto ToDto(Fahrten f, string angelegtVonUserName, int defaultDurationMinutes, FahrtSerie? serie, string? geaendertVonUserName)
    {
        var teilnehmer = (f.Teilnehmer ?? new List<FahrtTeilnehmer>())
            .Select(ToDto)
            // The pickup time belongs to the first route segment, the way there.  IDs reflect
            // insertion order and must not determine the order shown to staff.
            .OrderBy(tp => tp.Teilstrecken.FirstOrDefault()?.Startzeit ?? DateTime.MaxValue)
            .ThenBy(tp => tp.Nachname)
            .ThenBy(tp => tp.Vorname)
            .ThenBy(tp => tp.Id)
            .ToList();

        return new FahrtenDto(
            f.Id,
            f.Titel,
            f.Datum,
            f.DatumBis,
            f.Zielort,
            f.Fahrttyp,
            f.Startzeit,
            f.Endzeit,
            f.Bemerkung,
            f.Status,
            f.AngelegtAm,
            f.AngelegtVonUserId,
            angelegtVonUserName,
            f.FahrerId,
            f.FahrzeugId,
            f.InitiativeId,
            teilnehmer,
            AnzahlFahrgaeste: teilnehmer.Count,
            FahrerEingetragen: f.FahrerId.HasValue,
            NurUebersicht: false,
            Belegung: f.Fahrzeug is { } vehicle
                ? RideOccupancyService.ForRide(f, vehicle.Kapazitaet, defaultDurationMinutes)
                : null,
            GeplantesEnde: PlannedEnd(f, defaultDurationMinutes),
            Tour: f.Tour,
            SerieId: f.SerieId,
            SerieEinzelnGeaendert: f.SerieId.HasValue && f.SerieEinzelnGeaendert,
            Serie: f.SerieId.HasValue && serie is not null ? RideSeries.ToDto(serie) : null,
            Version: RideVersion.Of(f, serie),
            GeaendertAm: f.GeaendertAm is { } changedAt ? DateTime.SpecifyKind(changedAt, DateTimeKind.Utc) : null,
            GeaendertVon: geaendertVonUserName
        );
    }

    // Without a stated end a rental lasts until the end of its last day, any other ride as RideTimes.PlannedEnd says.
    internal static DateTime? PlannedEnd(Fahrten f, int defaultDurationMinutes)
    {
        if (f.Startzeit == default)
            return f.Endzeit;

        if (string.Equals(f.Fahrttyp, "Vermietung", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(f.Fahrttyp, "rental", StringComparison.OrdinalIgnoreCase))
            return f.Endzeit ?? RideTimes.EndOfDay(f.DatumBis ?? f.Startzeit);

        return RideTimes.PlannedEnd(f, (f.Teilnehmer ?? []).SelectMany(p => p.Teilstrecken ?? []), defaultDurationMinutes);
    }

    public static FahrtTeilnehmerDto ToDto(FahrtTeilnehmer teilnehmer)
    {
        return new FahrtTeilnehmerDto(
            teilnehmer.Id,
            teilnehmer.FahrtId,
            teilnehmer.FahrgastId,
            teilnehmer.Vorname,
            teilnehmer.Nachname,
            teilnehmer.Adresse,
            teilnehmer.Telefonnummer,
            teilnehmer.IstAbgehakt,
            teilnehmer.AbgehaktAm,
            teilnehmer.IstTemporaer,
            teilnehmer.AlsStammgastGespeichert,
            (teilnehmer.Teilstrecken ?? new List<Teilstrecke>())
                .OrderBy(t => t.Art)
                .ThenBy(t => t.Startzeit)
                .Select(ToDto)
                .ToList(),
            teilnehmer.HatBegleitperson,
            teilnehmer.Hilfsmittel,
            teilnehmer.Festnetznummer,
            teilnehmer.Handynummer,
            teilnehmer.Hinweise
        );
    }

    public static TeilstreckeDto ToDto(Teilstrecke t)
    {
        return new TeilstreckeDto(
            t.Id,
            t.FahrtTeilnehmerId ?? 0,
            t.Abholadresse,
            t.Zieladresse,
            t.Startzeit,
            t.Endzeit,
            t.Reihenfolge,
            t.Status,
            t.FahrgastId,
            t.Fahrgast == null
                ? null
                : new FahrgastDto(
                    t.Fahrgast.Id,
                    t.Fahrgast.Vorname,
                    t.Fahrgast.Nachname,
                    t.Fahrgast.Adresse,
                    t.Fahrgast.Email,
                    t.Fahrgast.Telefonnummer,
                    t.Fahrgast.Bemerkung,
                    t.Fahrgast.Festnetznummer,
                    t.Fahrgast.Handynummer,
                    t.Fahrgast.Hinweise,
                    t.Fahrgast.AngelegtAm,
                    t.Fahrgast.GeaendertAm,
                    t.Fahrgast.LetzteNutzung,
                    t.Fahrgast.Aktiv,
                    t.Fahrgast.InitiativeId,
                    t.Fahrgast.Initiative?.Name
                ),
            t.Art.ToString(),
            t.Terminzeit
        );
    }

    public static Fahrten ToEntity(CreateFahrtRequest request)
    {
        return new Fahrten
        {
            Titel = request.Fahrt.Titel,
            Datum = request.Fahrt.Datum,
            DatumBis = request.Fahrt.DatumBis,
            Zielort = request.Fahrt.Zielort,
            Fahrttyp = request.Fahrt.Fahrttyp,
            Startzeit = request.Fahrt.Startzeit,
            Endzeit = request.Fahrt.Endzeit,
            Bemerkung = request.Fahrt.Bemerkung,
            Status = request.Fahrt.Status,
            FahrerId = request.Fahrt.FahrerId,
            FahrzeugId = request.Fahrt.FahrzeugId,
        };
    }

    public static FahrtTeilnehmer ToEntity(CreateFahrtTeilnehmerDto dto)
    {
        return new FahrtTeilnehmer
        {
            FahrgastId = dto.FahrgastId,
            Vorname = dto.Vorname,
            Nachname = dto.Nachname,
            Adresse = dto.Adresse,
            Telefonnummer = dto.Telefonnummer,
            IstAbgehakt = false,
            AbgehaktAm = null,
            IstTemporaer = dto.FahrgastId is null && !dto.AlsStammgastSpeichern,
            AlsStammgastGespeichert = dto.AlsStammgastSpeichern,
            HatBegleitperson = dto.HatBegleitperson,
            Hilfsmittel = string.IsNullOrWhiteSpace(dto.Hilfsmittel) ? null : dto.Hilfsmittel.Trim(),
            Festnetznummer = string.IsNullOrWhiteSpace(dto.Festnetznummer) ? null : dto.Festnetznummer.Trim(),
            Handynummer = string.IsNullOrWhiteSpace(dto.Handynummer) ? null : dto.Handynummer.Trim(),
            Hinweise = string.IsNullOrWhiteSpace(dto.Hinweise) ? null : dto.Hinweise.Trim(),
        };
    }

    public static Teilstrecke ToEntity(CreateFahrtTeilnehmerDto dto, int teilnehmerIndex, int teilnehmerId = 0)
    {
        return new Teilstrecke
        {
            Abholadresse = dto.Abholadresse,
            Zieladresse = dto.Zieladresse,
            Startzeit = dto.Startzeit,
            Terminzeit = dto.Terminzeit,
            Endzeit = dto.Endzeit,
            Reihenfolge = dto.Reihenfolge ?? teilnehmerIndex,
            Status = dto.Status,
            FahrgastId = dto.FahrgastId,
            FahrtTeilnehmerId = teilnehmerId > 0 ? teilnehmerId : null,
        };
    }
}
