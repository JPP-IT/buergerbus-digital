using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>
/// Hours can pass between preparing a mail and sending it, and more until somebody sends it once more. Whoever must not know
/// its content any more does not get it, and nobody gets a link that is no longer valid.
/// </summary>
[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "F12")]
public sealed class HeldBackMailApiTests(SeededApiFixture fixture) : MailApiTests(fixture)
{
    private const string NoAccount = "Nicht gesendet: Das Konto ist gesperrt oder gelöscht.";
    private const string NotTheirs = "Nicht gesendet: Die Person darf diese Angaben nicht mehr sehen, zum Beispiel weil sie die Initiative gewechselt hat.";
    private const string DeadLink = "Nicht gesendet: Der Link ist abgelaufen oder schon benutzt. Über „Passwort vergessen“ bekommt die Person einen neuen.";
    private const string AlreadyActive = "Nicht gesendet: Das Konto ist schon aktiviert. Hier ist nichts mehr zu tun.";

    [MariaDbFact]
    public async Task WhoIsBlockedDeletedOrHasMovedGetsNoRideDataThatIsStillWaiting()
    {
        await ForgetMailsAsync();
        var (driver, blocked, deleted) = (await AddDriverWithMailAsync(), await AddDriverWithMailAsync(), await AddDriverWithMailAsync());
        var (moved, notDriving) = (await AddDriverWithMailAsync(), await AddDriverWithMailAsync());
        foreach (var item in new[] { driver, blocked, deleted, moved, notDriving })
            await PlanAsync(NextStart(), item.Driver);
        await SetActiveAsync(blocked.User, false);
        var toDeleted = await MailToAsync(deleted.Email);
        await DeleteAccountAsync(deleted.User);
        await MoveAsync(moved.User);
        await api.WithDbAsync(db => db.Fahrer.Where(item => item.Id == notDriving.Driver).ExecuteUpdateAsync(set => set.SetProperty(item => item.Aktiv, false)));

        var server = await SendAllAsync();

        Assert.Contains(driver.Email, server.Received);
        Assert.Empty(server.Received.Intersect([blocked.Email, deleted.Email, moved.Email, notDriving.Email]));
        // Whoever is unblocked can still get it, so the text stays.
        foreach (var (who, reason) in new[] { (blocked, NoAccount), (moved, NotTheirs), (notDriving, NotTheirs) })
        {
            var mail = await MailToAsync(who.Email);
            Assert.NotNull(mail.TemplateDataJson);
            await AssertHeldBackAsync(mail, reason);
        }
        await AssertHeldBackAsync(await MailAsync(toDeleted.Id), NoAccount);
        var numbers = await (await api.ClientAsync(TestAccounts.AdminA)).GetFromJsonAsync<EmailDashboardDto>("/api/v1/admin/email/dashboard");
        Assert.Equal((0, 0, 4), (numbers!.Pending, numbers.Processing, numbers.Failed));
    }

    // Nobody can get it any more. The text has names, times and addresses in it.
    [MariaDbTheory]
    [InlineData("waiting")]
    [InlineData("on its way")]
    [InlineData("failed")]
    [InlineData("held back")]
    [InlineData("link")]
    [InlineData("test")]
    public async Task OfTheMailsToADeletedAccountNeitherTheTextNorTheAddressIsLeft(string state)
    {
        await ForgetMailsAsync();
        var (deleted, other) = (await AddDriverWithMailAsync(), await AddDriverWithMailAsync());
        await PlanAsync(NextStart(), other.Driver);
        if (state == "link")
        {
            using var client = api.CreateAnonymousClient();
            using var asked = await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new ForgotPasswordRequest(deleted.Email));
            await ApiAssert.StatusAsync(HttpStatusCode.OK, asked);
        }
        else
        {
            await PlanAsync(NextStart(), deleted.Driver);
        }
        var mail = await MailToAsync(deleted.Email);
        if (state == "held back")
        {
            await SetActiveAsync(deleted.User, false);
            await SendAllAsync();
        }
        await api.WithDbAsync(db => db.EmailOutbox.Where(item => item.Id == mail.Id).ExecuteUpdateAsync(set => set
            .SetProperty(item => item.Status, item => state == "failed" || state == "test" ? "Failed" : state == "on its way" ? "Processing" : item.Status)
            .SetProperty(item => item.NotificationRecipientId, item => state == "test" ? null : item.NotificationRecipientId)));
        var toOther = await api.WithDbAsync(db => db.EmailOutbox.AsNoTracking().SingleAsync(item => item.NotificationRecipientId != mail.NotificationRecipientId && item.EmailType == "TripDriverAssigned" && item.Id != mail.Id));

        await DeleteAccountAsync(deleted.User);

        var left = await MailAsync(mail.Id);
        // The name can be the address, as with the first account.
        Assert.Equal(($"{deleted.Email[0]}***{deleted.Email[deleted.Email.IndexOf('@')..]}", null, null), (left.Recipient, left.RecipientName, left.TemplateDataJson));
        var untouched = await MailAsync(toOther.Id);
        Assert.Equal((toOther.Recipient, toOther.TemplateDataJson), (untouched.Recipient, untouched.TemplateDataJson));
        if (state == "on its way")
            return;
        Assert.DoesNotContain(left.Recipient, (await SendAllAsync()).Received);
        left = await MailAsync(mail.Id);
        Assert.Equal("Failed", left.Status);
        Assert.Equal((HttpStatusCode.BadRequest, NoAccount), await SendAgainAsync(left));
    }

    // A mail to them is being prepared: that keeps their news to itself, makes older mails urgent and stores the new one.
    [MariaDbFact]
    public async Task AMailThatIsMadeDuringTheDeletionIsNotLeftBehind()
    {
        await ForgetMailsAsync();
        var deleted = await AddDriverWithMailAsync();
        await PlanAsync(NextStart(), deleted.Driver);
        var older = await MailToAsync(deleted.Email);
        await api.WithDbAsync(async db =>
        {
            db.WaitingNews.Add(new WaitingNews { UserId = deleted.User, InitiativeId = api.Data.InitiativeA, RideId = 1, EventJson = "{}", CreatedAtUtc = DateTime.UtcNow.AddYears(1) });
            return await db.SaveChangesAsync();
        });

        Assert.Equal([HttpStatusCode.NoContent], await DuringAsync(
            db => db.WaitingNews.Where(news => news.UserId == deleted.User).ExecuteDeleteAsync(),
            admin => [admin.DeleteAsync($"/api/v1/users/{deleted.User}")],
            async db =>
            {
                await db.EmailOutbox.Where(mail => mail.Id == older.Id).ExecuteUpdateAsync(set => set.SetProperty(mail => mail.IsUrgent, true));
                await AddCopyAsync(db, older);
            }));

        await AssertForgottenAsync(deleted.Email, 2);
    }

    // A broadcast is stored for more than a thousand people at once, and nothing waits for that.
    [MariaDbFact]
    public async Task AMailThatIsStoredAfterTheDeletionIsForgottenOnceItIsHeldBack()
    {
        await ForgetMailsAsync();
        var deleted = await AddDriverWithMailAsync();
        await PlanAsync(NextStart(), deleted.Driver);
        var mail = await MailToAsync(deleted.Email);
        await DeleteAccountAsync(deleted.User);
        await ForgetMailsAsync();
        await api.WithDbAsync(async db => { await AddCopyAsync(db, mail); return 0; });

        Assert.Empty((await SendAllAsync()).Received);

        await AssertForgottenAsync(deleted.Email, 1);
    }

    private static Task AddCopyAsync(AppDbContext db, EmailOutbox mail)
    {
        db.EmailOutbox.Add(new EmailOutbox
        {
            Id = Guid.NewGuid(), EmailType = mail.EmailType, Recipient = mail.Recipient, RecipientName = mail.Recipient, Subject = mail.Subject, TemplateName = mail.TemplateName,
            TemplateDataJson = mail.TemplateDataJson, Status = "Pending", CreatedAtUtc = DateTime.UtcNow, NextAttemptUtc = DateTime.UtcNow, NotificationId = mail.NotificationId,
            NotificationRecipientId = mail.NotificationRecipientId, InitiativeId = mail.InitiativeId
        });
        return db.SaveChangesAsync();
    }

    private async Task AssertForgottenAsync(string address, int count)
    {
        // Not those to the disposition: the ride is open again.
        var mails = await api.WithDbAsync(db => db.EmailOutbox.AsNoTracking().Where(mail => mail.EmailType == "TripDriverAssigned").ToListAsync());
        Assert.Equal(Enumerable.Repeat(($"{address[0]}***{address[address.IndexOf('@')..]}", (string?)null, (string?)null), count), mails.Select(mail => (mail.Recipient, mail.RecipientName, mail.TemplateDataJson)));
    }

    // The mail had failed before the account was blocked.
    [MariaDbFact]
    public async Task AFailedMailIsOnlySentAgainWhileThePersonMayKnowIt()
    {
        await ForgetMailsAsync();
        var driver = await AddDriverWithMailAsync();
        await PlanAsync(NextStart(), driver.Driver);
        var mail = await MailToAsync(driver.Email);
        await api.WithDbAsync(db => db.EmailOutbox.Where(item => item.Id == mail.Id).ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, "Failed").SetProperty(item => item.Attempts, 5)));
        // The history can be deleted before the mail.
        await api.WithDbAsync(db => db.Notifications.Where(item => item.Id == mail.NotificationId).ExecuteDeleteAsync());

        await SetActiveAsync(driver.User, false);
        Assert.Equal((HttpStatusCode.BadRequest, NoAccount), await SendAgainAsync(mail));
        Assert.Equal(("Failed", 5), ((await MailToAsync(driver.Email)).Status, (await MailToAsync(driver.Email)).Attempts));

        await SetActiveAsync(driver.User, true);
        Assert.Equal(HttpStatusCode.OK, (await SendAgainAsync(mail)).Status);
        Assert.Contains(driver.Email, (await SendAllAsync()).Received);
    }

    // The administration blocks somebody while the next mail to them is about to leave.
    [MariaDbFact]
    public async Task AMailThatLeavesDuringTheBlockingWaitsForIt()
    {
        await ForgetMailsAsync();
        var driver = await AddDriverWithMailAsync();
        await PlanAsync(NextStart(), driver.Driver);

        var server = await api.WithDbAsync(async db =>
        {
            await using var blocking = await db.Database.BeginTransactionAsync();
            // As everybody does who changes an account.
            await db.Database.ExecuteSqlRawAsync("SELECT Id FROM Rollen ORDER BY Id FOR UPDATE");
            await db.Benutzer.Where(user => user.Id == driver.User).ExecuteUpdateAsync(set => set.SetProperty(user => user.Aktiv, false));
            var sending = SendAllAsync();
            await SeededApiFixture.SomebodyWaitsAsync(db);
            await blocking.CommitAsync();
            return await sending;
        });

        Assert.Empty(server.Received);
        await AssertHeldBackAsync(await MailToAsync(driver.Email), NoAccount);
    }

    // Before somebody can move, they are taken out of their rides. They still have to hear of that, also together.
    [MariaDbFact]
    public async Task WhoHasMovedStillGetsABundleThatOnlyTellsWhatIsNotTheirsAnyMore()
    {
        await ForgetMailsAsync();
        api.Host.SendsNewsAtOnce = false;
        try
        {
            var (moved, mixed, stayed) = (await AddDriverWithMailAsync(), await AddDriverWithMailAsync(), await AddDriverWithMailAsync());
            var rides = new List<(int Driver, FahrtenDto Ride)>();
            foreach (var driver in new[] { moved, moved, mixed, stayed })
                rides.Add((driver.Driver, await PlanAsync(NextStart(), driver.Driver)));
            await BundleAsync();
            await ForgetMailsAsync();
            // Two of the same kind would be one message.
            using (var deleted = await DeleteAsync(rides[0].Ride.Id))
                await ApiAssert.StatusAsync(HttpStatusCode.OK, deleted);
            foreach (var (_, ride) in rides.Skip(1))
                await SaveAsync(Edit(ride) with { Fahrt = Edit(ride).Fahrt with { FahrerId = null } }, ride.Id);
            await PlanAsync(NextStart(), mixed.Driver);
            await PlanAsync(NextStart(), stayed.Driver);
            await BundleAsync();
            Assert.All([await MailToAsync(moved.Email), await MailToAsync(mixed.Email), await MailToAsync(stayed.Email)], mail => Assert.Equal("NewsBundle", mail.EmailType));
            await MoveAsync(moved.User);
            await MoveAsync(mixed.User);

            var server = await SendAllAsync();

            Assert.Equal(new[] { moved.Email, stayed.Email }.Order(), server.Received.Intersect([moved.Email, mixed.Email, stayed.Email]).Order());
            await AssertHeldBackAsync(await MailToAsync(mixed.Email), NotTheirs);
        }
        finally
        {
            api.Host.SendsNewsAtOnce = true;
        }

        Task BundleAsync() => new MailBundleService(api.Host.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<MailBundleService>.Instance)
            .SendDueAsync(DateTime.UtcNow + MailBundleService.Interval);
    }

    // A new kind of mail has to be entered here, so that somebody decides what happens to it. Those with a link are below.
    [MariaDbTheory]
    [InlineData("stays", "DailyOverview NewsBundle RentalRequestAccepted RentalRequestCancelled RentalRequestReceived RentalRequestRejected RideTaken TripCancelled TripChangedShortNotice TripDriverAssigned TripDriverRemoved TripReopened TripSelfRegistered TripUpdated")]
    [InlineData("moves", "TripCancelled TripDriverRemoved")]
    [InlineData("becomes a guest", "RentalRequestAccepted RentalRequestCancelled RentalRequestRejected TripCancelled TripDriverRemoved")]
    [InlineData("is blocked", "")]
    public async Task EachKindOfMailIsOnlySentToThoseWhoMayStillKnowIt(string change, string expected)
    {
        await ForgetMailsAsync();
        var kinds = new Dictionary<string, string>();
        foreach (var type in EmailTemplateService.Types.Except(["UserCreated", "PasswordReset"]))
        {
            var (id, email) = await api.CreateExtraAccountAsync(AuthUtils.DisponentRole, AuthUtils.FahrerRole);
            kinds[email] = type;
            await api.WithScopeAsync(async services =>
            {
                var user = await services.GetRequiredService<AppDbContext>().Benutzer.SingleAsync(item => item.Id == id);
                var mail = await services.GetRequiredService<EmailTemplateService>().RenderAsync(type, EmailTemplateService.SampleContext(type));
                await services.GetRequiredService<EmailOutboxService>().EnqueueAsync(type, mail, user, user.InitiativeId, isUrgent: false);
                return true;
            });
            if (change == "moves")
                await MoveAsync(id);
            if (change == "is blocked")
                await SetActiveAsync(id, false);
            if (change != "becomes a guest")
                continue;
            await api.WithDbAsync(db => db.BenutzerRollen.Where(item => item.BenutzerId == id).ExecuteDeleteAsync());
            await api.WithDbAsync(db => db.Fahrer.Where(item => item.BenutzerId == id).ExecuteUpdateAsync(set => set.SetProperty(item => item.Aktiv, false)));
        }

        var server = await SendAllAsync();

        Assert.Equal(expected, string.Join(" ", server.Received.Select(address => kinds[address]).Order(StringComparer.Ordinal)));
    }

    [MariaDbFact]
    [Trait("Anforderung", "F17")]
    public async Task ABroadcastDoesNotReachWhoIsBlockedOrDeletedMeanwhileAndTellsWhy()
    {
        await ForgetMailsAsync();
        var (initiative, _) = await AddInitiativeAsync();
        var (reached, blocked, deleted, moved) = (await AddMemberAsync(initiative), await AddMemberAsync(initiative), await AddMemberAsync(initiative), await AddMemberAsync(initiative));
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        using var queued = await admin.PostAsJsonAsync("/api/v1/admin/broadcast-emails", new { subject = "Rundmail", message = "Test", type = "GeneralInfo", everybody = true, initiativeIds = new[] { initiative } });
        await ApiAssert.StatusAsync(HttpStatusCode.OK, queued);
        var broadcast = (await queued.Content.ReadFromJsonAsync<NotificationResultDto>())!.NotificationId;
        await SetActiveAsync(blocked.Id, false);
        await DeleteAccountAsync(deleted.Id);
        await MoveAsync(moved.Id);

        var server = await SendAllAsync();

        // It names no ride, and whoever has moved was meant when it was sent.
        Assert.Equal(new[] { reached.Email, moved.Email }.Order(), server.Received.Order());
        var details = (await admin.GetFromJsonAsync<NotificationDetailsDto>($"/api/v1/admin/broadcast-emails/{broadcast}"))!;
        Assert.Equal("PartiallyFailed", details.Status);
        Assert.Equal([("Failed", NoAccount), ("Failed", NoAccount), ("Sent", null), ("Sent", null)],
            details.Recipients.Select(item => (item.Status, item.ErrorMessage)).OrderBy(item => item.Status, StringComparer.Ordinal));
    }

    [MariaDbTheory]
    [InlineData("valid", null)]
    [InlineData("expired", DeadLink)]
    [InlineData("used", DeadLink)]
    [InlineData("cleaned up", DeadLink)]
    [InlineData("blocked", NoAccount)]
    [Trait("Anforderung", "F01")]
    public async Task AMailWithALinkForANewPasswordIsOnlySentWhileTheLinkIsValid(string link, string? reason)
    {
        await ForgetMailsAsync();
        var (id, email) = await api.CreateExtraAccountAsync();
        using (var client = api.CreateAnonymousClient())
        using (var asked = await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new ForgotPasswordRequest(email)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, asked);
        await api.WithDbAsync(db => link switch
        {
            "expired" => db.PasswordResetTokens.Where(item => item.UserId == id).ExecuteUpdateAsync(set => set.SetProperty(item => item.ExpiresAt, DateTime.UtcNow.AddSeconds(-1))),
            "used" => db.PasswordResetTokens.Where(item => item.UserId == id).ExecuteUpdateAsync(set => set.SetProperty(item => item.UsedAt, DateTime.UtcNow)),
            "cleaned up" => db.PasswordResetTokens.Where(item => item.UserId == id).ExecuteDeleteAsync(),
            "blocked" => db.Benutzer.Where(item => item.Id == id).ExecuteUpdateAsync(set => set.SetProperty(item => item.Aktiv, false)),
            _ => Task.FromResult(0)
        });

        var server = await SendAllAsync();

        if (reason is null)
        {
            Assert.Equal([email], server.Received);
            return;
        }

        Assert.Empty(server.Received);
        var mail = await MailToAsync(email);
        Assert.Equal(("Failed", 0, reason), (mail.Status, mail.Attempts, mail.LastError));
        Assert.Equal((HttpStatusCode.BadRequest, reason), await SendAgainAsync(mail));
        Assert.Equal("Failed", (await MailToAsync(email)).Status);
    }

    // The first invitation has failed, the second one has arrived. There is no button for this account any more.
    [MariaDbFact]
    [Trait("Anforderung", "F01")]
    public async Task AFailedInvitationTellsWhatIsLeftToDo()
    {
        await ForgetMailsAsync();
        var (id, email, token) = await api.InviteAsync();
        var mail = await MailToAsync(email);
        await api.WithDbAsync(db => db.EmailOutbox.Where(item => item.Id == mail.Id).ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, "Failed")));

        await SetActiveAsync(id, false);
        Assert.Equal((HttpStatusCode.BadRequest, NoAccount), await SendAgainAsync(mail));

        await SetActiveAsync(id, true);
        Assert.Equal((HttpStatusCode.BadRequest, "Bitte unter „Rollenverteilung“ auf „Einladung erneut senden“ klicken."), await SendAgainAsync(mail));

        using (var client = api.CreateAnonymousClient())
        using (var set = await client.PostAsJsonAsync("/api/v1/auth/reset-password", new ResetPasswordRequest(token, "Synthetic own password 1!")))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, set);
        Assert.Equal((HttpStatusCode.BadRequest, AlreadyActive), await SendAgainAsync(mail));
    }

    // Whether the person may still know it cannot be told just then. The mail keeps waiting, and neither gets lost nor leaves twice.
    [MariaDbFact]
    public async Task AMailKeepsWaitingWhileTheAccountCannotBeRead()
    {
        await ForgetMailsAsync();
        var driver = await AddDriverWithMailAsync();
        await PlanAsync(NextStart(), driver.Driver);
        var outage = new Outage { Failures = 3 };

        var server = await SendAllAsync(outage);

        var mail = await api.WithDbAsync(db => db.EmailOutbox.AsNoTracking().SingleAsync());
        Assert.Equal((0, "Sent", 0), (outage.Failures, mail.Status, mail.Attempts));
        Assert.Equal([driver.Email], server.Received);
    }

    // Otherwise it would be the next one again and again.
    [MariaDbFact]
    public async Task AMailThatCannotBeReadDoesNotStopTheOthers()
    {
        await ForgetMailsAsync();
        var (broken, driver) = (await AddDriverWithMailAsync(), await AddDriverWithMailAsync());
        await PlanAsync(NextStart(), broken.Driver);
        await PlanAsync(NextStart(), driver.Driver);
        await api.WithDbAsync(db => db.EmailOutbox.Where(mail => mail.Recipient == broken.Email)
            .ExecuteUpdateAsync(set => set.SetProperty(mail => mail.TemplateDataJson, "{").SetProperty(mail => mail.Attempts, 4)));

        var server = await SendAllAsync();

        Assert.Equal([driver.Email], server.Received);
        Assert.Equal("SMTP-Versand fehlgeschlagen.", (await MailToAsync(broken.Email)).LastError);
    }

    private async Task AssertHeldBackAsync(EmailOutbox mail, string reason)
    {
        // It is no attempt.
        Assert.Equal(("Failed", 0, reason), (mail.Status, mail.Attempts, mail.LastError));
        var person = await api.WithDbAsync(db => db.NotificationRecipients.AsNoTracking().SingleAsync(item => item.Id == mail.NotificationRecipientId));
        Assert.Equal(("Failed", reason), (person.Status, person.ErrorMessage));
        Assert.Equal((HttpStatusCode.BadRequest, reason), await SendAgainAsync(mail));
        var id = mail.Id.ToString();
        Assert.Equal(["EMAIL_FAILED"], await api.WithDbAsync(db => db.AuditLogs.Where(entry => entry.EntityId == id && entry.Action != "EMAIL_QUEUED").Select(entry => entry.Action).ToListAsync()));
    }

    private Task<EmailOutbox> MailAsync(Guid id) => api.WithDbAsync(db => db.EmailOutbox.AsNoTracking().SingleAsync(item => item.Id == id));

    private Task<EmailOutbox> MailToAsync(string email) => api.WithDbAsync(db => db.EmailOutbox.AsNoTracking().SingleAsync(item => item.Recipient == email));

    private async Task<(HttpStatusCode Status, string? Reason)> SendAgainAsync(EmailOutbox mail)
    {
        using var answer = await (await api.ClientAsync(TestAccounts.AdminA)).PostAsync($"/api/v1/admin/email/outbox/{mail.Id}/retry", null);
        return (answer.StatusCode, answer.IsSuccessStatusCode ? null : await answer.Content.ReadFromJsonAsync<string>());
    }

    private Task<int> ForgetMailsAsync() => api.WithDbAsync(db => db.EmailOutbox.ExecuteDeleteAsync());

    private Task<int> SetActiveAsync(int user, bool isActive) => api.WithDbAsync(db => db.Benutzer.Where(item => item.Id == user).ExecuteUpdateAsync(set => set.SetProperty(item => item.Aktiv, isActive)));

    private Task<int> MoveAsync(int user) => api.WithDbAsync(db => db.Benutzer.Where(item => item.Id == user).ExecuteUpdateAsync(set => set.SetProperty(item => item.InitiativeId, api.Data.InitiativeB)));

    private async Task DeleteAccountAsync(int user)
    {
        using var response = await (await api.ClientAsync(TestAccounts.AdminA)).DeleteAsync($"/api/v1/users/{user}");
        await ApiAssert.StatusAsync(HttpStatusCode.NoContent, response);
    }

    // Until nothing is waiting any more.
    private async Task<FakeMailServer> SendAllAsync(IInterceptor? database = null)
    {
        var server = new FakeMailServer();
        await using var host = api.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IEmailService>(server);
            if (database is not null)
                services.ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(database));
        }));
        using var worker = new EmailBackgroundWorker(host.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<EmailBackgroundWorker>.Instance) { Interval = TimeSpan.FromMilliseconds(50) };
        await worker.StartAsync(CancellationToken.None);
        for (var watch = Stopwatch.StartNew(); await api.WithDbAsync(db => db.EmailOutbox.AnyAsync(mail => mail.Status == "Pending" || mail.Status == "Processing")); await Task.Delay(50))
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60), "Der Mailversand hat die Mails nicht bearbeitet.");
        await worker.StopAsync(CancellationToken.None);
        return server;
    }

    private sealed class FakeMailServer : IEmailService
    {
        public ConcurrentQueue<string> Received { get; } = [];

        public Task SendEmailAsync(string to, string subject, string htmlBody, CancellationToken ct)
        {
            Received.Enqueue(to);
            return Task.CompletedTask;
        }
    }

    // The first questions whose mail it is are not answered.
    private sealed class Outage : DbCommandInterceptor
    {
        public int Failures;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (Failures == 0 || !command.CommandText.StartsWith("SELECT `n`.`UserId`", StringComparison.Ordinal))
                return ValueTask.FromResult(result);
            Failures--;
            throw new TimeoutException("Test");
        }
    }
}
