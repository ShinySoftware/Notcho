using Notcho.Services;
using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// The next meeting on a key: how long until it starts, drawn large, with its title under it, and Active while it's on.
/// A press joins it when it has a link and is about to start or under way, and opens the Calendar otherwise. The id is
/// saved in deck layouts: never renamed.
/// </summary>
sealed class CalendarDeckActions : IDeckActionSource
{
    /// <summary>How early a press joins rather than opening the Calendar.</summary>
    static readonly TimeSpan JoinEarly = TimeSpan.FromMinutes(10);

    readonly CalendarService calendar;
    readonly MeetingJoin join;
    readonly TimeProvider time;
    readonly IServiceProvider services;
    readonly CalendarDeckActionsLocalized l;
    readonly IReadOnlyList<DeckAction> actions;

    public CalendarDeckActions(CalendarService calendar, MeetingJoin join, TimeProvider time, IServiceProvider services, CalendarDeckActionsLocalized l)
    {
        this.calendar = calendar;
        this.join = join;
        this.time = time;
        this.services = services;
        this.l = l;
        this.actions = this.Build().ToList();
        calendar.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>With the other live keys.</summary>
    public int Order => 82;

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;

    IEnumerable<DeckAction> Build()
    {
        yield return new DeckAction
        {
            Id = "calendar.next", Name = this.l.NextMeeting, Group = this.l.GroupLive, Look = Look("calendar", "calendar", Red, stateful: true),
            Available = () => this.calendar.IsSupported,
            Run = async (_, _) =>
            {
                var now = this.time.GetLocalNow().DateTime;
                if (this.Next() is { Join: { } link } meeting && meeting.Start - now <= JoinEarly)
                    await this.join.JoinAsync(link);
                else
                    this.services.GetRequiredService<INotches>().OpenPinned("Calendar");
            },
            State = _ => this.Next() is { } meeting ? this.StateOf(meeting) : DeckActionState.Off,
            Describe = _ => this.l.Next
        };
    }

    /// <summary>The meeting under way, or the next one today or tomorrow; all-day events aren't meetings.</summary>
    CalendarItem? Next()
    {
        var now = this.time.GetLocalNow().DateTime;
        return this.calendar.Upcoming.Where(e => !e.AllDay && e.End > now).OrderBy(e => e.Start).FirstOrDefault();
    }

    DeckActionState StateOf(CalendarItem meeting)
    {
        var now = this.time.GetLocalNow().DateTime;
        if (meeting.Start <= now)
            return new DeckActionState(true, meeting.Title, this.l.Now);
        return new DeckActionState(false, meeting.Title, Until(meeting.Start - now, meeting.Start, m => this.l.MinutesFormat(m)));
    }

    /// <summary>"12 min" within the hour, the start time ("14:30") after that.</summary>
    internal static string Until(TimeSpan left, DateTime start, Func<int, string> minutes)
        => left < TimeSpan.FromHours(1) ? minutes(Math.Max(1, (int)Math.Ceiling(left.TotalMinutes))) : start.ToString("t");
}
