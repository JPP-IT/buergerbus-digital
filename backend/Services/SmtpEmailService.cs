using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using System.Net;
using System.Text.RegularExpressions;

namespace BuergerbusAPI.Services;

public class SmtpEmailService : IEmailService
{
    private readonly EmailSettings _settings;
    private readonly ILogger<SmtpEmailService> _logger;

    public SmtpEmailService(EmailSettings settings, ILogger<SmtpEmailService> logger)
    {
        _settings = settings;
        _logger = logger;
    }

    public async Task SendEmailAsync(string to, string subject, string htmlBody)
    {
        var message = CreateMessage(_settings, to, subject, htmlBody);

        using var client = new SmtpClient();
        client.Timeout = 30_000;

        await client.ConnectAsync(_settings.SmtpHost, _settings.SmtpPort, GetEncryption(_settings));

        if (!string.IsNullOrWhiteSpace(_settings.Username))
        {
            await client.AuthenticateAsync(_settings.Username, _settings.Password);
        }

        try
        {
            await client.SendAsync(message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fehler beim SMTP-Versand.");
            throw;
        }
        finally
        {
            await client.DisconnectAsync(true);
        }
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
