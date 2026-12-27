using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Mappers;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.EntityFrameworkCore;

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
}
