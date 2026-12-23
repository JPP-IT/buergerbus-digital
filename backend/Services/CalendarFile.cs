using System.Globalization;
using System.Text;

namespace BuergerbusAPI.Services;

/// <summary>
/// One appointment of a calendar file. Start and end are wall-clock times in Europe/Berlin, like all times of a ride.
/// </summary>
/// <param name="Uid">Stays the same for the same ride, so that a calendar can recognise it when it is imported again.</param>
/// <param name="Sequence">Grows with every change of the ride.</param>
public sealed record CalendarEntry(string Uid, int Sequence, DateTime Start, DateTime End, string Title, string Description);

/// <summary>
/// Writes appointments as an iCalendar file (F11, RFC 5545) that the calendars of phones and computers can import.
/// </summary>
public static class CalendarFile
{
    public const string ContentType = "text/calendar; charset=utf-8";

    // Without the line break. Longer lines go on in the next one, which then starts with a space.
    private const int MaxLineBytes = 75;

    // The EU rule, as in RideTimes. The first Sundays only say since when it counts, long before the first ride.
    private static readonly string[] Berlin =
    [
        "BEGIN:VTIMEZONE",
        "TZID:Europe/Berlin",
        "BEGIN:DAYLIGHT",
        "TZOFFSETFROM:+0100",
        "TZOFFSETTO:+0200",
        "TZNAME:CEST",
        "DTSTART:19700329T020000",
        "RRULE:FREQ=YEARLY;BYMONTH=3;BYDAY=-1SU",
        "END:DAYLIGHT",
        "BEGIN:STANDARD",
        "TZOFFSETFROM:+0200",
        "TZOFFSETTO:+0100",
        "TZNAME:CET",
        "DTSTART:19701025T030000",
        "RRULE:FREQ=YEARLY;BYMONTH=10;BYDAY=-1SU",
        "END:STANDARD",
        "END:VTIMEZONE"
    ];

    // No METHOD: that would make it an invitation with an organiser. Calendars then simply add the appointments.
    public static byte[] Write(IEnumerable<CalendarEntry> entries, DateTime nowUtc)
    {
        IEnumerable<string> lines =
        [
            "BEGIN:VCALENDAR",
            "VERSION:2.0",
            "PRODID:-//Buergerbus Digital//Kalenderexport//DE",
            "CALSCALE:GREGORIAN",
            .. Berlin,
            .. entries.SelectMany(entry => Lines(entry, nowUtc)),
            "END:VCALENDAR"
        ];

        var file = new StringBuilder();
        foreach (var line in lines)
            AppendFolded(file, line);

        return Encoding.UTF8.GetBytes(file.ToString());
    }

    private static string[] Lines(CalendarEntry entry, DateTime nowUtc) =>
    [
        "BEGIN:VEVENT",
        $"UID:{Escape(entry.Uid)}",
        $"SEQUENCE:{entry.Sequence.ToString(CultureInfo.InvariantCulture)}",
        $"DTSTAMP:{Clock(nowUtc)}Z",
        $"DTSTART;TZID=Europe/Berlin:{Clock(entry.Start)}",
        $"DTEND;TZID=Europe/Berlin:{Clock(entry.End)}",
        $"SUMMARY:{Escape(entry.Title)}",
        $"DESCRIPTION:{Escape(entry.Description)}",
        "END:VEVENT"
    ];

    private static string Clock(DateTime time) => time.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);

    // Separators, the backslash and line breaks have a meaning of their own in the file. Other control characters are
    // not allowed in it.
    private static string Escape(string text)
    {
        var escaped = new StringBuilder(text.Length);
        foreach (var letter in text.ReplaceLineEndings("\n"))
        {
            escaped.Append(letter switch
            {
                '\\' => @"\\",
                ';' => @"\;",
                ',' => @"\,",
                '\n' => @"\n",
                _ when char.IsControl(letter) => " ",
                _ => letter.ToString()
            });
        }

        return escaped.ToString();
    }

    // The limit counts bytes, and "ü" has two of them. A character is never split.
    private static void AppendFolded(StringBuilder file, string line)
    {
        var bytes = 0;
        foreach (var character in line.EnumerateRunes())
        {
            if (bytes + character.Utf8SequenceLength > MaxLineBytes)
            {
                file.Append("\r\n ");
                bytes = 1;
            }

            file.Append(character.ToString());
            bytes += character.Utf8SequenceLength;
        }

        file.Append("\r\n");
    }
}
