using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Text.RegularExpressions;

namespace BuergerbusAPI.Services;

public class NotificationService : INotificationService
{
    private const string StatusDraft = "Draft";
    private const string StatusSending = "Pending";
    private const string StatusSent = "Sent";
    private const string StatusPartiallyFailed = "PartiallyFailed";
    private const string StatusFailed = "Failed";

    private const string RecipientStatusPending = "Pending";
    private const string RecipientStatusSent = "Sent";
    private const string RecipientStatusFailed = "Failed";
    private const string RecipientStatusSkipped = "Skipped";

    /// <summary>The kinds of a broadcast. The outbox treats others in a special way, for example invitations.</summary>
    public static readonly string[] BroadcastTypes = ["GeneralInfo", "SystemMaintenance", "VehicleMaintenance"];

    private readonly AppDbContext _db;
    private readonly EmailSettings _emailSettings;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly EmailOutboxService _outbox;
    private readonly EmailTemplateService _templates;

    public NotificationService(
        AppDbContext db,
        EmailSettings emailSettings,
        IHttpContextAccessor httpContextAccessor,
        EmailOutboxService outbox,
        EmailTemplateService templates)
    {
        _db = db;
        _emailSettings = emailSettings;
        _httpContextAccessor = httpContextAccessor;
        _outbox = outbox;
        _templates = templates;
    }

    public async Task<List<BroadcastRecipientDto>> GetBroadcastRecipientsAsync(int? onlyInitiativeId, CancellationToken ct = default)
        => await Reachable(onlyInitiativeId)
            .OrderBy(user => user.Id)
            .Select(user => new BroadcastRecipientDto(user.Id, NameOf(user.Vorname, user.Nachname, user.Nutzername), user.InitiativeId, user.Initiative!.Name,
                user.BenutzerRollen.Select(role => role.Rolle!.Rollenname).ToList()))
            .ToListAsync(ct);

    // Another text under the same id is no repetition. It is not queued either, because the id is taken.
    public async Task<NotificationResultDto?> FindRepeatedAsync(SendBroadcastNotificationRequest request, int creatorId)
        => request.Id is not { } id ? null : await _db.Notifications
            .Where(item => item.Id == id && item.CreatedByUserId == creatorId && item.Type == request.Type && item.Subject == request.Subject && item.Message == request.Message)
            .Select(item => new NotificationResultDto(item.Id, item.Recipients.Count, item.Status))
            .FirstOrDefaultAsync();

    public async Task<NotificationResultDto> SendBroadcastAsync(SendBroadcastNotificationRequest request, int creatorId, int? onlyInitiativeId)
    {
        var subject = request.Subject.Trim();
        var message = request.Message.Trim();
        var type = request.Type.Trim();
        var (recipients, recipientGroup) = await ResolveRecipientsAsync(request, onlyInitiativeId);

        var notification = new Notification
        {
            Id = request.Id ?? Guid.NewGuid(),
            Type = type,
            Subject = subject,
            Message = message,
            CreatedByUserId = creatorId,
            InitiativeId = onlyInitiativeId,
            CreatedAt = DateTime.UtcNow,
            Status = StatusSending,
            RecipientGroup = recipientGroup,
        };

        notification.Recipients = recipients.Select(recipient => new NotificationRecipient
        {
            Id = Guid.NewGuid(),
            NotificationId = notification.Id,
            UserId = recipient.Id,
            Email = recipient.Email,
            DisplayName = NameOf(recipient.Vorname, recipient.Nachname, recipient.Nutzername),
            Status = RecipientStatusPending,
            CreatedAt = DateTime.UtcNow,
        }).ToList();

        _db.Notifications.Add(notification);
        await _db.SaveChangesAsync();

        // The mail itself greets with the user name, as all others do.
        var userNames = recipients.ToDictionary(recipient => recipient.Id, recipient => recipient.Nutzername);
        await _outbox.EnqueueBroadcastAsync(notification, recipient => (userNames[recipient.UserId], BuildBroadcastHtml(notification, userNames[recipient.UserId])));
        return new NotificationResultDto(notification.Id, notification.Recipients.Count, notification.Status);
    }

    public async Task SendUserCreatedEmailAsync(Benutzer user, string inviteToken)
    {
        var creatorId = GetCurrentUserId();
        var invitationLink = PasswordResetTokenHelper.BuildInvitationLink(_emailSettings.FrontendUrl, inviteToken);
        var rendered = await _templates.RenderAsync("UserCreated", new InvitationTemplateContext(user.Nutzername, invitationLink, PasswordResetTokenHelper.InvitationLifetimeDays.ToString()));
        var notification = new Notification
        {
            Id = Guid.NewGuid(),
            Type = "UserCreated",
            Subject = rendered.Subject,
            // The personal link belongs into the mail only.
            Message = rendered.PlainText.Replace(invitationLink, "[persönlicher Link]"),
            CreatedByUserId = creatorId,
            CreatedAt = DateTime.UtcNow,
            Status = StatusSending,
            RecipientGroup = "SingleUser",
        };

        var recipient = new NotificationRecipient
        {
            Id = Guid.NewGuid(),
            NotificationId = notification.Id,
            UserId = user.Id,
            Email = user.Email,
            DisplayName = user.Nutzername,
            Status = RecipientStatusPending,
            CreatedAt = DateTime.UtcNow,
        };

        notification.Recipients.Add(recipient);
        _db.Notifications.Add(notification);
        await _db.SaveChangesAsync();

        await _outbox.EnqueueAsync("UserCreated", user.Email, user.Nutzername, rendered.Subject, rendered.Html, isUrgent: true, notification.Id, recipient.Id);
    }

    public async Task<PagedNotificationResultDto> GetNotificationsAsync(int page, int pageSize, string? status, string? type, DateTime? fromUtc)
    {
        page = InputRules.PageNumber(page); pageSize = pageSize is 50 or 100 ? pageSize : 25;
        var query = _db.Notifications.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(item => item.Status == status);
        if (!string.IsNullOrWhiteSpace(type)) query = query.Where(item => item.Type == type);
        if (fromUtc.HasValue) query = query.Where(item => item.CreatedAt >= fromUtc.Value);
        var total = await query.CountAsync();
        var items = await query.OrderByDescending(item => item.CreatedAt).ThenBy(item => item.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(item => new NotificationSummaryDto(item.Id, item.Type, item.Subject, item.RecipientGroup, item.Status, item.CreatedAt, item.SentAt,
                item.Recipients.Count, item.Recipients.Count(recipient => recipient.Status == RecipientStatusSent),
                item.Recipients.Count(recipient => recipient.Status == RecipientStatusFailed)))
            .ToListAsync();
        return new PagedNotificationResultDto(items, page, pageSize, total);
    }

    public async Task<NotificationDetailsDto> GetNotificationDetailsAsync(Guid notificationId)
    {
        var notification = await _db.Notifications
            .AsNoTracking()
            .Include(entry => entry.Recipients)
            .FirstOrDefaultAsync(entry => entry.Id == notificationId);

        if (notification is null)
        {
            throw new KeyNotFoundException("Benachrichtigung wurde nicht gefunden.");
        }

        // Missing if the account is gone, or belongs to another initiative by now.
        var sender = await _db.Benutzer.Where(user => user.Id == notification.CreatedByUserId)
            .Select(user => NameOf(user.Vorname, user.Nachname, user.Nutzername)).FirstOrDefaultAsync();

        return new NotificationDetailsDto(
            notification.Id,
            notification.Type,
            notification.Subject,
            notification.Message,
            notification.RecipientGroup,
            notification.Status,
            notification.CreatedByUserId,
            sender,
            notification.CreatedAt,
            notification.SentAt,
            notification.Recipients
                .OrderBy(recipient => recipient.CreatedAt)
                .Select(recipient => new NotificationRecipientDto(
                    recipient.Id,
                    recipient.UserId,
                    MaskEmail(recipient.Email),
                    HideAddress(recipient.DisplayName),
                    recipient.Status,
                    recipient.ErrorMessage,
                    recipient.SentAt,
                    recipient.CreatedAt))
                .ToList());
    }

    /// <summary>
    /// Tells the history what became of one mail, and what that makes of the whole message. The caller has locked the mail and
    /// saves the changes in the same transaction. All callers lock in this order, so none waits for another one forever.
    /// </summary>
    /// <returns>Whether the history has the recipient of this mail.</returns>
    public static async Task<bool> RecordAsync(AppDbContext db, EmailOutbox mail, string status, string? error = null)
    {
        if (mail.NotificationId is not { } notificationId || mail.NotificationRecipientId is not { } recipientId) return false;
        // Two servers that finish the last two mails of a broadcast would each still see the other one waiting.
        await db.Database.SqlQuery<Guid>($"SELECT Id FROM Notifications WHERE Id = {notificationId} FOR UPDATE").ToListAsync();
        var notification = await db.Notifications.Include(item => item.Recipients).FirstOrDefaultAsync(item => item.Id == notificationId);
        if (notification?.Recipients.FirstOrDefault(item => item.Id == recipientId) is not { } recipient) return false;

        var now = DateTime.UtcNow;
        (recipient.Status, recipient.ErrorMessage, recipient.Email) = (status, error, MaskEmail(recipient.Email));
        recipient.SentAt = status == RecipientStatusSent ? now : null;
        var states = notification.Recipients.Select(item => item.Status).ToList();
        notification.Status = states.All(state => state == RecipientStatusSent) ? StatusSent
            : states.All(state => state == RecipientStatusFailed) ? StatusFailed
            : states.Contains(RecipientStatusFailed) ? StatusPartiallyFailed : StatusSending;
        // Somebody may be waiting again after all others were done.
        notification.SentAt = states.All(state => state is RecipientStatusSent or RecipientStatusFailed) ? now : null;
        return true;
    }

    // The one rule for who can be reached, for the choice on the page and for the sending. The filter of the context limits the
    // disposition as well, but whoever is written to must not depend on that alone.
    private IQueryable<Benutzer> Reachable(int? onlyInitiativeId)
        => _db.Benutzer.AsNoTracking().Where(user => user.Aktiv && (onlyInitiativeId == null || user.InitiativeId == onlyInitiativeId));

    // Refuses whatever does not name the recipients clearly. Leaving out a part of the choice could reach people nobody has chosen.
    private async Task<(List<Benutzer> Recipients, string Label)> ResolveRecipientsAsync(SendBroadcastNotificationRequest request, int? onlyInitiativeId)
    {
        if (new[] { request.Everybody, request.Roles is not null, request.UserIds is not null }.Count(isChosen => isChosen) != 1)
            throw new InvalidOperationException("Bitte wähle aus, wer die Rundmail bekommen soll: alle, bestimmte Rollen oder einzelne Personen.");

        if (request.UserIds is { } userIds)
            return (await ResolvePeopleAsync(userIds.Distinct().ToList(), request.InitiativeIds, onlyInitiativeId), "Einzelne Personen");

        if (request.InitiativeIds is { } chosen && (chosen.Count == 0 || chosen.Any(id => id <= 0)))
            throw new InvalidOperationException("Initiative ist ungültig.");
        if (request.Roles is { Count: 0 })
            throw new InvalidOperationException("Bitte wähle mindestens eine Rolle aus.");

        var roles = request.Roles?.Select(role => AuthUtils.NormalizeRole(role) ?? throw new InvalidOperationException("Rolle ist ungültig.")).Distinct().ToList();
        var initiativeIds = onlyInitiativeId is { } own ? [own] : request.InitiativeIds?.Distinct().ToList();
        if (initiativeIds is not null && await _db.Initiativen.CountAsync(initiative => initiativeIds.Contains(initiative.Id)) != initiativeIds.Count)
            throw new InvalidOperationException("Initiative ist ungültig.");
        var users = Reachable(onlyInitiativeId);
        if (initiativeIds is not null)
            users = users.Where(user => initiativeIds.Contains(user.InitiativeId));
        if (roles is not null)
            users = users.Where(user => user.BenutzerRollen.Any(role => roles.Contains(role.Rolle!.Rollenname)));

        var recipients = await users.ToListAsync();
        return recipients.Count > 0
            ? (recipients, await BuildRecipientGroupLabelAsync(initiativeIds, roles))
            : throw new InvalidOperationException("Keine Empfänger gefunden.");
    }

    private async Task<List<Benutzer>> ResolvePeopleAsync(List<int> userIds, List<int>? initiativeIds, int? onlyInitiativeId)
    {
        if (userIds.Count == 0)
            throw new InvalidOperationException("Bitte wähle mindestens eine Person aus.");
        if (initiativeIds is not null)
            throw new InvalidOperationException("Bitte wähle entweder einzelne Personen oder eine Initiative aus.");

        var people = await Reachable(onlyInitiativeId).Where(user => userIds.Contains(user.Id)).ToListAsync();
        // The same answer whether an account is blocked, deleted or belongs to another initiative, which is nobody else's business.
        return people.Count == userIds.Count
            ? people
            : throw new InvalidOperationException("Mindestens eine ausgewählte Person gibt es nicht mehr oder ihr Konto ist gesperrt. Bitte prüfe die Auswahl.");
    }

    private async Task<string> BuildRecipientGroupLabelAsync(List<int>? initiativeIds, List<string>? roles)
    {
        var initiativeLabel = initiativeIds is null
            ? "Alle Initiativen"
            : string.Join(", ", await _db.Initiativen
                .AsNoTracking()
                .Where(initiative => initiativeIds.Contains(initiative.Id))
                .OrderBy(initiative => initiative.Name)
                .Select(initiative => initiative.Name)
                .ToListAsync());

        return $"{(roles is null ? "Alle aktiven Nutzer" : string.Join(", ", roles.Select(GetRoleLabel)))} ({initiativeLabel})";
    }

    private static string GetRoleLabel(string roleName) => roleName switch
    {
        AuthUtils.AdminRole => "Administratoren",
        AuthUtils.DisponentRole => "Disponenten",
        AuthUtils.GastRole => "Gäste",
        _ => roleName,
    };

    private int GetCurrentUserId()
    {
        var httpContext = _httpContextAccessor.HttpContext;
        var userId = httpContext?.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        return int.TryParse(userId, out var parsed) ? parsed : 0;
    }

    private static string BuildBroadcastHtml(Notification notification, string userName)
    {
        var heading = notification.Type switch
        {
            "SystemMaintenance" => "Geplante Wartung",
            "VehicleMaintenance" => "Fahrzeugwartung",
            _ => notification.Subject,
        };

        var body = WebUtility.HtmlEncode(notification.Message).Replace("\n", "<br />");
        return $@"<div style='font-family: Arial, sans-serif; line-height: 1.6; color: #0f172a;'>
  <h2>{WebUtility.HtmlEncode(heading)}</h2>
  <p>Hallo {WebUtility.HtmlEncode(userName)},</p>
  <p>{body}</p>
  <p style='margin-top: 24px; font-size: 12px; color: #64748b;'>Dies ist eine automatische Nachricht des Bürgerbus-Systems.</p>
</div>";
    }

    private static string BuildUserCreatedHtml(Benutzer user, string resetLink)
    {
        return $@"<div style='font-family: Arial, sans-serif; line-height: 1.6; color: #0f172a;'>
  <h2>Dein Bürgerbus-Account wurde erstellt</h2>
  <p>Hallo {WebUtility.HtmlEncode(user.Nutzername)},</p>
  <p>Für dich wurde ein Benutzerkonto im Bürgerbus-System erstellt. Bitte setze über den folgenden Link dein Passwort.</p>
  <p><a href='{resetLink}'>Passwort jetzt setzen</a></p>
  <p style='margin-top: 24px; font-size: 12px; color: #64748b;'>Dies ist eine automatische Nachricht des Bürgerbus-Systems.</p>
</div>";
    }

    // People know each other by their full name, as in the list of drivers. Two of them can share it, so the user name follows.
    // An address is left out there, and stands in alone only as far as the history shows addresses.
    private static string NameOf(string? firstName, string? lastName, string userName)
    {
        var fullName = string.Join(' ', new[] { firstName, lastName }.Where(part => !string.IsNullOrWhiteSpace(part)).Select(part => part!.Trim()));
        return HideAddress(fullName.Length == 0 ? userName
            : userName.Contains('@') || fullName.Equals(userName, StringComparison.OrdinalIgnoreCase) ? fullName : $"{fullName} ({userName})");
    }

    // An account may carry its own address as its name, or have one in the wrong field. Only the address is shortened, and doing
    // so again changes nothing.
    private static string HideAddress(string name) => Regex.Replace(name, @"[^\s@]*@[\w.-]*", address => MaskEmail(address.Value));

    private static string MaskEmail(string email)
    {
        var at = email.IndexOf('@');
        if (at <= 1) return "***";
        return $"{email[0]}***{email[at..]}";
    }
}
