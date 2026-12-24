using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace BuergerbusAPI.Tests;

// What a calendar reads for one appointment: the clock times as written, and their moments in UTC by the rules for
// the time zone inside the file.
internal sealed record Appointment(
    string Uid, int Sequence, DateTime StampUtc, DateTime Start, DateTime StartUtc, DateTime End, DateTime EndUtc, string Title, string Description);

// Reads a calendar file (F11) by RFC 5545, written without the code that is tested. It is stricter than a calendar:
// whatever one of them could stumble over fails here.
internal static class CalendarReader
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    internal static IReadOnlyList<Appointment> Read(byte[] file)
    {
        var lines = Unfold(file);
        Assert.Equal("BEGIN:VCALENDAR", lines[0]);
        Assert.Equal("END:VCALENDAR", lines[^1]);
        Assert.Single(lines, "VERSION:2.0");
        Assert.Single(lines, line => line.StartsWith("PRODID:", StringComparison.Ordinal));

        var zone = Assert.Single(Blocks(lines, "VTIMEZONE"));
        Assert.Equal("Europe/Berlin", Value(zone, "TZID"));
        var summer = ClockChange.Read(Assert.Single(Blocks(zone, "DAYLIGHT")));
        var winter = ClockChange.Read(Assert.Single(Blocks(zone, "STANDARD")));
        Assert.Equal((winter.OffsetAfter, summer.OffsetAfter), (summer.OffsetBefore, winter.OffsetBefore));

        // A clock time that comes twice in autumn is the first one (section 3.3.5). One that is skipped in spring has no
        // business in a file: calendars do not agree on it.
        DateTime ToUtc(DateTime local)
        {
            var skippedFrom = summer.In(local.Year);
            Assert.False(local >= skippedFrom && local < skippedFrom + (summer.OffsetAfter - summer.OffsetBefore), $"Die Uhrzeit {local} gibt es nicht.");
            var isSummer = local >= summer.In(local.Year) && local < winter.In(local.Year);
            return DateTime.SpecifyKind(local - (isSummer ? summer.OffsetAfter : winter.OffsetAfter), DateTimeKind.Utc);
        }

        var appointments = Blocks(lines, "VEVENT").Select(block =>
        {
            var (start, end) = (Clock(Value(block, "DTSTART;TZID=Europe/Berlin")), Clock(Value(block, "DTEND;TZID=Europe/Berlin")));
            return new Appointment(
                Unescape(Value(block, "UID")),
                int.Parse(Value(block, "SEQUENCE"), NumberStyles.None, CultureInfo.InvariantCulture),
                DateTime.ParseExact(Value(block, "DTSTAMP"), "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal),
                start, ToUtc(start), end, ToUtc(end),
                Unescape(Value(block, "SUMMARY")),
                Unescape(Value(block, "DESCRIPTION")));
        }).ToList();

        Assert.NotEmpty(appointments);
        Assert.Equal(appointments.Count, appointments.Select(appointment => appointment.Uid).Distinct().Count());
        Assert.All(appointments, appointment => Assert.True(appointment.EndUtc > appointment.StartUtc, $"Endet nicht nach dem Beginn: {appointment}"));
        return appointments;
    }

    // The lines as they were before they were broken. The bytes of every line are read on their own, so a character
    // that is split between two lines fails.
    internal static List<string> Unfold(byte[] file)
    {
        var lines = new List<string>();
        for (var from = 0; from < file.Length;)
        {
            var length = file.AsSpan(from).IndexOf("\r\n"u8);
            Assert.True(length > 0, $"Leere Zeile oder kein CRLF ab Byte {from}.");
            Assert.True(length <= 75, $"{length} Bytes in einer Zeile ab Byte {from}.");
            var line = StrictUtf8.GetString(file, from, length);
            Assert.DoesNotContain(line, char.IsControl);
            if (line[0] == ' ')
                lines[^1] += line[1..];
            else
                lines.Add(line);
            from += length + 2;
        }

        return lines;
    }

    private static List<List<string>> Blocks(List<string> lines, string name)
    {
        var blocks = new List<List<string>>();
        for (var start = lines.IndexOf($"BEGIN:{name}"); start >= 0;)
        {
            var end = lines.IndexOf($"END:{name}", start);
            Assert.True(end > start, $"{name} endet nicht.");
            blocks.Add(lines[(start + 1)..end]);
            start = lines.IndexOf($"BEGIN:{name}", end);
        }

        return blocks;
    }

    private static string Value(List<string> block, string name)
        => Assert.Single(block, line => line.StartsWith($"{name}:", StringComparison.Ordinal))[(name.Length + 1)..];

    private static DateTime Clock(string value) => DateTime.ParseExact(value, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);

    private static string Unescape(string value)
    {
        Assert.Matches(@"^(?:[^\\;,]|\\[\\;,nN])*$", value);
        return Regex.Replace(value, @"\\(.)", match => match.Groups[1].Value is "n" or "N" ? "\n" : match.Groups[1].Value);
    }

    // Since when summer or winter time counts each year: on the last Sunday of a month.
    private sealed record ClockChange(int Month, TimeSpan Time, TimeSpan OffsetBefore, TimeSpan OffsetAfter)
    {
        internal static ClockChange Read(List<string> block)
        {
            var rule = Regex.Match(Value(block, "RRULE"), @"^FREQ=YEARLY;BYMONTH=(\d{1,2});BYDAY=-1SU$");
            Assert.True(rule.Success, "Unbekannte Regel zur Zeitumstellung.");
            var first = Clock(Value(block, "DTSTART"));
            var change = new ClockChange(int.Parse(rule.Groups[1].Value, CultureInfo.InvariantCulture), first.TimeOfDay,
                Offset(Value(block, "TZOFFSETFROM")), Offset(Value(block, "TZOFFSETTO")));
            // The first change has to follow the rule itself, otherwise calendars add it as one more.
            Assert.Equal(first, change.In(first.Year));
            return change;
        }

        internal DateTime In(int year)
        {
            var lastDay = new DateTime(year, Month, DateTime.DaysInMonth(year, Month));
            return lastDay.AddDays(-(int)lastDay.DayOfWeek) + Time;
        }

        private static TimeSpan Offset(string value)
        {
            Assert.Matches(@"^\+\d{4}$", value);
            return TimeSpan.ParseExact(value[1..], "hhmm", CultureInfo.InvariantCulture);
        }
    }
}
