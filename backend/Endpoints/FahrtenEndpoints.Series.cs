using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;
using System.Data;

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

            if (RefuseIncomplete(request.Fahrt, request.Teilnehmer) is { } incomplete)
            {
                return incomplete;
            }

            if (request.Regel is null)
            {
                return Results.BadRequest(InputRules.Incomplete);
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

            if (request.Teilnehmer.Count > MaxPassengers)
            {
                return Results.BadRequest(TooManyPassengers);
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

            var overlapRefusal = OverlapRefusal(overlaps, confirmOverlaps == true);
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

            var rides = new List<Fahrten>();
            var saved = await SaveSeriesAsync(db, httpContext, series, async () =>
            {
                db.FahrtSerien.Add(series);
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
                    // The first ride creates the new regular passengers, the others take them. Saved after the
                    // first ride and then once for all, as a long series would take seconds otherwise.
                    var applied = await ApplyPassengersAsync(db, ride, regulars.Use(passengers, AtTheirPlace(passengers)));
                    ApplyStatus(ride);
                    if (rides.Count == 0)
                    {
                        await SaveWithNewRegularsAsync(db, audit, userId);
                        regulars.Remember(passengers, applied);
                    }

                    rides.Add(ride);
                }

                await db.SaveChangesAsync();
                return rides;
            }, _ => audit.WriteAsync("Created", "RideSeries", "Success", userId, series.Id.ToString(), series.InitiativeId, new
            {
                rule = series.Regel.ToString(),
                rides = rides.Count,
                first = rides[0].Datum.ToString("yyyy-MM-dd"),
                last = rides[^1].Datum.ToString("yyyy-MM-dd")
            }));
            if (saved is null)
            {
                return Results.Problem(NotSaved);
            }

            await TellAboutAsync(httpContext, [.. rides.Select(ride => new StoredChange(ride.Id, null, StateOf(ride)))]);
            return Results.Ok(saved);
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
            string? version,
            bool? confirmOverlaps
        ) =>
        {
            if (!AuthUtils.CanManageRides(httpContext.User))
            {
                return Results.Forbid();
            }

            if (RefuseIncomplete(request.Fahrt, request.Teilnehmer) is { } incomplete)
            {
                return incomplete;
            }

            if (await RefuseTooManyPassengersAsync(db, id, request.Teilnehmer.Count) is { } tooMany)
            {
                return tooMany;
            }

            var (series, rides) = await LoadSeriesFromAsync(db, id, request.Teilnehmer);
            if (series is null || rides is null)
            {
                return Results.NotFound("Fahrt wurde nicht gefunden.");
            }

            var anchor = rides.Single(ride => ride.Id == id);
            var access = ValidateRideAccess(httpContext.User, anchor, request.Fahrt.InitiativeId)
                ?? RefuseOutdated(httpContext, anchor, version)
                ?? (CheckMarksOf(anchor).Count > 0 ? RefuseUnseenCheckMarks(anchor, version) : null);
            if (access is not null)
            {
                return access;
            }

            // The ride of the form first, so that a new regular passenger is created there and only once.
            var targets = rides.Where(ride => ride.Id == anchor.Id
                    || (IsStillPlanned(ride) && (request.EinzelnGeaenderteEinbeziehen || !ride.SerieEinzelnGeaendert)))
                .OrderBy(ride => ride.Id != anchor.Id).ThenBy(ride => ride.Datum).ThenBy(ride => ride.Startzeit).ToList();
            var outdated = RefuseOutdatedDates(targets, version);
            if (outdated is not null)
            {
                return outdated;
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
            var change = new SeriesChange(anchor, form, request.Teilnehmer, request.EinzelnGeaenderteEinbeziehen);

            // The dates can have different vehicles. In the order of their ids, so that two series do not wait for each other.
            foreach (var vehicleId in targets.Select(ride => ride.FahrzeugId).Append(form.FahrzeugId).OfType<int>().Distinct().Order())
            {
                await RideOccupancyService.LockVehicleAsync(db, vehicleId);
            }

            // The drivers likewise, see RideOccupancyService.LockDriverAsync.
            foreach (var driverId in targets.Select(ride => ride.FahrerId).Append(form.FahrerId).OfType<int>().Distinct().Order())
            {
                await RideOccupancyService.LockDriverAsync(db, driverId);
            }

            var defaultDuration = (await settings.GetAsync()).DefaultRideDurationMinutes;
            var overlaps = new List<RideOverlapDto>();
            var planned = new List<(Fahrten Ride, FahrtMetaDto Fahrt, List<CreateFahrtTeilnehmerDto> Teilnehmer, List<int?> Places)>();
            foreach (var target in targets)
            {
                var (meta, passengers, places) = target == anchor
                    ? (form, request.Teilnehmer, AtTheirPlace(request.Teilnehmer))
                    : change.For(target);
                var found = new List<RideOverlapDto>();
                var refusal = await ValidateRideWriteAsync(db, httpContext.User, meta, passengers, timeValidation, conflictService, defaultDuration, found, target);
                if (refusal is not null)
                {
                    return target == anchor ? refusal : OnDate(target.Datum, refusal);
                }

                overlaps.AddRange(found.Select(overlap => overlap with { Termin = target.Datum.Date }));
                planned.Add((target, meta, passengers, places));
            }

            var overlapRefusal = OverlapRefusal(overlaps, confirmOverlaps == true);
            if (overlapRefusal is not null)
            {
                return overlapRefusal;
            }

            var userId = AuthUtils.GetUserId(httpContext.User);
            var keptDriver = planned.Count(item => change.KeepsItsDriver(item.Ride));
            var before = targets.Select(ride => (Ride: ride, Before: StateOf(ride))).ToList();
            var saved = await SaveSeriesAsync(db, httpContext, series, async () =>
            {
                var regulars = new RegularsOfSeries();
                foreach (var (ride, meta, passengers, places) in planned)
                {
                    ApplyRideMetadata(ride, meta);
                    var applied = await ApplyPassengersAsync(db, ride, regulars.Use(passengers, places));
                    ApplyStatus(ride);
                    if (ride == anchor)
                    {
                        await SaveWithNewRegularsAsync(db, audit, userId, series.Id);
                        regulars.Remember(passengers, applied);
                    }
                }

                await db.SaveChangesAsync();
                await RecordChangesAsync(db, audit, "Updated", userId, before, ride => new { seriesId = series.Id, participantCount = ride.Teilnehmer.Count });
                return [.. planned.Select(item => item.Ride).OrderBy(ride => ride.Datum).ThenBy(ride => ride.Startzeit)];
            }, changed => audit.WriteAsync("Updated", "RideSeries", "Success", userId, series.Id.ToString(), series.InitiativeId, new
            {
                fromRideId = anchor.Id,
                from = anchor.Datum.ToString("yyyy-MM-dd"),
                rides = changed.Count,
                unchanged = rides.Count - changed.Count,
                keptDriver
            }), rides.Count - planned.Count, keptDriver);
            if (saved is null)
            {
                return Results.Problem(NotSaved);
            }

            await TellAboutAsync(httpContext, [.. before.Select(item => new StoredChange(item.Ride.Id, item.Before, StateOf(item.Ride)))]);
            return Results.Ok(saved);
        })
        .RequireAuthorization();

        app.MapDelete("/api/v1/rides/{id:int}/series", async (
            int id,
            bool? all,
            AppDbContext db,
            HttpContext httpContext,
            AuditService audit,
            string? version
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

            var anchor = rides.Single(ride => ride.Id == id);
            var access = ValidateRideAccess(httpContext.User, anchor) ?? RefuseOutdated(httpContext, anchor, version);
            if (access is not null)
            {
                return access;
            }

            // What has happened stays: completed rides and those with a passenger checked off. The whole series
            // keeps its past dates too, also those nobody checked off.
            var now = TimeZoneInfo.ConvertTime(DateTime.UtcNow, RideTimes.Berlin);
            var removed = rides.Where(ride => IsStillPlanned(ride) && (all != true || ride.Startzeit >= now)).ToList();
            var outdated = RefuseOutdatedDates(removed, version);
            if (outdated is not null)
            {
                return outdated;
            }

            var cancelled = removed.Select(ride => new StoredChange(ride.Id, StateOf(ride), null)).ToList();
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

            await TellAboutAsync(httpContext, cancelled);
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
        => !IsCompleted(ride.Status)
           && !IsCancelledRideStatus(ride.Status)
           && ride.Teilnehmer.All(passenger => !passenger.IstAbgehakt);

    // Everything or nothing, including the entry in the log. Returns nothing if nothing was saved.
    private static async Task<FahrtSerieDto?> SaveSeriesAsync(
        AppDbContext db,
        HttpContext httpContext,
        FahrtSerie series,
        Func<Task<List<Fahrten>>> change,
        Func<List<Fahrten>, Task> writeLog,
        int unchanged = 0,
        int keptDriver = 0)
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
                await ToDtosAsync(db, rides, settings.DefaultRideDurationMinutes), unchanged, keptDriver);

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

    // A series without rides has nothing left to describe. First the question, then the delete without a subquery:
    // the delete with one locked the rides of the series and could deadlock with another change of them.
    private static async Task RemoveSeriesWithoutRidesAsync(AppDbContext db, int? seriesId)
    {
        if (seriesId is int id && !await db.Fahrten.AnyAsync(ride => ride.SerieId == id))
        {
            await db.FahrtSerien.Where(series => series.Id == id).ExecuteDeleteAsync();
        }
    }

    // The refusal of a later date of a series names that date. The first date is the one in the form.
    private static IResult OnDate(DateTime date, IResult refusal)
        => refusal is IValueHttpResult { Value: string message } and IStatusCodeHttpResult { StatusCode: int status }
            ? Results.Json($"Termin am {date:dd.MM.yyyy}: {message}", statusCode: status)
            : refusal;

    // Every passenger of a list at the place of the form it comes from, as in the first ride of a new series.
    private static List<int?> AtTheirPlace(List<CreateFahrtTeilnehmerDto> passengers)
        => [.. passengers.Select((_, place) => (int?)place)];

    // Somebody who is saved as a regular passenger with the first ride is the same regular passenger in the others,
    // instead of a new one for every date. Known by the place in the form, as two of them may have the same name.
    private sealed class RegularsOfSeries
    {
        private Dictionary<int, int>? created;

        public List<CreateFahrtTeilnehmerDto> Use(List<CreateFahrtTeilnehmerDto> passengers, List<int?> places)
            => created is null ? passengers : [.. passengers.Select((passenger, index) =>
                IsNewRegular(passenger) && places[index] is int place && created.TryGetValue(place, out var id)
                    ? passenger with { FahrgastId = id, AlsStammgastSpeichern = false }
                    : passenger)];

        // The form and the passengers it gave the first ride, in the same order.
        public void Remember(List<CreateFahrtTeilnehmerDto> form, List<FahrtTeilnehmer> applied)
        {
            created = [];
            for (var place = 0; place < form.Count; place++)
            {
                if (IsNewRegular(form[place]) && applied[place].FahrgastId is int id)
                    created[place] = id;
            }
        }

        private static bool IsNewRegular(CreateFahrtTeilnehmerDto passenger)
            => !passenger.FahrgastId.HasValue && passenger.AlsStammgastSpeichern;
    }
}
