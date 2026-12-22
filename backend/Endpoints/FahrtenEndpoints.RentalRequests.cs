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

            var takenDays = await TakenDaysAsync(conflictService, vehicle, request.Von, request.Bis);
            if (takenDays.Count > 0)
            {
                return Results.Conflict(RentalRequestRules.TakenDaysError(takenDays));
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
            await transaction.CommitAsync();

            await SendQuietlyAsync(loggers, rentalRequest, () => mails.SendRentalRequestReceivedEmailsAsync(rentalRequest, VehicleName(vehicle)));

            return Results.Ok(await ToRentalRequestDtoAsync(db, rentalRequest.Id, forPlanning: false));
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

            if (rentalRequest.Bis <= RideTimes.LocalNow())
            {
                return Results.BadRequest("Der angefragte Zeitraum ist schon vorbei. Bitte lehne die Anfrage ab.");
            }

            var meta = new FahrtMetaDto(
                Titel: rentalRequest.Mieter,
                Datum: rentalRequest.Von.Date,
                DatumBis: RentalRequestRules.DaysOf(rentalRequest.Von, rentalRequest.Bis).Last(),
                Zielort: string.Empty,
                Fahrttyp: "Vermietung",
                Startzeit: rentalRequest.Von,
                Endzeit: rentalRequest.Bis,
                Bemerkung: RentalRequestRules.RideRemark(rentalRequest),
                Status: "Offen",
                FahrerId: null,
                FahrzeugId: vehicleId,
                InitiativeId: rentalRequest.InitiativeId);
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
                Decide(rentalRequest, MietanfrageStatus.Angenommen, request.Antwort, userId);
                AddRentalRequestEntry(audit, "Accepted", userId, rentalRequest);
                return Task.CompletedTask;
            }, FactsOf);
            if (notSaved is not null)
            {
                return notSaved;
            }

            await SendDecisionQuietlyAsync(db, loggers, mails, rentalRequest);
            return Results.Ok(await ToRentalRequestDtoAsync(db, id, forPlanning: true));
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
            await transaction.CommitAsync();

            await SendDecisionQuietlyAsync(db, loggers, mails, rentalRequest);
            return Results.Ok(await ToRentalRequestDtoAsync(db, id, forPlanning: true));
        })
        .RequireAuthorization();
    }

    // Drafts and cancelled rides take no vehicle, other requests neither.
    private static async Task<List<DateTime>> TakenDaysAsync(RideConflictService conflictService, Fahrzeug vehicle, DateTime from, DateTime to)
    {
        var days = RentalRequestRules.DaysOf(from, to).ToList();
        var wholeDays = new FahrtMetaDto(string.Empty, days[0], days[^1], string.Empty, "Vermietung", days[0], days[^1].AddDays(1), null, string.Empty, null, vehicle.Id, vehicle.InitiativeId);
        var occupancy = await conflictService.FindAsync(wholeDays, vehicle.InitiativeId, ignoreRideId: null, isRental: true);
        return RentalRequestRules.TakenDays(from, to, occupancy.Select(item => (item.Startzeit, item.Ende)));
    }

    // Locked, so that two people cannot decide at the same time. Needs a transaction.
    private static async Task<(Mietanfrage? Request, IResult? Refusal)> LoadOpenRentalRequestAsync(AppDbContext db, int id)
    {
        await db.Database.SqlQuery<int>($"SELECT Id FROM Mietanfragen WHERE Id = {id} FOR UPDATE").ToListAsync();
        var request = await db.Mietanfragen.FirstOrDefaultAsync(item => item.Id == id);
        return request?.Status switch
        {
            null => (null, Results.NotFound(RentalRequestNotFound)),
            MietanfrageStatus.Offen => (request, null),
            var status => (null, Results.Conflict($"Diese Mietanfrage wurde inzwischen schon {(status == MietanfrageStatus.Angenommen ? "angenommen" : "abgelehnt")}."))
        };
    }

    private static void Decide(Mietanfrage request, MietanfrageStatus status, string? answer, int userId)
    {
        request.Status = status;
        request.Antwort = RentalRequestRules.Clean(answer);
        request.BearbeitetAm = DateTime.UtcNow;
        request.BearbeitetVonUserId = userId;
    }

    // Without names, purpose and contact, because the log is kept longer.
    private static void AddRentalRequestEntry(AuditService audit, string action, int userId, Mietanfrage request)
        => audit.Add(action, RentalRequestEntity, "Success", userId, request.Id.ToString(), request.InitiativeId, new
        {
            from = request.Von.ToString("yyyy-MM-dd HH:mm"),
            to = request.Bis.ToString("yyyy-MM-dd HH:mm"),
            vehicleId = request.FahrzeugId
        });

    private static Task SendDecisionQuietlyAsync(AppDbContext db, ILoggerFactory loggers, TripEmailNotificationService mails, Mietanfrage request)
        => SendQuietlyAsync(loggers, request, async () =>
        {
            var vehicle = await db.Fahrzeuge.AsNoTracking().FirstOrDefaultAsync(item => item.Id == request.FahrzeugId);
            await mails.SendRentalRequestDecidedEmailAsync(request, vehicle is null ? "nicht mehr vorhanden" : VehicleName(vehicle));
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
