using BuergerbusAPI.Data;
using BuergerbusAPI.Models;
using Microsoft.EntityFrameworkCore;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BuergerbusAPI.Services;

/// <summary>What a mail made of several messages tells, and about which initiative. It decides who may still get it.</summary>
public sealed record MailPart(string Type, int? InitiativeId);

public sealed class EmailOutboxService(AppDbContext db, AuditService audit, IHttpContextAccessor httpContextAccessor)
{
    // The text is only read as JSON again and never becomes part of a page. Escaping every "&" and "<" of it once more can
    // nearly double the size of a long broadcast, and with it the time to save it.
    private static readonly JsonSerializerOptions StoredText = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>A mail to one account, which also appears among the messages of the administration.</summary>
    public async Task EnqueueAsync(string mailType, RenderedEmail mail, Benutzer user, int? initiativeId, bool isUrgent, CancellationToken ct = default, IReadOnlyList<MailPart>? parts = null)
    {
        var creatorId = httpContextAccessor.HttpContext is { } context ? AuthUtils.GetUserId(context.User) ?? 0 : 0;
        var notification = new Notification { Id = Guid.NewGuid(), Type = mailType, Subject = mail.Subject, Message = mail.PlainText, CreatedByUserId = creatorId, CreatedAt = DateTime.UtcNow, Status = "Pending", RecipientGroup = "SingleUser" };
        var recipient = new NotificationRecipient { Id = Guid.NewGuid(), NotificationId = notification.Id, UserId = user.Id, Email = user.Email, DisplayName = user.Nutzername, Status = "Pending", CreatedAt = DateTime.UtcNow };
        notification.Recipients.Add(recipient);
        db.Notifications.Add(notification);
        await db.SaveChangesAsync(ct);
        await EnqueueAsync(mailType, user.Email, user.Nutzername, mail.Subject, mail.Html, isUrgent, notification.Id, recipient.Id, initiativeId, ct, parts);
    }

    public async Task<EmailOutbox> EnqueueAsync(string emailType, string recipient, string? recipientName, string subject, string htmlBody, bool isUrgent, Guid? notificationId = null, Guid? notificationRecipientId = null, int? initiativeId = null, CancellationToken ct = default, IReadOnlyList<MailPart>? parts = null)
    {
        // Somebody who gets two mails about the same ride believes the later one, so the older mails to them leave first. The
        // broadcasts are not about a ride and can wait. A mail that has just failed still waits for its next attempt: the
        // urgent one must not wait for that, and using up the attempts earlier could lose it.
        if (isUrgent)
        {
            // Read first, so that only these rows are locked and not those the worker is sending.
            var older = await db.EmailOutbox.Where(mail => mail.Status == "Pending" && mail.Recipient == recipient && !mail.IsUrgent && EmailTemplateService.Types.Contains(mail.EmailType))
                .Select(mail => mail.Id).ToListAsync(ct);
            if (older.Count > 0)
                await db.EmailOutbox.Where(mail => older.Contains(mail.Id)).ExecuteUpdateAsync(set => set.SetProperty(mail => mail.IsUrgent, true), ct);
        }

        var item = NewMail(emailType, recipient, recipientName, subject, htmlBody, isUrgent, notificationId, notificationRecipientId, initiativeId, parts);
        db.EmailOutbox.Add(item);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("EMAIL_QUEUED", "EmailOutbox", "success", entityId: item.Id.ToString(), initiativeId: initiativeId, metadata: new { item.EmailType });
        return item;
    }

    /// <summary>
    /// Takes the text, the name and the address from the mails to an account that has just been deleted. None of them can leave
    /// any more, see <see cref="OutboxRules"/>, and those that have left are without them already. One that is stored only after
    /// this loses them when it is held back.
    /// </summary>
    public async Task ForgetRecipientAsync(string address, CancellationToken ct = default)
    {
        // Read first, so that only these rows are locked and not those the worker is sending.
        var mails = await db.EmailOutbox.Where(mail => mail.Recipient == address).Select(mail => mail.Id).ToListAsync(ct);
        if (mails.Count > 0)
            await db.EmailOutbox.Where(mail => mails.Contains(mail.Id)).ExecuteUpdateAsync(set => set
                .SetProperty(mail => mail.TemplateDataJson, (string?)null).SetProperty(mail => mail.RecipientName, (string?)null)
                .SetProperty(mail => mail.Recipient, EmailBackgroundWorker.MaskEmail(address)), ct);
    }

    /// <summary>
    /// A broadcast to all its recipients (F17). They can be more than a thousand, so the mails are saved many at once and get no
    /// entry in the log of their own. The caller writes one for all of them, in the same transaction: everybody gets the mail or nobody.
    /// </summary>
    public async Task EnqueueBroadcastAsync(Notification broadcast, Func<NotificationRecipient, (string UserName, string Html)> mailFor)
    {
        // A mail that somebody waits for must not wait until all of these are sent.
        db.EmailOutbox.AddRange(broadcast.Recipients.Select(recipient => (recipient, mail: mailFor(recipient))).Select(item => NewMail(broadcast.Type, item.recipient.Email,
            item.mail.UserName, broadcast.Subject, item.mail.Html, isUrgent: false, broadcast.Id, item.recipient.Id, broadcast.InitiativeId)));
        await db.SaveChangesAsync();
    }

    // Names from before the limits and subjects with filled-in names can be longer than the columns.
    private static EmailOutbox NewMail(string emailType, string recipient, string? recipientName, string subject, string htmlBody, bool isUrgent, Guid? notificationId, Guid? notificationRecipientId, int? initiativeId, IReadOnlyList<MailPart>? parts = null)
        => new()
        {
            Id = Guid.NewGuid(), EmailType = emailType, Recipient = recipient,
            RecipientName = recipientName is null ? null : InputRules.Shorten(recipientName, InputRules.TextLength),
            Subject = InputRules.Shorten(subject, InputRules.SubjectLength), TemplateName = "HtmlBody", TemplateDataJson = JsonSerializer.Serialize(new { htmlBody, parts }, StoredText),
            Status = "Pending", IsUrgent = isUrgent, CreatedAtUtc = DateTime.UtcNow, NextAttemptUtc = DateTime.UtcNow,
            NotificationId = notificationId, NotificationRecipientId = notificationRecipientId, InitiativeId = initiativeId
        };
}
