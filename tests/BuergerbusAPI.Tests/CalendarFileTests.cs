using System.Globalization;
using System.Text;
using BuergerbusAPI.Services;
using Xunit;

namespace BuergerbusAPI.Tests;

// The calendar file itself (F11): clock times in Berlin, special characters and long lines. What stands in the file
// of a ride and who gets it is tested in RideCalendarApiTests.
[Trait("Anforderung", "F11")]
public sealed class CalendarFileTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 17, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Departure = new(2030, 7, 17, 9, 0, 0);

    [Theory]
    // Winter and summer, one and two hours ahead of UTC.
    [InlineData("2030-01-17 09:00", "2030-01-17 08:00")]
    [InlineData("2030-07-17 09:00", "2030-07-17 07:00")]
    // Around midnight, the date in UTC is still the day before.
    [InlineData("2030-12-31 23:30", "2030-12-31 22:30")]
    [InlineData("2031-01-01 00:00", "2030-12-31 23:00")]
    [InlineData("2030-07-17 00:30", "2030-07-16 22:30")]
    // 28 March 2027: the clocks jump from 02:00 to 03:00.
    [InlineData("2027-03-28 01:59", "2027-03-28 00:59")]
    [InlineData("2027-03-28 03:00", "2027-03-28 01:00")]
    [InlineData("2027-03-28 09:00", "2027-03-28 07:00")]
    // 31 October 2027: the clocks go back from 03:00 to 02:00.
    [InlineData("2027-10-31 01:59", "2027-10-30 23:59")]
    [InlineData("2027-10-31 03:00", "2027-10-31 02:00")]
    [InlineData("2027-10-31 09:00", "2027-10-31 08:00")]
    public void AnAppointmentStartsAndEndsAtTheClockTimeInBerlin(string clock, string utc)
    {
        var (time, moment) = (Parse(clock), Parse(utc));

        var start = ReadOne(Entry(time, time.AddDays(2)));
        Assert.Equal((time, moment), (start.Start, start.StartUtc));

        var end = ReadOne(Entry(time.AddDays(-2), time));
        Assert.Equal((time, moment), (end.End, end.EndUtc));
    }

    [Fact]
    public void AClockTimeThatComesTwiceIsTheFirstOne()
    {
        var appointment = ReadOne(Entry(Parse("2027-10-31 01:30"), Parse("2027-10-31 02:30")));

        Assert.Equal((Parse("2027-10-31 01:30"), Parse("2027-10-31 02:30")), (appointment.Start, appointment.End));
        Assert.Equal((Parse("2027-10-30 23:30"), Parse("2027-10-31 00:30")), (appointment.StartUtc, appointment.EndUtc));
    }

    // Two sets of rules: those in the file, and those of the system that the application calculates with.
    [Fact]
    public void TheClockChangesInTheFileAreThoseOfTheApplication()
    {
        var times = Enumerable.Range(2026, 20)
            .SelectMany(year => new[] { new DateTime(year, 3, 24), new DateTime(year, 10, 24) })
            .SelectMany(first => Enumerable.Range(0, 9 * 48).Select(halfHours => first.AddMinutes(30 * halfHours)))
            .Where(time => !RideTimes.Berlin.IsInvalidTime(time) && !RideTimes.Berlin.IsAmbiguousTime(time))
            .ToList();

        var appointments = CalendarReader.Read(CalendarFile.Write(times.Select((time, index) => Entry(time, time.AddDays(1).Date.AddHours(12), uid: $"{index}")), Now));

        Assert.Equal(times.Select(time => TimeZoneInfo.ConvertTimeToUtc(time, RideTimes.Berlin)), appointments.Select(appointment => appointment.StartUtc));
    }

    [Fact]
    public void SpecialCharactersArriveAsTheyWereEntered()
    {
        string[] texts =
        [
            "Ausflug nach Überlingen, Größe egal",
            "Kaffee, Kuchen; Tee",
            @"Pfad C:\neu\, mit Strich am Ende \",
            @"Schon maskiert: \, \; \n",
            "\"Zitat\" und „Zitat“: 50 % – ja/nein? #1 <b>&amp;</b>",
            "BEGIN:VEVENT",
            "Bus 🚌 und Familie 👨‍👩‍👧",
            " Leerzeichen vorn und hinten ",
        ];

        Assert.All(texts, text =>
        {
            var appointment = ReadOne(Entry(title: text, description: $"{text}\n{text}"));

            Assert.Equal((text, $"{text}\n{text}"), (appointment.Title, appointment.Description));
        });
    }

    [Theory]
    [InlineData("Zeile 1\nZeile 2\n\nZeile 4")]
    [InlineData("Zeile 1\r\nZeile 2\r\n\r\nZeile 4")]
    [InlineData("Zeile 1\rZeile 2\r\rZeile 4")]
    public void EveryKindOfLineBreakIsOneInTheAppointment(string text)
    {
        Assert.Equal("Zeile 1\nZeile 2\n\nZeile 4", ReadOne(Entry(description: text)).Description);
    }

    // They come along when a text is pasted and are not allowed in the file.
    [Fact]
    public void ControlCharactersBecomeSpaces()
    {
        Assert.Equal("a b c d", ReadOne(Entry(title: "a\tb\u0000c\u001bd")).Title);
    }

    // A text cannot add an appointment or a property of its own.
    [Fact]
    public void ALineBreakInATextDoesNotStartALineOfTheFile()
    {
        const string text = "Ausflug\r\nEND:VEVENT\r\nBEGIN:VEVENT\r\nUID:fremd";

        var lines = CalendarReader.Unfold(CalendarFile.Write([Entry(title: text)], Now));

        Assert.Single(lines, "BEGIN:VEVENT");
        Assert.Single(lines, @"SUMMARY:Ausflug\nEND:VEVENT\nBEGIN:VEVENT\nUID:fremd");
    }

    // With one letter more in front each time, every character comes to lie on the end of a line once. The reader
    // counts the bytes of every line and does not accept half a character.
    [Fact]
    public void LongLinesAreBrokenBetweenCharacters()
    {
        for (var letters = 0; letters <= 80; letters++)
        {
            var text = new string('a', letters) + string.Concat(Enumerable.Repeat(@"ü€🚌,\", 30));

            Assert.Equal(text, ReadOne(Entry(title: text)).Title);
        }
    }

    [Theory]
    [InlineData(75, 1)]
    [InlineData(76, 2)]
    [InlineData(75 + 74, 2)]
    [InlineData(75 + 74 + 1, 3)]
    public void ALineIsOnlyBrokenAfter75Bytes(int bytes, int expectedLines)
    {
        var title = new string('a', bytes - "SUMMARY:".Length);

        var lines = Encoding.UTF8.GetString(CalendarFile.Write([Entry(title: title)], Now)).Split("\r\n");

        Assert.Equal(expectedLines, 1 + lines.SkipWhile(line => !line.StartsWith("SUMMARY:", StringComparison.Ordinal)).Skip(1).TakeWhile(line => line.StartsWith(' ')).Count());
    }

    [Fact]
    public void EveryAppointmentKeepsItsOwnData()
    {
        var appointments = CalendarReader.Read(CalendarFile.Write(
        [
            Entry(uid: "fahrt-1@example.invalid", sequence: 0, title: "Erste"),
            Entry(Departure.AddDays(1), Departure.AddDays(1).AddHours(2), uid: "fahrt-2@example.invalid", sequence: 12, title: "Zweite"),
        ], Now));

        Assert.Equal(
            [("fahrt-1@example.invalid", 0, "Erste", Departure, Departure.AddHours(1)), ("fahrt-2@example.invalid", 12, "Zweite", Departure.AddDays(1), Departure.AddDays(1).AddHours(2))],
            appointments.Select(appointment => (appointment.Uid, appointment.Sequence, appointment.Title, appointment.Start, appointment.End)));
        Assert.All(appointments, appointment => Assert.Equal(Now, appointment.StampUtc));
    }

    // The files in docs/kalenderimport are for the import into real calendars, which is checked by hand, see
    // docs/testprotokoll.md. If this test fails, the format has changed: renew the files and repeat that check.
    [Theory]
    [MemberData(nameof(ImportExamples))]
    public void TheExamplesForTheImportAreWhatTheApplicationWrites(string fileName, CalendarEntry[] entries)
    {
        var example = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "kalenderimport", fileName));

        Assert.Equal(entries.Length, CalendarReader.Read(example).Count);
        Assert.Equal(Encoding.UTF8.GetString(example), Encoding.UTF8.GetString(CalendarFile.Write(entries, Now)));
    }

    public static TheoryData<string, CalendarEntry[]> ImportExamples()
    {
        const string asOf = "Stand 23.12.2026, 18:00 Uhr. Spätere Änderungen stehen nur in Bürgerbus Digital.";
        const string bus = "Fahrzeug: Testbus (XX-BB 101)";
        CalendarEntry Example(int id, string title, string start, string end, string details = "Fahrgäste: 3", int sequence = 0)
            => new($"fahrt-{id}@kalendertest.example", sequence, Parse(start), Parse(end), $"Bürgerbus: {title}", $"{bus}\n{details}\n{asOf}");

        return new TheoryData<string, CalendarEntry[]>
        {
            {
                "test-termine.ics",
                [
                    Example(1, "Test 1 Winter", "2027-01-11 09:00", "2027-01-11 10:30"),
                    Example(2, "Test 2 Mitternacht", "2027-01-16 23:30", "2027-01-17 00:45"),
                    Example(3, "Test 3 Kaffee, Kuchen; „Größe“ \\ Überlingen – ein langer Titel für den Ausflug an den Bodensee 🚌", "2027-01-20 14:00", "2027-01-20 15:00", "Tour: Nord, Süd; Mitte\nFahrgäste: 3\nDas Ende ist geschätzt."),
                    Example(4, "Test 4 Beginn der Sommerzeit", "2027-03-28 01:30", "2027-03-28 03:30"),
                    Example(5, "Test 5 Sommer", "2027-07-14 09:00", "2027-07-14 10:30"),
                    Example(6, "Test 6 Ende der Sommerzeit", "2027-10-31 01:30", "2027-10-31 04:00"),
                ]
            },
            { "test-einzeltermin.ics", [Example(7, "Test 7 Einzeltermin", "2027-01-22 09:00", "2027-01-22 10:00")] },
            { "test-einzeltermin-geaendert.ics", [Example(7, "Test 7 Einzeltermin", "2027-01-22 10:00", "2027-01-22 11:30", sequence: 1)] },
        };
    }

    private static Appointment ReadOne(CalendarEntry entry) => Assert.Single(CalendarReader.Read(CalendarFile.Write([entry], Now)));

    private static CalendarEntry Entry(string uid = "fahrt-1@example.invalid", int sequence = 0, string title = "Titel", string description = "Text")
        => new(uid, sequence, Departure, Departure.AddHours(1), title, description);

    private static CalendarEntry Entry(DateTime start, DateTime end, string uid = "fahrt-1@example.invalid", int sequence = 0, string title = "Titel")
        => Entry(uid, sequence, title) with { Start = start, End = end };

    private static DateTime Parse(string time) => DateTime.ParseExact(time, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}
