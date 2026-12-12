using System.Globalization;
using System.Text;
using System.Xml;
using Shiny.Calendar;
using Shiny.Net.HttpServer.CalDav;

namespace Notcho.Services;

/// <summary>
/// A device event as an iCalendar VEVENT, and a VEVENT a client sent back onto an event. Shiny.Calendar hands out each
/// occurrence of a repeating event as an event of its own (with an id of its own), and can't write a repeat rule, so that's
/// how they're served: one object per occurrence, each edited or deleted on its own, with no RRULE either way.
/// </summary>
static class ICal
{
    public const string Extension = ".ics";

    public static string Write(CalendarEvent e, string uid)
    {
        var text = new StringBuilder();
        text.Append("BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Notcho//CalDAV//EN\r\nCALSCALE:GREGORIAN\r\nBEGIN:VEVENT\r\n");
        DavText.Line(text, "UID", uid);
        // Fixed, so the text (and its ETag) only changes when the event does.
        DavText.Raw(text, "DTSTAMP", Utc(e.Start));
        if (e.IsAllDay)
        {
            var (start, end) = AllDayDates(e.Start, e.End);
            DavText.Raw(text, "DTSTART", start.ToString("yyyyMMdd", CultureInfo.InvariantCulture), "VALUE=DATE");
            DavText.Raw(text, "DTEND", end.ToString("yyyyMMdd", CultureInfo.InvariantCulture), "VALUE=DATE");
        }
        else
        {
            DavText.Raw(text, "DTSTART", Utc(e.Start));
            DavText.Raw(text, "DTEND", Utc(e.End > e.Start ? e.End : e.Start));
        }
        DavText.Line(text, "SUMMARY", e.Title);
        DavText.Line(text, "LOCATION", e.Location);
        DavText.Line(text, "DESCRIPTION", e.Description);
        DavText.Line(text, "URL", e.Url);
        DavText.Raw(text, "TRANSP", e.Availability == EventAvailability.Free ? "TRANSPARENT" : "OPAQUE");
        if (e.Availability == EventAvailability.Tentative)
            DavText.Raw(text, "STATUS", "TENTATIVE");
        if (e.Organizer is { Email.Length: > 0 } organizer)
            DavText.Raw(text, "ORGANIZER", "mailto:" + organizer.Email, CommonName(organizer.Name));
        foreach (var attendee in e.Attendees.Where(a => !String.IsNullOrEmpty(a.Email)))
        {
            var parameters = $"ROLE={Role(attendee.Role)};PARTSTAT={Status(attendee.Status)}";
            if (CommonName(attendee.Name) is { } cn)
                parameters = cn + ";" + parameters;
            DavText.Raw(text, "ATTENDEE", "mailto:" + attendee.Email, parameters);
        }
        foreach (var reminder in e.Reminders)
        {
            text.Append("BEGIN:VALARM\r\nACTION:DISPLAY\r\n");
            DavText.Line(text, "DESCRIPTION", e.Title ?? "Reminder");
            DavText.Raw(text, "TRIGGER", "-" + XmlConvert.ToString(reminder.Offset < TimeSpan.Zero ? TimeSpan.Zero : reminder.Offset));
            text.Append("END:VALARM\r\n");
        }
        text.Append("END:VEVENT\r\nEND:VCALENDAR\r\n");
        return text.ToString();
    }

    /// <summary>The calendar's one event a client may send: the VEVENT with no RECURRENCE-ID (an occurrence's override isn't one).</summary>
    public static ContentComponent? MainEvent(ContentComponent calendar)
        => calendar.GetComponents("VEVENT").FirstOrDefault(v => v.GetProperty("RECURRENCE-ID") == null);

    /// <summary>A repeat rule in what was sent: Shiny.Calendar can't write one.</summary>
    public static bool Repeats(ContentComponent vevent) => vevent.GetProperty("RRULE") != null || vevent.GetProperty("RDATE") != null;

    /// <summary>What a client sent, onto <paramref name="e"/> (a new one, or the device's copy).</summary>
    public static CalendarEvent Read(ContentComponent vevent, CalendarEvent e)
    {
        e.Title = Text(vevent, "SUMMARY") ?? "";
        e.Location = Text(vevent, "LOCATION")!;
        e.Description = Text(vevent, "DESCRIPTION")!;
        e.Url = Text(vevent, "URL")!;

        var start = vevent.GetProperty("DTSTART");
        var allDay = IsDate(start);
        var startAt = When(start) ?? DateTimeOffset.Now;
        DateTimeOffset endAt;
        if (When(vevent.GetProperty("DTEND")) is { } end)
            endAt = end;
        else if (Duration(vevent.GetProperty("DURATION")?.Value) is { } duration)
            endAt = startAt + duration;
        else
            endAt = allDay ? startAt.AddDays(1) : startAt;
        e.IsAllDay = allDay;
        e.Start = startAt;
        // An all-day event's DTEND is the morning after; the device's end is the last moment of the last day.
        e.End = allDay ? (endAt > startAt ? endAt : startAt.AddDays(1)).AddSeconds(-1) : endAt < startAt ? startAt : endAt;

        var transparent = String.Equals(vevent.GetProperty("TRANSP")?.Value, "TRANSPARENT", StringComparison.OrdinalIgnoreCase);
        var tentative = String.Equals(vevent.GetProperty("STATUS")?.Value, "TENTATIVE", StringComparison.OrdinalIgnoreCase);
        e.Availability = transparent ? EventAvailability.Free : tentative ? EventAvailability.Tentative : EventAvailability.Busy;

        e.Reminders = vevent.GetComponents("VALARM")
            .Select(a => Duration(a.GetProperty("TRIGGER")?.Value))
            .OfType<TimeSpan>()
            .Where(t => t <= TimeSpan.Zero)
            .Select(t => new EventReminder(-t))
            .ToList();
        // Attendees and the organizer are the device's to keep: a phone edits its own copy of them, and a calendar
        // account sends the invitations, so they're left as they are.
        return e;
    }

    static string? Text(ContentComponent c, string name) => c.GetProperty(name)?.GetText() is { Length: > 0 } t ? t : null;

    static string Utc(DateTimeOffset at) => at.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    /// <summary>
    /// An all-day event's first day, and the day after its last (DTEND is exclusive). The device may end it at midnight after
    /// or at the last second of the day; both end on the same day here.
    /// </summary>
    static (DateTime Start, DateTime End) AllDayDates(DateTimeOffset start, DateTimeOffset end)
    {
        var first = start.Date;
        var last = end.TimeOfDay == TimeSpan.Zero && end.Date > first ? end.Date : end.Date.AddDays(1);
        return (first, last > first ? last : first.AddDays(1));
    }

    static string? CommonName(string? name) => String.IsNullOrWhiteSpace(name) ? null : $"CN=\"{name.Replace("\"", "'")}\"";

    static string Role(AttendeeRole role) => role switch
    {
        AttendeeRole.Optional => "OPT-PARTICIPANT",
        AttendeeRole.Resource => "NON-PARTICIPANT",
        _ => "REQ-PARTICIPANT"
    };

    static string Status(AttendeeStatus status) => status switch
    {
        AttendeeStatus.Accepted => "ACCEPTED",
        AttendeeStatus.Declined => "DECLINED",
        AttendeeStatus.Tentative => "TENTATIVE",
        _ => "NEEDS-ACTION"
    };

    static bool IsDate(ContentProperty? property)
        => String.Equals(property?.GetParameter("VALUE"), "DATE", StringComparison.OrdinalIgnoreCase) || property?.Value?.Trim().Length == 8;

    /// <summary>
    /// A DATE or DATE-TIME: in UTC (a Z), in its TZID's zone, or floating (this computer's zone); a date is midnight here.
    /// </summary>
    public static DateTimeOffset? When(ContentProperty? property)
    {
        var value = property?.Value?.Trim();
        if (String.IsNullOrEmpty(value))
            return null;
        if (IsDate(property))
        {
            return DateTime.TryParseExact(value[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                ? new DateTimeOffset(day, TimeZoneInfo.Local.GetUtcOffset(day))
                : null;
        }
        var utc = value.EndsWith('Z');
        if (!DateTime.TryParseExact(value.TrimEnd('Z'), "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
            return null;
        if (utc)
            return new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc));
        var zone = Zone(property!.GetParameter("TZID"));
        return new DateTimeOffset(at, zone.GetUtcOffset(at));
    }

    /// <summary>A TZID as the system knows it (IANA names work everywhere .NET runs), else this computer's zone.</summary>
    static TimeZoneInfo Zone(string? tzid)
    {
        if (String.IsNullOrWhiteSpace(tzid))
            return TimeZoneInfo.Local;
        // Some clients send a path-like id ("/mozilla.org/.../Europe/London").
        var id = tzid.Trim('"');
        // Only quotes: nothing to look up (and IndexOf from 1 would throw on it).
        if (id.Length == 0)
            return TimeZoneInfo.Local;
        var slash = id.IndexOf('/', 1);
        var candidates = new[] { id, id.TrimStart('/'), slash > 0 && id.StartsWith('/') ? String.Join('/', id.Split('/').TakeLast(2)) : id };
        foreach (var candidate in candidates.Distinct())
        {
            if (TimeZoneInfo.TryFindSystemTimeZoneById(candidate, out var zone))
                return zone;
        }
        return TimeZoneInfo.Local;
    }

    /// <summary>An RFC 5545 duration ("PT15M", "-PT1H", "P1D", "-P1W"), or null.</summary>
    public static TimeSpan? Duration(string? value)
    {
        if (String.IsNullOrWhiteSpace(value))
            return null;
        var text = value.Trim();
        var negative = text.StartsWith('-');
        text = text.TrimStart('-', '+');
        // XML's durations have no weeks.
        var weeks = text.IndexOf('W');
        try
        {
            var span = weeks > 0 && Int32.TryParse(text[1..weeks], NumberStyles.Integer, CultureInfo.InvariantCulture, out var w)
                ? TimeSpan.FromDays(7 * w)
                : XmlConvert.ToTimeSpan(text);
            return negative ? -span : span;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
