using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Mappers;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;
using System.Net.Mail;

namespace BuergerbusAPI.Endpoints;

public static partial class UserEndpoints
{
    private static void MapCreateUserEndpoint(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/users", async (
            CreateBenutzerRequest request,
            HttpContext httpContext,
            AppDbContext db,
            INotificationService notificationService,
            ILoggerFactory loggerFactory,
            AuditService audit
        ) =>
        {
            var logger = loggerFactory.CreateLogger("UserEndpoints");
            var principal = httpContext.User;
            var isAdmin = AuthUtils.IsAdmin(principal);
            var isDisponent = IsDisponentWithoutAdmin(principal);
            var requesterInitiativeId = AuthUtils.GetInitiativeId(principal);

            if (!AuthUtils.CanManageUsers(principal))
            {
                return Results.Forbid();
            }

            if (string.IsNullOrWhiteSpace(request.Name))
            {
                return Results.BadRequest("Name ist erforderlich.");
            }

            if (string.IsNullOrWhiteSpace(request.Email))
            {
                return Results.BadRequest("E-Mail ist erforderlich.");
            }

            if (request.RoleId <= 0)
            {
                return Results.BadRequest("Rolle ist erforderlich.");
            }

            if (request.InitiativeId <= 0)
            {
                return Results.BadRequest("Initiative ist erforderlich.");
            }

            var name = request.Name.Trim();
            var email = request.Email.Trim();

            try
            {
                _ = new MailAddress(email);
            }
            catch
            {
                return Results.BadRequest("E-Mail ist ungültig.");
            }

            var normalizedEmail = email.ToLowerInvariant();
            var normalizedUsername = name.ToLowerInvariant();

            var emailExists = await db.Benutzer
                .AnyAsync(u => u.Email.ToLower() == normalizedEmail);
            if (emailExists)
            {
                return Results.BadRequest("E-Mail ist bereits vergeben.");
            }

            var usernameExists = await db.Benutzer
                .AnyAsync(u => u.Nutzername.ToLower() == normalizedUsername);
            if (usernameExists)
            {
                return Results.BadRequest("Name ist bereits vergeben.");
            }

            var initiative = await db.Initiativen
                .FirstOrDefaultAsync(i => i.Id == request.InitiativeId);
            if (initiative is null)
            {
                return Results.NotFound("Initiative wurde nicht gefunden.");
            }

            var role = await db.Rollen
                .FirstOrDefaultAsync(r => r.Id == request.RoleId);
            if (role is null)
            {
                return Results.NotFound("Rolle wurde nicht gefunden.");
            }

            var normalizedRole = AuthUtils.NormalizeRole(role.Rollenname);
            if (normalizedRole is null)
            {
                return Results.BadRequest("Rolle ist ungültig.");
            }

            if (isDisponent)
            {
                if (!requesterInitiativeId.HasValue)
                {
                    return Results.Forbid();
                }

                if (request.InitiativeId != requesterInitiativeId.Value)
                {
                    return Results.Forbid();
                }

                if (string.Equals(normalizedRole, AuthUtils.AdminRole, StringComparison.OrdinalIgnoreCase))
                {
                    return Results.Forbid();
                }
            }

            await using var transaction = await db.Database.BeginTransactionAsync();

            var user = new Benutzer
            {
                Nutzername = name,
                Email = email,
                InitiativeId = initiative.Id,
                // No login until the person sets a password through the invitation.
                PasswortHash = "",
                Aktiv = true,
                AngelegtAm = DateTime.UtcNow,
                AktiveRolle = normalizedRole,
            };

            db.Benutzer.Add(user);
            await db.SaveChangesAsync();

            db.BenutzerRollen.Add(new BenutzerRolle
            {
                BenutzerId = user.Id,
                RolleId = role.Id,
            });

            if (string.Equals(normalizedRole, AuthUtils.FahrerRole, StringComparison.OrdinalIgnoreCase))
            {
                db.Fahrer.Add(new Fahrer
                {
                    BenutzerId = user.Id,
                    Aktiv = true,
                    AngelegtAm = DateTime.UtcNow,
                });
            }

            var inviteToken = AddInvitation(db, user.Id);

            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            var loadedUser = await db.Benutzer
                .Include(u => u.Initiative)
                .Include(u => u.BenutzerRollen)
                    .ThenInclude(br => br.Rolle)
                .Include(u => u.Fahrer)
                .FirstOrDefaultAsync(u => u.Id == user.Id);

            if (loadedUser is null)
            {
                return Results.Problem("Benutzer wurde angelegt, konnte aber nicht geladen werden.");
            }

            await audit.WriteAsync("Created", "User", "Success", AuthUtils.GetUserId(principal), loadedUser.Id.ToString(), loadedUser.InitiativeId, new
            {
                username = loadedUser.Nutzername,
                role = normalizedRole,
                driverProfileCreated = loadedUser.Fahrer is not null
            });

            try
            {
                await notificationService.SendUserCreatedEmailAsync(loadedUser, inviteToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Einladungs-E-Mail für Benutzer {UserId} konnte nicht versendet werden.", loadedUser.Id);
            }

            return Results.Created($"/api/v1/users/{loadedUser.Id}", UserMapper.CreateUserProfile(loadedUser));
        })
        .Accepts<CreateBenutzerRequest>("application/json")
        .Produces<UserProfileDto>(StatusCodes.Status201Created)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status404NotFound)
        .RequireAuthorization();
    }

    private static void MapSendInvitationAgainEndpoint(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/users/{id:int}/invitation", async (
            int id,
            HttpContext httpContext,
            AppDbContext db,
            INotificationService notificationService,
            AuditService audit
        ) =>
        {
            var principal = httpContext.User;
            if (!AuthUtils.CanManageUsers(principal))
            {
                return Results.Forbid();
            }

            var user = await db.Benutzer.FirstOrDefaultAsync(u => u.Id == id);
            if (user is null)
            {
                return Results.NotFound("Benutzer wurde nicht gefunden.");
            }

            if (!AuthUtils.IsAdmin(principal) && AuthUtils.GetInitiativeId(principal) != user.InitiativeId)
            {
                return Results.Forbid();
            }

            if (!user.Aktiv)
            {
                return Results.BadRequest("Das Konto ist deaktiviert.");
            }

            if (user.AktiviertAm is not null)
            {
                return Results.BadRequest("Das Konto ist bereits aktiviert.");
            }

            // Earlier invitations stay valid until they expire or the account becomes active,
            // so it does not matter which of the mails is opened.
            var inviteToken = AddInvitation(db, user.Id);
            await db.SaveChangesAsync();
            await notificationService.SendUserCreatedEmailAsync(user, inviteToken);
            await audit.WriteAsync("InvitationSentAgain", "User", "Success", AuthUtils.GetUserId(principal), user.Id.ToString(), user.InitiativeId, new { username = user.Nutzername });

            return Results.NoContent();
        })
        .Produces(StatusCodes.Status204NoContent)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status404NotFound)
        .RequireAuthorization();
    }

    private static string AddInvitation(AppDbContext db, int userId)
    {
        var token = PasswordResetTokenHelper.GenerateToken();
        db.PasswordResetTokens.Add(new PasswordResetToken
        {
            UserId = userId,
            TokenHash = PasswordResetTokenHelper.HashToken(token),
            Purpose = PasswordResetTokenPurpose.Invitation,
            ExpiresAt = DateTime.UtcNow.AddDays(PasswordResetTokenHelper.InvitationLifetimeDays),
            CreatedAt = DateTime.UtcNow,
        });
        return token;
    }

    private static void MapUpdateAndDeleteUserEndpoints(IEndpointRouteBuilder app)
    {
// -----------------------------------------------------------------------------
// Benutzerprofil aktualisieren
// - Allgemeine Profildaten speichern
// - Nutzername validieren (nicht leer, eindeutig)
// - Führerschein- und G25-Daten speichern
// - Optional Fahrer-Daten aktualisieren
// -----------------------------------------------------------------------------
        app.MapPut("/api/v1/users/{id:int}", async (
            int id,
            HttpContext httpContext,
            UpdateUserProfileRequest request,
            AppDbContext db,
            RefreshSessionService refreshSessions,
            AuditService audit
        ) =>
        {
            var principal = httpContext.User;
            var tokenUserId = AuthUtils.GetUserId(principal);
            var isOwnProfile = tokenUserId.HasValue && tokenUserId.Value == id;
            if (!AuthUtils.IsAdmin(principal))
            {
                if (!tokenUserId.HasValue || tokenUserId.Value != id)
                {
                    return Results.Forbid();
                }
            }

            var user = await db.Benutzer
                .Include(u => u.Initiative)
                .Include(u => u.BenutzerRollen)
                    .ThenInclude(br => br.Rolle)
                .Include(u => u.Fahrer)
                .FirstOrDefaultAsync(u => u.Id == id);

            if (user is null)
            {
                return Results.NotFound("Benutzer wurde nicht gefunden.");
            }
            var previousUsername = user.Nutzername;
            var previousActive = user.Aktiv;
            var previousDriverActive = user.Fahrer?.Aktiv;
            // Benutzername prüfen und sicherstellen, dass er eindeutig ist
            if (isOwnProfile && request.Aktiv.HasValue && request.Aktiv.Value != user.Aktiv)
            {
                return Results.BadRequest(request.Aktiv.Value
                    ? "Der Status des eigenen Kontos kann nicht geÃ¤ndert werden."
                    : "Das eigene Konto kann nicht deaktiviert werden.");
            }

            if (isOwnProfile
                && request.Fahrer?.Aktiv.HasValue == true
                && user.Fahrer is not null
                && request.Fahrer.Aktiv.Value != user.Fahrer.Aktiv)
            {
                return Results.BadRequest(request.Fahrer.Aktiv.Value
                    ? "Der Status des eigenen Fahrerprofils kann nicht geÃ¤ndert werden."
                    : "Das eigene Fahrerprofil kann nicht deaktiviert werden.");
            }

            if (string.IsNullOrWhiteSpace(request.Username))
            {
                return Results.BadRequest("Benutzername darf nicht leer sein.");
            }

            var normalizedUsername = request.Username.Trim().ToLowerInvariant();

            var usernameExists = await db.Benutzer.AnyAsync(b =>
                b.Id != id && b.Nutzername.ToLower() == normalizedUsername);

            if (usernameExists)
            {
                return Results.BadRequest("Benutzername ist bereits vergeben.");
            }
            // Allgemeine Profilfelder in das Benutzerobjekt übernehmen
            user.Vorname = request.Vorname;
            user.Nachname = request.Nachname;
            user.Nutzername = request.Username.Trim();
            user.Strasse = request.Strasse;
            user.Postleitzahl = request.Postleitzahl;
            user.Ort = request.Ort;
            user.Fuehrerscheinklasse = request.Fuehrerscheinklasse;
            user.LetzteG25 = request.LetzteG25;
            user.NaechsteG25 = request.NaechsteG25;
            user.Telefonnummer = request.Telefonnummer;
            user.Bemerkung = request.Bemerkung;
            if (request.Aktiv.HasValue)
            {
                if (user.Aktiv != request.Aktiv.Value)
                    user.AuthVersion++;
                user.Aktiv = request.Aktiv.Value;
            }

            user.GeaendertAm = DateTime.UtcNow;

            // Prüfen, ob der Benutzer die Rolle "Fahrer" besitzt
            var hasFahrerRole = user.BenutzerRollen.Any(br =>
                string.Equals(br.Rolle?.Rollenname, "fahrer", StringComparison.OrdinalIgnoreCase));

            if (request.Fahrer != null && hasFahrerRole)
            {
                if (user.Fahrer == null)
                {
                    // Falls notwendig, Fahrer-Datensatz automatisch anlegen
                    user.Fahrer = new Fahrer
                    {
                        BenutzerId = user.Id,
                        Aktiv = true,
                        AngelegtAm = DateTime.UtcNow
                    };
                }
                // Fahrerspezifische Zusatzdaten aktualisieren
                user.Fahrer.Bemerkung = request.Fahrer.Bemerkung;
                if (request.Fahrer.Aktiv.HasValue)
                {
                    user.Fahrer.Aktiv = request.Fahrer.Aktiv.Value;
                }
                user.Fahrer.GeaendertAm = DateTime.UtcNow;
            }

            // Änderungen dauerhaft in der Datenbank speichern
            await db.SaveChangesAsync();

            if (request.Aktiv.HasValue && user.Fahrer is not null)
            {
                user.Fahrer.Aktiv = user.Aktiv && hasFahrerRole;
                user.Fahrer.GeaendertAm = DateTime.UtcNow;
                await db.SaveChangesAsync();
            }

            if (request.Aktiv.HasValue)
            {
                await refreshSessions.RevokeAllAsync(user.Id, "user_status_changed");
            }

            var changedFields = new List<string>();
            if (!string.Equals(previousUsername, user.Nutzername, StringComparison.Ordinal)) changedFields.Add("Benutzername");
            if (previousActive != user.Aktiv) changedFields.Add("Kontostatus");
            if (request.Fahrer is not null) changedFields.Add("Fahrerprofil");
            if (changedFields.Count == 0) changedFields.Add("Profilangaben");
            if (changedFields.Count > 0)
            {
                await audit.WriteAsync(request.Fahrer is not null ? "DriverUpdated" : "Updated", request.Fahrer is not null ? "Driver" : "User", "Success", AuthUtils.GetUserId(principal), user.Id.ToString(), user.InitiativeId, new { username = user.Nutzername, changes = changedFields, driverActive = user.Fahrer?.Aktiv, previousDriverActive });
            }

            return Results.Ok(UserMapper.CreateUserProfile(user));
        })
        .Accepts<UpdateUserProfileRequest>("application/json")
        .Produces<UserProfileDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status404NotFound)
        .RequireAuthorization();

// -----------------------------------------------------------------------------
// Benutzerprofil löschen
// - Nur Admins dürfen fremde Profile löschen
// - Eigenes Profil darf nicht gelöscht werden
// - Von dem Benutzer angelegte Fahrten werden auf den ausführenden Admin umgehängt
// - Fahrer-Verknüpfungen werden vor dem Löschen gelöst
// -----------------------------------------------------------------------------
        app.MapDelete("/api/v1/users/{id:int}", async (
            int id,
            HttpContext httpContext,
            AppDbContext db,
            AuditService audit
        ) =>
        {
            var principal = httpContext.User;
            if (!AuthUtils.IsAdmin(principal))
            {
                return Results.Forbid();
            }

            var requesterUserId = AuthUtils.GetUserId(principal);
            if (!requesterUserId.HasValue)
            {
                return Results.Forbid();
            }

            if (requesterUserId.Value == id)
            {
                return Results.BadRequest("Das eigene Profil kann nicht gelöscht werden.");
            }

            var user = await db.Benutzer
                .Include(u => u.Fahrer)
                .FirstOrDefaultAsync(u => u.Id == id);

            if (user is null)
            {
                return Results.NotFound("Benutzer wurde nicht gefunden.");
            }

            var auditUsername = user.Nutzername;
            var auditInitiativeId = user.InitiativeId;

            if (user.Fahrer is not null)
            {
                await db.Fahrten
                    .Where(f => f.FahrerId == user.Fahrer.Id)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(f => f.FahrerId, (int?)null));
            }

            await db.Fahrten
                .Where(f => f.AngelegtVonUserId == id)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(f => f.AngelegtVonUserId, requesterUserId.Value));

            db.Benutzer.Remove(user);
            await db.SaveChangesAsync();
            await audit.WriteAsync("Deleted", "User", "Success", requesterUserId, id.ToString(), auditInitiativeId, new { username = auditUsername });

            return Results.NoContent();
        })
        .Produces(StatusCodes.Status204NoContent)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status404NotFound)
        .RequireAuthorization("AdminOnly");
    }
}
