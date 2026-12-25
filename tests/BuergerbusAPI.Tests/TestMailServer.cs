using System.Data.Common;
using System.Globalization;
using System.Net.Http.Json;
using BuergerbusAPI.Services;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>
/// The test mailbox (Mailpit) on this computer. The variable names only its ports, for example "SmtpPort=1027;WebPort=8027",
/// so a test can never reach another mail server.
/// </summary>
internal static class TestMailServer
{
    internal const string PortsVariable = "BUERGERBUS_TEST_MAILPIT";

    private static readonly HttpClient web = new();

    internal static string? SkipReason
        => string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PortsVariable)) ? $"{PortsVariable} ist nicht gesetzt." : null;

    // It needs no sign-in. Somebody could have the user name and password of a real mail server in the environment.
    internal static void Use(EmailSettings settings)
        => (settings.SmtpHost, settings.SmtpPort, settings.Username, settings.Password, settings.UseSsl) = ("127.0.0.1", Port("SmtpPort"), "", "", false);

    /// <summary>What has arrived for this address, the oldest first.</summary>
    internal static async Task<IReadOnlyList<ReceivedMail>> ReceivedAsync(string address)
    {
        var url = $"http://127.0.0.1:{Port("WebPort")}/api/v1";
        var found = await web.GetFromJsonAsync<Found>($"{url}/search?limit=100&query={Uri.EscapeDataString($"to:\"{address}\"")}");
        var mails = new List<ReceivedMail>();
        foreach (var message in found!.Messages.OrderBy(message => message.Created))
            mails.Add((await web.GetFromJsonAsync<ReceivedMail>($"{url}/message/{message.Id}"))!);
        return mails;
    }

    private static int Port(string name)
        => int.Parse((string)new DbConnectionStringBuilder { ConnectionString = Environment.GetEnvironmentVariable(PortsVariable) }[name], CultureInfo.InvariantCulture);

    private sealed record Found(Found.Message[] Messages)
    {
        internal sealed record Message(string Id, DateTimeOffset Created);
    }
}

internal sealed record ReceivedMail(ReceivedMail.Mailbox From, ReceivedMail.Mailbox[] To, string Subject, string Text, string Html)
{
    internal sealed record Mailbox(string Name, string Address);
}

/// <summary>Needs the database and the test mailbox.</summary>
public sealed class MailServerFactAttribute : FactAttribute
{
    public MailServerFactAttribute() => Skip = TestDatabase.SkipReason ?? TestMailServer.SkipReason;
}
