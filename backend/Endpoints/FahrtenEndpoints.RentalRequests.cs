using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace BuergerbusAPI.Endpoints;

// Guests ask to rent a vehicle, the disposition decides (F16). Accepting a request creates the rental with the same
// checks and the same log as a ride that the disposition enters itself.
public static partial class FahrtenEndpoints
{
    private const string RentalRequestEntity = "RentalRequest";
    private const string RentalRequestNotFound = "Mietanfrage wurde nicht gefunden.";

    private static void MapRentalRequestEndpoints(IEndpointRouteBuilder app)
    {
        // Everybody with an account may ask. There is no check for "is a guest", see docs/role-permissions.md.
        app.MapPost("/api/v1/rental-requests", async (
            CreateMietanfrageRequest request,
            AppDbContext db,
            HttpContext httpContext,
            AuditService audit,
            RideConflictService conflictService,
            TripEmailNotificationService mails,
            ILoggerFactory loggers
        ) =>
        {
            var principal = httpContext.User;
            if (AuthUtils.GetUserId(principal) is not int userId || (!AuthUtils.IsAdmin(principal) && AuthUtils.GetInitiativeId(principal) is null))
            {
                return Results.Forbid();
            }

            if (RentalRequestRules.Validate(request, RideTimes.LocalNow()) is { } error)
            {
                return Results.BadRequest(error);
            }

            // The lock keeps a double click from asking twice.
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            await RideOccupancyService.LockVehicleAsync(db, request.FahrzeugId);
            var vehicle = await db.Fahrzeuge.AsNoTracking().FirstOrDefaultAsync(item => item.Id == request.FahrzeugId);
            if (vehicle is null)
            {
                return Results.NotFound("Fahrzeug wurde nicht gefunden.");
            }

            if (!vehicle.Aktiv)
            {
                return Results.BadRequest("Dieses Fahrzeug kann zurzeit nicht gemietet werden. Bitte wähle ein anderes Fahrzeug.");
            }

            var open = await db.Mietanfragen.AsNoTracking()
                .Where(item => item.GastId == userId && item.Status == MietanfrageStatus.Offen)
                .Select(item => new { item.FahrzeugId, item.Von, item.Bis })
                .ToListAsync();
            if (open.Any(item => item.FahrzeugId == vehicle.Id && item.Von == request.Von && item.Bis == request.Bis))
            {
                return Results.Conflict("Diese Mietanfrage hast du schon gestellt. Du bekommst eine E-Mail, sobald darüber entschieden ist.");
            }

            if (open.Count >= RentalRequestRules.MaxOpenRequests)
            {
                return Results.Conflict($"Du hast schon {open.Count} offene Mietanfragen. Bitte warte, bis darüber entschieden ist.");
            }

            // Only what is planned takes the vehicle, other requests do not. It is taken from the moment of accepting.
            var taken = await conflictService.FindAsync(
                RentalOf(request.Mieter!, request.Von, request.Bis, null, vehicle.Id, vehicle.InitiativeId), vehicle.InitiativeId, ignoreRideId: null, isRental: true);
            if (taken.Count > 0)
            {
                return Results.Conflict(RentalRequestRules.TakenError(taken.Select(item => (item.Startzeit, item.Ende))));
            }

            var rentalRequest = new Mietanfrage
            {
                InitiativeId = vehicle.InitiativeId,
                GastId = userId,
                FahrzeugId = vehicle.Id,
                Von = request.Von,
                Bis = request.Bis,
                Zweck = request.Zweck!.Trim(),
                Personenzahl = request.Personenzahl,
                Mieter = request.Mieter!.Trim(),
                Ansprechperson = RentalRequestRules.Clean(request.Ansprechperson),
                Telefon = request.Telefon!.Trim(),
                Bemerkung = RentalRequestRules.Clean(request.Bemerkung),
                Status = MietanfrageStatus.Offen,
                AngelegtAm = DateTime.UtcNow
            };
            db.Mietanfragen.Add(rentalRequest);
            await db.SaveChangesAsync();
            AddRentalRequestEntry(audit, "Created", userId, rentalRequest);
            await db.SaveChangesAsync();
            // After the commit the request can be gone, together with its initiative.
            var added = await ToRentalRequestDtoAsync(db, rentalRequest.Id, forPlanning: false);
            await transaction.CommitAsync();

            await SendQuietlyAsync(loggers, rentalRequest, () => mails.SendRentalRequestReceivedEmailsAsync(rentalRequest, VehicleName(vehicle)));

            return Results.Ok(added);
        })
        .RequireAuthorization();

        app.MapGet("/api/v1/rental-requests/mine", async (AppDbContext db, HttpContext httpContext) =>
        {
            var userId = AuthUtils.GetUserId(httpContext.User);
            return Results.Ok(await ToRentalRequestDtosAsync(db, db.Mietanfragen.Where(item => item.GastId == userId), forPlanning: false));
        })
        .RequireAuthorization();

        app.MapGet("/api/v1/rental-requests", async (AppDbContext db, HttpContext httpContext) =>
            AuthUtils.CanManageRides(httpContext.User)
                ? Results.Ok(await ToRentalRequestDtosAsync(db, db.Mietanfragen, forPlanning: true))
                : Results.Forbid())
        .RequireAuthorization();

        app.MapPost("/api/v1/rental-requests/{id:int}/accept", async (
            int id,
            AcceptMietanfrageRequest request,
            AppDbContext db,
            HttpContext httpContext,
            AuditService audit,
            RideTimeValidationService timeValidation,
            RideConflictService conflictService,
            SystemSettingsService settings,
            TripEmailNotificationService mails,
            ILoggerFactory loggers,
            bool? confirmOverlaps
        ) =>
        {
            if (!AuthUtils.CanManageRides(httpContext.User) || AuthUtils.GetUserId(httpContext.User) is not int userId)
            {
                return Results.Forbid();
            }

            if (RentalRequestRules.ValidateAnswer(request.Antwort) is { } error)
            {
                return Results.BadRequest(error);
            }

            // The vehicle is locked first, as for its deletion.
            var askedFor = await db.Mietanfragen.Where(item => item.Id == id).Select(item => item.FahrzeugId).FirstOrDefaultAsync();
            await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            var vehicleId = request.FahrzeugId ?? askedFor;
            if (vehicleId.HasValue)
            {
                await RideOccupancyService.LockVehicleAsync(db, vehicleId.Value);
            }

            var (rentalRequest, refusal) = await LoadOpenRentalRequestAsync(db, id);
            if (rentalRequest is null)
            {
                return refusal!;
            }

            var asked = (rentalRequest.Von, rentalRequest.Bis);
            var (from, to) = (request.Von ?? asked.Von, request.Bis ?? asked.Bis);
            if (RentalRequestRules.ValidatePeriod(from, to, RideTimes.LocalNow()) is { } periodError)
            {
                return Results.BadRequest(periodError);
            }

            var meta = RentalOf(rentalRequest.Mieter, from, to, RentalRequestRules.RideRemark(rentalRequest), vehicleId, rentalRequest.InitiativeId);
            var defaultDuration = (await settings.GetAsync()).DefaultRideDurationMinutes;
            var overlaps = new List<RideOverlapDto>();
            var validation = await ValidateRideWriteAsync(db, httpContext.User, meta, [], timeValidation, conflictService, defaultDuration, overlaps)
                ?? OverlapRefusal(overlaps, confirmOverlaps == true);
            if (validation is not null)
            {
                return validation;
            }

            var ride = new Fahrten { InitiativeId = rentalRequest.InitiativeId, AngelegtVonUserId = userId, AngelegtAm = DateTime.UtcNow };
            // The rental and the decision are stored together or not at all.
            var (_, notSaved) = await SaveRideAsync(db, httpContext, audit, ride, null, "Created", () =>
            {
                db.Fahrten.Add(ride);
                ApplyRideMetadata(ride, meta);
                rentalRequest.Fahrt = ride;
                rentalRequest.FahrzeugId = vehicleId;
                (rentalRequest.Von, rentalRequest.Bis) = (from, to);
                Decide(rentalRequest, MietanfrageStatus.Angenommen, request.Antwort, userId);
                AddRentalRequestEntry(audit, "Accepted", userId, rentalRequest);
                return Task.CompletedTask;
            }, FactsOf);
            if (notSaved is not null)
            {
                return notSaved;
            }

            await SendStatusQuietlyAsync(db, loggers, mails, rentalRequest, asked == (from, to) ? null
                : $"Die Disposition hat den Zeitraum angepasst. Angefragt hattest du das Fahrzeug {RideConflictService.Period(asked.Von, asked.Bis)}.");
            // It was stored, but by now the initiative can have been deleted with everything that belongs to it.
            var accepted = await ToRentalRequestDtosAsync(db, db.Mietanfragen.Where(item => item.Id == id), forPlanning: true);
            return accepted.Count > 0 ? Results.Ok(accepted[0]) : Results.NotFound(RentalRequestNotFound);
        })
        .RequireAuthorization();

        app.MapPost("/api/v1/rental-requests/{id:int}/reject", async (
            int id,
            RejectMietanfrageRequest request,
            AppDbContext db,
            HttpContext httpContext,
            AuditService audit,
            TripEmailNotificationService mails,
            ILoggerFactory loggers
        ) =>
        {
            if (!AuthUtils.CanManageRides(httpContext.User) || AuthUtils.GetUserId(httpContext.User) is not int userId)
            {
                return Results.Forbid();
            }

            if (RentalRequestRules.ValidateAnswer(request.Antwort) is { } error)
            {
                return Results.BadRequest(error);
            }

            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            var (rentalRequest, refusal) = await LoadOpenRentalRequestAsync(db, id);
            if (rentalRequest is null)
            {
                return refusal!;
            }

            Decide(rentalRequest, MietanfrageStatus.Abgelehnt, request.Antwort, userId);
            AddRentalRequestEntry(audit, "Rejected", userId, rentalRequest);
            await db.SaveChangesAsync();
            var rejected = await ToRentalRequestDtoAsync(db, id, forPlanning: true);
            await transaction.CommitAsync();

            await SendStatusQuietlyAsync(db, loggers, mails, rentalRequest);
            return Results.Ok(rejected);
        })
        .RequireAuthorization();
    }

    private static FahrtMetaDto RentalOf(string renter, DateTime from, DateTime to, string? remark, int? vehicleId, int initiativeId) => new(
        Titel: renter,
        Datum: from.Date,
        DatumBis: to.Date,
        Zielort: string.Empty,
        Fahrttyp: "Vermietung",
        Startzeit: from,
        Endzeit: to,
        Bemerkung: remark,
        Status: "Offen",
        FahrerId: null,
        FahrzeugId: vehicleId,
        InitiativeId: initiativeId);

    // Locked, so that two people cannot decide at the same time. Needs a transaction.
    private static async Task<(Mietanfrage? Request, IResult? Refusal)> LoadOpenRentalRequestAsync(AppDbContext db, int id)
    {
        await db.Database.SqlQuery<int>($"SELECT Id FROM Mietanfragen WHERE Id = {id} FOR UPDATE").ToListAsync();
        var request = await db.Mietanfragen.FirstOrDefaultAsync(item => item.Id == id);
        return request?.Status switch
        {
            null => (null, Results.NotFound(RentalRequestNotFound)),
            MietanfrageStatus.Offen => (request, null),
            var status => (null, Results.Conflict($"Diese Mietanfrage wurde inzwischen schon {(status == MietanfrageStatus.Abgelehnt ? "abgelehnt" : "angenommen")}."))
        };
    }

    private static void Decide(Mietanfrage request, MietanfrageStatus status, string? answer, int userId)
    {
        request.Status = status;
        request.Antwort = RentalRequestRules.Clean(answer);
        request.BearbeitetAm = DateTime.UtcNow;
        request.BearbeitetVonUserId = userId;
    }

    // An accepted request follows its rental in the calendar, where the disposition may move it or give it another
    // vehicle. If it is deleted or not planned any more before it is over, the request is cancelled and keeps what was
    // planned last. A rental that has taken place may be cleared away. Called with the rental locked, before it is stored.
    // Returns the request if its guest has to be told after the commit, see TellGuestAsync.
    private static async Task<Mietanfrage?> FollowRentalAsync(AppDbContext db, Fahrten ride, bool isDeleted = false)
    {
        var request = await db.Mietanfragen.FirstOrDefaultAsync(item => item.FahrtId == ride.Id);
        if (request is null)
            return null;

        var (before, now) = (request.Status, RideTimes.LocalNow());
        if (!isDeleted && IsRentalRide(ride.Fahrttyp) && !IsDraft(ride.Status) && !IsCancelledRideStatus(ride.Status))
        {
            request.Status = MietanfrageStatus.Angenommen;
            request.FahrzeugId = ride.FahrzeugId;
            (request.Von, request.Bis) = (ride.Startzeit, ride.Endzeit ?? RideTimes.EndOfDay(ride.DatumBis ?? ride.Startzeit));
        }
        else if (request.Bis > now)
        {
            request.Status = MietanfrageStatus.Entfallen;
        }

        return request.Status != before && request.Bis > now ? request : null;
    }

    // The guest was told that the request is accepted. So they also hear that the rental is cancelled or, if it was only a
    // draft for a while, planned again. After the commit and with services of its own, like the mails about a ride.
    private static async Task TellGuestAsync(HttpContext httpContext, Mietanfrage? request)
    {
        if (request is null)
            return;

        await using var scope = httpContext.RequestServices.CreateAsyncScope();
        var services = scope.ServiceProvider;
        await SendStatusQuietlyAsync(services.GetRequiredService<AppDbContext>(), services.GetRequiredService<ILoggerFactory>(),
            services.GetRequiredService<TripEmailNotificationService>(), request, "Die Vermietung war entfallen und ist jetzt wieder eingeplant.");
    }

    // Without names, purpose and contact, because the log is kept longer.
    private static void AddRentalRequestEntry(AuditService audit, string action, int userId, Mietanfrage request)
        => audit.Add(action, RentalRequestEntity, "Success", userId, request.Id.ToString(), request.InitiativeId, new
        {
            from = request.Von.ToString("yyyy-MM-dd HH:mm"),
            to = request.Bis.ToString("yyyy-MM-dd HH:mm"),
            vehicleId = request.FahrzeugId
        });

    // To the guest: accepted, rejected or cancelled. The note is about the acceptance.
    private static Task SendStatusQuietlyAsync(AppDbContext db, ILoggerFactory loggers, TripEmailNotificationService mails, Mietanfrage request, string? note = null)
        => SendQuietlyAsync(loggers, request, async () =>
        {
            var vehicle = await db.Fahrzeuge.AsNoTracking().FirstOrDefaultAsync(item => item.Id == request.FahrzeugId);
            var vehicleName = vehicle is null ? "nicht mehr vorhanden" : VehicleName(vehicle);
            await (request.Status == MietanfrageStatus.Entfallen
                ? mails.SendRentalRequestCancelledEmailAsync(request, vehicleName)
                : mails.SendRentalRequestDecidedEmailAsync(request, vehicleName, note));
        });

    // What has been stored stays stored, also if the mail cannot be queued.
    private static async Task SendQuietlyAsync(ILoggerFactory loggers, Mietanfrage request, Func<Task> send)
    {
        try
        {
            await send();
        }
        catch (Exception exception)
        {
            loggers.CreateLogger(nameof(FahrtenEndpoints)).LogError(exception, "E-Mail zur Mietanfrage {RequestId} konnte nicht vorbereitet werden.", request.Id);
        }
    }

    private static async Task<MietanfrageDto> ToRentalRequestDtoAsync(AppDbContext db, int id, bool forPlanning)
        => (await ToRentalRequestDtosAsync(db, db.Mietanfragen.Where(item => item.Id == id), forPlanning)).Single();

    // Open ones first, in the order of their dates. Then the decided ones, the latest first.
    private static async Task<List<MietanfrageDto>> ToRentalRequestDtosAsync(AppDbContext db, IQueryable<Mietanfrage> query, bool forPlanning)
    {
        var requests = await query.AsNoTracking()
            .Include(item => item.Initiative)
            .Include(item => item.Fahrzeug)
            .OrderBy(item => item.Status == MietanfrageStatus.Offen ? 0 : 1)
            .ThenByDescending(item => item.BearbeitetAm)
            .ThenBy(item => item.Von)
            .ThenBy(item => item.Id)
            .ToListAsync();

        // Loaded on their own: included, the filter of the initiatives would hide the requests of an account that has
        // moved to another one.
        var guestIds = requests.Select(item => item.GastId).Distinct().ToList();
        var addresses = await db.Benutzer.AsNoTracking().Where(user => guestIds.Contains(user.Id)).ToDictionaryAsync(user => user.Id, user => user.Email);
        var plannerIds = forPlanning ? requests.Select(item => item.BearbeitetVonUserId).OfType<int>().Distinct().ToList() : [];
        var planners = await db.Benutzer.AcrossInitiatives().AsNoTracking().Where(user => plannerIds.Contains(user.Id)).ToDictionaryAsync(user => user.Id, user => user.Nutzername);

        return [.. requests.Select(item => new MietanfrageDto(
            Id: item.Id,
            InitiativeId: item.InitiativeId,
            Initiative: item.Initiative?.Name,
            FahrzeugId: item.FahrzeugId,
            Fahrzeug: item.Fahrzeug is null ? null : VehicleName(item.Fahrzeug),
            Von: item.Von,
            Bis: item.Bis,
            Zweck: item.Zweck,
            Personenzahl: item.Personenzahl,
            Mieter: item.Mieter,
            Ansprechperson: item.Ansprechperson,
            Telefon: item.Telefon,
            Email: addresses.GetValueOrDefault(item.GastId),
            Bemerkung: item.Bemerkung,
            Status: item.Status,
            Antwort: item.Antwort,
            AngelegtAm: DateTime.SpecifyKind(item.AngelegtAm, DateTimeKind.Utc),
            BearbeitetAm: item.BearbeitetAm is { } decidedAt ? DateTime.SpecifyKind(decidedAt, DateTimeKind.Utc) : null,
            BearbeitetVon: item.BearbeitetVonUserId is int plannerId ? planners.GetValueOrDefault(plannerId) : null,
            FahrtId: forPlanning ? item.FahrtId : null))];
    }
}
