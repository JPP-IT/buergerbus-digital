using BuergerbusAPI.Data;
using BuergerbusAPI.Mappers;
using BuergerbusAPI.Models;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace BuergerbusAPI.Services;

/// <summary>
/// Whether a mail may still leave the outbox. After an outage of the mail server that can be hours after it was made, and
/// later still if the administration sends it once more.
/// </summary>
public static class OutboxRules
{
    private const string NoAccount = "Nicht gesendet: Das Konto ist gesperrt oder gelöscht.";

    /// <summary>The reason why this mail must not be sent any more, or null.</summary>
    public static async Task<string?> RejectAsync(AppDbContext db, EmailOutbox mail, DateTime nowUtc, CancellationToken ct)
    {
        if (mail.EmailType == "PasswordReset")
            return await RejectLinkAsync(db, mail, nowUtc, ct);
        // Test mails belong to no account. Only the deletion of one takes their text.
        if (mail.NotificationRecipientId is not { } recipientId)
            return mail.TemplateDataJson is null ? NoAccount : null;

        // The history can be deleted before the mail. The address of an account never changes.
        var userId = await db.NotificationRecipients.Where(item => item.Id == recipientId).Select(item => (int?)item.UserId).FirstOrDefaultAsync(ct);
        var user = await db.Benutzer.AsNoTracking().Include(item => item.Fahrer).Include(item => item.BenutzerRollen).ThenInclude(role => role.Rolle)
            .FirstOrDefaultAsync(item => userId == null ? item.Email == mail.Recipient : item.Id == userId, ct);
        if (user is not { Aktiv: true })
            return NoAccount;
        if (mail.EmailType == "UserCreated" && !UserMapper.IsInvited(user))
            return "Nicht gesendet: Das Konto ist schon aktiviert. Hier ist nichts mehr zu tun.";
        return PartsOf(mail).All(part => MailRecipients.MayKnow(user, part.Type, part.InitiativeId)) ? null
            : "Nicht gesendet: Die Person darf diese Angaben nicht mehr sehen, zum Beispiel weil sie die Initiative gewechselt hat.";
    }

    private static async Task<string?> RejectLinkAsync(AppDbContext db, EmailOutbox mail, DateTime nowUtc, CancellationToken ct)
    {
        // With the account its text is gone, too.
        if (mail.TemplateDataJson is null)
            return NoAccount;
        if (PasswordResetTokenHelper.FindToken(mail.TemplateDataJson) is not { } token)
            return null;

        var hash = PasswordResetTokenHelper.HashToken(token);
        var link = await db.PasswordResetTokens.AsNoTracking().Include(item => item.Benutzer).FirstOrDefaultAsync(item => item.TokenHash == hash, ct);
        if (link is { Benutzer.Aktiv: false })
            return NoAccount;
        return PasswordResetTokenHelper.GetRejection(link, nowUtc) is null ? null
            : "Nicht gesendet: Der Link ist abgelaufen oder schon benutzt. Über „Passwort vergessen“ bekommt die Person einen neuen.";
    }

    // What cannot be read has no text either, and then the sending fails.
    private static IReadOnlyList<MailPart> PartsOf(EmailOutbox mail)
    {
        try
        {
            if (JsonSerializer.Deserialize<StoredParts>(mail.TemplateDataJson ?? "{}", JsonSerializerOptions.Web)?.Parts is { Count: > 0 } parts)
                return parts;
        }
        catch (JsonException) { }

        return [new MailPart(mail.EmailType, mail.InitiativeId)];
    }

    private sealed record StoredParts(List<MailPart>? Parts);
}
