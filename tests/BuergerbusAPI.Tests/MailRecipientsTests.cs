using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>Who is still responsible when the mail to the disposition is made (F12.6), without a database.</summary>
[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "F12")]
public sealed class MailRecipientsTests
{
    [Theory]
    [InlineData(AuthUtils.DisponentRole, 1, true)]
    [InlineData("Fahrer,Disponent", 1, true)]
    [InlineData(AuthUtils.DisponentRole, 2, false)]
    [InlineData(AuthUtils.FahrerRole, 1, false)]
    [InlineData(AuthUtils.GastRole, 1, false)]
    [InlineData("", 1, false)]
    // The administration works for all initiatives.
    [InlineData(AuthUtils.AdminRole, 2, true)]
    public void OnlyWhoeverCanPlanIsResponsible(string roles, int initiative, bool expected)
    {
        var user = new Benutzer
        {
            Nutzername = "Test", Email = "test@example.invalid", PasswortHash = "", Aktiv = true, AktiviertAm = DateTime.UtcNow, InitiativeId = initiative,
            BenutzerRollen = [.. roles.Split(',').Select(role => new BenutzerRolle { Rolle = new Rollen { Rollenname = role } })]
        };
        Assert.Equal(expected, MailRecipients.PlansFor(user, 1));

        // Nobody who is blocked or has not accepted the invitation.
        user.AktiviertAm = null;
        Assert.False(MailRecipients.PlansFor(user, 1));
        (user.AktiviertAm, user.Aktiv) = (DateTime.UtcNow, false);
        Assert.False(MailRecipients.PlansFor(user, 1));
    }

    // A mail about several initiatives names none.
    [Theory]
    [InlineData(EmailTemplateService.NewsBundle)]
    [InlineData(EmailTemplateService.DailyOverview)]
    [InlineData(RideEvents.Reopened)]
    public void OnlyTheAdministrationMayKnowWhatIsAboutSeveralInitiatives(string mailType)
    {
        Assert.True(MailRecipients.MayKnow(UserWith(AuthUtils.AdminRole), mailType, null));
        Assert.False(MailRecipients.MayKnow(UserWith(AuthUtils.DisponentRole), mailType, null));
    }

    [Theory]
    [InlineData(AuthUtils.FahrerRole, true, 1, true)]
    [InlineData(AuthUtils.FahrerRole, false, 1, false)]
    [InlineData(AuthUtils.FahrerRole, true, 2, false)]
    // Older data: today the profile is switched off together with the role.
    [InlineData(AuthUtils.GastRole, true, 1, false)]
    public void OnlyWhoeverCanDriveIsToldAboutARide(string role, bool hasActiveProfile, int initiative, bool expected)
    {
        var user = UserWith(role, initiative);
        user.Fahrer = new Fahrer { Aktiv = hasActiveProfile };
        foreach (var mail in new[] { RideEvents.DriverAssigned, RideEvents.SelfRegistered, RideEvents.Updated, RideEvents.ChangedAtShortNotice, EmailTemplateService.NewsBundle, EmailTemplateService.DailyOverview })
            Assert.Equal((mail, expected), (mail, MailRecipients.MayKnow(user, mail, 1)));
    }

    private static Benutzer UserWith(string role, int initiative = 1) => new()
    {
        Nutzername = "Test", Email = "test@example.invalid", PasswortHash = "", Aktiv = true, AktiviertAm = DateTime.UtcNow, InitiativeId = initiative,
        BenutzerRollen = [new BenutzerRolle { Rolle = new Rollen { Rollenname = role } }]
    };
}
