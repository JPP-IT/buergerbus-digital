using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>The rules of the selection of mails in the profile (F12.3), without a database.</summary>
[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "F12")]
public sealed class MailSelectionTests
{
    private static readonly SystemSettings Settings = new() { EnableDriverAssignmentEmails = true, EnableSelfRegistrationEmails = true };

    // Whoever adds a mail has to decide here whether somebody can do without it.
    [Fact]
    public void EveryMailCanBeChosenOnceOrAlwaysComes()
    {
        string[] always = [EmailTemplateService.DailyOverview, EmailTemplateService.NewsBundle, "PasswordReset", "RentalRequestAccepted", "RentalRequestCancelled", "RentalRequestRejected", "UserCreated"];

        Assert.Equal(EmailTemplateService.Types.Order(StringComparer.Ordinal),
            MailSelection.Kinds.SelectMany(kind => kind.MailTypes).Concat(always).Order(StringComparer.Ordinal));
        Assert.Equal(Enum.GetValues<Mailarten>().Where(art => art != Mailarten.Keine), MailSelection.Kinds.Select(kind => kind.Art).Order());
        Assert.All(MailSelection.Kinds, kind => Assert.True(int.IsPow2((int)kind.Art)));
    }

    [Theory]
    [InlineData(AuthUtils.FahrerRole, "NeueFahrten EigeneAnmeldungen Aenderungen KurzfristigeAenderungen Absagen")]
    [InlineData(AuthUtils.DisponentRole, "FahrerGesucht UebernommeneFahrten Mietanfragen")]
    [InlineData(AuthUtils.AdminRole, "FahrerGesucht UebernommeneFahrten Mietanfragen")]
    [InlineData(AuthUtils.GastRole, "")]
    [InlineData("Disponent,Fahrer", "NeueFahrten EigeneAnmeldungen Aenderungen KurzfristigeAenderungen Absagen FahrerGesucht UebernommeneFahrten Mietanfragen")]
    public void EverybodyIsOnlyAskedAboutTheirOwnMails(string roles, string expected)
        => Assert.Equal(expected, Offered(roles, Settings));

    [Fact]
    public void WhatIsSwitchedOffForEverybodyIsNotOffered()
    {
        Assert.Equal("EigeneAnmeldungen Aenderungen KurzfristigeAenderungen Absagen",
            Offered(AuthUtils.FahrerRole, new SystemSettings { EnableDriverAssignmentEmails = false, EnableSelfRegistrationEmails = true }));
        Assert.Equal("NeueFahrten Aenderungen KurzfristigeAenderungen Absagen",
            Offered(AuthUtils.FahrerRole, new SystemSettings { EnableDriverAssignmentEmails = true, EnableSelfRegistrationEmails = false }));
    }

    [Fact]
    public void AChoiceChangesOnlyWhatItNames()
    {
        var start = Mailarten.Absagen | Mailarten.Mietanfragen;

        Assert.Equal(start, MailSelection.Change(start, new Dictionary<string, bool>()));
        Assert.Equal(start | Mailarten.Aenderungen, MailSelection.Change(start, new Dictionary<string, bool> { ["Aenderungen"] = false, ["Absagen"] = false }));
        Assert.Equal(Mailarten.Mietanfragen, MailSelection.Change(start, new Dictionary<string, bool> { ["Absagen"] = true, ["NeueFahrten"] = true }));
    }

    [Theory]
    [InlineData("PasswordReset")]
    [InlineData("Keine")]
    [InlineData("absagen")]
    [InlineData("16")]
    [InlineData("Absagen, Aenderungen")]
    public void AnUnknownNameChangesNothing(string name)
        => Assert.Null(MailSelection.Change(Mailarten.Keine, new Dictionary<string, bool> { ["Absagen"] = false, [name] = false }));

    [Fact]
    public void OnlyTheMailsOfADeselectedKindAreNotWanted()
    {
        Assert.All(EmailTemplateService.Types, type => Assert.True(MailSelection.IsWanted(Mailarten.Keine, type)));
        Assert.All(MailSelection.Kinds, kind => Assert.Equal(kind.MailTypes.Order(StringComparer.Ordinal),
            EmailTemplateService.Types.Where(type => !MailSelection.IsWanted(kind.Art, type)).Order(StringComparer.Ordinal)));
        Assert.Equal([EmailTemplateService.DailyOverview, EmailTemplateService.NewsBundle, "PasswordReset", "RentalRequestAccepted", "RentalRequestCancelled", "RentalRequestRejected", "UserCreated"],
            EmailTemplateService.Types.Where(type => MailSelection.IsWanted((Mailarten)255, type)).Order(StringComparer.Ordinal));
    }

    private static string Offered(string roles, SystemSettings settings)
        => string.Join(" ", MailSelection.OfferedTo(roles.Split(','), settings).Select(kind => kind.Art));
}
