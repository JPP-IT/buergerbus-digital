using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using BuergerbusAPI.Services;
using MailKit.Security;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BuergerbusAPI.Tests;

// Mails contain links that set a password. They leave the server encrypted or not at all.
[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "P6")]
public sealed class MailEncryptionTests
{
    [Fact]
    public async Task ServerWithoutEncryptionGetsNeitherPasswordNorMail()
    {
        await using var server = new UnencryptedMailServer();
        var service = new SmtpEmailService(new EmailSettings
        {
            // 127.0.0.1 in another spelling, because the usual one counts as the test mailbox.
            SmtpHost = "127.1",
            SmtpPort = server.Port,
            Username = "synthetic-user",
            Password = "synthetic-password",
            FromAddress = "buergerbus@example.invalid",
            FromName = "Buergerbus test",
            UseSsl = false
        }, NullLogger<SmtpEmailService>.Instance);

        await Assert.ThrowsAsync<NotSupportedException>(() => service.SendEmailAsync("driver@example.invalid", "Test", "<p>Test</p>"));

        Assert.Contains(server.Received, line => line.StartsWith("EHLO", StringComparison.Ordinal));
        Assert.DoesNotContain(server.Received, line => line.StartsWith("AUTH", StringComparison.Ordinal)
            || line.StartsWith("MAIL", StringComparison.Ordinal));
    }

    // Mailpit is the test mailbox next to the application and offers no encryption. Mails to this computer stay on it.
    [Theory]
    [InlineData("mail.example.invalid", false, SecureSocketOptions.StartTls)]
    [InlineData("mail.example.invalid", true, SecureSocketOptions.SslOnConnect)]
    [InlineData("mailpit", false, SecureSocketOptions.StartTlsWhenAvailable)]
    [InlineData("Mailpit", false, SecureSocketOptions.StartTlsWhenAvailable)]
    [InlineData("localhost", false, SecureSocketOptions.StartTlsWhenAvailable)]
    [InlineData("127.0.0.1", false, SecureSocketOptions.StartTlsWhenAvailable)]
    [InlineData("127.0.0.1", true, SecureSocketOptions.SslOnConnect)]
    [InlineData("mailpit.example.invalid", false, SecureSocketOptions.StartTls)]
    [InlineData("localhost.example.invalid", false, SecureSocketOptions.StartTls)]
    public void OnlyTheTestMailboxWorksWithoutEncryption(string host, bool useSsl, SecureSocketOptions expected)
        => Assert.Equal(expected, SmtpEmailService.GetEncryption(new EmailSettings { SmtpHost = host, UseSsl = useSsl }));

    private sealed class UnencryptedMailServer : IAsyncDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly Task serving;

        public UnencryptedMailServer()
        {
            listener.Start();
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            serving = ServeAsync();
        }

        public int Port { get; }

        public ConcurrentQueue<string> Received { get; } = new();

        public async ValueTask DisposeAsync()
        {
            listener.Stop();
            await serving;
        }

        private async Task ServeAsync()
        {
            try
            {
                using var client = await listener.AcceptTcpClientAsync();
                using var reader = new StreamReader(client.GetStream(), Encoding.ASCII);
                await using var writer = new StreamWriter(client.GetStream(), Encoding.ASCII) { AutoFlush = true, NewLine = "\r\n" };
                await writer.WriteLineAsync("220 test");
                var readingMail = false;
                while (await reader.ReadLineAsync() is { } line)
                {
                    Received.Enqueue(line);
                    if (readingMail && line != ".")
                        continue;

                    readingMail = line == "DATA";
                    await writer.WriteLineAsync(line.Split(' ')[0] switch
                    {
                        "EHLO" => "250-test\r\n250 AUTH PLAIN",
                        "AUTH" => "235 ok",
                        "DATA" => "354 go on",
                        "QUIT" => "221 bye",
                        _ => "250 ok"
                    });
                }
            }
            catch (Exception ex) when (ex is SocketException or IOException or ObjectDisposedException)
            {
                // The client or the test has ended the connection.
            }
        }
    }
}
