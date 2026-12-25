using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using BuergerbusAPI.Services;
using MailKit;
using MailKit.Net.Smtp;
using Xunit;

namespace BuergerbusAPI.Tests;

// The conversation with the mail server decides whether a mail may be sent again (F12.9): if it was refused or never handed
// over it may, if nobody knows whether it has arrived it may not.
[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "F12")]
public sealed class MailHandoverTests
{
    private const string HangUp = "(hang up)", Silence = "(silence)";

    // What a server offers changes the conversation: one step after the other, sender and recipient at once, or the content
    // without DATA and without asking first.
    private const string Simple = "", Together = "PIPELINING|SIZE 10000000|8BITMIME", Binary = "PIPELINING|SIZE 10000000|8BITMIME|CHUNKING|BINARYMIME";

    // Even a slow computer has handed over the mail by then.
    private static readonly TimeSpan Enough = TimeSpan.FromSeconds(10);

    // Far below the minute after which the sending gives up by itself.
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(15);

    [Theory]
    [InlineData(Simple, "RCPT", 550)]
    [InlineData(Simple, "content", 554)]
    [InlineData(Together, "RCPT", 550)]
    [InlineData(Together, "content", 554)]
    [InlineData(Binary, "RCPT", 550)]
    [InlineData(Binary, "content", 554)]
    public async Task WhatTheServerRefusesHasNotArrived(string offers, string step, int code)
    {
        await using var server = new ScriptedMailServer(offers, (step, $"{code} no"));

        var refusal = await Assert.ThrowsAsync<SmtpCommandException>(() => SendAsync(server));

        Assert.Equal(code, (int)refusal.StatusCode);
        Assert.Equal(step == "content" ? 1 : 0, server.Mails);
    }

    [Fact]
    public async Task ARefusalCountsAlthoughTheServerHangsUpAfterIt()
    {
        await using var server = new ScriptedMailServer(Simple, ("content", "554 no"), ("RSET", HangUp));

        await Assert.ThrowsAsync<SmtpCommandException>(() => SendAsync(server));
    }

    // MailKit has an exception of its own for this answer.
    [Fact]
    public async Task ARefusalBecauseOfTheMissingSignInIsNoUnclearAnswer()
    {
        await using var server = new ScriptedMailServer(Simple, ("content", "530 sign in first"));

        await Assert.ThrowsAsync<ServiceNotAuthenticatedException>(() => SendAsync(server));
    }

    [Theory]
    [InlineData(Simple, HangUp)]
    [InlineData(Simple, "nonsense")]
    [InlineData(Together, HangUp)]
    [InlineData(Together, "nonsense")]
    [InlineData(Binary, HangUp)]
    [InlineData(Binary, "nonsense")]
    // The limit for all steps together ends the waiting.
    [InlineData(Simple, Silence)]
    public async Task WithoutAnAnswerToTheContentTheMailMayHaveArrived(string offers, string answer)
    {
        await using var server = new ScriptedMailServer(offers, ("content", answer));

        await Assert.ThrowsAsync<MailMayHaveArrivedException>(() => SendAsync(server, Enough));

        Assert.Equal(1, server.Mails);
    }

    // 250 is usual, but whatever begins with 2 says yes. Sent again, the mail would arrive several times.
    [Fact]
    public async Task AnUnusualYesIsNoRefusal()
    {
        await using var server = new ScriptedMailServer(Simple, ("content", "251 yes"));

        var failure = await Record.ExceptionAsync(() => SendAsync(server));

        Assert.True(failure is null or MailMayHaveArrivedException, $"Als Ablehnung verstanden: {failure}");
    }

    [Theory]
    [InlineData(Simple, "MAIL")]
    [InlineData(Simple, "RCPT")]
    [InlineData(Simple, "DATA")]
    [InlineData(Together, "MAIL")]
    [InlineData(Together, "RCPT")]
    [InlineData(Together, "DATA")]
    [InlineData(Binary, "MAIL")]
    [InlineData(Binary, "RCPT")]
    public async Task HangingUpBeforeTheContentIsAFailureThatMayBeTriedAgain(string offers, string step)
    {
        await using var server = new ScriptedMailServer(offers, (step, HangUp));

        var failure = await Record.ExceptionAsync(() => SendAsync(server));

        Assert.NotNull(failure);
        Assert.IsNotType<MailMayHaveArrivedException>(failure);
        Assert.Contains(step, server.Steps);
        Assert.Equal(0, server.Mails);
    }

    [Theory]
    [InlineData(HangUp)]
    [InlineData(Silence)]
    public async Task AMailThatWasAcceptedIsSentAlthoughTheGoodbyeIsMissing(string goodbye)
    {
        await using var server = new ScriptedMailServer(Simple, ("QUIT", goodbye));

        await SendAsync(server, Enough);

        Assert.Equal(1, server.Mails);
        Assert.Contains("QUIT", server.Steps);
    }

    [Fact]
    public async Task AServerThatNeverGreetsIsGivenUpAfterTheLimit()
    {
        await using var server = new ScriptedMailServer(Simple, ("greeting", Silence));
        var watch = Stopwatch.StartNew();

        await Assert.ThrowsAsync<TimeoutException>(() => SendAsync(server, TimeSpan.FromSeconds(1)));

        Assert.True(watch.Elapsed < Soon, $"Der Versand hat {watch.Elapsed} gewartet.");
        Assert.DoesNotContain(server.Steps, step => step != "greeting");
    }

    [Theory]
    [InlineData(Simple, "greeting")]
    [InlineData("STARTTLS", "encryption")]
    [InlineData(Simple, "AUTH")]
    public async Task WhoStopsBeforeTheHandoverNeitherWaitsNorSends(string offers, string step)
    {
        using var stop = new CancellationTokenSource();
        var watch = new Stopwatch();
        await using var server = new ScriptedMailServer(offers, (step, Silence))
        {
            Before = async current =>
            {
                if (current != step) return;
                watch.Start();
                await stop.CancelAsync();
            }
        };

        // The mail worker recognises by the kind of exception that this was no attempt.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SendAsync(server, ct: stop.Token));

        Assert.True(watch.Elapsed < Soon, $"Nach dem Anhalten hat der Versand noch {watch.Elapsed} gewartet.");
        Assert.DoesNotContain("MAIL", server.Steps);
    }

    [Theory]
    [InlineData(Simple)]
    [InlineData(Together)]
    [InlineData(Binary)]
    public async Task OnceHandedOverAMailIsFinishedAlthoughTheApplicationStops(string offers)
    {
        using var stop = new CancellationTokenSource();
        await using var server = new ScriptedMailServer(offers) { Before = step => step == "content" ? stop.CancelAsync() : Task.CompletedTask };

        await SendAsync(server, ct: stop.Token);

        Assert.True(stop.IsCancellationRequested);
        Assert.Equal(1, server.Mails);
    }

    private static Task SendAsync(ScriptedMailServer server, TimeSpan? maxDuration = null, CancellationToken ct = default)
        => new SmtpEmailService(new EmailSettings
        {
            SmtpHost = "127.0.0.1", SmtpPort = server.Port, Username = "synthetic-user", Password = "synthetic-password",
            FromAddress = "buergerbus@example.invalid", FromName = "Buergerbus test", UseSsl = false
        })
        { MaxDuration = maxDuration ?? TimeSpan.FromMinutes(1) }
        // Only with a character like the last one the mail library sends the content without DATA, if the server offers it.
        .SendEmailAsync("driver@example.invalid", "Test", "<p>Größe\0</p>", ct);

    /// <summary>Takes one mail, and does something else only at the steps a test names.</summary>
    private sealed class ScriptedMailServer : IAsyncDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource closing = new();
        private readonly Dictionary<string, string> answers = new()
        {
            ["greeting"] = "220 test", ["STARTTLS"] = "220 go on", ["AUTH"] = "235 ok", ["DATA"] = "354 go on", ["QUIT"] = "221 bye"
        };
        private readonly Task serving;

        public ScriptedMailServer(string offers, params (string Step, string Answer)[] differently)
        {
            answers["EHLO"] = $"250-{string.Join("\r\n250-", ["test", .. offers.Split('|', StringSplitOptions.RemoveEmptyEntries)])}\r\n250 AUTH PLAIN";
            foreach (var (step, answer) in differently)
                answers[step] = answer;
            listener.Start();
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            serving = ServeAsync();
        }

        public int Port { get; }

        /// <summary>How far the conversation got. "content" is the end of the mail, whichever way it came.</summary>
        public ConcurrentQueue<string> Steps { get; } = [];

        public int Mails => Steps.Count(step => step == "content");

        /// <summary>Runs before the answer to a step.</summary>
        public Func<string, Task> Before { get; init; } = _ => Task.CompletedTask;

        public async ValueTask DisposeAsync()
        {
            await closing.CancelAsync();
            await serving;
            listener.Stop();
            closing.Dispose();
        }

        private async Task ServeAsync()
        {
            try
            {
                using var client = await listener.AcceptTcpClientAsync(closing.Token);
                await using var stream = client.GetStream();
                // One character for each byte, because BDAT tells the number of bytes.
                using var reader = new StreamReader(stream, Encoding.Latin1);

                var goesOn = await AnswerAsync("greeting");
                while (goesOn && await reader.ReadLineAsync(closing.Token) is { } line)
                {
                    var step = line.Split(' ')[0];
                    if (step == "BDAT")
                    {
                        var content = new char[int.Parse(line.Split(' ')[1], CultureInfo.InvariantCulture)];
                        goesOn = await reader.ReadBlockAsync(content, closing.Token) == content.Length && await AnswerAsync("content");
                        continue;
                    }

                    goesOn = await AnswerAsync(step);
                    if (goesOn && step == "DATA")
                    {
                        string? text;
                        while ((text = await reader.ReadLineAsync(closing.Token)) is not (null or ".")) { }
                        goesOn = text is not null && await AnswerAsync("content");
                    }
                    // The first byte shows that the other side has begun with it.
                    else if (goesOn && step == "STARTTLS")
                        goesOn = await reader.ReadAsync(new char[1], closing.Token) == 1 && await AnswerAsync("encryption");
                }

                async Task<bool> AnswerAsync(string step)
                {
                    Steps.Enqueue(step);
                    await Before(step);
                    var answer = answers.GetValueOrDefault(step, "250 ok");
                    if (answer is not (HangUp or Silence))
                        await stream.WriteAsync(Encoding.ASCII.GetBytes($"{answer}\r\n"), closing.Token);
                    return answer != HangUp;
                }
            }
            catch (Exception ex) when (ex is SocketException or IOException or ObjectDisposedException or OperationCanceledException)
            {
                // The client or the test has ended the connection.
            }
        }
    }
}
