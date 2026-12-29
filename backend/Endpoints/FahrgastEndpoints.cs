using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Mappers;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// Enthält API-Endpunkte für Fahrgäste.
/// </summary>
namespace BuergerbusAPI.Endpoints;

public static class FahrgastEndpoints
{
    public static IEndpointRouteBuilder MapFahrgastEndpoints(this IEndpointRouteBuilder app)
    {
        // Alle Fahrgäste abrufen
        app.MapGet("/api/v1/passengers", async (
            HttpContext httpContext,
            AppDbContext db,
            int? initiativeId
        ) =>
        {
            var principal = httpContext.User;
            if (!AuthUtils.CanManagePassengers(principal))
            {
                return Results.Forbid();
            }

            var isAdmin = AuthUtils.IsAdmin(principal);
            var claimInitiativeId = AuthUtils.GetInitiativeId(principal);

            if (!isAdmin && !claimInitiativeId.HasValue)
            {
                return Results.Forbid();
            }

            if (!isAdmin && initiativeId.HasValue && claimInitiativeId.HasValue && initiativeId.Value != claimInitiativeId.Value)
            {
                return Results.Forbid();
            }

            // Admins use this management endpoint globally unless they explicitly
            // apply an initiative filter. Non-admins always resolve to their claim.
            var targetInitiativeId = isAdmin ? initiativeId : claimInitiativeId;

            var fahrgaeste = await db.Fahrgaeste
                .Include(f => f.Initiative)
                .AsNoTracking()
                .Where(f => !targetInitiativeId.HasValue || f.InitiativeId == targetInitiativeId.Value)
                .OrderBy(f => f.Nachname)
                .ThenBy(f => f.Vorname)
                .ToListAsync();

            var result = fahrgaeste
                .Select(FahrgastMapper.CreateFahrgast);

            return Results.Ok(result);
        })
        .RequireAuthorization();

        // Einzelnen Fahrgast abrufen
        app.MapGet("/api/v1/passengers/{id:int}", async (
            int id,
            HttpContext httpContext,
            AppDbContext db
        ) =>
        {
            var principal = httpContext.User;
            if (!AuthUtils.CanManagePassengers(principal))
            {
                return Results.Forbid();
            }

            var isAdmin = AuthUtils.IsAdmin(principal);
            var initiativeId = AuthUtils.GetInitiativeId(principal);
            if (!isAdmin && !initiativeId.HasValue)
            {
                return Results.Forbid();
            }

            var fahrgast = await db.Fahrgaeste
                .Include(f => f.Initiative)
                .AsNoTracking()
                .FirstOrDefaultAsync(f => f.Id == id);

            if (fahrgast is null)
            {
                return Results.NotFound("Fahrgast wurde nicht gefunden.");
            }

            if (!isAdmin && fahrgast.InitiativeId != initiativeId)
            {
                return Results.Forbid();
            }

            return Results.Ok(
                FahrgastMapper.CreateFahrgast(fahrgast)
            );
        })
        .RequireAuthorization();

        // Fahrgast erstellen
        app.MapPost("/api/v1/passengers", async (
            CreateFahrgastDto request,
            HttpContext httpContext,
            AppDbContext db,
            AuditService audit
        ) =>
        {
            var principal = httpContext.User;
            if (!AuthUtils.CanManagePassengers(principal))
            {
                return Results.Forbid();
            }

            if (RefuseInput(request) is { } invalid)
            {
                return invalid;
            }

            var isAdmin = AuthUtils.IsAdmin(principal);
            var claimInitiativeId = AuthUtils.GetInitiativeId(principal);

            int targetInitiativeId;
            if (isAdmin)
            {
                if (!request.InitiativeId.HasValue || request.InitiativeId.Value <= 0)
                {
                    return Results.BadRequest("Initiative muss angegeben werden.");
                }

                targetInitiativeId = request.InitiativeId.Value;
            }
            else
            {
                if (!claimInitiativeId.HasValue)
                {
                    return Results.BadRequest("Benutzer hat keine Initiative zugeordnet.");
                }

                if (request.InitiativeId.HasValue && request.InitiativeId.Value != claimInitiativeId.Value)
                {
                    return Results.Forbid();
                }

                targetInitiativeId = claimInitiativeId.Value;
            }

            var initiative = await db.Initiativen
                .AsNoTracking()
                .FirstOrDefaultAsync(i => i.Id == targetInitiativeId);

            if (initiative is null)
            {
                return Results.NotFound("Initiative wurde nicht gefunden.");
            }

            var fahrgast = new Fahrgast
            {
                Vorname = request.Vorname,
                Nachname = request.Nachname,
                Adresse = request.Adresse ?? string.Empty,
                Email = request.Email,
                Telefonnummer = request.Telefonnummer,
                Bemerkung = request.Bemerkung,
                Festnetznummer = request.Festnetznummer,
                Handynummer = request.Handynummer,
                Hinweise = request.Hinweise,
                AngelegtAm = DateTime.UtcNow,
                GeaendertAm = null,
                LetzteNutzung = DateTime.UtcNow,
                Aktiv = request.Aktiv,
                InitiativeId = targetInitiativeId
            };

            await using var transaction = await db.Database.BeginTransactionAsync();
            db.Fahrgaeste.Add(fahrgast);
            await db.SaveChangesAsync();
            await audit.WriteAsync("Created", "Passenger", "Success", AuthUtils.GetUserId(principal), fahrgast.Id.ToString(), fahrgast.InitiativeId);
            await transaction.CommitAsync();

            fahrgast.Initiative = initiative;

            return Results.Ok(
                FahrgastMapper.CreateFahrgast(fahrgast)
            );
        })
        .RequireAuthorization();


        app.MapPut("/api/v1/passengers/{id:int}", async (
            int id,
            CreateFahrgastDto request,
            HttpContext httpContext,
            AppDbContext db,
            AuditService audit,
            SystemSettingsService settings
        ) =>
        {
            var principal = httpContext.User;
            if (!AuthUtils.CanManagePassengers(principal))
            {
                return Results.Forbid();
            }

            var isAdmin = AuthUtils.IsAdmin(principal);
            var claimInitiativeId = AuthUtils.GetInitiativeId(principal);

            int targetInitiativeId;
            if (isAdmin)
            {
                if (!request.InitiativeId.HasValue || request.InitiativeId.Value <= 0)
                {
                    return Results.BadRequest("Initiative muss angegeben werden.");
                }

                targetInitiativeId = request.InitiativeId.Value;
            }
            else
            {
                if (!claimInitiativeId.HasValue)
                {
                    return Results.BadRequest("Benutzer hat keine Initiative zugeordnet.");
                }

                if (request.InitiativeId.HasValue && request.InitiativeId.Value != claimInitiativeId.Value)
                {
                    return Results.Forbid();
                }

                targetInitiativeId = claimInitiativeId.Value;
            }

            // Somebody may be deleting the passenger at this moment.
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT Id FROM Fahrgaeste WHERE Id = {id} FOR UPDATE");

            var fahrgast = await db.Fahrgaeste
                .Include(f => f.Initiative)
                .FirstOrDefaultAsync(f => f.Id == id);

            if (fahrgast is null)
            {
                return Results.NotFound("Fahrgast wurde nicht gefunden.");
            }

            if (!isAdmin && fahrgast.InitiativeId != claimInitiativeId)
            {
                return Results.Forbid();
            }

            // An older form still has the data.
            if (IsDeleted(fahrgast))
            {
                return Results.Conflict("Dieser Fahrgast wurde gelöscht und lässt sich nicht mehr ändern. Bitte lade die Seite neu.");
            }

            if (DataVersion.RefuseOutdated(request.Version, DataVersion.Of(fahrgast), "Dieser Fahrgast wurde inzwischen geändert.") is { } outdated)
            {
                return outdated;
            }

            if (RefuseInput(request, fahrgast) is { } invalid)
            {
                return invalid;
            }

            var initiative = await db.Initiativen
                .AsNoTracking()
                .FirstOrDefaultAsync(i => i.Id == targetInitiativeId);

            if (initiative is null)
            {
                return Results.NotFound("Initiative wurde nicht gefunden.");
            }

            if (targetInitiativeId != fahrgast.InitiativeId
                && await FahrtenEndpoints.RefuseMoveAsync(db, settings, "Der Fahrgast", fahrgast.InitiativeId,
                    ride => ride.Teilnehmer.Any(passenger => passenger.FahrgastId == id)) is { } refusal)
            {
                return refusal;
            }

            fahrgast.Vorname = request.Vorname ?? string.Empty;
            fahrgast.Nachname = request.Nachname ?? string.Empty;
            fahrgast.Adresse = request.Adresse ?? string.Empty;
            fahrgast.Email = request.Email;
            fahrgast.Telefonnummer = request.Telefonnummer;
            fahrgast.Bemerkung = request.Bemerkung;
            fahrgast.Festnetznummer = request.Festnetznummer;
            fahrgast.Handynummer = request.Handynummer;
            fahrgast.Hinweise = request.Hinweise;
            fahrgast.GeaendertAm = DateTime.UtcNow;
            fahrgast.InitiativeId = targetInitiativeId;
            // A ride in the future counts until then.
            if (!(fahrgast.LetzteNutzung > DateTime.UtcNow))
            {
                fahrgast.LetzteNutzung = DateTime.UtcNow;
            }
            fahrgast.Aktiv = request.Aktiv;

            if (audit.ChangedFields(fahrgast) is { Length: > 0 } changes)
            {
                audit.Add("Updated", "Passenger", "Success", AuthUtils.GetUserId(principal), id.ToString(), fahrgast.InitiativeId, new { changes });
            }

            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            fahrgast.Initiative = initiative;

            return Results.Ok(FahrgastMapper.CreateFahrgast(fahrgast));
        })
        .RequireAuthorization();

        // Fahrgast löschen
        app.MapDelete("/api/v1/passengers/{id:int}", async (
            int id,
            HttpContext httpContext,
            AppDbContext db,
            AuditService audit,
            SystemSettingsService settings,
            bool? confirmPlannedRides
        ) =>
        {
            var principal = httpContext.User;
            if (!AuthUtils.CanManagePassengers(principal))
            {
                return Results.Forbid();
            }

            var isAdmin = AuthUtils.IsAdmin(principal);
            var initiativeId = AuthUtils.GetInitiativeId(principal);
            if (!isAdmin && !initiativeId.HasValue)
            {
                return Results.Forbid();
            }

            // Somebody may be entering the passenger in a ride at this moment. That request locks the ride first
            // and then the passenger, so the order is the same here.
            await FahrtenEndpoints.LockRidesAsync(db, ride => ride.Teilnehmer.Any(passenger => passenger.FahrgastId == id),
                () => db.Database.ExecuteSqlAsync($"SELECT Id FROM Fahrgaeste WHERE Id = {id} FOR UPDATE"));

            var fahrgast = await db.Fahrgaeste
                .FirstOrDefaultAsync(f => f.Id == id);

            if (fahrgast is null)
            {
                return Results.NotFound("Fahrgast wurde nicht gefunden.");
            }

            if (!isAdmin && fahrgast.InitiativeId != initiativeId)
            {
                return Results.Forbid();
            }

            // Another page can still list them. What was entered in their rides since then stays.
            if (IsDeleted(fahrgast))
            {
                return Results.Ok("Fahrgast wurde deaktiviert und anonymisiert.");
            }

            if (await FahrtenEndpoints.AskAboutPlannedRidesAsync(db, settings, "Der Fahrgast", "Dort steht danach „Gelöschter Fahrgast“ ohne Adressen und Telefonnummern.",
                ride => ride.Teilnehmer.Any(passenger => passenger.FahrgastId == id), confirmPlannedRides == true) is { } question)
            {
                return question;
            }

            await SoftDeleteFahrgastAsync(id, fahrgast, db);
            // An older form still has the data that is deleted now.
            await FahrtenEndpoints.ChangeRidesAsync(db, audit, "PassengerDataDeleted", AuthUtils.GetUserId(principal),
                ride => ride.Teilnehmer.Any(passenger => passenger.FahrgastId == id), new FahrtenEndpoints.RideChange("Fahrgastdaten gelöscht"));
            // Without the name, which must not stay in the log longer than here.
            await audit.WriteAsync("Deleted", "Passenger", "Success", AuthUtils.GetUserId(principal), id.ToString(), fahrgast.InitiativeId);
            await db.Database.CommitTransactionAsync();

            return Results.Ok("Fahrgast wurde deaktiviert und anonymisiert.");
        })
        .RequireAuthorization();

        return app;
    }

    private static bool IsDeleted(Fahrgast fahrgast)
        => fahrgast is { Aktiv: false, Vorname: DeletedFirstName, Nachname: DeletedLastName, Adresse: "" };

    private static IResult? RefuseInput(CreateFahrgastDto request, Fahrgast? stored = null)
    {
        bool IsMissing(string? sent, string? before)
            => string.IsNullOrWhiteSpace(sent) && (stored is null || !string.IsNullOrWhiteSpace(before));

        if (IsMissing(request.Vorname, stored?.Vorname) || IsMissing(request.Nachname, stored?.Nachname))
            return Results.BadRequest("Vorname und Nachname sind erforderlich.");

        // With blanks at the end, because the texts are stored as they are sent.
        if (request.Hinweise?.Length > Fahrgast.MaxHinweiseLength)
            return Results.BadRequest($"Die Hinweise dürfen höchstens {Fahrgast.MaxHinweiseLength} Zeichen lang sein.");

        var tooLong = InputRules.RejectLength("Vorname", request.Vorname, InputRules.TextLength, stored?.Vorname)
            ?? InputRules.RejectLength("Nachname", request.Nachname, InputRules.TextLength, stored?.Nachname)
            ?? InputRules.RejectLength("Adresse", request.Adresse, InputRules.TextLength, stored?.Adresse)
            ?? InputRules.RejectLength("E-Mail", request.Email, InputRules.TextLength, stored?.Email)
            ?? InputRules.RejectLength("Telefonnummer", request.Telefonnummer, InputRules.TextLength, stored?.Telefonnummer)
            ?? InputRules.RejectLength("Festnetznummer", request.Festnetznummer, InputRules.TextLength, stored?.Festnetznummer)
            ?? InputRules.RejectLength("Handynummer", request.Handynummer, InputRules.TextLength, stored?.Handynummer)
            ?? InputRules.RejectLength("Bemerkungen", request.Bemerkung, InputRules.RemarkLength, stored?.Bemerkung);
        return tooLong is null ? null : Results.BadRequest(tooLong);
    }

    private const string DeletedFirstName = "Gelöschter";
    private const string DeletedLastName = "Fahrgast";

    private static async Task SoftDeleteFahrgastAsync(int fahrgastId, Fahrgast fahrgast, AppDbContext db)
    {
        fahrgast.Vorname = DeletedFirstName;
        fahrgast.Nachname = DeletedLastName;
        fahrgast.Adresse = string.Empty;
        fahrgast.Email = null;
        fahrgast.Telefonnummer = string.Empty;
        fahrgast.Bemerkung = null;
        fahrgast.Festnetznummer = null;
        fahrgast.Handynummer = null;
        fahrgast.Hinweise = null;
        fahrgast.Aktiv = false;
        fahrgast.GeaendertAm = DateTime.UtcNow;

        // The passenger may have moved. Rides of the former initiative must not keep personal data either.
        // Written directly, because a ride can have been changed since the passenger was locked.
        await db.Teilstrecken.AcrossInitiatives()
            .Where(segment => segment.FahrgastId == fahrgastId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(segment => segment.Abholadresse, string.Empty)
                .SetProperty(segment => segment.Zieladresse, string.Empty));
        await db.FahrtTeilnehmer.AcrossInitiatives()
            .Where(passenger => passenger.FahrgastId == fahrgastId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(passenger => passenger.Vorname, fahrgast.Vorname)
                .SetProperty(passenger => passenger.Nachname, fahrgast.Nachname)
                .SetProperty(passenger => passenger.Adresse, string.Empty)
                .SetProperty(passenger => passenger.Telefonnummer, string.Empty)
                .SetProperty(passenger => passenger.Hilfsmittel, (string?)null)
                .SetProperty(passenger => passenger.Festnetznummer, (string?)null)
                .SetProperty(passenger => passenger.Handynummer, (string?)null)
                .SetProperty(passenger => passenger.Hinweise, (string?)null));

        await db.SaveChangesAsync();
    }
}
