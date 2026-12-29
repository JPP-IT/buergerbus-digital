using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using BuergerbusAPI.Models;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;
using System.Data;
using System.Security.Claims;

namespace BuergerbusAPI.Endpoints;

public static class AdminNotificationEndpoints
{
    public static IEndpointRouteBuilder MapAdminNotificationEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/admin/notifications", async (AppDbContext db, CancellationToken ct) =>
        {
            var items = await db.AdminNotifications.AsNoTracking().OrderByDescending(x => x.CreatedAtUtc)
                .Select(x => new AdminNotificationDto(x.Id, x.Title, x.Message, x.Audience, x.InitiativeId, null, x.Priority, x.ValidFromUtc, x.ValidUntilUtc, x.IsActive, x.CreatedAtUtc, x.UpdatedAtUtc)).ToListAsync(ct);
            return Results.Ok(items);
        }).RequireAuthorization("AdminOnly");
        app.MapGet("/api/v1/admin/notifications/{id:guid}", async (Guid id, AppDbContext db, CancellationToken ct) =>
        {
            var x = await db.AdminNotifications.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
            return x is null ? Results.NotFound() : Results.Ok(ToDto(x));
        }).RequireAuthorization("AdminOnly");
        app.MapPost("/api/v1/admin/notifications", async (AdminNotificationRequestDto request, HttpContext ctx, AppDbContext db, AuditService audit, CancellationToken ct) =>
        {
            if (!TryValidate(request, out var error)) return Results.BadRequest(error);
            if (!int.TryParse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Results.Forbid();
            if (request.InitiativeId.HasValue && !await db.Initiativen.AnyAsync(x => x.Id == request.InitiativeId, ct)) return Results.BadRequest("Die Initiative existiert nicht.");
            var item = new AdminNotification { Id = Guid.NewGuid(), Title = request.Title!.Trim(), Message = request.Message!.Trim(), Audience = request.Audience, InitiativeId = request.InitiativeId, Priority = request.Priority, ValidFromUtc = request.ValidFromUtc, ValidUntilUtc = request.ValidUntilUtc, IsActive = request.IsActive, CreatedByUserId = userId, CreatedAtUtc = DateTime.UtcNow };
            db.AdminNotifications.Add(item); await db.SaveChangesAsync(ct); await audit.WriteAsync("AdminNotificationCreated", "AdminNotification", "success", userId, item.Id.ToString(), item.InitiativeId, new { item.Audience, item.Priority, item.IsActive }); return Results.Created($"/api/v1/admin/notifications/{item.Id}", ToDto(item));
        }).RequireAuthorization("AdminOnly");
        app.MapPut("/api/v1/admin/notifications/{id:guid}", async (Guid id, AdminNotificationRequestDto request, HttpContext ctx, AppDbContext db, AuditService audit, CancellationToken ct) =>
        {
            if (!TryValidate(request, out var error)) return Results.BadRequest(error); var item = await db.AdminNotifications.FirstOrDefaultAsync(x => x.Id == id, ct); if (item is null) return Results.NotFound(); if (!int.TryParse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Results.Forbid(); if (request.InitiativeId.HasValue && !await db.Initiativen.AnyAsync(x => x.Id == request.InitiativeId, ct)) return Results.BadRequest("Die Initiative existiert nicht.");
            item.Title=request.Title!.Trim(); item.Message=request.Message!.Trim(); item.Audience=request.Audience; item.InitiativeId=request.InitiativeId; item.Priority=request.Priority; item.ValidFromUtc=request.ValidFromUtc; item.ValidUntilUtc=request.ValidUntilUtc; item.IsActive=request.IsActive; item.UpdatedAtUtc=DateTime.UtcNow; item.UpdatedByUserId=userId; await db.SaveChangesAsync(ct); await audit.WriteAsync("AdminNotificationUpdated","AdminNotification","success",userId,item.Id.ToString(),item.InitiativeId,new { item.Audience,item.Priority,item.IsActive }); return Results.Ok(ToDto(item));
        }).RequireAuthorization("AdminOnly");
        app.MapMethods("/api/v1/admin/notifications/{id:guid}/{state}", new[] { "PATCH" }, async (Guid id, string state, HttpContext ctx, AppDbContext db, AuditService audit, CancellationToken ct) =>
        {
            if (state is not ("activate" or "deactivate")) return Results.NotFound(); var item=await db.AdminNotifications.FirstOrDefaultAsync(x=>x.Id==id,ct); if(item is null)return Results.NotFound(); if(!int.TryParse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier),out var userId))return Results.Forbid(); item.IsActive=state=="activate";item.UpdatedAtUtc=DateTime.UtcNow;item.UpdatedByUserId=userId;await db.SaveChangesAsync(ct);await audit.WriteAsync(item.IsActive?"AdminNotificationActivated":"AdminNotificationDeactivated","AdminNotification","success",userId,item.Id.ToString(),item.InitiativeId,new { item.IsActive });return Results.Ok(ToDto(item));
        }).RequireAuthorization("AdminOnly");
        app.MapGet("/api/v1/admin/broadcast-emails/recipients", async (HttpContext httpContext, INotificationService notificationService, CancellationToken ct) =>
            MayBroadcast(httpContext.User, out var onlyInitiativeId)
                ? Results.Ok(await notificationService.GetBroadcastRecipientsAsync(onlyInitiativeId, ct))
                : Results.Forbid())
        .RequireAuthorization();

        app.MapPost("/api/v1/admin/broadcast-emails", async (
            SendBroadcastNotificationRequest request,
            HttpContext httpContext,
            AppDbContext db,
            INotificationService notificationService,
            ILoggerFactory loggerFactory,
            AuditService audit) =>
        {
            if (!MayBroadcast(httpContext.User, out var onlyInitiativeId) || AuthUtils.GetUserId(httpContext.User) is not { } currentUserId)
            {
                return Results.Forbid();
            }

            if (onlyInitiativeId is not null && request.InitiativeIds?.Any(id => id != onlyInitiativeId) == true)
            {
                return Results.Forbid();
            }

            var subject = request.Subject?.Trim();
            var message = request.Message?.Trim();
            var type = request.Type?.Trim();

            if (string.IsNullOrWhiteSpace(subject))
            {
                return Results.BadRequest("Betreff ist erforderlich.");
            }

            if (string.IsNullOrWhiteSpace(message))
            {
                return Results.BadRequest("Nachricht ist erforderlich.");
            }

            if (string.IsNullOrWhiteSpace(type))
            {
                return Results.BadRequest("Typ ist erforderlich.");
            }

            var tooLong = InputRules.RejectLength("Betreff", subject, InputRules.TitleLength)
                ?? InputRules.RejectLength("Nachricht", message, InputRules.MessageLength)
                ?? InputRules.RejectLength("Typ", type, InputRules.ShortTextLength);
            if (tooLong is not null)
            {
                return Results.BadRequest(tooLong);
            }

            if (!NotificationService.BroadcastTypes.Contains(type))
            {
                return Results.BadRequest("Typ ist ungültig.");
            }

            if (request.Id == Guid.Empty)
            {
                return Results.BadRequest("Id ist ungültig.");
            }

            request = request with { Subject = subject, Message = message, Type = type };
            // The answer to the first try was lost on its way. Everybody has the mail already or is waiting for it.
            if (await notificationService.FindRepeatedAsync(request, currentUserId) is { } alreadyQueued)
            {
                return Results.Ok(alreadyQueued);
            }

            request = request with { Id = request.Id ?? Guid.NewGuid() };
            try
            {
                // All mails and the entry in the log are saved together or not at all, so that sending
                // again after a failure reaches nobody twice.
                await using var transaction = await db.Database.BeginTransactionAsync();
                var result = await notificationService.SendBroadcastAsync(request, currentUserId, onlyInitiativeId);

                await audit.WriteAsync("BroadcastEmailQueued", "EmailDelivery", "success", currentUserId, result.NotificationId.ToString(), onlyInitiativeId,
                    metadata: new { Type = type, result.RecipientCount });
                await transaction.CommitAsync();

                return Results.Ok(result);
            }
            catch (Exception ex)
            {
                // What could not be saved is still waiting here and would stop the entry about the failure as well.
                db.ChangeTracker.Clear();
                // Without an inner exception it is a refusal by the service and not a failure of the database.
                var isRefusal = ex is InvalidOperationException { InnerException: null };
                if (!isRefusal)
                {
                    loggerFactory.CreateLogger("AdminNotificationEndpoints").LogError(ex, "Rundmail konnte nicht eingereiht werden.");
                    // Another try was still under way and has taken the id meanwhile, or only the answer of the database got lost.
                    if (await notificationService.FindRepeatedAsync(request, currentUserId) is { } queuedMeanwhile)
                    {
                        return Results.Ok(queuedMeanwhile);
                    }

                    // The other try still holds the id. Nobody knows yet whether it will succeed.
                    if (HadToWaitTooLong(ex))
                    {
                        return Results.Conflict("Die Rundmail wird vielleicht noch eingereiht. Bitte sieh in ein paar Minuten unter „Gesendete Rundmails“ nach. Ein neuer Versuch ohne Änderung schickt sie nicht doppelt.");
                    }
                }

                await audit.WriteAsync("BroadcastEmailFailed", "EmailDelivery", "failure", currentUserId, initiativeId: onlyInitiativeId, metadata: new { Type = type });

                return isRefusal
                    ? Results.BadRequest(ex.Message)
                    : Results.Problem("Die Rundmail konnte nicht vorbereitet werden. Es wurde keine E-Mail verschickt.");
            }
        })
        .RequireAuthorization();

        app.MapGet("/api/v1/admin/email/dashboard", async (AppDbContext db, SystemSettingsService settings, CancellationToken ct) =>
        {
            var today = RideTimes.ToUtc(RideTimes.LocalNow().Date);
            var active = await settings.GetAsync(ct);
            return Results.Ok(new EmailDashboardDto(
                await db.EmailOutbox.CountAsync(x => x.Status == "Pending", ct),
                await db.EmailOutbox.CountAsync(x => x.Status == "Processing", ct),
                await db.EmailOutbox.CountAsync(x => x.Status == "Sent" && x.SentAtUtc >= today, ct),
                await db.EmailOutbox.CountAsync(x => x.Status == "Failed", ct),
                (active.EnableDriverAssignmentEmails ? 1 : 0) + (active.EnableSelfRegistrationEmails ? 1 : 0)));
        }).RequireAuthorization("AdminOnly");

        app.MapGet("/api/v1/admin/email/outbox", async (int? page, int? pageSize, string? status, string? type, DateTime? fromUtc, DateTime? toUtc,
            // The page names the kinds and the states, so it sends those whose names contain the search as well.
            string? search, string[]? code, AppDbContext db, CancellationToken ct) =>
        {
            var currentPage = InputRules.PageNumber(page ?? 1); var size = pageSize is 50 or 100 ? pageSize.Value : 25;
            var query = db.EmailOutbox.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);
            if (!string.IsNullOrWhiteSpace(type)) query = query.Where(x => x.EmailType == type);
            if (fromUtc.HasValue) query = query.Where(x => x.CreatedAtUtc >= fromUtc.Value);
            if (toUtc.HasValue) query = query.Where(x => x.CreatedAtUtc <= toUtc.Value);
            if (search?.Trim() is { Length: > 0 } text)
            {
                // The address of a mail that has left is stored shortened, so a whole address is shortened here as well. With a
                // single letter before the @ nothing of it is stored, and the search would find everybody like that.
                var address = text.IndexOf('@') > 1 ? MaskEmail(text) : null;
                var codes = code ?? [];
                query = query.Where(x => x.Subject.Contains(text) || x.Recipient.Contains(text) || (address != null && x.Recipient.StartsWith(address))
                    || codes.Contains(x.EmailType) || codes.Contains(x.Status));
            }
            var total = await query.CountAsync(ct);
            var items = await query.OrderByDescending(x => x.CreatedAtUtc).ThenBy(x => x.Id).Skip((currentPage - 1) * size).Take(size).Select(x => new EmailOutboxItemDto(x.Id, x.EmailType, MaskEmail(x.Recipient), x.Subject, x.Status, x.Attempts, x.CreatedAtUtc, x.SentAtUtc, x.NextAttemptUtc, x.LastError)).ToListAsync(ct);
            return Results.Ok(new PagedEmailOutboxDto(items, currentPage, size, total));
        }).RequireAuthorization("AdminOnly");

        app.MapPost("/api/v1/admin/email/outbox/{id:guid}/retry", async (Guid id, HttpContext context, AppDbContext db, AuditService audit, CancellationToken ct) =>
        {
            var item = await db.EmailOutbox.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (item is null) return Results.NotFound();
            if (item.Status != "Failed") return Results.BadRequest("Nur fehlgeschlagene E-Mails können erneut versendet werden.");
            if (await OutboxRules.RejectAsync(db, item, DateTime.UtcNow, ct) is { } rejection) return Results.BadRequest(rejection);
            // The stored mail carries the old link; its deadline keeps running from the first attempt.
            if (item.EmailType == "UserCreated") return Results.BadRequest("Bitte unter „Rollenverteilung“ auf „Einladung erneut senden“ klicken.");
            // Without the entry in the change log nobody would know who has sent an unclear mail once more.
            // As in the worker, it reads what others have stored while it had to wait for them.
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            // Only once, also if two people click: the second one would send a mail again that is already on its way.
            if (await db.EmailOutbox.Where(x => x.Id == id && x.Status == "Failed").ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "Pending")
                .SetProperty(x => x.Attempts, 0).SetProperty(x => x.NextAttemptUtc, DateTime.UtcNow).SetProperty(x => x.LastError, (string?)null), ct) == 0)
                return Results.BadRequest("Nur fehlgeschlagene E-Mails können erneut versendet werden.");
            // Otherwise the history would go on telling that this person got nothing, and somebody would write to them once more.
            await NotificationService.RecordAsync(db, item, "Pending");
            var userId = int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsed) ? parsed : (int?)null;
            await audit.WriteAsync("EMAIL_RETRY_MANUAL", "EmailOutbox", "success", userId, item.Id.ToString(), await audit.ExistingInitiativeAsync(item.InitiativeId), new { item.EmailType });
            await transaction.CommitAsync(CancellationToken.None);
            return Results.Ok();
        }).RequireAuthorization("AdminOnly");

        app.MapGet("/api/v1/admin/broadcast-emails", async (
            int? page, int? pageSize, string? status, string? type, DateTime? fromUtc, HttpContext httpContext, INotificationService notificationService) =>
        {
            // What the disposition finds here is limited by the filter of the context: the broadcasts of its own initiative.
            if (!MayBroadcast(httpContext.User, out _))
            {
                return Results.Forbid();
            }

            var notifications = await notificationService.GetNotificationsAsync(page ?? 1, pageSize ?? 25, status, type, fromUtc);
            return Results.Ok(notifications);
        })
        .RequireAuthorization();

        app.MapGet("/api/v1/admin/broadcast-emails/{id:guid}", async (
            Guid id,
            HttpContext httpContext,
            INotificationService notificationService) =>
        {
            if (!MayBroadcast(httpContext.User, out _))
            {
                return Results.Forbid();
            }

            try
            {
                var details = await notificationService.GetNotificationDetailsAsync(id);
                return Results.Ok(details);
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(ex.Message);
            }
        })
        .RequireAuthorization();

        app.MapPost("/api/v1/admin/cleanup/temporary-participants", async (
            HttpContext httpContext,
            ITemporaryParticipantCleanupService cleanupService,
            CancellationToken cancellationToken) =>
        {
            var count = await cleanupService.CleanupAsync(AuthUtils.GetUserId(httpContext.User), cancellationToken);

            return Results.Ok(new
            {
                anonymisiert = count
            });
        })
        .RequireAuthorization("AdminOnly");

        return app;
    }

    /// <param name="onlyInitiativeId">The disposition writes to its own initiative only and sees what was sent there (F17). Missing for admins.</param>
    private static bool MayBroadcast(ClaimsPrincipal user, out int? onlyInitiativeId)
    {
        var isAdmin = AuthUtils.IsAdmin(user);
        onlyInitiativeId = isAdmin ? null : AuthUtils.GetInitiativeId(user);
        return isAdmin || (AuthUtils.IsDisponent(user) && onlyInitiativeId is not null);
    }

    // When the driver stops waiting, its own error is around that of the database. So every link of the chain counts.
    private static bool HadToWaitTooLong(Exception? ex)
        => ex is not null && (ex is MySqlException { ErrorCode: MySqlErrorCode.CommandTimeoutExpired or MySqlErrorCode.LockWaitTimeout or MySqlErrorCode.LockDeadlock } || HadToWaitTooLong(ex.InnerException));

    private static bool TryValidate(AdminNotificationRequestDto request, out string error)
    { error = string.Empty; if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Trim().Length > InputRules.TitleLength) { error = "Der Titel ist erforderlich und darf höchstens 150 Zeichen lang sein."; return false; } if (string.IsNullOrWhiteSpace(request.Message) || request.Message.Trim().Length > InputRules.MessageLength) { error = "Die Nachricht ist erforderlich und darf höchstens 4000 Zeichen lang sein."; return false; } if (!Enum.IsDefined(request.Audience)) { error = "Die Zielgruppe ist unbekannt."; return false; } if (!Enum.IsDefined(request.Priority)) { error = "Die Priorität ist unbekannt."; return false; } if (request.ValidUntilUtc.HasValue && request.ValidUntilUtc <= request.ValidFromUtc) { error = "Das Gültigkeitsende muss nach dem Beginn liegen."; return false; } return true; }
    private static AdminNotificationDto ToDto(AdminNotification x) => new(x.Id,x.Title,x.Message,x.Audience,x.InitiativeId,null,x.Priority,x.ValidFromUtc,x.ValidUntilUtc,x.IsActive,x.CreatedAtUtc,x.UpdatedAtUtc);
    private static string MaskEmail(string email) { var at = email.IndexOf('@'); return at <= 1 ? "***" : $"{email[0]}***{email[at..]}"; }
}
