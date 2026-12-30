using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using System.Security.Claims;

namespace BuergerbusAPI.Endpoints;

// Who sees what of a ride, see docs/role-permissions.md. The overview and the passenger for drivers name
// every field instead of removing some, so a new field does not compile until somebody has decided who may see it.
public static partial class FahrtenEndpoints
{
    private static async Task<List<FahrtenDto>> ToVisibleDtosAsync(
        AppDbContext db,
        ClaimsPrincipal principal,
        IReadOnlyCollection<Fahrten> rides,
        int defaultDurationMinutes)
    {
        var dtos = await ToDtosAsync(db, rides, defaultDurationMinutes);
        if (AuthUtils.CanManageRides(principal))
        {
            return dtos;
        }

        // Everybody else here is a driver, the endpoints refuse guests.
        var ownDriverId = await ResolveFahrerIdAsync(db, AuthUtils.GetUserId(principal));

        return dtos.Select(ride => ownDriverId.HasValue && ride.FahrerId == ownDriverId
            ? ToOwnRide(ride)
            : ToOverview(ride)).ToList();
    }

    // For planning a day: when, which vehicle, how many passengers and whether there is a driver. Title,
    // destination and remark can name people: a rental has the name of the renter, the way back leads home.
    private static FahrtenDto ToOverview(FahrtenDto ride) => new(
        Id: ride.Id,
        Titel: IsThemeRide(ride.Fahrttyp) ? ride.Titel : IsRentalRide(ride.Fahrttyp) ? "Vermietung" : "Standardfahrt",
        Datum: ride.Datum,
        DatumBis: ride.DatumBis,
        Zielort: string.Empty,
        Fahrttyp: ride.Fahrttyp,
        Startzeit: ride.Startzeit,
        Endzeit: ride.Endzeit,
        Bemerkung: null,
        Status: ride.Status,
        AngelegtAm: ride.AngelegtAm,
        AngelegtVonUserId: null,
        AngelegtVonUserName: string.Empty,
        FahrerId: null,
        FahrzeugId: ride.FahrzeugId,
        InitiativeId: ride.InitiativeId,
        Teilnehmer: [],
        AnzahlFahrgaeste: ride.AnzahlFahrgaeste,
        FahrerEingetragen: ride.FahrerEingetragen,
        NurUebersicht: true,
        Belegung: null,
        GeplantesEnde: ride.GeplantesEnde,
        // A tour has a name without people, like the title of a theme ride. The series is left out: with it the
        // dates of other drivers could be put together, which the overview is not for.
        Tour: ride.Tour,
        SerieId: null,
        SerieEinzelnGeaendert: false,
        Serie: null,
        Version: RideVersion.ForDrivers(ride.Version),
        GeaendertAm: null,
        GeaendertVon: null,
        // Would tell something about the account of a colleague.
        FahrerNichtMehrVerfuegbar: false);

    // The whole ride, but only those details of the passengers that are needed to pick them up. Who changed it last
    // is for planning.
    private static FahrtenDto ToOwnRide(FahrtenDto ride) => ride with
    {
        Teilnehmer = ride.Teilnehmer.Select(ToPassengerForDriver).ToList(),
        Version = RideVersion.ForDrivers(ride.Version),
        GeaendertAm = null,
        GeaendertVon = null,
        FahrerNichtMehrVerfuegbar = false
    };

    private static FahrtTeilnehmerDto ToPassengerForDriver(FahrtTeilnehmerDto passenger) => new(
        Id: passenger.Id,
        FahrtId: passenger.FahrtId,
        FahrgastId: null,
        Vorname: passenger.Vorname,
        Nachname: passenger.Nachname,
        // Old rides have no route segment, then this is where the passenger waits.
        Adresse: passenger.Teilstrecken.Count == 0 ? passenger.Adresse : null,
        Telefonnummer: passenger.Telefonnummer,
        IstAbgehakt: passenger.IstAbgehakt,
        AbgehaktAm: passenger.AbgehaktAm,
        IstTemporaer: false,
        AlsStammgastGespeichert: false,
        Teilstrecken: passenger.Teilstrecken.Select(segment => new TeilstreckeDto(
            Id: segment.Id,
            FahrtTeilnehmerId: segment.FahrtTeilnehmerId,
            Abholadresse: segment.Abholadresse,
            Zieladresse: segment.Zieladresse,
            Startzeit: segment.Startzeit,
            Endzeit: segment.Endzeit,
            Reihenfolge: segment.Reihenfolge,
            Status: segment.Status,
            FahrgastId: null,
            Art: segment.Art,
            Terminzeit: segment.Terminzeit)).ToList(),
        HatBegleitperson: passenger.HatBegleitperson,
        Hilfsmittel: passenger.Hilfsmittel,
        Festnetznummer: passenger.Festnetznummer,
        Handynummer: passenger.Handynummer,
        Hinweise: passenger.Hinweise);
}
