using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Mappers;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Net.Mail;
/// <summary>
/// Enthält API-Endpunkte für Authentifizierung.
/// Aktuell wird hier der Login-Prozess implementiert.
/// </summary>
namespace BuergerbusAPI.Endpoints;

public static class AuthEndpoints
{
    // Anybody can call these endpoints, and the body is read before any limit per account applies.
    private static readonly RequestSizeLimitAttribute SmallRequest = new(16 * 1024);

    // The same answer for unknown, deactivated and not yet activated accounts.
    private const string LoginRejectedMessage = "Anmeldung nicht möglich. Bitte prüfe E-Mail-Adresse und Passwort.";

    // Belongs to no account. Only there so that checking a password takes equally long without one.
    private static string? substituteHash;

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/auth/login", async (
            LoginRequest request,
            HttpContext httpContext,
            AppDbContext db,
            IPasswordHasher<Benutzer> passwordHasher,
            JwtService jwtService,
            RefreshSessionService refreshSessions,
            AuthAttemptLimiter attempts,
            AuditService audit
        ) =>
        {
            if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
            {
                return Results.BadRequest("E-Mail oder Benutzername und Passwort sind erforderlich.");
            }

            var identifier = request.Email.Trim();
            var normalizedIdentifier = identifier.ToLowerInvariant();
            var connection = ClientConnection.Of(httpContext);

            if (attempts.Reject(AuthAttempt.Login, $"{connection} {normalizedIdentifier}") is { } tooManyAttempts)
            {
                return tooManyAttempts;
            }

            var user = await db.Benutzer
                .Include(u => u.Initiative)
                .Include(u => u.BenutzerRollen)
                    .ThenInclude(br => br.Rolle)
                .Include(u => u.Fahrer)
                .FirstOrDefaultAsync(u =>
                    u.Email.ToLower() == normalizedIdentifier
                    || u.Nutzername.ToLower() == normalizedIdentifier);

            substituteHash ??= passwordHasher.HashPassword(null!, Guid.NewGuid().ToString());
            // Without a password yet: the invitation was not used so far.
            var canLogIn = user is { Aktiv: true, PasswortHash.Length: > 0 };
            var tooManyAttemptsForAccount = canLogIn
                && (!attempts.IsAllowed(AuthAttempt.LoginAccountFromAddress, $"{connection} {user!.Id}")
                    || !attempts.IsAllowed(AuthAttempt.LoginAccount, $"{user!.Id}"));

            // Same answer and same work for every reason, otherwise the text or the response time would
            // reveal that the account exists.
            var passwordResult = passwordHasher.VerifyHashedPassword(user!,
                canLogIn ? user!.PasswortHash : substituteHash, request.Password);

            if (user is null || !canLogIn || tooManyAttemptsForAccount || passwordResult == PasswordVerificationResult.Failed)
            {
                await audit.WriteAsync("login", "Benutzer", "failed", user?.Id, user?.Id.ToString(), user?.InitiativeId, new { reason = tooManyAttemptsForAccount ? "too_many_attempts" : "invalid_credentials" });
                return Results.Text(
                    LoginRejectedMessage,
                    statusCode: StatusCodes.Status401Unauthorized
                );
            }

            if (passwordResult == PasswordVerificationResult.SuccessRehashNeeded)
            {
                // Unless a new password was saved after this one was checked.
                var checkedHash = user.PasswortHash;
                var renewedHash = passwordHasher.HashPassword(user, request.Password);
                await db.Benutzer.Where(u => u.Id == user.Id && u.PasswortHash == checkedHash)
                    .ExecuteUpdateAsync(set => set.SetProperty(u => u.PasswortHash, renewedHash));
            }

            // The browser has only one cookie. A logout would not reach the former login anymore.
            await refreshSessions.RevokeAsync(RefreshSessionService.ReadCookie(httpContext.Request), "login");

            var refresh = await refreshSessions.CreateAsync(user);
            var token = await jwtService.CreateTokenAsync(refresh.Session);
            refreshSessions.WriteCookie(httpContext.Response, refresh.Token, refresh.Session.ExpiresAtUtc);
            await audit.WriteAsync("RefreshSessionCreated", "RefreshSession", "success", user.Id, refresh.Session.Id.ToString(), user.InitiativeId);
            await audit.WriteAsync("login", "Benutzer", "success", user.Id, user.Id.ToString(), user.InitiativeId);

            return Results.Ok(new LoginResponseDto(
                true,
                "Login erfolgreich.",
                token,
                UserMapper.CreateUserProfile(user)));
        }).RequireRateLimiting("auth-login").WithMetadata(SmallRequest).AllowAnonymous().WorksAcrossInitiatives();

        app.MapPost("/api/v1/auth/refresh", async (HttpContext context, JwtService jwtService, RefreshSessionService refreshSessions, AuditService audit, CancellationToken ct) =>
        {
            var rotated = await refreshSessions.RotateAsync(RefreshSessionService.ReadCookie(context.Request), ct);
            if (rotated is null) { refreshSessions.DeleteCookie(context.Response); return Results.Unauthorized(); }
            refreshSessions.WriteCookie(context.Response, rotated.Value.Token, rotated.Value.New.ExpiresAtUtc);
            await audit.WriteAsync("RefreshSessionRotated", "RefreshSession", "success", rotated.Value.User.Id, rotated.Value.New.Id.ToString(), rotated.Value.User.InitiativeId, new { sessionId = rotated.Value.New.Id });
            return Results.Ok(new RefreshTokenResponseDto(await jwtService.CreateTokenAsync(rotated.Value.New, ct)));
        }).AllowAnonymous().WorksAcrossInitiatives();
        app.MapPost("/api/v1/auth/logout", async (HttpContext context, RefreshSessionService refreshSessions, AuditService audit, CancellationToken ct) =>
        {
            var ended = await refreshSessions.RevokeAsync(RefreshSessionService.ReadCookie(context.Request), "logout", ct);
            refreshSessions.DeleteCookie(context.Response);
            if (ended is not null) await audit.WriteAsync("Logout", "RefreshSession", "success", ended.UserId, ended.Id.ToString());
            return Results.NoContent();
        }).AllowAnonymous().WorksAcrossInitiatives();

        app.MapPost("/api/v1/auth/forgot-password", async (
            ForgotPasswordRequest request,
            HttpContext httpContext,
            AuthAttemptLimiter attempts,
            BackgroundWork background) =>
        {
            const string neutralResponse = "Falls ein Konto mit dieser E-Mail existiert, wurde eine E-Mail zum Zurücksetzen versendet.";

            var email = request.Email?.Trim();
            if (string.IsNullOrWhiteSpace(email))
            {
                return Results.BadRequest("E-Mail ist erforderlich.");
            }

            try
            {
                _ = new MailAddress(email);
            }
            catch
            {
                return Results.BadRequest("E-Mail ist ungültig.");
            }

            var normalizedEmail = email.ToLowerInvariant();

            if (attempts.Reject(AuthAttempt.ResetRequest, $"{ClientConnection.Of(httpContext)} {normalizedEmail}") is { } tooManyAttempts)
            {
                return tooManyAttempts;
            }

            // Looking for the account and preparing the mail takes time. Before the answer that would reveal
            // whether the account exists.
            _ = background.Start(services => SendResetLinkAsync(services, normalizedEmail));

            return Results.Ok(new { message = neutralResponse });
        }).RequireRateLimiting("auth-forgot-password").WithMetadata(SmallRequest).AllowAnonymous().WorksAcrossInitiatives();

        app.MapPost("/api/v1/auth/reset-password", async (
            ResetPasswordRequest request,
            AppDbContext db,
            IPasswordHasher<Benutzer> passwordHasher,
            RefreshSessionService refreshSessions,
            AuthAttemptLimiter attempts,
            AuditService audit) =>
        {
            if (string.IsNullOrWhiteSpace(request.Token))
            {
                return Results.BadRequest(PasswordResetTokenHelper.InvalidLinkMessage);
            }

            if (string.IsNullOrWhiteSpace(request.NewPassword))
            {
                return Results.BadRequest("Neues Passwort ist erforderlich.");
            }

            var newPassword = request.NewPassword;
            if (PasswordRules.Reject(newPassword) is { } tooWeak)
            {
                return Results.BadRequest(tooWeak);
            }

            var tokenHash = PasswordResetTokenHelper.HashToken(request.Token.Trim());

            if (attempts.Reject(AuthAttempt.Link, tokenHash) is { } tooManyAttempts)
            {
                return tooManyAttempts;
            }

            var userId = await db.PasswordResetTokens.Where(t => t.TokenHash == tokenHash).Select(t => t.UserId).FirstOrDefaultAsync();
            await using var transaction = await db.Database.BeginTransactionAsync();
            // Requests for the same account wait for each other here. Only the first one finds its link still open.
            await db.Database.ExecuteSqlAsync($"SELECT Id FROM Benutzer WHERE Id = {userId} FOR UPDATE");

            var resetToken = await db.PasswordResetTokens
                .Include(t => t.Benutzer)
                .FirstOrDefaultAsync(t => t.TokenHash == tokenHash);

            if (PasswordResetTokenHelper.GetRejection(resetToken, DateTime.UtcNow) is { } rejection)
            {
                return Results.BadRequest(rejection);
            }

            var user = resetToken!.Benutzer;
            if (user is null)
                return Results.Problem(statusCode: StatusCodes.Status500InternalServerError, title: "Inkonsistenter Passwort-Reset-Datensatz");
            if (!user.Aktiv)
                return Results.BadRequest(PasswordResetTokenHelper.InvalidLinkMessage);
            if (PasswordRules.Reject(newPassword, user) is { } tooPersonal)
                return Results.BadRequest(tooPersonal);
            user.PasswortHash = passwordHasher.HashPassword(user, newPassword);
            user.AktiviertAm ??= DateTime.UtcNow;
            user.AuthVersion++;
            await CloseOpenTokensAsync(db, user.Id);
            await refreshSessions.RevokeAllAsync(user.Id, "password_reset");

            await db.SaveChangesAsync();
            await audit.WriteAsync("password_reset", "Benutzer", "success", user.Id, user.Id.ToString(), user.InitiativeId);
            await transaction.CommitAsync();

            return Results.Ok(new { message = "Passwort wurde erfolgreich zurückgesetzt." });
        }).RequireRateLimiting("auth-reset-password").WithMetadata(SmallRequest).AllowAnonymous().WorksAcrossInitiatives();

        app.MapPost("/api/v1/auth/change-password", async (
            ChangePasswordRequest request,
            HttpContext httpContext,
            AppDbContext db,
            IPasswordHasher<Benutzer> passwordHasher,
            RefreshSessionService refreshSessions,
            JwtService jwtService,
            AuthAttemptLimiter attempts,
            AuditService audit) =>
        {
            var principal = httpContext.User;
            var currentUserId = AuthUtils.GetUserId(principal);

            if (!currentUserId.HasValue)
            {
                return Results.Unauthorized();
            }

            if (string.IsNullOrWhiteSpace(request.CurrentPassword))
            {
                return Results.BadRequest("Aktuelles Passwort ist erforderlich.");
            }

            if (string.IsNullOrWhiteSpace(request.NewPassword))
            {
                return Results.BadRequest("Neues Passwort ist erforderlich.");
            }

            var currentPassword = request.CurrentPassword;
            var newPassword = request.NewPassword;

            if (string.Equals(currentPassword, newPassword, StringComparison.Ordinal))
            {
                return Results.BadRequest("Neues Passwort darf nicht dem aktuellen Passwort entsprechen.");
            }

            var user = await db.Benutzer.FirstOrDefaultAsync(u => u.Id == currentUserId.Value);
            if (user is null || !user.Aktiv)
            {
                return Results.Unauthorized();
            }

            if (PasswordRules.Reject(newPassword, user) is { } tooWeak)
            {
                return Results.BadRequest(tooWeak);
            }

            if (attempts.Reject(AuthAttempt.PasswordChange, $"{user.Id}") is { } tooManyAttempts)
            {
                return tooManyAttempts;
            }

            var verificationResult = passwordHasher.VerifyHashedPassword(user, user.PasswortHash, currentPassword);
            if (verificationResult == PasswordVerificationResult.Failed)
            {
                return await RejectPasswordAsync();
            }

            await using var transaction = await db.Database.BeginTransactionAsync();
            // As in reset-password: first the account, then its links and sessions.
            await db.Database.ExecuteSqlAsync($"SELECT Id FROM Benutzer WHERE Id = {user.Id} FOR UPDATE");
            // Meanwhile the password can have been replaced, or the login has ended, for example because the initiative is gone.
            var stored = await db.Benutzer.AcrossInitiatives().AsNoTracking().Where(u => u.Id == user.Id)
                .Select(u => new { u.PasswortHash, u.AuthVersion }).FirstOrDefaultAsync();
            if (stored is not null && stored.PasswortHash != user.PasswortHash)
            {
                await transaction.RollbackAsync();
                return await RejectPasswordAsync();
            }

            if (stored?.AuthVersion != user.AuthVersion)
            {
                return Results.Unauthorized();
            }

            user.PasswortHash = passwordHasher.HashPassword(user, newPassword);
            user.GeaendertAm = DateTime.UtcNow;
            user.AuthVersion++;
            await CloseOpenTokensAsync(db, user.Id);
            // Every other login ends. This one goes on, but no longer than before.
            var login = Guid.TryParse(principal.FindFirst(JwtService.SessionClaim)?.Value, out var id) ? id : Guid.Empty;
            var renewed = await refreshSessions.ContinueLockedAsync(user, login, "password_changed");

            await db.SaveChangesAsync();
            await audit.WriteAsync("password_changed", "Benutzer", "success", user.Id, user.Id.ToString(), user.InitiativeId);
            // This also reads the roles, without which the token would allow nothing.
            var newToken = renewed is { } own ? await jwtService.CreateTokenAsync(own.Session) : null;
            await transaction.CommitAsync();

            if (renewed is { } goesOn)
            {
                refreshSessions.WriteCookie(httpContext.Response, goesOn.Token, goesOn.Session.ExpiresAtUtc);
            }

            return Results.Ok(new ChangePasswordResponse("Passwort wurde erfolgreich geändert.", newToken));

            async Task<IResult> RejectPasswordAsync()
            {
                await audit.WriteAsync("password_changed", "Benutzer", "failed", user.Id, user.Id.ToString(), user.InitiativeId, new { reason = "wrong_password" });
                return Results.BadRequest("Aktuelles Passwort ist falsch.");
            }
        })
        .Accepts<ChangePasswordRequest>("application/json")
        .Produces<ChangePasswordResponse>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized)
        .RequireAuthorization();

        if (app.ServiceProvider.GetRequiredService<IHostEnvironment>().IsDevelopment())
        {
            app.MapGet("/api/v1/test", (HttpContext httpContext) =>
        {
            var userName = httpContext.User.Identity?.Name;

            return Results.Ok(new
            {
                Message = "Du bist eingeloggt!",
                User = userName
            });
            }).RequireAuthorization();
        }

        return app;
    }

    private static async Task SendResetLinkAsync(IServiceProvider services, string normalizedEmail)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var user = await db.Benutzer.Include(u => u.Initiative).FirstOrDefaultAsync(u => u.Email.ToLower() == normalizedEmail);
        if (user is not { Aktiv: true }
            || !services.GetRequiredService<AuthAttemptLimiter>().IsAllowed(AuthAttempt.ResetRequestAccount, $"{user.Id}"))
        {
            return;
        }

        // Earlier links stay valid. Otherwise anybody could make the link useless that somebody else is
        // about to open, just by asking for another one.
        var token = PasswordResetTokenHelper.GenerateToken();
        db.PasswordResetTokens.Add(new PasswordResetToken
        {
            UserId = user.Id,
            TokenHash = PasswordResetTokenHelper.HashToken(token),
            Purpose = PasswordResetTokenPurpose.PasswordReset,
            ExpiresAt = DateTime.UtcNow.AddMinutes(PasswordResetTokenHelper.ResetLifetimeMinutes),
            CreatedAt = DateTime.UtcNow,
        });

        await db.SaveChangesAsync();

        var resetLink = PasswordResetTokenHelper.BuildResetLink(services.GetRequiredService<EmailSettings>().FrontendUrl, token);
        var rendered = await services.GetRequiredService<EmailTemplateService>().RenderAsync("PasswordReset", new PasswordResetTemplateContext(user.Nutzername, resetLink, PasswordResetTokenHelper.ResetLifetimeMinutes.ToString(), user.Initiative?.Name ?? "Bürgerbus", "Bürgerbus-Team"));
        await services.GetRequiredService<EmailOutboxService>().EnqueueAsync("PasswordReset", user.Email, user.Nutzername, rendered.Subject, rendered.Html, isUrgent: true, initiativeId: user.InitiativeId);
        await services.GetRequiredService<AuditService>().WriteAsync("password_reset_requested", "Benutzer", "success", user.Id, user.Id.ToString(), user.InitiativeId);
    }

    // Once the account has its own password, no earlier invitation or reset link may set another one.
    // Expired links cannot set one anyway and are left to the daily cleanup.
    private static async Task CloseOpenTokensAsync(AppDbContext db, int userId)
    {
        var now = DateTime.UtcNow;
        var openTokens = await db.PasswordResetTokens
            .Where(t => t.UserId == userId && t.UsedAt == null && t.ExpiresAt > now)
            .ToListAsync();
        openTokens.ForEach(t => t.UsedAt = now);
    }
}
