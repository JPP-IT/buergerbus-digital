using BuergerbusAPI.Data;
using BuergerbusAPI.Models;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace BuergerbusAPI.Services;

public sealed class EmailOutboxService(AppDbContext db, AuditService audit)
{
    public async Task<EmailOutbox> EnqueueAsync(string emailType, string recipient, string? recipientName, string subject, string htmlBody, bool isUrgent, Guid? notificationId = null, Guid? notificationRecipientId = null, int? initiativeId = null, CancellationToken ct = default)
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

        // Names from before the limits and subjects with filled-in names can be longer than the columns.
        var item = new EmailOutbox
        {
            Id = Guid.NewGuid(), EmailType = emailType, Recipient = recipient,
            RecipientName = recipientName is null ? null : InputRules.Shorten(recipientName, InputRules.TextLength),
            Subject = InputRules.Shorten(subject, InputRules.SubjectLength), TemplateName = "HtmlBody", TemplateDataJson = JsonSerializer.Serialize(new { htmlBody }),
            Status = "Pending", IsUrgent = isUrgent, CreatedAtUtc = DateTime.UtcNow, NextAttemptUtc = DateTime.UtcNow,
            NotificationId = notificationId, NotificationRecipientId = notificationRecipientId, InitiativeId = initiativeId
        };
        db.EmailOutbox.Add(item);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("EMAIL_QUEUED", "EmailOutbox", "success", entityId: item.Id.ToString(), initiativeId: initiativeId, metadata: new { item.EmailType });
        return item;
    }
}
