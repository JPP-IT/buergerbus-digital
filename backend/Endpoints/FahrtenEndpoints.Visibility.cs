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
        IReadOnlyCollection<Fahrten> rides)
    {
        var dtos = await ToDtosAsync(db, rides);
        if (AuthUtils.CanManageRides(principal))
        {
            return dtos;
        }

        // The driver profile outlives the role, so the role decides first.
        var isDriver = AuthUtils.IsFahrer(principal);
        var ownDriverId = isDriver ? await ResolveFahrerIdAsync(db, AuthUtils.GetUserId(principal)) : null;

        return dtos.Select(ride => ownDriverId.HasValue && ride.FahrerId == ownDriverId
            ? ToOwnRide(ride)
            : ToOverview(ride, withPassengerCount: isDriver)).ToList();
    }

    // For planning a day: when, which vehicle, how many passengers and whether there is a driver. Title,
    // destination and remark can name people: a rental has the name of the renter, the way back leads home.
    private static FahrtenDto ToOverview(FahrtenDto ride, bool withPassengerCount) => new(
        Id: ride.Id,
        Titel: IsThemeRide(ride.Fahrttyp) ? ride.Titel : IsRentalRide(ride.Fahrttyp) ? "Vermietung" : "Standardfahrt",
        Datum: ride.Datum,
        DatumBis: ride.DatumBis,
        Zielort: string.Empty,
        Fahrttyp: ride.Fahrttyp,
        Startzeit: ride.Startzeit,
        Endzeit: ride.Endzeit ?? LastPassengerTime(ride),
        Bemerkung: null,
        Status: ride.Status,
        AngelegtAm: ride.AngelegtAm,
        AngelegtVonUserId: null,
        AngelegtVonUserName: string.Empty,
        FahrerId: null,
        FahrzeugId: ride.FahrzeugId,
        InitiativeId: ride.InitiativeId,
        Teilnehmer: [],
        AnzahlFahrgaeste: withPassengerCount ? ride.AnzahlFahrgaeste : null,
        FahrerEingetragen: ride.FahrerEingetragen,
        NurUebersicht: true);

    // While a ride is in progress it has no end. The calendar shows the last arrival or pickup then, but
    // cannot find it without the passengers.
    private static DateTime? LastPassengerTime(FahrtenDto ride)
    {
        var segments = ride.Teilnehmer.SelectMany(passenger => passenger.Teilstrecken).ToList();
        return segments.Max(segment => segment.Endzeit) ?? segments.Max(segment => segment.Startzeit);
    }

    // The whole ride, but only those details of the passengers that are needed to pick them up.
    private static FahrtenDto ToOwnRide(FahrtenDto ride)
        => ride with { Teilnehmer = ride.Teilnehmer.Select(ToPassengerForDriver).ToList() };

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
            Fahrgast: null)).ToList());
}
