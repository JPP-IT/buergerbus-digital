using System.Text.RegularExpressions;
using BuergerbusAPI.Models;

namespace BuergerbusAPI.Services;

/// <summary>
/// Lehnt Passwörter ab, die beim Durchprobieren zuerst an der Reihe sind: häufige Wörter, Zahlen- und
/// Tastaturfolgen und Angaben zur Person. Welche Zeichen vorkommen, bleibt frei.
/// </summary>
public static partial class PasswordRules
{
    public const int MinLength = 8;

    // The checks below take much longer with every further character.
    public const int MaxLength = 200;

    private const string TooEasy =
        "Dieses Passwort ist leicht zu erraten. Es besteht fast nur aus häufigen Wörtern, deinem Namen oder einfachen Folgen wie 1234. "
        + "Nimm ein Wort dazu, auf das andere nicht so leicht kommen.";

    // Without everything known, this much has to be left.
    private const int RequiredRest = 4;

    private static readonly string[] CommonWords = """
        passwort password passwd kennwort geheim secret buergerbus bürgerbus fahrtenplaner fahrdienst
        hallo hello willkommen welcome guten morgen login anmelden admin administrator master chef
        benutzer user gast guest test tester testen default standard start changeme letmein
        schatz schatzi liebe love iloveyou ichliebedich engel angel baby prinzessin princess sonnenschein sunshine
        sommer winter herbst fruehling frühling summer spring autumn januar februar maerz märz april juni juli
        august september oktober november dezember montag dienstag mittwoch donnerstag freitag samstag sonntag
        fussball fußball football baseball soccer hockey schalke dortmund borussia bayern muenchen münchen
        hamburg berlin koeln köln frankfurt hessen kassel wiesbaden deutschland germany
        michael thomas andreas stefan daniel alexander sebastian christian martin peter
        sandra nicole sabrina jessica jennifer melanie claudia monika charlie jordan
        monkey dragon tiger superman batman pokemon starwars naruto computer internet samsung google
        ficken arschloch scheisse scheiße fuckyou killer shadow freedom whatever trustno
        hund katze mausi hase banane schokolade ferrari porsche mercedes
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static readonly string[] Rows =
    [
        "abcdefghijklmnopqrstuvwxyz", "01234567890", "qwertzuiopü", "qwertyuiop", "asdfghjklöä", "yxcvbnm", "zxcvbnm",
        "1q2w3e4r5t6z7u8i9o0p", "1q2w3e4r5t6y7u8i9o0p", "1qay2wsx3edc4rfv", "1qaz2wsx3edc4rfv"
    ];

    /// <summary>Liefert den Grund der Ablehnung oder null, wenn das Passwort gelten darf.</summary>
    public static string? Reject(string password, Benutzer? user = null)
    {
        if (password.Length < MinLength)
            return $"Das Passwort muss mindestens {MinLength} Zeichen lang sein.";
        if (password.Length > MaxLength)
            return $"Das Passwort darf höchstens {MaxLength} Zeichen lang sein.";

        string?[] person = [user?.Nutzername, user?.Email, user?.Email.Split('@')[0], user?.Vorname, user?.Nachname];
        var known = person.SelectMany(item => NoLetters().Split(item ?? "").Append(item ?? ""))
            .Select(word => word.ToLowerInvariant())
            .Where(word => word.Length >= 4)
            .Concat(CommonWords)
            .OrderByDescending(word => word.Length)
            .ToArray();
        var text = password.ToLowerInvariant();

        return CountRest(text, known) < RequiredRest || CountRest(WithoutReplacedLetters(text), known) < RequiredRest
            ? TooEasy
            : null;
    }

    private static int CountRest(string text, string[] known)
    {
        foreach (var word in known)
            text = text.Replace(word, " ", StringComparison.Ordinal);

        // Numbers and characters at the beginning or the end are what most people add first.
        text = NoLettersAtTheEnds().Replace(text, "");
        return text.Where((letter, index) => index == 0 || !Continues(text[index - 1], letter)).Count(letter => letter != ' ');
    }

    private static bool Continues(char previous, char next)
        => previous == next || Rows.Any(row => row.Contains($"{previous}{next}") || row.Contains($"{next}{previous}"));

    private static string WithoutReplacedLetters(string text) => string.Concat(text.Select(letter => letter switch
    {
        '0' => 'o', '1' or '!' => 'i', '3' => 'e', '4' or '@' => 'a', '5' or '$' => 's', '7' => 't', _ => letter
    }));

    [GeneratedRegex(@"\P{L}+")]
    private static partial Regex NoLetters();

    [GeneratedRegex(@"^\P{L}+|\P{L}+$")]
    private static partial Regex NoLettersAtTheEnds();
}
