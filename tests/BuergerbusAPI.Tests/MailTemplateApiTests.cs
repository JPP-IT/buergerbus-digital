using System.Net;
using System.Net.Http.Json;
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

    // The defaults have everything in the main text. Nothing around it is repeated for each message.
    [MariaDbFact]
    [Trait("Anforderung", "F12")]
    public async Task ADefaultMessageInABundleHasNoGreetingAndNoEnd()
    {
        foreach (var type in new[] { RideEvents.DriverAssigned, RideEvents.SelfRegistered, RideEvents.Updated, RideEvents.Cancelled, RideEvents.DriverRemoved, RideEvents.Reopened, "RentalRequestReceived" })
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
