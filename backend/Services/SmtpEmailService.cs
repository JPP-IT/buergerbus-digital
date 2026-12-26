using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using System.Net;
using System.Text.RegularExpressions;

namespace BuergerbusAPI.Services;

public class SmtpEmailService : IEmailService
{
    private readonly EmailSettings _settings;

    public SmtpEmailService(EmailSettings settings)
    {
        _settings = settings;
    }

    /// <summary>For all steps together. An urgent mail must not wait long behind one the mail server does not answer.</summary>
    public TimeSpan MaxDuration { get; init; } = TimeSpan.FromMinutes(1);

    public async Task SendEmailAsync(string to, string subject, string htmlBody, CancellationToken ct = default)
    {
        var message = CreateMessage(_settings, to, subject, htmlBody);

        using var client = new SmtpClient();
        using var limit = new CancellationTokenSource(MaxDuration);
        using var untilHandover = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);
        var handover = new Handover();
        try
        {
            await client.ConnectAsync(_settings.SmtpHost, _settings.SmtpPort, GetEncryption(_settings), untilHandover.Token);

            if (!string.IsNullOrWhiteSpace(_settings.Username))
            {
                await client.AuthenticateAsync(_settings.Username, _settings.Password, untilHandover.Token);
            }

            untilHandover.Token.ThrowIfCancellationRequested();
            await client.SendAsync(message, limit.Token, handover);
        }
        // From 400 on the server has said that it does not take the mail. MailKit has an exception of its own for 530, and
        // every other answer than 250 is an exception as well.
        catch (Exception exception) when (handover.HasBegun
            && exception is not (SmtpCommandException { StatusCode: >= (SmtpStatusCode)400 } or ServiceNotAuthenticatedException))
        {
            throw new MailMayHaveArrivedException(exception);
        }
        // While the encryption is agreed on, MailKit hides the cancellation in an exception of its own.
        catch (Exception exception) when (!handover.HasBegun && ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(exception.Message, exception, ct);
        }
        catch (OperationCanceledException exception)
        {
            throw new TimeoutException("Der Mailserver hat nicht rechtzeitig geantwortet.", exception);
        }
        finally
        {
            // Only the goodbye. A server that hangs up without it has still taken the mail.
            try { await client.DisconnectAsync(true, limit.Token); }
            catch (Exception) { }
        }
    }

    private sealed class Handover : ITransferProgress
    {
        public bool HasBegun { get; private set; }

        public void Report(long bytesTransferred, long totalSize) => HasBegun = true;

        public void Report(long bytesTransferred) => HasBegun = true;
    }

    // Mails contain links that set a password. Only the test mailbox, which offers no encryption, gets them without,
    // in Docker under its name and otherwise on this computer.
    public static SecureSocketOptions GetEncryption(EmailSettings settings) => settings switch
    {
        { UseSsl: true } => SecureSocketOptions.SslOnConnect,
        _ when settings.SmtpHost.ToLowerInvariant() is "mailpit" or "localhost" or "127.0.0.1" => SecureSocketOptions.StartTlsWhenAvailable,
        _ => SecureSocketOptions.StartTls
    };

    public static MimeMessage CreateMessage(EmailSettings settings, string to, string subject, string htmlBody)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(settings.FromName, settings.FromAddress));
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = subject;
        message.Body = new BodyBuilder
        {
            HtmlBody = htmlBody,
            TextBody = ToPlainText(htmlBody)
        }.ToMessageBody();
        return message;
    }

    // Line breaks first: without them the next word sticks to the link before it.
    private static string ToPlainText(string html)
    {
        var text = Regex.Replace(html, @">\s+<", "><");
        text = Regex.Replace(text, @"</(p|h[1-6])>", "\n\n");
        text = Regex.Replace(text, @"<br\s*/?>|</div>", "\n");
        text = Regex.Replace(text, "<[^>]+>", string.Empty).Replace("&nbsp;", " ", StringComparison.Ordinal);
        return WebUtility.HtmlDecode(text).Trim();
    }
}
