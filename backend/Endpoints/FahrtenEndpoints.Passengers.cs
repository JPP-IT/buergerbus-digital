using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace BuergerbusAPI.Endpoints;

public static partial class FahrtenEndpoints
{
    // One passenger of a ride. Of the ride itself only the status is written. The rest of it is not checked
    // again, apart from the seats for one more, so a vehicle out of service does not block a new phone number.
    private static void MapPassengerEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/rides/{fahrtId:int}/participants", async (
            int fahrtId,
            CreateFahrtTeilnehmerDto request,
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

            var ride = await LoadRideAsync(db, fahrtId, request);
            if (ride is null)
            {
                return Results.NotFound("Fahrt wurde nicht gefunden.");
            }

            var refusal = ValidateRideAccess(httpContext.User, ride)
                ?? RefuseOutdated(httpContext, ride, version)
                ?? await ValidateOnePassengerAsync(db, ride, null, request, timeValidation, conflictService, settings, confirmOverlaps == true);
            if (refusal is not null)
            {
                return refusal;
            }

            var passenger = new FahrtTeilnehmer();
            return await SavePassengerAsync(db, httpContext, audit, ride, version, passenger, "PassengerAdded",
                () => ApplyOnePassengerAsync(db, ride, passenger, request, []));
        })
        .RequireAuthorization();

        app.MapPut("/api/v1/participants/{id:int}", async (
            int id,
            CreateFahrtTeilnehmerDto request,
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

            var ride = await LoadRideOfPassengerAsync(db, id, request);
            if (ride is null)
            {
                return Results.NotFound("Fahrtteilnehmer wurde nicht gefunden.");
            }

            var passenger = ride.Teilnehmer.Single(item => item.Id == id);
            var refusal = ValidateRideAccess(httpContext.User, ride)
                ?? RefuseOutdated(httpContext, ride, version)
                ?? await ValidateOnePassengerAsync(db, ride, passenger, request, timeValidation, conflictService, settings, confirmOverlaps == true);
            if (refusal is not null)
            {
                return refusal;
            }

            return await SavePassengerAsync(db, httpContext, audit, ride, version, passenger, "PassengerUpdated",
                () => ApplyOnePassengerAsync(db, ride, passenger, request, passenger.Fahrgast is null ? [] : [passenger.Fahrgast]));
        })
        .RequireAuthorization();

        app.MapDelete("/api/v1/participants/{id:int}", async (
            int id,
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

            var ride = await LoadRideOfPassengerAsync(db, id);
            if (ride is null)
            {
                return Results.NotFound("Fahrtteilnehmer wurde nicht gefunden.");
            }

            var access = ValidateRideAccess(httpContext.User, ride) ?? RefuseOutdated(httpContext, ride, version);
            if (access is not null)
            {
                return access;
            }

            if (ride.Teilnehmer.Count == 1 && !IsDraft(ride.Status))
            {
                return Results.BadRequest("Mindestens ein Teilnehmer ist erforderlich.");
            }

            var passenger = ride.Teilnehmer.Single(item => item.Id == id);
            return await SavePassengerAsync(db, httpContext, audit, ride, version, passenger, "PassengerRemoved", () =>
            {
                ride.Teilnehmer.Remove(passenger);
                db.FahrtTeilnehmer.Remove(passenger);
                return Task.CompletedTask;
            });
        })
        .RequireAuthorization();
    }

    // Loads a ride to change it. A second change of the same ride waits here until the first one is stored,
    // so it is checked against what is really there. Without a commit, the end of the request takes everything back.
    private static async Task<Fahrten?> LoadRideAsync(AppDbContext db, int id, params IEnumerable<CreateFahrtTeilnehmerDto> requests)
    {
        // Always in this order: the ride, its regular passengers, then the vehicle. Every query sees what was stored
        // before it, so the seats are right although the vehicle is locked last.
        await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        await RideOccupancyService.LockRideAsync(db, id);
        await LockRegularPassengersAsync(db, requests, await db.FahrtTeilnehmer.AcrossInitiatives()
            .Where(passenger => passenger.FahrtId == id).Select(passenger => passenger.FahrgastId).ToListAsync());

        return await db.Fahrten
            .Include(ride => ride.Teilnehmer)
                .ThenInclude(passenger => passenger.Fahrgast)
            .Include(ride => ride.Teilnehmer)
                .ThenInclude(passenger => passenger.Teilstrecken)
                    .ThenInclude(segment => segment.Fahrgast)
            .FirstOrDefaultAsync(ride => ride.Id == id);
    }

    // The same for the regular passengers, those who are in the ride and those who are chosen now. Otherwise somebody
    // who is deleted at this moment would stay in the ride.
    private static async Task LockRegularPassengersAsync(AppDbContext db, IEnumerable<CreateFahrtTeilnehmerDto> requests, params IEnumerable<int?> present)
    {
        // Always in the same order. Otherwise two rides with the same regular passengers can wait for each other.
        foreach (var regular in requests.Select(request => request.FahrgastId).Concat(present).OfType<int>().Distinct().Order())
        {
            await db.Database.ExecuteSqlAsync($"SELECT Id FROM Fahrgaeste WHERE Id = {regular} FOR UPDATE");
        }
    }

    private static async Task<Fahrten?> LoadRideOfPassengerAsync(AppDbContext db, int passengerId, params IEnumerable<CreateFahrtTeilnehmerDto> requests)
    {
        var ride = await LoadRideAsync(db, await db.FahrtTeilnehmer
            .Where(passenger => passenger.Id == passengerId)
            .Select(passenger => passenger.FahrtId)
            .FirstOrDefaultAsync(), requests);

        // The passenger can have been removed while this request was waiting.
        return ride?.Teilnehmer.Any(passenger => passenger.Id == passengerId) == true ? ride : null;
    }

    private static async Task<IResult> SavePassengerAsync(
        AppDbContext db,
        HttpContext httpContext,
        AuditService audit,
        Fahrten ride,
        string? version,
        FahrtTeilnehmer passenger,
        string action,
        Func<Task> change)
    {
        var before = StateOf(ride);
        var (saved, refusal) = await SaveRideAsync(db, httpContext, audit, ride, version, action, change,
            saved => new { participantId = passenger.Id, participantCount = saved.Teilnehmer.Count });
        if (refusal is not null)
        {
            return refusal;
        }

        await TellAboutAsync(httpContext, ride, before);
        return Results.Ok(saved);
    }

    private const string NotSaved = "Fahrt konnte nicht gespeichert werden.";

    // Everything or nothing, including the entry in the log with the details.
    private static async Task<(FahrtenDto? Saved, IResult? Refusal)> SaveRideAsync(
        AppDbContext db,
        HttpContext httpContext,
        AuditService audit,
        Fahrten ride,
        string? version,
        string action,
        Func<Task> change,
        Func<Fahrten, object> details)
    {
        FahrtenDto saved;
        Mietanfrage? rentalRequest = null;
        await using var transaction = db.Database.CurrentTransaction ?? await db.Database.BeginTransactionAsync();
        try
        {
            var isNew = ride.Id == 0;
            var before = StateOf(ride);
            var beforeInSeries = ride.SerieId.HasValue ? SeriesFingerprint(ride) : null;
            await change();
            MarkChangedOnItsOwn(ride, beforeInSeries);
            ApplyStatus(ride);
            if (LosesCheckMark(ride, before) && RefuseUnseenCheckMarks(ride, version) is { } refusal)
            {
                return (null, refusal);
            }

            if (!isNew)
            {
                rentalRequest = await FollowRentalAsync(db, ride);
            }

            var userId = AuthUtils.GetUserId(httpContext.User);
            await SaveWithNewRegularsAsync(db, audit, userId, ride.SerieId);
            if (isNew)
            {
                AddRideEntry(audit, action, userId, ride, details(ride));
                await db.SaveChangesAsync();
            }
            else
            {
                await RecordChangesAsync(db, audit, action, userId, [(ride, before)], details);
            }

            // The answer shows the free seats. The vehicle can be another one now.
            await db.Fahrzeuge.Where(vehicle => vehicle.Id == ride.FahrzeugId).LoadAsync();
            var settings = await httpContext.RequestServices.GetRequiredService<SystemSettingsService>().GetAsync();
            saved = (await ToDtosAsync(db, [ride], settings.DefaultRideDurationMinutes)).Single();

            // Last, because an error after it would report a ride as lost that is stored.
            await transaction.CommitAsync();
        }
        catch (Exception exception)
        {
            // Without the commit the transaction takes everything back.
            httpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger(nameof(FahrtenEndpoints))
                .LogError(exception, "Fahrt {RideId} konnte nicht gespeichert werden.", ride.Id);
            return (null, Results.Problem(NotSaved));
        }

        await TellGuestAsync(httpContext, rentalRequest);
        return (saved, null);
    }
}
