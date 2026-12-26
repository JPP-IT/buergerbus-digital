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
                        await SaveWithNewRegularsAsync(db, audit, userId);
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

    /// <summary>
    /// What the form of one ride of a series changes there, applied to another ride of the series. Only what the
    /// form changes is taken over, field by field, so the other ride keeps what was changed in it alone, such as an
    /// earlier pickup or a passenger who was removed there. Clock times stay clock times on the other day.
    /// </summary>
    private sealed class SeriesChange(Fahrten anchor, FahrtMetaDto form, List<CreateFahrtTeilnehmerDto> passengers, bool includeChanged)
    {
        private readonly FahrtMetaDto before = MetaOf(anchor);
        private readonly List<CreateFahrtTeilnehmerDto> stored = [.. anchor.Teilnehmer.OrderBy(passenger => passenger.Id).Select(RequestOf)];

        // The places of the form in their new order, if the form changes the order. Numbers alone do not: after somebody
        // was removed or added at the end, everybody is where they were.
        private readonly List<int>? order = OrderOf(anchor, passengers);

        // The form puts the passengers in order, even if it is the one they are in. Then the order of the other rides is set
        // from now on, too, each as it is at the moment. Otherwise each ride looks for itself whether its order still counts,
        // see SortByPickupAgain.
        private readonly bool setsPlaces = passengers.Any(passenger => passenger.Reihenfolge.HasValue);

        private static List<int>? OrderOf(Fahrten anchor, List<CreateFahrtTeilnehmerDto> passengers)
        {
            var before = anchor.Teilnehmer.ToDictionary(passenger => passenger.Id, passenger => FirstSegment(passenger)?.Reihenfolge);
            int? PlaceBefore(CreateFahrtTeilnehmerDto passenger) => passenger.Id is int id ? before.GetValueOrDefault(id) : null;
            List<int> Sorted(Func<CreateFahrtTeilnehmerDto, int?> placeOf)
                => [.. Enumerable.Range(0, passengers.Count).OrderBy(place => OrderKey(passengers[place] with { Reihenfolge = placeOf(passengers[place]) }))];

            var after = Sorted(passenger => passenger.Reihenfolge ?? PlaceBefore(passenger));
            return after.SequenceEqual(Sorted(PlaceBefore)) ? null : after;
        }

        // A date with a driver of its own, for example one who entered themselves, keeps that driver, unless the
        // dates changed on their own are included. A date without a driver has none to keep.
        public bool KeepsItsDriver(Fahrten ride)
            => ride != anchor && form.FahrerId != before.FahrerId && !includeChanged
               && ride.FahrerId is not null && ride.FahrerId != before.FahrerId && ride.FahrerId != form.FahrerId;

        public (FahrtMetaDto Fahrt, List<CreateFahrtTeilnehmerDto> Teilnehmer, List<int?> Places) For(Fahrten ride)
        {
            var days = (ride.Datum.Date - anchor.Datum.Date).Days;
            var (after, moved) = RideSeries.Shift(form, passengers, days);
            var meta = MetaOf(ride) with { InitiativeId = ride.InitiativeId };

            if (form.Titel != before.Titel) meta = meta with { Titel = after.Titel };
            if (form.Zielort != before.Zielort) meta = meta with { Zielort = after.Zielort };
            if (form.Fahrttyp != before.Fahrttyp) meta = meta with { Fahrttyp = after.Fahrttyp };
            if (form.Bemerkung != before.Bemerkung) meta = meta with { Bemerkung = after.Bemerkung };
            if (form.FahrerId != before.FahrerId && !KeepsItsDriver(ride)) meta = meta with { FahrerId = after.FahrerId };
            if (form.FahrzeugId != before.FahrzeugId) meta = meta with { FahrzeugId = after.FahrzeugId };
            if (!string.Equals(RideConflictService.NormalizeTour(form.Tour), RideConflictService.NormalizeTour(before.Tour), StringComparison.Ordinal))
                meta = meta with { Tour = after.Tour };
            if (IsDraft(form.Status) != IsDraft(before.Status)) meta = meta with { Status = after.Status };
            if (ClockOf(form.Startzeit, form.Datum) != ClockOf(before.Startzeit, before.Datum))
                meta = meta with { Startzeit = after.Startzeit };
            if (ClockOf(form.Endzeit, form.Datum) != ClockOf(before.Endzeit, before.Datum))
                meta = meta with { Endzeit = after.Endzeit, DatumBis = after.DatumBis };

            // Somebody new in a theme ride goes where this ride goes, which may differ from the ride of the form.
            var (result, places) = PassengersFor(ride, moved, IsThemeRide(meta.Fahrttyp) ? meta.Zielort : null);
            // In a theme ride the destination belongs to the ride: a new one is the destination of everybody.
            if (IsThemeRide(meta.Fahrttyp) && form.Zielort != before.Zielort)
                result = [.. result.Select(passenger => passenger with { Zieladresse = after.Zielort })];

            return (meta, result, places);
        }

        private (List<CreateFahrtTeilnehmerDto> Passengers, List<int?> Places) PassengersFor(
            Fahrten ride, List<CreateFahrtTeilnehmerDto> moved, string? destinationOfNewPassengers)
        {
            // A way back from the destination of the form starts where this ride goes.
            if (destinationOfNewPassengers is not null)
            {
                moved = [.. moved.Select(passenger => passenger.Rueckfahrt is { } back && Text(back.Abholadresse) == Text(form.Zielort)
                    ? passenger with { Rueckfahrt = back with { Abholadresse = destinationOfNewPassengers } }
                    : passenger)];
            }

            var present = ride.Teilnehmer.OrderBy(passenger => passenger.Id).Select(RequestOf).ToList();
            var places = present.Select(_ => (int?)null).ToList();
            var placesInForm = present.Select(_ => (int?)null).ToList();
            var gone = new bool[present.Count];

            // Who of the form is who in the other ride, each one only once: as they were in the ride of the form,
            // and somebody new as entered now, so that nobody is there twice. Then those the form removes.
            var wanted = passengers.Select(request => request.Id is int id ? stored.Find(passenger => passenger.Id == id) ?? request : request).ToList();
            var removed = stored.Where(passenger => passengers.All(request => request.Id != passenger.Id)).ToList();
            var found = Match([.. wanted, .. removed], present, ride.Datum);

            foreach (var index in found.Skip(wanted.Count).OfType<int>())
                gone[index] = true;

            var added = new List<(CreateFahrtTeilnehmerDto Passenger, int Place)>();
            for (var place = 0; place < passengers.Count; place++)
            {
                var earlier = passengers[place].Id is int id ? stored.Find(passenger => passenger.Id == id) : null;
                if (found[place] is int index)
                {
                    placesInForm[index] = place;
                    // In both rides: what the form changes for this passenger. Somebody new in the form who is
                    // already there stays as that ride has them.
                    if (earlier is not null)
                    {
                        present[index] = Merge(present[index], earlier, passengers[place], moved[place]);
                        places[index] = place;
                    }
                }
                else if (earlier is null)
                {
                    // New in the form, so new in the other ride too. Somebody who was there before and is missing
                    // in the other ride has been removed there or was never there: nothing to do.
                    var passenger = moved[place] with { Id = null, Reihenfolge = null };
                    if (destinationOfNewPassengers is not null) passenger = passenger with { Zieladresse = destinationOfNewPassengers };
                    added.Add((passenger, place));
                }
            }

            var result = present.Where((_, index) => !gone[index]).Concat(added.Select(item => item.Passenger)).ToList();
            List<int?> OfResult(List<int?> all) => [.. all.Where((_, index) => !gone[index]), .. added.Select(item => (int?)item.Place)];
            return (setsPlaces ? InOrder(result, OfResult(placesInForm)) : [.. result.Select(passenger => passenger with { Reihenfolge = null })], OfResult(places));
        }

        // Those of the form in its new order, then those only this ride has, in the order they are in there. If the form
        // keeps its order, everybody stays where they are.
        private List<CreateFahrtTeilnehmerDto> InOrder(List<CreateFahrtTeilnehmerDto> result, List<int?> resultPlaces)
        {
            var sorted = Enumerable.Range(0, result.Count)
                .OrderBy(index => order is not null && resultPlaces[index] is int place ? order.IndexOf(place) : int.MaxValue)
                .ThenBy(index => OrderKey(result[index]))
                .ToList();
            return [.. result.Select((passenger, index) => passenger with { Reihenfolge = sorted.IndexOf(index) + 1 })];
        }

        /// <summary>
        /// For each wanted passenger of the form the index of the same one among those present in another ride, or
        /// nothing. Of two who are alike the first entered is the first in the other ride, too, wherever they are in the
        /// form. The same regular passenger first, then the same name, where one of them may be a regular
        /// passenger and the other not; of two with the same name the one with the same pickup place and time, and
        /// of two without a name the one with the same phone number and aid, too.
        /// </summary>
        private List<int?> Match(List<CreateFahrtTeilnehmerDto> wanted, List<CreateFahrtTeilnehmerDto> present, DateTime presentDate)
        {
            bool IsSamePickupTime(CreateFahrtTeilnehmerDto who, CreateFahrtTeilnehmerDto other)
                => ClockOf(who.Startzeit, anchor.Datum) == ClockOf(other.Startzeit, presentDate);
            Func<CreateFahrtTeilnehmerDto, CreateFahrtTeilnehmerDto, bool>[] rules =
            [
                (who, other) => who.FahrgastId.HasValue && who.FahrgastId == other.FahrgastId,
                (who, other) => HasNoName(who) && HasNoName(other) && IsSamePickupPlace(who, other) && IsSamePickupTime(who, other)
                    && Text(who.Telefonnummer) == Text(other.Telefonnummer) && Text(who.Hilfsmittel) == Text(other.Hilfsmittel),
                (who, other) => IsSameName(who, other) && IsSamePickupPlace(who, other) && IsSamePickupTime(who, other),
                (who, other) => IsSameName(who, other) && (IsSamePickupPlace(who, other) || IsSamePickupTime(who, other)),
                IsSameName
            ];

            var found = wanted.Select(_ => (int?)null).ToList();
            var taken = new bool[present.Count];
            // Those of the form by age, then those new in it, then those it removes: somebody removed and entered again
            // is the same person.
            var byAge = Enumerable.Range(0, wanted.Count).OrderBy(index => index < passengers.Count ? wanted[index].Id ?? int.MaxValue : int.MaxValue).ToList();
            foreach (var rule in rules)
            {
                foreach (var index in byAge)
                {
                    for (var other = 0; found[index] is null && other < present.Count; other++)
                    {
                        if (!taken[other] && rule(wanted[index], present[other]))
                        {
                            found[index] = other;
                            taken[other] = true;
                        }
                    }
                }
            }

            return found;
        }

        /// <summary>
        /// A passenger of another ride with what the form changes: from how the passenger was in the ride of the
        /// form to how the form has them now. Times are taken as clock times on the day of the other ride.
        /// </summary>
        private CreateFahrtTeilnehmerDto Merge(
            CreateFahrtTeilnehmerDto other, CreateFahrtTeilnehmerDto earlier, CreateFahrtTeilnehmerDto now, CreateFahrtTeilnehmerDto moved)
        {
            bool Changes(string? was, string? becomes) => Text(was) != Text(becomes);
            bool ChangesTime(DateTime? was, DateTime? becomes) => ClockOf(was, anchor.Datum) != ClockOf(becomes, anchor.Datum);

            var result = other;
            // Another person, or the same one saved as a regular passenger now. The address belongs to the master data.
            if (earlier.FahrgastId != now.FahrgastId || Changes(earlier.Vorname, now.Vorname) || Changes(earlier.Nachname, now.Nachname) || now.AlsStammgastSpeichern)
                result = result with { FahrgastId = now.FahrgastId, Vorname = now.Vorname, Nachname = now.Nachname, Adresse = now.Adresse, AlsStammgastSpeichern = now.AlsStammgastSpeichern };
            if (Changes(earlier.Zieladresse, now.Zieladresse)) result = result with { Zieladresse = now.Zieladresse };
            if (ChangesTime(earlier.Startzeit, now.Startzeit)) result = result with { Startzeit = moved.Startzeit };
            if (ChangesTime(earlier.Terminzeit, now.Terminzeit)) result = result with { Terminzeit = moved.Terminzeit };
            if (ChangesTime(earlier.Endzeit, now.Endzeit)) result = result with { Endzeit = moved.Endzeit };

            // What the earlier person had of their own in the other ride, such as a phone number or a way back, is
            // not passed on to somebody else: they take it as the form has it. A way back that the form has too keeps
            // the times of the other ride, as the way there does, and its start if that is where the way there ends;
            // what the form changes of it follows below. Without a name, another phone number may be another person.
            if (IsSomebodyElse(earlier, now) || (HasNoName(earlier) && Text(earlier.Telefonnummer) != Text(other.Telefonnummer)))
            {
                result = result with
                {
                    Telefonnummer = now.Telefonnummer, Abholadresse = now.Abholadresse, Hilfsmittel = now.Hilfsmittel,
                    Festnetznummer = now.Festnetznummer, Handynummer = now.Handynummer, Hinweise = now.Hinweise,
                    HatBegleitperson = now.HatBegleitperson,
                    Rueckfahrt = earlier.Rueckfahrt is null || moved.Rueckfahrt is null || result.Rueckfahrt is null
                        ? moved.Rueckfahrt
                        : result.Rueckfahrt with
                        {
                            Abholadresse = Text(result.Rueckfahrt.Abholadresse) == Text(result.Zieladresse)
                                ? result.Rueckfahrt.Abholadresse
                                : moved.Rueckfahrt.Abholadresse,
                            Zieladresse = moved.Rueckfahrt.Zieladresse
                        }
                };
            }

            if (Changes(earlier.Telefonnummer, now.Telefonnummer)) result = result with { Telefonnummer = now.Telefonnummer };
            if (Changes(earlier.Abholadresse, now.Abholadresse)) result = result with { Abholadresse = now.Abholadresse };
            if (Changes(earlier.Hilfsmittel, now.Hilfsmittel)) result = result with { Hilfsmittel = now.Hilfsmittel };
            if (Changes(earlier.Festnetznummer, now.Festnetznummer)) result = result with { Festnetznummer = now.Festnetznummer };
            if (Changes(earlier.Handynummer, now.Handynummer)) result = result with { Handynummer = now.Handynummer };
            if (Changes(earlier.Hinweise, now.Hinweise)) result = result with { Hinweise = now.Hinweise };
            if (earlier.HatBegleitperson != now.HatBegleitperson) result = result with { HatBegleitperson = now.HatBegleitperson };

            // A way back that is added or removed, or the parts of it that change, as far as the other ride has one.
            if (earlier.Rueckfahrt is null || now.Rueckfahrt is null || moved.Rueckfahrt is null)
            {
                if ((earlier.Rueckfahrt is null) != (now.Rueckfahrt is null))
                    result = result with { Rueckfahrt = moved.Rueckfahrt };
            }
            else if (result.Rueckfahrt is { } back)
            {
                if (Changes(earlier.Rueckfahrt.Abholadresse, now.Rueckfahrt.Abholadresse)) back = back with { Abholadresse = moved.Rueckfahrt.Abholadresse };
                if (Changes(earlier.Rueckfahrt.Zieladresse, now.Rueckfahrt.Zieladresse)) back = back with { Zieladresse = now.Rueckfahrt.Zieladresse };
                if (ChangesTime(earlier.Rueckfahrt.Startzeit, now.Rueckfahrt.Startzeit)) back = back with { Startzeit = moved.Rueckfahrt.Startzeit };
                if (ChangesTime(earlier.Rueckfahrt.Endzeit, now.Rueckfahrt.Endzeit)) back = back with { Endzeit = moved.Rueckfahrt.Endzeit };
                result = result with { Rueckfahrt = back };
            }

            return result;
        }

        // As IsSomebodyElse for a stored passenger: a corrected first or last name is the same person, somebody chosen
        // from the list of regular passengers with another whole name is not. Here more depends on it, so small
        // letters, both names the wrong way round and a name entered later count as the same person, too.
        internal static bool IsSomebodyElse(CreateFahrtTeilnehmerDto earlier, CreateFahrtTeilnehmerDto now)
        {
            if (HasNoName(earlier))
                return false;

            if (earlier.FahrgastId.HasValue && now.FahrgastId.HasValue)
                return earlier.FahrgastId != now.FahrgastId;

            if (now.FahrgastId.HasValue)
                return !string.Equals(FullName(Text(earlier.Vorname), Text(earlier.Nachname)), FullName(Text(now.Vorname), Text(now.Nachname)),
                    StringComparison.OrdinalIgnoreCase);

            bool IsSame(string? first, string? second) => string.Equals(Text(first), Text(second), StringComparison.OrdinalIgnoreCase);
            return !IsSame(earlier.Vorname, now.Vorname) && !IsSame(earlier.Nachname, now.Nachname)
                && !(IsSame(earlier.Vorname, now.Nachname) && IsSame(earlier.Nachname, now.Vorname));
        }

        private static bool HasNoName(CreateFahrtTeilnehmerDto passenger)
            => !passenger.FahrgastId.HasValue && Text($"{passenger.Vorname}{passenger.Nachname}").Length == 0;

        // Two regular passengers of the same name are two people.
        private static bool IsSameName(CreateFahrtTeilnehmerDto first, CreateFahrtTeilnehmerDto second)
            => !(first.FahrgastId.HasValue && second.FahrgastId.HasValue && first.FahrgastId != second.FahrgastId)
               && string.Equals(Text(first.Vorname), Text(second.Vorname), StringComparison.OrdinalIgnoreCase)
               && string.Equals(Text(first.Nachname), Text(second.Nachname), StringComparison.OrdinalIgnoreCase);

        private static bool IsSamePickupPlace(CreateFahrtTeilnehmerDto first, CreateFahrtTeilnehmerDto second)
            => string.Equals(Text(first.Abholadresse), Text(second.Abholadresse), StringComparison.OrdinalIgnoreCase);

        private static string Text(string? value) => (value ?? string.Empty).Trim();

        // The time after midnight of the ride's date, or nothing. See MetaOf for a draft without departure.
        internal static TimeSpan? ClockOf(DateTime? time, DateTime date)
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
            passenger.Id, passenger.Festnetznummer, passenger.Handynummer, passenger.Hinweise);
    }

    // Whether a change of one ride makes it differ from its series. Check marks do not, and neither does the driver:
    // a change of the series leaves a driver of its own where it is, see SeriesChange.KeepsItsDriver.
    private static string SeriesFingerprint(Fahrten ride) => JsonSerializer.Serialize(new
    {
        Fahrt = MetaOf(ride) with { Status = IsDraft(ride.Status) ? "Entwurf" : "Geplant", InitiativeId = null, FahrerId = null },
        // In the order they are shown in, so another order is a change and numbers that keep it are not.
        Teilnehmer = ride.Teilnehmer.Select(RequestOf).OrderBy(OrderKey)
            .Select(passenger => passenger with { Reihenfolge = null, Status = null, Adresse = null })
    });

    private static (int, DateTime, string, string, int) OrderKey(CreateFahrtTeilnehmerDto passenger)
        => PassengerOrder.Of(passenger.Reihenfolge, passenger.Startzeit, passenger.Nachname, passenger.Vorname, passenger.Id);

    private static void MarkChangedOnItsOwn(Fahrten ride, string? before)
    {
        if (before is not null && before != SeriesFingerprint(ride))
        {
            ride.SerieEinzelnGeaendert = true;
        }
    }
}
