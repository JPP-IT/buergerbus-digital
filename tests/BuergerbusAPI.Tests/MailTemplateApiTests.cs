using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "P6")]
public sealed class MailTemplateApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string PreviewPath = "/api/v1/admin/email/templates/UserCreated/preview";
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

    // What is in the form, before it is saved and goes out in real mails.
    [MariaDbFact]
    public async Task ThePreviewAndTheTestMailShowTheDraft()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var email = $"probe-{Guid.NewGuid():N}@example.invalid";
        var draft = EmailTemplateService.Default("UserCreated") with { Subject = "Entwurf für {{UserName}}", Closing = "Noch nicht gespeichert" };

        using var preview = await admin.PostAsJsonAsync(PreviewPath, draft);
        using var sent = await admin.PostAsJsonAsync(TestMailPath, new TestMailRequest(email, draft));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, preview);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, sent);
        var shown = await preview.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Entwurf für Max Mustermann", shown.GetProperty("subject").GetString());
        Assert.Contains("Noch nicht gespeichert", shown.GetProperty("html").GetString());
        Assert.Contains("Noch nicht gespeichert", await api.ReadLatestMailAsync(email));
        Assert.False(await api.WithDbAsync(db => db.EmailTemplates.AnyAsync(template => template.TemplateType == "UserCreated")));
    }

    // It can be saved without one as well.
    [MariaDbFact]
    public async Task ADraftNeedsNoClosing()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var draft = EmailTemplateService.Default("UserCreated") with { Closing = null! };

        using var preview = await admin.PostAsJsonAsync(PreviewPath, draft);

        await ApiAssert.StatusAsync(HttpStatusCode.OK, preview);
    }

    [MariaDbFact]
    public async Task ADraftThatCannotBeSavedIsNotShownEither()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var email = $"probe-{Guid.NewGuid():N}@example.invalid";
        var draft = EmailTemplateService.Default("UserCreated") with { Heading = "{{Unbekannt}}" };

        using var preview = await admin.PostAsJsonAsync(PreviewPath, draft);
        using var sent = await admin.PostAsJsonAsync(TestMailPath, new TestMailRequest(email, draft));

        foreach (var response in new[] { preview, sent })
        {
            await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
            Assert.Equal("Unbekannter Platzhalter.", await response.Content.ReadFromJsonAsync<string>());
        }
        Assert.False(await api.WithDbAsync(db => db.EmailOutbox.AnyAsync(mail => mail.Recipient == email)));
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

    [MariaDbFact]
    [Trait("Anforderung", "F01")]
    public async Task TheMailForANewPasswordNamesTheInitiativeOfTheAccount()
    {
        const string path = "/api/v1/admin/email/templates/PasswordReset";
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        var template = EmailTemplateService.Default("PasswordReset");
        using var saved = await admin.PutAsJsonAsync(path, template with
        {
            Subject = "Neues Passwort, {{InitiativeName}}", Closing = "Initiative des Kontos: {{InitiativeName}}"
        });
        await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);
        var (_, email) = await api.CreateExtraAccountAsync();
        using var client = api.CreateAnonymousClient();

        using var requested = await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new ForgotPasswordRequest(email));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, requested);
        Assert.Equal("Neues Passwort, Testinitiative A",
            await api.WithDbAsync(db => db.EmailOutbox.Where(mail => mail.Recipient == email).Select(mail => mail.Subject).SingleAsync()));
        Assert.Contains("Initiative des Kontos: Testinitiative A", await api.ReadLatestMailAsync(email));
    }
}
