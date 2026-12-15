using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Security.Claims;
using System.Text.Json;

namespace BuergerbusAPI.Endpoints;

// Recurring rides (F09). A series keeps its rule, and every date is a ride of its own: one date is changed or
// deleted with the endpoints of a ride, the series from one of its rides on with these. All dates are checked
// like single rides; overlaps are reported once for the whole series and need one confirmation.
public static partial class FahrtenEndpoints
{
    private static void MapSeriesEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/ride-series", async (
            CreateFahrtSerieRequest request,
            AppDbContext db,
            HttpContext httpContext,
            AuditService audit,
            RideTimeValidationService timeValidation,
            RideConflictService conflictService,
            SystemSettingsService settings,
            bool? confirmOverlaps
        ) =>
        {
            if (!AuthUtils.CanManageRides(httpContext.User))
            {
                return Results.Forbid();
            }

            if (IsRentalRide(request.Fahrt.Fahrttyp))
            {
                return Results.BadRequest("Eine Vermietung lässt sich nicht als Serie anlegen.");
            }

            var ruleError = RideSeries.Validate(request.Regel, request.Fahrt.Datum);
            if (ruleError is not null)
            {
                return Results.BadRequest(ruleError);
            }

            // Nobody is in the rides yet, so there are no ids to keep.
            var template = request.Teilnehmer.Select(passenger => passenger with { Id = null }).ToList();

            await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            await LockRegularPassengersAsync(db, template);

            var defaultDuration = (await settings.GetAsync()).DefaultRideDurationMinutes;
            var overlaps = new List<RideOverlapDto>();
            var planned = new List<(FahrtMetaDto Fahrt, List<CreateFahrtTeilnehmerDto> Teilnehmer)>();
            foreach (var date in RideSeries.Dates(request.Regel, request.Fahrt.Datum))
            {
                var (meta, passengers) = RideSeries.Shift(request.Fahrt, template, (date - request.Fahrt.Datum.Date).Days);
                var found = new List<RideOverlapDto>();
                var refusal = await ValidateRideWriteAsync(db, httpContext.User, meta, passengers, timeValidation, conflictService, defaultDuration, found);
                if (refusal is not null)
                {
                    return planned.Count == 0 ? refusal : OnDate(date, refusal);
                }

                overlaps.AddRange(found.Select(overlap => overlap with { Termin = date }));
                planned.Add((meta, passengers));
            }

            var overlapRefusal = OverlapRefusal(overlaps, confirmOverlaps == true, isRental: false);
            if (overlapRefusal is not null)
            {
                return overlapRefusal;
            }

            var userId = AuthUtils.GetUserId(httpContext.User)!.Value;
            var series = new FahrtSerie
            {
                Regel = request.Regel.Regel,
                Intervall = request.Regel.Intervall,
                Wochentage = request.Regel.Regel == SerienRegel.Woechentlich
                    ? RideSeries.ToMask(request.Regel.Wochentage is { Count: > 0 } days ? days : [RideSeries.IsoWeekday(request.Fahrt.Datum)])
                    : 0,
                Beginn = request.Fahrt.Datum.Date,
                Ende = request.Regel.Ende?.Date,
                Anzahl = request.Regel.Anzahl,
                InitiativeId = AuthUtils.IsAdmin(httpContext.User) && request.Fahrt.InitiativeId.HasValue
                    ? request.Fahrt.InitiativeId.Value
                    : AuthUtils.GetInitiativeId(httpContext.User)!.Value,
                AngelegtVonUserId = userId,
                AngelegtAm = DateTime.UtcNow
            };

            var saved = await SaveSeriesAsync(db, httpContext, series, async () =>
            {
                db.FahrtSerien.Add(series);
                var rides = new List<Fahrten>();
                var regulars = new RegularsOfSeries();
                foreach (var (meta, passengers) in planned)
                {
                    var ride = new Fahrten
                    {
                        InitiativeId = series.InitiativeId,
                        AngelegtVonUserId = userId,
                        AngelegtAm = series.AngelegtAm,
                        Serie = series
                    };
                    db.Fahrten.Add(ride);
                    ApplyRideMetadata(ride, meta);
                    await ApplyPassengersAsync(db, ride, regulars.Use(passengers));
                    ApplyStatus(ride);
                    await db.SaveChangesAsync();
                    regulars.Remember(passengers, ride);
                    rides.Add(ride);
                }

                return rides;
            }, rides => audit.WriteAsync("Created", "RideSeries", "Success", userId, series.Id.ToString(), series.InitiativeId, new
            {
                rule = series.Regel.ToString(),
                rides = rides.Count,
                first = rides[0].Datum.ToString("yyyy-MM-dd"),
                last = rides[^1].Datum.ToString("yyyy-MM-dd")
            }));

            return saved is null ? Results.Problem(NotSaved) : Results.Ok(saved);
        })
        .RequireAuthorization();

        app.MapPut("/api/v1/rides/{id:int}/series", async (
            int id,
            UpdateFahrtSerieRequest request,
            AppDbContext db,
            HttpContext httpContext,
            AuditService audit,
            RideTimeValidationService timeValidation,
            RideConflictService conflictService,
            SystemSettingsService settings,
            bool? confirmOverlaps
        ) =>
        {
            if (!AuthUtils.CanManageRides(httpContext.User))
            {
                return Results.Forbid();
            }

            var (series, rides) = await LoadSeriesFromAsync(db, id, request.Teilnehmer);
            if (series is null || rides is null)
            {
                return Results.NotFound("Fahrt wurde nicht gefunden.");
            }

            var anchor = rides.Single(ride => ride.Id == id);
            var access = ValidateRideAccess(httpContext.User, anchor, request.Fahrt.InitiativeId);
            if (access is not null)
            {
                return access;
            }

            if (request.Fahrt.Datum.Date != anchor.Datum.Date)
            {
                return Results.BadRequest("Das Datum lässt sich nur für einen einzelnen Termin ändern. Für einen anderen Tag die Serie ab diesem Termin löschen und neu anlegen.");
            }

            if (IsRentalRide(request.Fahrt.Fahrttyp) != IsRentalRide(anchor.Fahrttyp))
            {
                return Results.BadRequest("Eine Vermietung lässt sich nicht als Serie anlegen.");
            }

            var form = request.Fahrt with { InitiativeId = request.Fahrt.InitiativeId ?? anchor.InitiativeId };
            var change = new SeriesChange(anchor, form, request.Teilnehmer);
            // The ride of the form first, so that a new regular passenger is created there and only once.
            var targets = rides.Where(ride => ride.Id == anchor.Id
                    || (IsStillPlanned(ride) && (request.EinzelnGeaenderteEinbeziehen || !ride.SerieEinzelnGeaendert)))
                .OrderBy(ride => ride.Id != anchor.Id).ThenBy(ride => ride.Datum).ThenBy(ride => ride.Startzeit).ToList();

            var defaultDuration = (await settings.GetAsync()).DefaultRideDurationMinutes;
            var overlaps = new List<RideOverlapDto>();
            var planned = new List<(Fahrten Ride, FahrtMetaDto Fahrt, List<CreateFahrtTeilnehmerDto> Teilnehmer)>();
            foreach (var target in targets)
            {
                var (meta, passengers) = target == anchor ? (form, request.Teilnehmer) : change.For(target);
                var found = new List<RideOverlapDto>();
                var refusal = await ValidateRideWriteAsync(db, httpContext.User, meta, passengers, timeValidation, conflictService, defaultDuration, found, target);
                if (refusal is not null)
                {
                    return target == anchor ? refusal : OnDate(target.Datum, refusal);
                }

                overlaps.AddRange(found.Select(overlap => overlap with { Termin = target.Datum.Date }));
                planned.Add((target, meta, passengers));
            }

            var overlapRefusal = OverlapRefusal(overlaps, confirmOverlaps == true, IsRentalRide(anchor.Fahrttyp));
            if (overlapRefusal is not null)
            {
                return overlapRefusal;
            }

            var userId = AuthUtils.GetUserId(httpContext.User);
            var saved = await SaveSeriesAsync(db, httpContext, series, async () =>
            {
                var regulars = new RegularsOfSeries();
                foreach (var (ride, meta, passengers) in planned)
                {
                    ApplyRideMetadata(ride, meta);
                    await ApplyPassengersAsync(db, ride, regulars.Use(passengers));
                    ApplyStatus(ride);
                    await db.SaveChangesAsync();
                    regulars.Remember(passengers, ride);
                }

                return [.. planned.Select(item => item.Ride).OrderBy(ride => ride.Datum).ThenBy(ride => ride.Startzeit)];
            }, changed => audit.WriteAsync("Updated", "RideSeries", "Success", userId, series.Id.ToString(), series.InitiativeId, new
            {
                fromRideId = anchor.Id,
                from = anchor.Datum.ToString("yyyy-MM-dd"),
                rides = changed.Count,
                unchanged = rides.Count - changed.Count
            }), rides.Count - planned.Count);

            return saved is null ? Results.Problem(NotSaved) : Results.Ok(saved);
        })
        .RequireAuthorization();

        app.MapDelete("/api/v1/rides/{id:int}/series", async (
            int id,
            bool? all,
            AppDbContext db,
            HttpContext httpContext,
            AuditService audit
        ) =>
        {
            if (!AuthUtils.CanManageRides(httpContext.User))
            {
                return Results.Forbid();
            }

            var (series, rides) = await LoadSeriesFromAsync(db, id, [], all == true);
            if (series is null || rides is null)
            {
                return Results.NotFound("Fahrt wurde nicht gefunden.");
            }

            var access = ValidateRideAccess(httpContext.User, rides.Single(ride => ride.Id == id));
            if (access is not null)
            {
                return access;
            }

            // What has happened stays: completed rides and those with a passenger checked off.
            var removed = rides.Where(IsStillPlanned).ToList();
            db.Fahrten.RemoveRange(removed);
            await db.SaveChangesAsync();
            await RemoveSeriesWithoutRidesAsync(db, series.Id);

            await audit.WriteAsync("Deleted", "RideSeries", "Success", AuthUtils.GetUserId(httpContext.User), series.Id.ToString(), series.InitiativeId, new
            {
                fromRideId = all == true ? (int?)null : id,
                rides = removed.Count,
                kept = rides.Count - removed.Count
            });
            await db.Database.CommitTransactionAsync();

            return Results.Ok(new FahrtSerieGeloeschtDto(removed.Count, rides.Count - removed.Count));
        })
        .RequireAuthorization();
    }

    // The series of a ride and its rides from that ride's date on, or all of them, each locked like a single ride
    // that is changed. Nothing if the ride is not part of a series or belongs to another initiative.
    private static async Task<(FahrtSerie? Series, List<Fahrten>? Rides)> LoadSeriesFromAsync(
        AppDbContext db, int rideId, IEnumerable<CreateFahrtTeilnehmerDto> requests, bool all = false)
    {
        await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);

        var anchor = await db.Fahrten.AsNoTracking()
            .Where(ride => ride.Id == rideId && ride.SerieId != null)
            .Select(ride => new { ride.SerieId, ride.Datum })
            .FirstOrDefaultAsync();
        if (anchor is null)
        {
            return (null, null);
        }

        // Always in the order of the ids, as two changes of the same series would wait for each other otherwise.
        var ids = await db.Fahrten
            .Where(ride => ride.SerieId == anchor.SerieId && (all || ride.Datum >= anchor.Datum || ride.Id == rideId))
            .OrderBy(ride => ride.Id)
            .Select(ride => ride.Id)
            .ToListAsync();
        foreach (var id in ids)
        {
            await RideOccupancyService.LockRideAsync(db, id);
        }

        await LockRegularPassengersAsync(db, requests, await db.FahrtTeilnehmer.AcrossInitiatives()
            .Where(passenger => ids.Contains(passenger.FahrtId)).Select(passenger => passenger.FahrgastId).ToListAsync());

        var rides = await db.Fahrten
            .Include(ride => ride.Teilnehmer)
                .ThenInclude(passenger => passenger.Fahrgast)
            .Include(ride => ride.Teilnehmer)
                .ThenInclude(passenger => passenger.Teilstrecken)
                    .ThenInclude(segment => segment.Fahrgast)
            .Where(ride => ids.Contains(ride.Id))
            .ToListAsync();
        var series = await db.FahrtSerien.FirstOrDefaultAsync(item => item.Id == anchor.SerieId);

        // The ride may have been deleted while this request was waiting.
        return series is null || rides.All(ride => ride.Id != rideId) ? (null, null) : (series, rides);
    }

    // Not completed and nobody checked off yet: what a change of the series may still change.
    private static bool IsStillPlanned(Fahrten ride)
        => !string.Equals(ride.Status, "Abgeschlossen", StringComparison.OrdinalIgnoreCase)
           && !string.Equals(ride.Status, "Completed", StringComparison.OrdinalIgnoreCase)
           && !IsCancelledRideStatus(ride.Status)
           && ride.Teilnehmer.All(passenger => !passenger.IstAbgehakt);

    // Everything or nothing, including the entry in the log. Returns nothing if nothing was saved.
    private static async Task<FahrtSerieDto?> SaveSeriesAsync(
        AppDbContext db,
        HttpContext httpContext,
        FahrtSerie series,
        Func<Task<List<Fahrten>>> change,
        Func<List<Fahrten>, Task> writeLog,
        int unchanged = 0)
    {
        await using var transaction = db.Database.CurrentTransaction ?? await db.Database.BeginTransactionAsync();
        try
        {
            var rides = await change();
            await writeLog(rides);

            // The answer shows the free seats of every ride.
            var vehicleIds = rides.Select(ride => ride.FahrzeugId).OfType<int>().Distinct().ToList();
            await db.Fahrzeuge.Where(vehicle => vehicleIds.Contains(vehicle.Id)).LoadAsync();
            var settings = await httpContext.RequestServices.GetRequiredService<SystemSettingsService>().GetAsync();
            var saved = new FahrtSerieDto(series.Id, series.InitiativeId, RideSeries.ToDto(series),
                await ToDtosAsync(db, rides, settings.DefaultRideDurationMinutes), unchanged);

            // Last, because an error after it would report rides as lost that are stored.
            await transaction.CommitAsync();
            return saved;
        }
        catch (Exception exception)
        {
            // Without the commit the transaction takes everything back.
            httpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger(nameof(FahrtenEndpoints))
                .LogError(exception, "Serie {SeriesId} konnte nicht gespeichert werden.", series.Id);
            return null;
        }
    }

    // A series without rides has nothing left to describe.
    private static async Task RemoveSeriesWithoutRidesAsync(AppDbContext db, int? seriesId)
    {
        if (seriesId is int id)
        {
            await db.FahrtSerien.Where(series => series.Id == id && !series.Fahrten.Any()).ExecuteDeleteAsync();
        }
    }

    // The refusal of a later date of a series names that date. The first date is the one in the form.
    private static IResult OnDate(DateTime date, IResult refusal)
        => refusal is IValueHttpResult { Value: string message } and IStatusCodeHttpResult { StatusCode: int status }
            ? Results.Json($"Termin am {date:dd.MM.yyyy}: {message}", statusCode: status)
            : refusal;

    // Somebody who is saved as a regular passenger with the first ride is the same regular passenger in the others,
    // instead of a new one for every date.
    private sealed class RegularsOfSeries
    {
        private Dictionary<string, int>? created;

        public List<CreateFahrtTeilnehmerDto> Use(List<CreateFahrtTeilnehmerDto> passengers)
            => created is null ? passengers : [.. passengers.Select(passenger =>
                IsNewRegular(passenger) && created.TryGetValue(NameOf(passenger), out var id)
                    ? passenger with { FahrgastId = id, AlsStammgastSpeichern = false }
                    : passenger)];

        public void Remember(List<CreateFahrtTeilnehmerDto> passengers, Fahrten ride)
        {
            if (created is not null)
                return;

            created = [];
            foreach (var passenger in passengers.Where(IsNewRegular))
            {
                // A new passenger is added after those who were there before.
                var regular = ride.Teilnehmer.LastOrDefault(stored => stored.FahrgastId.HasValue
                    && (passenger.Id.HasValue ? stored.Id == passenger.Id
                        : IsSameText(stored.Vorname, passenger.Vorname) && IsSameText(stored.Nachname, passenger.Nachname)));
                if (regular?.FahrgastId is int id)
                    created[NameOf(passenger)] = id;
            }
        }

        private static bool IsNewRegular(CreateFahrtTeilnehmerDto passenger)
            => !passenger.FahrgastId.HasValue && passenger.AlsStammgastSpeichern;

        private static string NameOf(CreateFahrtTeilnehmerDto passenger)
            => $"{passenger.Vorname.Trim().ToLowerInvariant()}|{passenger.Nachname.Trim().ToLowerInvariant()}";
    }

    /// <summary>
    /// What the form of one ride of a series changes there, applied to another ride of the series. Only what the
    /// form changes is taken over, so the other ride keeps what was changed in it alone, such as another driver.
    /// Clock times stay clock times on the other day.
    /// </summary>
    private sealed class SeriesChange(Fahrten anchor, FahrtMetaDto form, List<CreateFahrtTeilnehmerDto> passengers)
    {
        private readonly FahrtMetaDto before = MetaOf(anchor);
        private readonly Dictionary<int, FahrtTeilnehmer> stored = anchor.Teilnehmer.ToDictionary(passenger => passenger.Id);

        public (FahrtMetaDto Fahrt, List<CreateFahrtTeilnehmerDto> Teilnehmer) For(Fahrten ride)
        {
            var days = (ride.Datum.Date - anchor.Datum.Date).Days;
            var (after, moved) = RideSeries.Shift(form, passengers, days);
            var meta = MetaOf(ride) with { InitiativeId = ride.InitiativeId };

            if (form.Titel != before.Titel) meta = meta with { Titel = after.Titel };
            if (form.Zielort != before.Zielort) meta = meta with { Zielort = after.Zielort };
            if (form.Fahrttyp != before.Fahrttyp) meta = meta with { Fahrttyp = after.Fahrttyp };
            if (form.Bemerkung != before.Bemerkung) meta = meta with { Bemerkung = after.Bemerkung };
            if (form.FahrerId != before.FahrerId) meta = meta with { FahrerId = after.FahrerId };
            if (form.FahrzeugId != before.FahrzeugId) meta = meta with { FahrzeugId = after.FahrzeugId };
            if (!string.Equals(RideConflictService.NormalizeTour(form.Tour), RideConflictService.NormalizeTour(before.Tour), StringComparison.Ordinal))
                meta = meta with { Tour = after.Tour };
            if (IsDraft(form.Status) != IsDraft(before.Status)) meta = meta with { Status = after.Status };
            if (ClockOf(form.Startzeit, form.Datum) != ClockOf(before.Startzeit, before.Datum))
                meta = meta with { Startzeit = after.Startzeit };
            if (ClockOf(form.Endzeit, form.Datum) != ClockOf(before.Endzeit, before.Datum))
                meta = meta with { Endzeit = after.Endzeit, DatumBis = after.DatumBis };

            return (meta, PassengersFor(ride, moved));
        }

        private List<CreateFahrtTeilnehmerDto> PassengersFor(Fahrten ride, List<CreateFahrtTeilnehmerDto> moved)
        {
            var result = ride.Teilnehmer.Select(RequestOf).ToList();
            int IndexOf(string key) => result.FindIndex(passenger => KeyOf(passenger) == key);

            // Removed in the form, so removed in the other ride too.
            foreach (var removed in stored.Values.Where(passenger => passengers.All(request => request.Id != passenger.Id)))
            {
                var index = IndexOf(KeyOf(RequestOf(removed)));
                if (index >= 0)
                    result.RemoveAt(index);
            }

            for (var position = 0; position < passengers.Count; position++)
            {
                var request = passengers[position];
                var earlier = request.Id is int id ? stored.GetValueOrDefault(id) : null;
                if (earlier is not null && IsSame(RequestOf(earlier), request))
                    continue;

                // Changed or new: who it was before, or who it is now.
                var index = IndexOf(KeyOf(earlier is null ? request : RequestOf(earlier)));
                var taken = moved[position] with { Id = index >= 0 ? result[index].Id : null };
                if (index >= 0)
                    result[index] = taken;
                else
                    result.Add(taken);
            }

            return result;
        }

        // A regular passenger by the master data, anybody else by name.
        private static string KeyOf(CreateFahrtTeilnehmerDto passenger)
            => passenger.FahrgastId is int id ? $"#{id}" : $"{Text(passenger.Vorname).ToLowerInvariant()}|{Text(passenger.Nachname).ToLowerInvariant()}";

        private static bool IsSame(CreateFahrtTeilnehmerDto storedPassenger, CreateFahrtTeilnehmerDto request)
            => !request.AlsStammgastSpeichern
               && JsonSerializer.Serialize(Comparable(storedPassenger)) == JsonSerializer.Serialize(Comparable(request));

        private static object Comparable(CreateFahrtTeilnehmerDto passenger) => new
        {
            passenger.FahrgastId,
            Vorname = Text(passenger.Vorname),
            Nachname = Text(passenger.Nachname),
            Telefonnummer = Text(passenger.Telefonnummer),
            Abholadresse = Text(passenger.Abholadresse),
            Zieladresse = Text(passenger.Zieladresse),
            passenger.Startzeit,
            passenger.Terminzeit,
            passenger.Endzeit,
            passenger.HatBegleitperson,
            Hilfsmittel = Text(passenger.Hilfsmittel),
            Rueckfahrt = passenger.Rueckfahrt is { } back
                ? new { Abholadresse = Text(back.Abholadresse), Zieladresse = Text(back.Zieladresse), back.Startzeit, back.Endzeit }
                : null
        };

        private static string Text(string? value) => (value ?? string.Empty).Trim();

        // The time after midnight of the ride's date, or nothing. See MetaOf for a draft without departure.
        private static TimeSpan? ClockOf(DateTime? time, DateTime date)
            => time is { } value && value != default ? value - date.Date : null;
    }

    private static FahrtMetaDto MetaOf(Fahrten ride) => new(
        ride.Titel, ride.Datum, ride.DatumBis, ride.Zielort, ride.Fahrttyp,
        // A draft without departure is kept at midnight of its day, see ApplyRideMetadata.
        IsDraft(ride.Status) && ride.Startzeit == ride.Datum.Date ? default : ride.Startzeit,
        ride.Endzeit, ride.Bemerkung, IsDraft(ride.Status) ? "Gespeichert" : ride.Status,
        ride.FahrerId, ride.FahrzeugId, ride.InitiativeId, ride.Tour);

    // A passenger as the form would send it unchanged.
    private static CreateFahrtTeilnehmerDto RequestOf(FahrtTeilnehmer passenger)
    {
        var segment = FirstSegment(passenger);
        var wayBack = WayBack(passenger);
        return new CreateFahrtTeilnehmerDto(
            passenger.FahrgastId, passenger.Vorname, passenger.Nachname, passenger.Adresse, passenger.Telefonnummer, false,
            segment?.Abholadresse ?? string.Empty, segment?.Zieladresse ?? string.Empty, segment?.Startzeit, segment?.Endzeit,
            segment?.Reihenfolge, segment?.Status, passenger.HatBegleitperson, passenger.Hilfsmittel, segment?.Terminzeit,
            wayBack is null ? null : new CreateRueckfahrtDto(wayBack.Abholadresse, wayBack.Zieladresse, wayBack.Startzeit, wayBack.Endzeit),
            passenger.Id);
    }

    // Whether a change of one ride makes it differ from its series. Check marks do not.
    private static string SeriesFingerprint(Fahrten ride) => JsonSerializer.Serialize(new
    {
        Fahrt = MetaOf(ride) with { Status = IsDraft(ride.Status) ? "Entwurf" : "Geplant", InitiativeId = null },
        Teilnehmer = ride.Teilnehmer.OrderBy(passenger => passenger.Id).Select(RequestOf)
            .Select(passenger => passenger with { Reihenfolge = null, Status = null, Adresse = null })
    });

    private static void MarkChangedOnItsOwn(Fahrten ride, string? before)
    {
        if (before is not null && before != SeriesFingerprint(ride))
        {
            ride.SerieEinzelnGeaendert = true;
        }
    }
}
