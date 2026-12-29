using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>The links everybody sees lead to pages that everybody can open.</summary>
[Trait("Bereich", "Seiten")]
[Trait("Anforderung", "F14")]
public sealed class PublicFooterApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string FooterLinks = "/api/v1/admin/footer-links";

    [MariaDbFact]
    public async Task ALinkToAPageThatWasWithdrawnIsLeftOutUntilThePageIsBack()
    {
        var (page, link) = await AddAsync();
        Assert.Contains(link.Label, await PublicLabelsAsync());

        await PublishAsync(page.Id, false);
        Assert.DoesNotContain(link.Label, await PublicLabelsAsync());

        await PublishAsync(page.Id, true);
        Assert.Contains(link.Label, await PublicLabelsAsync());
    }

    [MariaDbFact]
    public async Task ALinkToAPageThatWasWithdrawnCanBeSwitchedOffButNotOn()
    {
        var (page, link) = await AddAsync();
        await PublishAsync(page.Id, false);

        await SaveAsync(link, isActive: false, HttpStatusCode.OK);
        Assert.False(await api.WithDbAsync(db => db.FooterLinks.Where(item => item.Id == link.Id).Select(item => item.IsActive).SingleAsync()));

        await SaveAsync(link, isActive: true, HttpStatusCode.BadRequest);
        await PublishAsync(page.Id, true);
        await SaveAsync(link, isActive: true, HttpStatusCode.OK);
    }

    private async Task SaveAsync(FooterLink link, bool isActive, HttpStatusCode expected)
    {
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        using var saved = await admin.PutAsJsonAsync($"{FooterLinks}/{link.Id}",
            new UpdateFooterLinkRequest(link.Label, link.LinkType, link.SitePageId, null, link.SortOrder, isActive, false));
        await ApiAssert.StatusAsync(expected, saved);
        if (expected == HttpStatusCode.BadRequest)
            Assert.Equal("Interne Footer-Links müssen auf veröffentlichte Seiten zeigen.", await saved.Content.ReadFromJsonAsync<string>());
    }

    private async Task<string[]> PublicLabelsAsync()
        => [.. (await api.CreateAnonymousClient().GetFromJsonAsync<PublicFooterResponse>("/api/v1/public/footer"))!.Links.Select(link => link.Label)];

    private Task<int> PublishAsync(Guid pageId, bool isPublished) => api.WithDbAsync(db =>
        db.SitePages.Where(page => page.Id == pageId).ExecuteUpdateAsync(setters => setters.SetProperty(page => page.IsPublished, isPublished)));

    private Task<(SitePage Page, FooterLink Link)> AddAsync() => api.WithDbAsync(async db =>
    {
        var name = $"test-{Guid.NewGuid():N}";
        var page = new SitePage { Id = Guid.NewGuid(), Slug = name, Title = name, Content = "Test", IsPublished = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
        var link = new FooterLink
        {
            Id = Guid.NewGuid(), Label = name, LinkType = FooterLinkType.InternalPage, SitePageId = page.Id, IsActive = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        db.AddRange(page, link);
        await db.SaveChangesAsync();
        return (page, link);
    });
}
