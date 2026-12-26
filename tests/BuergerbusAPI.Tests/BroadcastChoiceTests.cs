using System.Data.Common;
using System.Text.Json;
using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>Which choice of recipients is clear enough to be looked up, and what a broadcast is (F17), without a database.</summary>
[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "F17")]
public sealed class BroadcastChoiceTests
{
    // Every combination there is. Whatever is not clear is refused before anybody is looked for, and never taken for "everybody".
    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    public async Task OnlyAClearChoiceIsLookedUp(int? onlyInitiativeId)
    {
        foreach (var everybody in new[] { false, true })
            foreach (var roles in new List<string>?[] { null, [], ["Fahrer"], [" fahrer ", "Gast"], ["Fahrer", "Unbekannt"], [""] })
                foreach (var userIds in new List<int>?[] { null, [], [7], [7, 7] })
                    foreach (var initiativeIds in new List<int>?[] { null, [], [1], [1, 1], [1, 0], [-1] })
                    {
                        var isClear = (everybody, roles, userIds) switch
                        {
                            (true, null, null) or (false, ["Fahrer"] or [_, "Gast"], null) => initiativeIds is null or [1] or [1, 1],
                            (false, null, { Count: > 0 }) => initiativeIds is null,
                            _ => false
                        };

                        var isLookedUp = await IsLookedUpAsync(new("Test", "Testtext", "GeneralInfo", initiativeIds, roles, userIds, everybody), onlyInitiativeId);

                        Assert.True(isClear == isLookedUp, $"{(isLookedUp ? "Nicht abgelehnt" : "Abgelehnt")}: {JsonSerializer.Serialize(new { everybody, roles, userIds, initiativeIds })}");
                    }
    }

    // Whoever leaves something out has not chosen "everybody".
    [Fact]
    public void NothingIsChosenByItself()
    {
        var request = JsonSerializer.Deserialize<SendBroadcastNotificationRequest>("""{"Subject":"Test","Message":"Testtext","Type":"GeneralInfo"}""")!;

        Assert.Equal((false, null, null, null, null), (request.Everybody, request.Roles, request.UserIds, request.InitiativeIds, request.Id));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SendBroadcastNotificationRequest>("""{"Subject":"Test","Message":"Testtext","Type":"GeneralInfo","Email":"a@example.invalid"}"""));
    }

    // Otherwise the queue would treat it like the mail of that name, and somebody could have switched it off.
    [Fact]
    public void ABroadcastIsNoneOfTheOtherMails()
    {
        var everything = MailSelection.Kinds.Aggregate(default(Mailarten), (all, kind) => all | kind.Art);

        Assert.Empty(NotificationService.BroadcastTypes.Intersect(EmailTemplateService.Types, StringComparer.OrdinalIgnoreCase));
        Assert.All(NotificationService.BroadcastTypes, type => Assert.True(MailSelection.IsWanted(everything, type)));
    }

    private static async Task<bool> IsLookedUpAsync(SendBroadcastNotificationRequest request, int? onlyInitiativeId)
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql("Server=127.0.0.1", ServerVersion.Parse("11.4.14-mariadb")).AddInterceptors(new NoDatabase()).Options);
        var service = new NotificationService(db, new EmailSettings(), new HttpContextAccessor(), null!, null!);
        try
        {
            await service.SendBroadcastAsync(request, 1, onlyInitiativeId);
            Assert.Fail("Ohne Datenbank kann nichts eingereiht werden.");
            return true;
        }
        catch (DatabaseAskedException)
        {
            return true;
        }
        catch (InvalidOperationException refusal)
        {
            // The page shows this text.
            Assert.Null(refusal.InnerException);
            Assert.Matches(@"^(Bitte wähle .+|Rolle ist ungültig|Initiative ist ungültig)\.$", refusal.Message);
            return false;
        }
    }

    private sealed class NoDatabase : DbConnectionInterceptor
    {
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
            => throw new DatabaseAskedException();
    }

    private sealed class DatabaseAskedException : Exception;
}
