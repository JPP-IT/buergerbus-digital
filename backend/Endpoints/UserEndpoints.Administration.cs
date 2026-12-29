using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Mappers;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Endpoints;

public static partial class UserEndpoints
{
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

            // Locked before anything is read, so that all of it is as it is now. The rules come first, as when deleting.
            await using var transaction = await db.Database.BeginTransactionAsync();
            await LockAccountRulesAsync(db);
            await db.Database.ExecuteSqlAsync($"SELECT Id FROM Benutzer WHERE Id = {id} FOR UPDATE");
            if (!await IsStillLoggedInAsync(db, principal))
            {
                return Results.Unauthorized();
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

            // The disposition may have changed the contact data under "Fahrerinfos", or the person in the own profile (F13).
            if (DataVersion.RefuseOutdated(request.Version, DataVersion.Of(user), "Diese Angaben wurden inzwischen geändert.") is { } outdated)
            {
                return outdated;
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

            var farAway = InputRules.RejectDate("Letzte G25", request.LetzteG25, user.LetzteG25)
                ?? InputRules.RejectDate("Nächste G25", request.NaechsteG25, user.NaechsteG25);
            if (farAway is not null)
            {
                return Results.BadRequest(farAway);
            }

            if (user.Aktiv && request.Aktiv == false
                && user.BenutzerRollen.Any(br => string.Equals(br.Rolle?.Rollenname, AuthUtils.AdminRole, StringComparison.OrdinalIgnoreCase))
                && !await HasOtherAdminAsync(db, id))
            {
                return Results.BadRequest(LastAdminMessage);
            }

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

            if (previousDriverActive == true && user.Fahrer is { Aktiv: false } blocked)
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
            AuditService audit,
            EmailOutboxService mails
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
            // Only now: a mail to them that was just being made is stored by then, and whoever makes one takes the locks in this order.
            await mails.ForgetRecipientAsync(user.Email);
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
