namespace BuergerbusAPI.Services;

public interface IEmailService
{
    /// <param name="ct">Stops as long as the mail has not been handed over. After that it is finished.</param>
    /// <exception cref="MailMayHaveArrivedException">Nobody knows whether it has arrived. After every other exception it has not.</exception>
    Task SendEmailAsync(string to, string subject, string htmlBody, CancellationToken ct = default);
}

/// <summary>The mail was handed over, but the answer of the mail server is missing. If it was sent again, it could arrive twice.</summary>
public sealed class MailMayHaveArrivedException(Exception cause) : Exception("Die Antwort des Mailservers fehlt.", cause);
