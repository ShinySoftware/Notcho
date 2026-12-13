namespace Notcho.Services;

/// <summary>The calendar's settings: whether a meeting with a link to join it by carries a Join button.</summary>
public sealed class CalendarSettings : ChipSettings
{
    /// <summary>Backed up but never synced: whether this computer still owes Focus a turning off.</summary>
    static readonly HashSet<string> NotSynced = [nameof(CalendarFocusRestore)];

    public override IReadOnlySet<string> MachineKeys => NotSynced;

    /// <summary>Join on the meeting about to start (the closed notch, the plate) and on the tab's events with a meeting link. On unless turned off.</summary>
    public bool CalendarShowJoin
    {
        get => this.Bool(nameof(this.CalendarShowJoin), true);
        set => this.Set(nameof(this.CalendarShowJoin), value);
    }

    /// <summary>Focus (Do Not Disturb) while a meeting with a link to join it by is on. Off unless turned on.</summary>
    public bool CalendarMeetingFocus
    {
        get => this.Bool(nameof(this.CalendarMeetingFocus), false);
        set => this.Set(nameof(this.CalendarMeetingFocus), value);
    }

    /// <summary>
    /// Notcho turned Focus on for a meeting and hasn't turned it off yet: written before asking, so a Notcho that quits
    /// mid-meeting turns it off at the next start.
    /// </summary>
    public bool CalendarFocusRestore
    {
        get => this.Bool(nameof(this.CalendarFocusRestore), false);
        set => this.Set(nameof(this.CalendarFocusRestore), value);
    }
}
