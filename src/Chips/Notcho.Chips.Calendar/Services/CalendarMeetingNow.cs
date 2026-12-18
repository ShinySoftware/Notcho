using Shiny;

namespace Notcho.Services;

/// <summary>
/// The meeting on now, for another chip to name something after (Meeting minutes' recording) without knowing about the
/// calendar: a timed event under way, one with a link to join by before any other, the latest to start first.
/// </summary>
[Singleton]
public sealed class CalendarMeetingNow(CalendarService calendar) : IMeetingNow
{
    public string? Title(DateTime now) => Pick(calendar.Upcoming, now)?.Title;

    /// <summary>The event to name it after: timed, under way at <paramref name="now"/>, titled; joinable first, then the latest started.</summary>
    public static CalendarItem? Pick(IEnumerable<CalendarItem> events, DateTime now)
        => events
            .Where(e => !e.AllDay && e.Start <= now && e.End > now && !String.IsNullOrWhiteSpace(e.Title))
            .OrderByDescending(e => e.Join != null)
            .ThenByDescending(e => e.Start)
            .FirstOrDefault();
}
