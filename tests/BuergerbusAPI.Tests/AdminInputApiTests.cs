using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.Models;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

// Missing, unknown and far too long values get an answer that says what is wrong instead of a failure of the server.
[Trait("Bereich", "Eingaben")]
[Trait("Anforderung", "P6")]
public sealed class AdminInputApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string Pages = "/api/v1/admin/pages";
    private const string FooterLinks = "/api/v1/admin/footer-links";
    private const string Notices = "/api/v1/admin/notifications";
    private const string Broadcasts = "/api/v1/admin/broadcast-emails";
    private const string Template = "/api/v1/admin/email/templates/TripSelfRegistered";

    [MariaDbTheory]
    [InlineData("slug", null, "Slug darf nur Kleinbuchstaben, Zahlen und Bindestriche enthalten.")]
    [InlineData("slug", 201, "Das Feld „Slug“ darf höchstens 200 Zeichen lang sein.")]
    [InlineData("title", null, "Titel ist erforderlich.")]
    [InlineData("title", 201, "Das Feld „Titel“ darf höchstens 200 Zeichen lang sein.")]
    [InlineData("content", null, "Inhalt ist erforderlich.")]
    [InlineData("content", 100_001, "Das Feld „Inhalt“ darf höchstens 100000 Zeichen lang sein.")]
    public async Task APageKeepsToTheLimits(string field, int? length, string message)
    {
        var page = Page(NewSlug());
        await AssertRefusedAsync(HttpMethod.Post, Pages, With(page, field, Text(length)), message);

        var id = await CreateAsync(Pages, page);
        await AssertRefusedAsync(HttpMethod.Put, $"{Pages}/{id}", With(page, field, Text(length)), message);
    }

    [MariaDbTheory]
    [InlineData("label", null, "Label ist erforderlich.")]
    [InlineData("label", 201, "Das Feld „Label“ darf höchstens 200 Zeichen lang sein.")]
    [InlineData("externalUrl", null, "Externe URL ist erforderlich.")]
    [InlineData("externalUrl", 2_001, "Das Feld „Externe URL“ darf höchstens 2000 Zeichen lang sein.")]
    public async Task AFooterLinkKeepsToTheLimits(string field, int? length, string message)
    {
        var link = FooterLink();
        var value = field == "externalUrl" && length is not null ? Url(length.Value) : Text(length);
        await AssertRefusedAsync(HttpMethod.Post, FooterLinks, With(link, field, value), message);

        var id = await CreateAsync(FooterLinks, link);
        await AssertRefusedAsync(HttpMethod.Put, $"{FooterLinks}/{id}", With(link, field, value), message);
    }

    [MariaDbTheory]
    [InlineData("audience", "Die Zielgruppe ist unbekannt.")]
    [InlineData("priority", "Die Priorität ist unbekannt.")]
    public async Task ANoticeNeedsAKnownAudienceAndPriority(string field, string message)
    {
        var notice = Notice();
        await AssertRefusedAsync(HttpMethod.Post, Notices, With(notice, field, 99), message);

        var id = await CreateAsync(Notices, notice, HttpStatusCode.Created);
        await AssertRefusedAsync(HttpMethod.Put, $"{Notices}/{id}", With(notice, field, 99), message);
    }

    // Such entries could be saved before. They must not hide all the others.
    [MariaDbFact]
    public async Task ANoticeForAnUnknownAudienceIsStillListed()
    {
        var id = Guid.NewGuid();
        await api.WithDbAsync(db =>
        {
            db.AdminNotifications.Add(new AdminNotification
            {
                Id = id, Title = "Test", Message = "Test", Audience = (AdminNotificationAudience)99, Priority = AdminNotificationPriority.Info,
                ValidFromUtc = DateTime.UtcNow, CreatedAtUtc = DateTime.UtcNow
            });
            return db.SaveChangesAsync();
        });

        using var response = await (await AdminAsync()).GetAsync(Notices);

        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        Assert.Contains(id.ToString(), await response.Content.ReadAsStringAsync());
    }

    [MariaDbTheory]
    [InlineData("subject", null, "Betreff ist erforderlich.")]
    [InlineData("subject", 151, "Das Feld „Betreff“ darf höchstens 150 Zeichen lang sein.")]
    [InlineData("message", null, "Nachricht ist erforderlich.")]
    [InlineData("message", 4_001, "Das Feld „Nachricht“ darf höchstens 4000 Zeichen lang sein.")]
    [InlineData("type", null, "Typ ist erforderlich.")]
    [InlineData("type", 51, "Das Feld „Typ“ darf höchstens 50 Zeichen lang sein.")]
    [InlineData("type", 50, "Typ ist ungültig.")]
    [InlineData("roles", null, "Rolle ist ungültig.")]
    [Trait("Anforderung", "F17")]
    public async Task ABroadcastKeepsToTheLimits(string field, int? length, string message)
    {
        var broadcast = new Dictionary<string, object?> { ["subject"] = "Test", ["message"] = "Test", ["type"] = "GeneralInfo", ["roles"] = new[] { "Admin" } };

        await AssertRefusedAsync(HttpMethod.Post, Broadcasts, With(broadcast, field, field == "roles" ? new string?[] { null } : Text(length)), message);
    }

    [MariaDbTheory]
    [InlineData("subject", 251, "Das Feld „Betreff“ darf höchstens 250 Zeichen lang sein.")]
    [InlineData("heading", 4_001, "Das Feld „Überschrift“ darf höchstens 4000 Zeichen lang sein.")]
    [InlineData("intro", 4_001, "Das Feld „Einleitung“ darf höchstens 4000 Zeichen lang sein.")]
    [InlineData("body", 4_001, "Das Feld „Haupttext“ darf höchstens 4000 Zeichen lang sein.")]
    [InlineData("closing", 4_001, "Das Feld „Abschluss“ darf höchstens 4000 Zeichen lang sein.")]
    [InlineData("signature", 4_001, "Das Feld „Signatur“ darf höchstens 4000 Zeichen lang sein.")]
    [InlineData("footer", 4_001, "Das Feld „Fußzeile“ darf höchstens 4000 Zeichen lang sein.")]
    [InlineData("body", null, "Pflichtfelder dürfen nicht leer sein.")]
    public async Task AMailTemplateKeepsToTheLimits(string field, int? length, string message)
        => await AssertRefusedAsync(HttpMethod.Put, Template, With(MailTemplate(), field, Text(length)), message);

    // The page does not ask for it either.
    [MariaDbFact]
    public async Task AMailTemplateNeedsNoClosing()
    {
        using var saved = await SendAsync(HttpMethod.Put, Template, With(MailTemplate(), "closing", null));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, saved);
        Assert.Equal("", (await saved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("closing").GetString());
    }

    // Entries from before the limits stay editable as long as the long text itself is not changed.
    [MariaDbFact]
    public async Task FormerLongerTextsCanStillBeSaved()
    {
        var slug = NewSlug() + Text(180);
        var pageId = await CreateAsync(Pages, Page(NewSlug()));
        var linkId = await CreateAsync(FooterLinks, FooterLink());
        using (var template = await SendAsync(HttpMethod.Put, Template, MailTemplate()))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, template);
        await api.WithDbAsync(async db =>
        {
            await db.SitePages.Where(page => page.Id == pageId).ExecuteUpdateAsync(setters => setters
                .SetProperty(page => page.Slug, slug).SetProperty(page => page.Title, Text(300)).SetProperty(page => page.Content, Text(150_000)));
            await db.FooterLinks.Where(link => link.Id == linkId).ExecuteUpdateAsync(setters => setters
                .SetProperty(link => link.Label, Text(300)).SetProperty(link => link.ExternalUrl, Url(3_000)));
            return await db.EmailTemplates.ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Body, Text(5_000)));
        });

        using var savedPage = await SendAsync(HttpMethod.Put, $"{Pages}/{pageId}",
            With(With(Page(slug), "title", Text(300)), "content", Text(150_000)));
        using var savedLink = await SendAsync(HttpMethod.Put, $"{FooterLinks}/{linkId}",
            With(With(FooterLink(), "label", Text(300)), "externalUrl", Url(3_000)));
        using var savedTemplate = await SendAsync(HttpMethod.Put, Template, With(MailTemplate(), "body", Text(5_000)));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, savedPage);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, savedLink);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, savedTemplate);
    }

    [MariaDbTheory]
    [InlineData("/api/v1/users?pageSize=100&page=")]
    [InlineData("/api/v1/admin/audit-logs?pageSize=100&page=")]
    [InlineData("/api/v1/admin/broadcast-emails?pageSize=100&page=")]
    [InlineData("/api/v1/admin/email/outbox?pageSize=100&page=")]
    public async Task APageFarBehindTheEndIsEmpty(string path)
    {
        var admin = await AdminAsync();

        using var behindTheEnd = await admin.GetAsync(path + int.MaxValue);
        using var beforeTheStart = await admin.GetAsync(path + int.MinValue);

        await ApiAssert.StatusAsync(HttpStatusCode.OK, behindTheEnd);
        Assert.Empty((await behindTheEnd.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray());
        await ApiAssert.StatusAsync(HttpStatusCode.OK, beforeTheStart);
    }

    private Task<HttpClient> AdminAsync() => api.ClientAsync(TestAccounts.AdminA);

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, Dictionary<string, object?> body)
    {
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
        return await (await AdminAsync()).SendAsync(request);
    }

    private async Task AssertRefusedAsync(HttpMethod method, string path, Dictionary<string, object?> body, string message)
    {
        using var response = await SendAsync(method, path, body);

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, response);
        Assert.Equal(message, await response.Content.ReadFromJsonAsync<string>());
    }

    private async Task<Guid> CreateAsync(string path, Dictionary<string, object?> body, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var created = await SendAsync(HttpMethod.Post, path, body);
        await ApiAssert.StatusAsync(expected, created);
        return (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static Dictionary<string, object?> With(Dictionary<string, object?> body, string field, object? value) => new(body) { [field] = value };

    private static Dictionary<string, object?> Page(string slug)
        => new() { ["slug"] = slug, ["title"] = "Test", ["content"] = "Test", ["isPublished"] = false, ["showInFooter"] = false };

    private static Dictionary<string, object?> FooterLink()
        => new() { ["label"] = "Test", ["linkType"] = "ExternalUrl", ["externalUrl"] = "https://example.invalid", ["sortOrder"] = 1, ["isActive"] = false };

    private static Dictionary<string, object?> Notice()
        => new() { ["title"] = "Test", ["message"] = "Test", ["audience"] = "All", ["priority"] = "Info", ["validFromUtc"] = DateTime.UtcNow, ["isActive"] = false };

    private static Dictionary<string, object?> MailTemplate() => new()
    {
        ["subject"] = "Test", ["heading"] = "Test", ["intro"] = "Test", ["body"] = "Test", ["closing"] = "Test", ["signature"] = "Test", ["footer"] = "Test"
    };

    private static string Url(int length) => "https://example.invalid/".PadRight(length, 'a');

    private static string NewSlug() => $"test-{Guid.NewGuid():N}";

    private static string? Text(int? length) => length is { } count ? new string('a', count) : null;
}
