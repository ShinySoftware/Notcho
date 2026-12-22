using Notcho.Chips;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// What's left of today's events and all of tomorrow's, for Today: in its timeline, all-day ones at the top of their day,
/// with a button to join a meeting that has a link.
/// </summary>
/// <remarks>Registered by <c>chip.Today</c> alone: a <c>[Singleton]</c> as well would offer it twice.</remarks>
public sealed class CalendarToday(CalendarService calendar, MeetingJoin join, Notcho.Services.CalendarTodayLocalized l) : ITodaySource
{
    public string Id => "calendar";

    public int Order => 10;

    public bool IsAvailable => calendar.IsAuthorized;

    public event EventHandler? Changed
    {
        add => calendar.Changed += value;
        remove => calendar.Changed -= value;
    }

    public IEnumerable<TodayEntry> Entries(DateOnly today, DateTime now)
        => calendar.Upcoming.Select(e =>
        {
            // An event that began before today (a trip, a conference) is on today.
            var day = DateOnly.FromDateTime(e.Start) < today ? today : DateOnly.FromDateTime(e.Start);
            return new TodayEntry($"event:{e.Start:O}:{e.Title}", TodayKind.Event, e.Title, day, "calendar", e.Color)
            {
                Start = e.AllDay ? null : e.Start,
                End = e.AllDay ? null : e.End,
                Detail = e.Location,
                Tab = "Calendar",
                Action = e.Join is { } link ? new TodayAction(l.JoinFormat(link.ServiceName), "video.fill", () => join.Join(link)) : null
            };
        });

    public Task RefreshAsync(CancellationToken ct) => calendar.RefreshAsync();
}
