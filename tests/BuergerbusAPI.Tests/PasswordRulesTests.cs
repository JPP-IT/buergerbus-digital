using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Anmeldung")]
[Trait("Anforderung", "F01")]
public sealed class PasswordRulesTests
{
    private static readonly Benutzer Person = new()
    {
        Nutzername = "Erika Beispielfrau", Email = "e.mustername@example.invalid", PasswortHash = "", Nachname = "Testheim"
    };

    [Theory]
    [InlineData("1234567")]
    [InlineData("kq7#Tz4")]
    public void ShortPasswordsNameTheMinimum(string password)
        => Assert.Contains("mindestens 8 Zeichen", PasswordRules.Reject(password, Person));

    // Every character is looked at several times, so an unlimited length would keep the server busy.
    [Fact]
    public void LongPasswordsNameTheMaximum()
    {
        const string sentence = "Der lila Kaktus steht neben 7 Gießkannen auf dem Dachboden. ";
        var longest = string.Concat(Enumerable.Repeat(sentence, 4))[..200];

        Assert.Null(PasswordRules.Reject(longest, Person));
        Assert.Contains("höchstens 200 Zeichen", PasswordRules.Reject(longest + "x", Person));
        Assert.Contains("höchstens 200 Zeichen", PasswordRules.Reject($"a{new string('1', 1_000_000)}a", Person));
    }

    [Theory]
    [InlineData("12345678")]
    [InlineData("24121985")]
    [InlineData("aaaaaaaa")]
    [InlineData("abcabcabc")]
    [InlineData("qwertzuiop")]
    [InlineData("1q2w3e4r5t")]
    [InlineData("Asdf1234!")]
    [InlineData("password")]
    [InlineData("Passwort2026!")]
    [InlineData("P@ssw0rd")]
    [InlineData("HalloSchatz1")]
    [InlineData("!!Sommer2026")]
    [InlineData("Bürgerbus1")]
    [InlineData("buergerbus-2026")]
    [InlineData("Beispielfrau7")]
    [InlineData("ErikaTestheim")]
    [InlineData("mustername#1")]
    [InlineData("e.mustername@example.invalid")]
    public void EasilyGuessedPasswordsAreRejected(string password)
        => Assert.Contains("leicht zu erraten", PasswordRules.Reject(password, Person));

    [Theory]
    [InlineData("kq7#Tz4p")]
    [InlineData("4k!9x2#7")]
    [InlineData("lila Kaktus Dachboden")]
    [InlineData("Own new password 1!")]
    [InlineData("Erika mag Regenschirme")]
    public void OtherPasswordsAreAccepted(string password)
        => Assert.Null(PasswordRules.Reject(password, Person));
}
