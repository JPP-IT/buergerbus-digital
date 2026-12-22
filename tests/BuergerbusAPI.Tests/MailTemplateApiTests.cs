using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "P6")]
public sealed class MailTemplateApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string TestMailPath = "/api/v1/admin/email/templates/UserCreated/test-send";

    // The address is part of the text of the request, because the path and its parameters end up in logs.
    [MariaDbFact]
    public async Task ATestMailGoesToTheAddressInTheRequest()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var email = $"probe-{Guid.NewGuid():N}@example.invalid";

        using var sent = await admin.PostAsJsonAsync(TestMailPath, new TestMailRequest(email));
        using var inTheAddress = await admin.PostAsJsonAsync($"{TestMailPath}?email={email}", new { });

        await ApiAssert.StatusAsync(HttpStatusCode.OK, sent);
        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, inTheAddress);
        Assert.Equal(1, await api.WithDbAsync(db => db.EmailOutbox.CountAsync(mail => mail.Recipient == email)));
    }

    [MariaDbTheory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("probe")]
    [InlineData("Probe <probe@example.invalid>")]
    public async Task ATestMailNeedsABareAddress(string? email)
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);

        using var response = await admin.PostAsJsonAsync(TestMailPath, new TestMailRequest(email));

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
        Assert.Equal("E-Mail ist ungültig.", await response.Content.ReadFromJsonAsync<string>());
    }
}
