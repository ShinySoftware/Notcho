using Microsoft.Maui.Graphics;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// When a meeting counts as on for Focus during meetings: only a timed event with a link to join it by, from its start
/// until it ends, so lunches, reminders and all-day events never silence anything.
/// </summary>
public sealed class MeetingFocusTests
{
    static readonly DateTime Now = new(2026, 12, 11, 10, 30, 0);
    static readonly MeetingLink Zoom = new(MeetingService.Zoom, new Uri("https://zoom.us/j/123456789"));

    static CalendarItem Event(DateTime start, DateTime end, MeetingLink? join, bool allDay = false)
        => new("Standup", start, end, allDay, Colors.Red, null, join);

    [Fact]
    public void A_meeting_with_a_link_that_has_started_is_on()
        => Assert.True(MeetingFocus.InMeeting([Event(Now.AddMinutes(-10), Now.AddMinutes(20), Zoom)], Now));

    [Fact]
    public void It_is_on_from_the_minute_it_starts()
        => Assert.True(MeetingFocus.InMeeting([Event(Now, Now.AddMinutes(30), Zoom)], Now));

    [Fact]
    public void It_is_over_the_minute_it_ends()
        => Assert.False(MeetingFocus.InMeeting([Event(Now.AddMinutes(-30), Now, Zoom)], Now));

    [Fact]
    public void A_meeting_still_to_come_is_not_on()
        => Assert.False(MeetingFocus.InMeeting([Event(Now.AddMinutes(5), Now.AddMinutes(35), Zoom)], Now));

    [Fact]
    public void An_event_without_a_meeting_link_never_counts()
        => Assert.False(MeetingFocus.InMeeting([Event(Now.AddMinutes(-10), Now.AddMinutes(20), null)], Now));

    [Fact]
    public void An_all_day_event_never_counts()
        => Assert.False(MeetingFocus.InMeeting([Event(Now.Date, Now.Date.AddDays(1), Zoom, allDay: true)], Now));

    [Fact]
    public void One_meeting_on_among_others_is_enough()
        => Assert.True(MeetingFocus.InMeeting(
            [
                Event(Now.AddMinutes(-60), Now.AddMinutes(-30), Zoom),
                Event(Now.AddMinutes(-10), Now.AddMinutes(20), null),
                Event(Now.AddMinutes(-5), Now.AddMinutes(25), Zoom)
            ], Now));

    [Fact]
    public void No_events_is_no_meeting()
        => Assert.False(MeetingFocus.InMeeting([], Now));
}
