using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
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

    // In a bundle (F12.6) only heading and main text of a message are left. An own template can say the date elsewhere.
    [MariaDbTheory]
    [InlineData("", "")]
    [InlineData("Hallo {{RecipientName}}, abgesagt wurde: {{RideList}}", "")]
    [InlineData("Hallo {{RecipientName}},", "Es geht um {{RideList}}")]
    [InlineData("Hallo {{RecipientName}}, es geht um den {{RideDate}}", "{{RideList}}")]
    [InlineData("Hallo {{RecipientName}},", "", "Abgesagt: {{RideList}}")]
    [Trait("Anforderung", "F12")]
    public async Task AMessageInABundleSaysWhatItsOwnMailWouldSay(string intro, string closing, string? subject = null)
    {
        const string type = RideEvents.Cancelled;
        var isDefault = intro.Length == 0;
        var own = EmailTemplateService.Default(type);
        if (!isDefault)
            await SaveAsync(own with { Subject = subject ?? own.Subject, Intro = intro, Body = "nichts weiter zu tun.", Closing = closing }, HttpStatusCode.OK);
        try
        {
            var part = await PartAsync(type);
            Assert.StartsWith("▸ Fahrt abgesagt\n", part);
            Assert.Contains("17.07.2026, 13:30 Uhr", part);
            Assert.DoesNotContain("{{", part);
            Assert.Equal(isDefault, part.Contains("Du warst als Fahrer eingetragen."));
            Assert.Equal(!isDefault, part.Contains("ichts weiter zu tun."));
        }
        finally
        {
            await ResetAsync(type);
        }
    }

    // Not a placeholder that a template has to have, but without it nobody knows which ride it is.
    [MariaDbFact]
    [Trait("Anforderung", "F12")]
    public async Task ADateThatStandsOnlyInTheSubjectComesAlong()
    {
        await SaveAsync(EmailTemplateService.Default(RideEvents.Updated) with { Body = "{{ChangedFieldsSummary}}" }, HttpStatusCode.OK);
        try
        {
            Assert.Equal("▸ Fahrt geändert\nGeändert: deine Fahrt am 17.07.2026\n\nDatum: 16.07.2026 → 17.07.2026\nStartzeit: 12:30 → 13:30", await PartAsync(RideEvents.Updated));
        }
        finally
        {
            await ResetAsync(RideEvents.Updated);
        }
    }

    // Everywhere else the driver is the one who is greeted. Here nobody would know who it was.
    [MariaDbFact]
    [Trait("Anforderung", "F18")]
    public async Task WhoHasTakenARideComesAlong()
    {
        await SaveAsync(EmailTemplateService.Default(RideEvents.Taken) with { Intro = "Hallo {{RecipientName}}, {{DriverName}} fährt.", Body = "{{RideList}}\n{{OverlapNote}}" }, HttpStatusCode.OK);
        try
        {
            Assert.Equal("▸ Fahrt übernommen\nHallo Max Mustermann, Erika Musterfrau fährt.\n\n17.07.2026, 13:30 Uhr\nBeim Übernehmen wurde keine Überschneidung gefunden.", await PartAsync(RideEvents.Taken));
        }
        finally
        {
            await ResetAsync(RideEvents.Taken);
        }
    }

    // The defaults have everything in the main text. Nothing around it is repeated for each message.
    [MariaDbFact]
    [Trait("Anforderung", "F12")]
    public async Task ADefaultMessageInABundleHasNoGreetingAndNoEnd()
    {
        foreach (var type in new[] { RideEvents.DriverAssigned, RideEvents.SelfRegistered, RideEvents.Updated, RideEvents.Cancelled, RideEvents.DriverRemoved, RideEvents.Reopened, RideEvents.Taken, "RentalRequestReceived" })
        {
            var template = EmailTemplateService.Default(type);
            var part = await PartAsync(type);
            Assert.DoesNotContain("Hallo", part);
            Assert.DoesNotContain(template.Closing, part);
            Assert.StartsWith($"▸ {template.Heading}\n{char.ToUpper(template.Body[0])}{template.Body[1..8]}", part);
        }
    }

    // Only in the subject they would be cut off, and the mail would say nothing.
    [MariaDbTheory]
    [InlineData(EmailTemplateService.NewsBundle, "{{Messages}}")]
    [InlineData(EmailTemplateService.DailyOverview, "{{Overview}}")]
    [Trait("Anforderung", "F12")]
    public async Task WhatIsLongBelongsIntoTheMainText(string type, string placeholder)
    {
        var own = EmailTemplateService.Default(type);
        await SaveAsync(own with { Subject = $"Neu: {placeholder}", Body = "Das ist neu." }, HttpStatusCode.BadRequest, $"{placeholder} muss im Haupttext stehen.");
        await SaveAsync(own with { Body = $"Das ist neu:\n\n{placeholder}" }, HttpStatusCode.OK);
        await ResetAsync(own.TemplateType);
    }

    [MariaDbFact]
    [Trait("Anforderung", "F12")]
    public async Task AnOwnTextIsWhatTheMailSays()
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        foreach (var definition in EmailTemplateService.Definitions)
        {
            var own = definition.DefaultTemplate with
            {
                Subject = "Eigener Betreff", Heading = "Eigene Überschrift", Intro = "Eigene Einleitung", Closing = "Eigener Abschluss", Signature = "Eigene Signatur", Footer = "Eigene Fußzeile",
                // Every placeholder that is offered has to be filled.
                Body = string.Join("\n", definition.AllowedPlaceholders.Select(name => $"{name}: {{{{{name}}}}}"))
            };
            await SaveAsync(own, HttpStatusCode.OK);
            try
            {
                using var preview = await admin.PostAsync($"/api/v1/admin/email/templates/{definition.Type}/preview", null);
                var mail = (await preview.Content.ReadFromJsonAsync<RenderedEmail>())!;
                Assert.Equal("Eigener Betreff", mail.Subject);
                Assert.All([own.Heading, own.Intro, own.Closing, own.Signature, own.Footer], text => Assert.Contains(text, WebUtility.HtmlDecode(mail.Html)));
                Assert.DoesNotContain("{{", mail.Html);
                Assert.All(definition.AllowedPlaceholders, name => Assert.Matches($"{name}: (<a |[^\\s<])", mail.Html));
            }
            finally
            {
                await ResetAsync(definition.Type);
            }

            Assert.NotEqual("Eigener Betreff", (await api.WithScopeAsync(services => services.GetRequiredService<EmailTemplateService>()
                .RenderAsync(definition.Type, EmailTemplateService.SampleContext(definition.Type)))).Subject);
        }
    }

    // It would stand in every mail as it is. The destination is only meant for the mails that may name it.
    [MariaDbTheory]
    [InlineData("Hallo {{RecipentName}},", "Diese Nachricht wurde automatisch erstellt.")]
    [InlineData("Ziel: {{Destination}}", "Diese Nachricht wurde automatisch erstellt.")]
    [InlineData("Hallo {{RecipientName}},", "{{Team}}")]
    [Trait("Anforderung", "F12")]
    public async Task APlaceholderNobodyFillsIsRefused(string intro, string footer)
    {
        await SaveAsync(EmailTemplateService.Default(RideEvents.Cancelled) with { Intro = intro, Footer = footer }, HttpStatusCode.BadRequest, "Unbekannter Platzhalter.");
        Assert.False(await api.WithDbAsync(db => db.EmailTemplates.AnyAsync(item => item.TemplateType == RideEvents.Cancelled)));
    }

    [MariaDbFact]
    [Trait("Anforderung", "F12")]
    public async Task TheHeadingsInABundleAreBold()
    {
        var mail = await api.WithScopeAsync(services => services.GetRequiredService<EmailTemplateService>()
            .RenderAsync(EmailTemplateService.NewsBundle, new NewsBundleTemplateContext("Max", "2", "▸ Eins & mehr\nText\n\n▸ Zwei\nText <b>")));

        Assert.Contains("<br /><strong>▸ Eins &amp; mehr</strong><br />Text<br /><br /><strong>▸ Zwei</strong><br />Text &lt;b&gt;</p>", mail.Html);
    }

    private Task<string> PartAsync(string type) => api.WithScopeAsync(services => services.GetRequiredService<EmailTemplateService>()
        .RenderPartAsync(type, EmailTemplateService.SampleContext(type), null));

    private async Task SaveAsync(EmailTemplateDto template, HttpStatusCode expected, string? message = null)
    {
        using var response = await (await api.ClientAsync(TestAccounts.AdminA)).PutAsJsonAsync($"/api/v1/admin/email/templates/{template.TemplateType}", template);
        await ApiAssert.StatusAsync(expected, response);
        if (message is not null)
            Assert.Equal(message, await response.Content.ReadFromJsonAsync<string>());
    }

    private async Task ResetAsync(string type)
    {
        using var response = await (await api.ClientAsync(TestAccounts.AdminA)).PostAsync($"/api/v1/admin/email/templates/{type}/reset", null);
        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, response);
    }
}
