using Notcho.Chips;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// Focus (Do Not Disturb) while a meeting is on, when Settings ▸ Calendar says so. Only meetings with a link to join them
/// by count, so a lunch or a reminder blocked out in the calendar never silences anything. Focus is held through
/// <see cref="FocusModeService"/> as the "Meeting" holder, so a talk or a Timer work phase running at the same time
/// shares it and the last to finish turns it off. Checked when the calendar changes and once a minute, which is close
/// enough to a meeting's start and end.
/// </summary>
[Singleton]
public sealed class MeetingFocus : IChipLifecycle, IDisposable
{
    /// <summary>Meetings' name among Focus's holders.</summary>
    public const string FocusOwner = "Meeting";

    readonly CalendarService calendar;
    readonly CalendarSettings settings;
    readonly FocusModeService focus;
    readonly TimeProvider time;
    readonly IDispatcher dispatcher;
    readonly ITimer tick;
    Task following = Task.CompletedTask;
    /// <summary>The system refused Focus for the meeting on now: not asked again until that meeting is over.</summary>
    bool refused;

    public MeetingFocus(CalendarService calendar, CalendarSettings settings, FocusModeService focus, TimeProvider time, IDispatcher dispatcher)
    {
        this.calendar = calendar;
        this.settings = settings;
        this.focus = focus;
        this.time = time;
        this.dispatcher = dispatcher;
        this.tick = time.CreateTimer(_ => this.dispatcher.Dispatch(this.Follow), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        calendar.Changed += (_, _) => this.Follow();
        settings.Changed += (_, key) =>
        {
            if (key == nameof(CalendarSettings.CalendarMeetingFocus))
                this.Follow();
        };
    }

    /// <summary>Whether this head can turn Focus on at all; Settings hides the switch where it can't.</summary>
    public bool IsSupported => this.focus.IsSupported;

    /// <summary>
    /// Whether a meeting is on at <paramref name="now"/>: a timed event with a link to join it by that has started and
    /// hasn't ended. All-day events and events without a meeting link never count.
    /// </summary>
    public static bool InMeeting(IEnumerable<CalendarItem> events, DateTime now)
        => events.Any(e => !e.AllDay && e.Join != null && e.Start <= now && e.End > now);

    /// <summary>A Notcho that quit during a meeting holding Focus turns it off now, then starts watching.</summary>
    public async Task StartAsync(CancellationToken ct)
    {
        if (this.settings.CalendarFocusRestore)
        {
            await this.focus.PutBackLeftoverAsync(FocusOwner);
            this.settings.CalendarFocusRestore = false;
        }
        this.tick.Change(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        this.Follow();
    }

    /// <summary>At quit, Focus held for a meeting is let go there and then.</summary>
    public Task StopAsync(CancellationToken ct)
    {
        this.tick.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        if (this.settings.CalendarFocusRestore)
        {
            this.focus.PutBackNow(FocusOwner);
            this.settings.CalendarFocusRestore = false;
        }
        return Task.CompletedTask;
    }

    void Follow() => this.following = this.FollowAsync(this.following);

    async Task FollowAsync(Task before)
    {
        // Each call follows the last, whatever became of it: every one reads what's wanted afresh.
        await before.ContinueWith(_ => { }, TaskScheduler.Default);
        var inMeeting = InMeeting(this.calendar.Upcoming, this.time.GetLocalNow().DateTime);
        if (!inMeeting)
            this.refused = false;

        var wanted = this.settings.CalendarMeetingFocus && inMeeting;
        var held = this.focus.IsHeldBy(FocusOwner);
        if (wanted && !held && !this.refused)
        {
            // Written first: a crash between the change and the record would leave nothing to turn it off by.
            this.settings.CalendarFocusRestore = true;
            var result = await this.focus.HoldAsync(FocusOwner);
            this.settings.CalendarFocusRestore = result.Ours;
            this.refused = result.Outcome is FocusHold.Failed or FocusHold.Unsupported;
        }
        else if (!wanted && held)
        {
            await this.focus.ReleaseAsync(FocusOwner);
            this.settings.CalendarFocusRestore = false;
        }
    }

    public void Dispose() => this.tick.Dispose();
}
