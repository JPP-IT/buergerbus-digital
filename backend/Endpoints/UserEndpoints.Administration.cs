using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Mappers;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Text;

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
            AuthAttemptLimiter attempts,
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

            if ((InputRules.RejectLength("Name", name, InputRules.UsernameLength) ?? InputRules.RejectEmail(email)) is { } refusal)
            {
                return Results.BadRequest(refusal);
            }

            var normalizedEmail = email.ToLowerInvariant();
            var normalizedUsername = name.ToLowerInvariant();

            await using var transaction = await db.Database.BeginTransactionAsync();
            await LockAccountRulesAsync(db);
            if (!await IsStillLoggedInAsync(db, principal))
            {
                return Results.Unauthorized();
            }

            var emailExists = await IsLoginNameInUseAsync(db, normalizedEmail);
            if (emailExists)
            {
                return Results.BadRequest("E-Mail ist bereits vergeben.");
            }

            if (IsEmailOfAnotherPerson(name, email))
            {
                return Results.BadRequest(NameIsOtherEmailMessage);
            }

            var usernameExists = await IsLoginNameInUseAsync(db, normalizedUsername);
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

            if (attempts.Reject(AuthAttempt.InvitationSender, $"{AuthUtils.GetUserId(principal)}") is { } tooMany)
            {
                return tooMany;
            }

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

            if (!await TryInviteAsync(db, notificationService, logger, user))
            {
                return Results.Problem("Die Einladung konnte nicht erzeugt werden. Das Konto wurde nicht angelegt.");
            }

            var loadedUser = await db.Benutzer
                .Include(u => u.Initiative)
                .Include(u => u.BenutzerRollen)
                    .ThenInclude(br => br.Rolle)
                .Include(u => u.Fahrer)
                .FirstOrDefaultAsync(u => u.Id == user.Id);

            if (loadedUser is null)
            {
                return Results.Problem("Das Konto konnte nicht angelegt werden.");
            }

            await audit.WriteAsync("Created", "User", "Success", AuthUtils.GetUserId(principal), loadedUser.Id.ToString(), loadedUser.InitiativeId, new
            {
                username = loadedUser.Nutzername,
                role = normalizedRole,
                driverProfileCreated = loadedUser.Fahrer is not null
            });

            await transaction.CommitAsync();

            return Results.Created($"/api/v1/users/{loadedUser.Id}", UserMapper.CreateUserProfile(loadedUser));
        })
        .Accepts<CreateBenutzerRequest>("application/json")
        .Produces<UserProfileDto>(StatusCodes.Status201Created)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status500InternalServerError)
        .RequireAuthorization();
    }

    // Names and admins are counted before saving. Whoever does that takes this lock first and keeps it until the commit.
    // So does everybody who changes an account: the entry in the log needs the own one too, and two admins who change
    // each other would wait for each other.
    internal static Task LockAccountRulesAsync(AppDbContext db)
        => db.Database.ExecuteSqlAsync($"SELECT Id FROM Rollen ORDER BY Id FOR UPDATE");

    // Asked again after waiting for that lock: somebody may just have taken the role away that allows the request, or
    // blocked or deleted the account.
    internal static async Task<bool> IsStillLoggedInAsync(AppDbContext db, ClaimsPrincipal principal)
    {
        var id = AuthUtils.GetUserId(principal);
        var version = await db.Benutzer.AcrossInitiatives().Where(user => user.Id == id && user.Aktiv).Select(user => (int?)user.AuthVersion).FirstOrDefaultAsync();
        return version is not null && principal.FindFirstValue("authVersion") == $"{version}";
    }

    private const string LastAdminMessage = "Es muss immer einen aktiven Admin geben. Eingeladene zählen erst, wenn sie ihr Passwort gesetzt haben.";

    // Without an admin nobody could give the role to anyone again. Whoever is only invited cannot log in yet (see UserMapper.IsInvited).
    private static Task<bool> HasOtherAdminAsync(AppDbContext db, int userId)
        => db.Benutzer.AcrossInitiatives().AnyAsync(other => other.Id != userId && other.Aktiv && (other.AktiviertAm != null || other.PasswortHash != "")
            && other.BenutzerRollen.Any(br => br.Rolle!.Rollenname == AuthUtils.AdminRole));

    // The login accepts e-mail or name, so neither may occur in another account of any initiative.
    private static Task<bool> IsLoginNameInUseAsync(AppDbContext db, string normalizedName, int? exceptUserId = null)
        => db.Benutzer.AcrossInitiatives().AnyAsync(u => u.Id != exceptUserId
            && (u.Email.ToLower() == normalizedName || u.Nutzername.ToLower() == normalizedName));

    private const string NameIsOtherEmailMessage = "Der Name darf kein @ enthalten, außer er ist die E-Mail-Adresse dieses Kontos.";

    // Refused before the search, so that the answer does not tell whether the address has an account.
    // Normalized, because the database treats other forms of the @ sign as the same.
    private static bool IsEmailOfAnotherPerson(string name, string ownEmail)
        => name.Normalize(NormalizationForm.FormKC).Contains('@') && !string.Equals(name, ownEmail, StringComparison.OrdinalIgnoreCase);

    private static void MapSendInvitationAgainEndpoint(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/users/{id:int}/invitation", async (
            int id,
            HttpContext httpContext,
            AppDbContext db,
            INotificationService notificationService,
            ILoggerFactory loggerFactory,
            AuthAttemptLimiter attempts,
            AuditService audit
        ) =>
        {
            var principal = httpContext.User;
            if (!AuthUtils.CanManageUsers(principal))
            {
                return Results.Forbid();
            }

            // Before the account is read: it moves when its initiative is deleted.
            await using var transaction = await db.Database.BeginTransactionAsync();
            await LockAccountRulesAsync(db);
            if (!await IsStillLoggedInAsync(db, principal))
            {
                return Results.Unauthorized();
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

            if (!UserMapper.IsInvited(user))
            {
                return Results.BadRequest("Das Konto ist bereits aktiviert.");
            }

            if ((attempts.Reject(AuthAttempt.Invitation, $"{id}")
                ?? attempts.Reject(AuthAttempt.InvitationSender, $"{AuthUtils.GetUserId(principal)}")) is { } tooMany)
            {
                return tooMany;
            }

            // Earlier invitations stay valid until they expire or the account becomes active,
            // so it does not matter which of the mails is opened.
            if (!await TryInviteAsync(db, notificationService, loggerFactory.CreateLogger("UserEndpoints"), user))
            {
                return Results.Problem("Die Einladung konnte nicht erzeugt werden.");
            }

            await audit.WriteAsync("InvitationSentAgain", "User", "Success", AuthUtils.GetUserId(principal), user.Id.ToString(), user.InitiativeId, new { username = user.Nutzername });
            await transaction.CommitAsync();

            return Results.NoContent();
        })
        .Produces(StatusCodes.Status204NoContent)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status500InternalServerError)
        .RequireAuthorization();
    }

    // Runs inside the caller's transaction: link and mail are saved together or not at all.
    private static async Task<bool> TryInviteAsync(AppDbContext db, INotificationService notificationService, ILogger logger, Benutzer user)
    {
        var token = PasswordResetTokenHelper.GenerateToken();
        db.PasswordResetTokens.Add(new PasswordResetToken
        {
            UserId = user.Id,
            TokenHash = PasswordResetTokenHelper.HashToken(token),
            Purpose = PasswordResetTokenPurpose.Invitation,
            ExpiresAt = DateTime.UtcNow.AddDays(PasswordResetTokenHelper.InvitationLifetimeDays),
            CreatedAt = DateTime.UtcNow,
        });

        try
        {
            await db.SaveChangesAsync();
            await notificationService.SendUserCreatedEmailAsync(user, token);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Einladung für Benutzer {UserId} konnte nicht erzeugt werden.", user.Id);
            return false;
        }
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
            var previousActive = user.Aktiv;
            var previousDriverActive = user.Fahrer?.Aktiv;
            // Benutzername prüfen und sicherstellen, dass er eindeutig ist
            if (isOwnProfile && request.Aktiv.HasValue && request.Aktiv.Value != user.Aktiv)
            {
                return Results.BadRequest(request.Aktiv.Value
                    ? "Der Status des eigenen Kontos kann nicht geändert werden."
                    : "Das eigene Konto kann nicht deaktiviert werden.");
            }

            if (isOwnProfile
                && request.Fahrer?.Aktiv.HasValue == true
                && user.Fahrer is not null
                && request.Fahrer.Aktiv.Value != user.Fahrer.Aktiv)
            {
                return Results.BadRequest(request.Fahrer.Aktiv.Value
                    ? "Der Status des eigenen Fahrerprofils kann nicht geändert werden."
                    : "Das eigene Fahrerprofil kann nicht deaktiviert werden.");
            }

            if (string.IsNullOrWhiteSpace(request.Username))
            {
                return Results.BadRequest("Benutzername darf nicht leer sein.");
            }

            var username = request.Username.Trim();

            await using var transaction = await db.Database.BeginTransactionAsync();
            await LockAccountRulesAsync(db);
            if (!await IsStillLoggedInAsync(db, principal))
            {
                return Results.Unauthorized();
            }

            // Only a new name is checked, so accounts with a former name can still be saved.
            if (!string.Equals(username, user.Nutzername, StringComparison.OrdinalIgnoreCase))
            {
                if (InputRules.RejectLength("Benutzername", username, InputRules.UsernameLength) is { } nameTooLong)
                {
                    return Results.BadRequest(nameTooLong);
                }

                if (IsEmailOfAnotherPerson(username, user.Email))
                {
                    return Results.BadRequest(NameIsOtherEmailMessage);
                }

                if (await IsLoginNameInUseAsync(db, username.ToLowerInvariant(), exceptUserId: id))
                {
                    return Results.BadRequest("Benutzername ist bereits vergeben.");
                }
            }

            // The page has one input for both remarks, so either of the stored ones counts as unchanged.
            string?[] storedRemarks = [user.Bemerkung, user.Fahrer?.Bemerkung];
            var tooLong = InputRules.RejectLength("Vorname", request.Vorname, InputRules.TextLength, user.Vorname)
                ?? InputRules.RejectLength("Nachname", request.Nachname, InputRules.TextLength, user.Nachname)
                ?? InputRules.RejectLength("Straße", request.Strasse, InputRules.TextLength, user.Strasse)
                ?? InputRules.RejectLength("Postleitzahl", request.Postleitzahl, InputRules.ShortTextLength, user.Postleitzahl)
                ?? InputRules.RejectLength("Ort", request.Ort, InputRules.TextLength, user.Ort)
                ?? InputRules.RejectLength("Führerscheinklasse", request.Fuehrerscheinklasse, InputRules.ShortTextLength, user.Fuehrerscheinklasse)
                ?? InputRules.RejectLength("Telefonnummer", request.Telefonnummer, InputRules.ShortTextLength, user.Telefonnummer)
                ?? InputRules.RejectLength("Bemerkung", request.Bemerkung, InputRules.RemarkLength, storedRemarks)
                ?? InputRules.RejectLength("Bemerkung zum Fahrerprofil", request.Fahrer?.Bemerkung, InputRules.RemarkLength, storedRemarks);
            if (tooLong is not null)
            {
                return Results.BadRequest(tooLong);
            }

            if (user.Aktiv && request.Aktiv == false
                && user.BenutzerRollen.Any(br => string.Equals(br.Rolle?.Rollenname, AuthUtils.AdminRole, StringComparison.OrdinalIgnoreCase))
                && !await HasOtherAdminAsync(db, id))
            {
                return Results.BadRequest(LastAdminMessage);
            }

            // Somebody may be deleting the account at this moment. The rules are locked before it, as when deleting.
            if ((await db.Database.SqlQuery<int>($"SELECT Id FROM Benutzer WHERE Id = {id} FOR UPDATE").ToListAsync()).Count == 0)
            {
                return Results.NotFound("Benutzer wurde nicht gefunden.");
            }

            // Somebody else may have blocked the driver while this request was waiting, and has told the disposition then.
            var wasStillActive = await db.Fahrer.AnyAsync(driver => driver.BenutzerId == id && driver.Aktiv);

            // Allgemeine Profilfelder in das Benutzerobjekt übernehmen
            user.Vorname = request.Vorname;
            user.Nachname = request.Nachname;
            user.Nutzername = username;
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

            // The driver profile follows a change of the account status. Saving without such a change
            // must not switch it on again, and a blocked account never has an active one.
            if (user.Fahrer is not null)
            {
                var statusChanged = previousActive != user.Aktiv;
                var driverActive = user.Aktiv && hasFahrerRole && (statusChanged || user.Fahrer.Aktiv);
                if (user.Fahrer.Aktiv != driverActive)
                {
                    user.Fahrer.Aktiv = driverActive;
                    user.Fahrer.GeaendertAm = DateTime.UtcNow;
                }
            }

            // Änderungen dauerhaft in der Datenbank speichern, nur zusammen mit dem Protokolleintrag
            var changes = audit.ChangedFields(user, user.Fahrer).ToList();
            if (user.Fahrer?.Id == 0 && !changes.Contains("Fahrerprofil"))
            {
                changes.Add("Fahrerprofil");
            }

            if (changes.Count > 0)
            {
                audit.Add(request.Fahrer is not null ? "DriverUpdated" : "Updated", request.Fahrer is not null ? "Driver" : "User", "Success", AuthUtils.GetUserId(principal), user.Id.ToString(), user.InitiativeId, new { username = user.Nutzername, changes, active = user.Aktiv, driverActive = user.Fahrer?.Aktiv, previousDriverActive });
            }

            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            if (previousActive != user.Aktiv)
            {
                await refreshSessions.RevokeAllAsync(user.Id, "user_status_changed");
            }

            if (previousDriverActive == true && wasStillActive && user.Fahrer is { Aktiv: false } blocked)
            {
                await FahrtenEndpoints.TellDriverIsBlockedAsync(httpContext, blocked.Id);
            }

            return Results.Ok(UserMapper.CreateUserProfile(user));
        })
        .Accepts<UpdateUserProfileRequest>("application/json")
        .Produces<UserProfileDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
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

            // The rides stay without a driver, which is a change of them like any other. Then they are open again.
            var driverId = user.Fahrer?.Id;
            await FahrtenEndpoints.LockRidesAsync(db,
                ride => ride.AngelegtVonUserId == id || ride.GeaendertVonUserId == id || (driverId != null && ride.FahrerId == driverId),
                async () =>
                {
                    await LockAccountRulesAsync(db);
                    await db.Database.ExecuteSqlAsync($"SELECT Id FROM Benutzer WHERE Id = {id} FOR UPDATE");
                    // Waits for an assignment of this driver that is not finished yet.
                    await db.Database.ExecuteSqlAsync($"SELECT Id FROM Fahrer WHERE BenutzerId = {id} FOR UPDATE");
                });
            if (!await IsStillLoggedInAsync(db, principal))
            {
                return Results.Unauthorized();
            }

            if (!await db.Benutzer.AnyAsync(u => u.Id == id))
            {
                return Results.NotFound("Benutzer wurde nicht gefunden.");
            }

            // Also if this admin has just been deleted by the other one.
            if (!await HasOtherAdminAsync(db, id))
            {
                return Results.BadRequest(LastAdminMessage);
            }

            // Before any ride is loaded: one that still belongs to the account would be deleted with it.
            await db.Fahrten
                .Where(f => f.AngelegtVonUserId == id)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(f => f.AngelegtVonUserId, requesterUserId.Value));

            List<FahrtenEndpoints.StoredChange> reopened = [];
            if (driverId.HasValue)
            {
                reopened = await FahrtenEndpoints.ChangeRidesAsync(db, audit, "DriverRemoved", requesterUserId, ride => ride.FahrerId == driverId,
                    new FahrtenEndpoints.RideChange("Fahrer", AltFahrerId: driverId), ride => ride.FahrerId = null);
            }

            db.Benutzer.Remove(user);
            await db.SaveChangesAsync();
            await audit.WriteAsync("Deleted", "User", "Success", requesterUserId, id.ToString(), auditInitiativeId, new { username = auditUsername });
            await db.Database.CommitTransactionAsync();

            await FahrtenEndpoints.TellAboutAsync(httpContext, reopened, FahrtenEndpoints.DriverDeleted);
            return Results.NoContent();
        })
        .Produces(StatusCodes.Status204NoContent)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status404NotFound)
        .RequireAuthorization("AdminOnly");
    }
}
