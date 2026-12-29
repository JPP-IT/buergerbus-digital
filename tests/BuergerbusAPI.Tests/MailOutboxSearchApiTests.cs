using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Tests.Seed;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>What the page of the mails finds with its search field, in the whole history and not only on the page one sees.</summary>
[Trait("Bereich", "Mail")]
[Trait("Anforderung", "F12")]
public sealed class MailOutboxSearchApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    [MariaDbFact]
    public async Task TheSearchCoversAllMailsAndCountsWhatItFinds()
    {
        var word = Word();
        // Older than a whole page of others.
        for (var number = 0; number < 27; number++) await AddAsync(subject: $"Fahrt {word}", daysAgo: 30);
        for (var number = 0; number < 25; number++) await AddAsync();

        var first = await FindAsync($"search={word}");
        var second = await FindAsync($"search={word}&page=2");

        Assert.Equal((25, 27), (first.Items.Count, first.TotalCount));
        Assert.Equal((2, 27), (second.Items.Count, second.TotalCount));
        Assert.All([.. first.Items, .. second.Items], mail => Assert.Equal($"Fahrt {word}", mail.Subject));
        Assert.Equal(27, first.Items.Concat(second.Items).Select(mail => mail.Id).Distinct().Count());
    }

    // The address of a mail that has left is stored shortened, so the search shortens what it looks for.
    [MariaDbFact]
    public async Task AWholeAddressFindsItsMailsBeforeAndAfterTheyHaveLeft()
    {
        var domain = $"{Word()}.example.invalid";
        var sent = await AddAsync(recipient: $"e***@{domain}", status: "Sent");
        var waiting = await AddAsync(recipient: $"erika@{domain}");
        var other = await AddAsync(recipient: $"m***@{domain}", status: "Sent");

        Assert.Equal([sent, waiting], await IdsAsync($" Erika@{domain} "));
        // Somebody who has not typed all of it, and somebody who only knows the end.
        Assert.Equal([sent, waiting], await IdsAsync($"erika@{domain[..12]}"));
        Assert.Equal([sent, waiting, other], await IdsAsync($"@{domain}"));
    }

    // Of such an address nothing is left that could be searched for. All others like it would be found instead.
    [MariaDbFact]
    public async Task AnAddressWithASingleLetterDoesNotFindTheMailsOfOthers()
    {
        var domain = $"{Word()}.example.invalid";
        var waiting = await AddAsync(recipient: $"a@{domain}");
        await AddAsync(recipient: "***", status: "Sent");

        Assert.Equal([waiting], await IdsAsync($"a@{domain}"));
    }

    [MariaDbTheory]
    [InlineData("%")]
    [InlineData("_")]
    [InlineData("\\")]
    public async Task ASignThatStandsForOthersInTheDatabaseIsSearchedForItself(string sign)
    {
        var word = Word();
        var meant = await AddAsync(subject: $"{word}{sign}{word}");
        await AddAsync(subject: $"{word}x{word}");

        Assert.Equal([meant], await IdsAsync($"{word}{sign}{word}"));
    }

    // The names of the kinds and of the states are those of the page, so it says which of them it means.
    [MariaDbFact]
    public async Task TheKindsAndStatesThePageMeansAreFoundAsWell()
    {
        var word = Word();
        var byKind = await AddAsync(type: $"Test:{word}");
        var byState = await AddAsync(status: word);
        var bySubject = await AddAsync(subject: $"Text {word}x");
        await AddAsync();

        var found = await FindAsync($"search={word}x&code={Uri.EscapeDataString($"Test:{word}")}&code={word}");

        Assert.Equal(Sorted(byKind, byState, bySubject), Sorted([.. found.Items.Select(mail => mail.Id)]));
    }

    [MariaDbFact]
    public async Task TheSearchAndTheFiltersCountTogether()
    {
        var word = Word();
        var failed = await AddAsync(subject: word, status: "Failed");
        await AddAsync(subject: word);
        await AddAsync(status: "Failed");

        var found = await FindAsync($"search={word}&status=Failed");

        Assert.Equal(failed, Assert.Single(found.Items).Id);
        Assert.Equal(1, found.TotalCount);
    }

    private static string Word() => $"w{Guid.NewGuid():N}"[..20];

    private static Guid[] Sorted(params Guid[] ids) => [.. ids.Order()];

    private Task<Guid> AddAsync(string subject = "Test", string recipient = "", string type = "GeneralInfo", string status = "Pending", int daysAgo = 0)
        => api.WithDbAsync(async db =>
        {
            // The worker of the application leaves it alone.
            var mail = new EmailOutbox
            {
                Id = Guid.NewGuid(), Subject = subject, Recipient = recipient, EmailType = type, Status = status,
                CreatedAtUtc = DateTime.UtcNow.AddDays(-daysAgo), NextAttemptUtc = DateTime.UtcNow.AddYears(1)
            };
            db.EmailOutbox.Add(mail);
            await db.SaveChangesAsync();
            return mail.Id;
        });

    private async Task<PagedEmailOutboxDto> FindAsync(string filter)
        => (await (await api.ClientAsync(TestAccounts.AdminA)).GetFromJsonAsync<PagedEmailOutboxDto>($"/api/v1/admin/email/outbox?{filter}"))!;

    // In the order in which they were added.
    private async Task<Guid[]> IdsAsync(string search)
        => [.. (await FindAsync($"search={Uri.EscapeDataString(search)}")).Items.Reverse().Select(mail => mail.Id)];
}
