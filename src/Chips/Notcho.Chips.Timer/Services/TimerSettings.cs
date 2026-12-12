using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>
/// The Timer's settings: the lengths of a focus session's work and breaks, how it moves from one to the next, whether work
/// turns on Focus (Do Not Disturb), and today's tally. Every name starts with Timer: settings share one space across chips.
/// </summary>
public sealed class TimerSettings : ChipSettings
{
    public const double MinWork = 1;
    public const double MaxWork = 180;
    public const double MinBreak = 1;
    public const double MaxBreak = 60;
    public const double MinLongEvery = 2;
    public const double MaxLongEvery = 12;

    /// <summary>Bookkeeping and today's tally: what this computer did today, not a choice worth restoring elsewhere.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(TimerFocusRestore), nameof(TimerFocusDay), nameof(TimerFocusSessions), nameof(TimerFocusMinutes), nameof(TimerFocusShown)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>A work phase's length, in minutes.</summary>
    public double TimerFocusWork
    {
        get => Math.Clamp(this.Double(nameof(this.TimerFocusWork), 25), MinWork, MaxWork);
        set => this.Set(nameof(this.TimerFocusWork), Math.Clamp(value, MinWork, MaxWork));
    }

    /// <summary>A short break's length, in minutes.</summary>
    public double TimerFocusShortBreak
    {
        get => Math.Clamp(this.Double(nameof(this.TimerFocusShortBreak), 5), MinBreak, MaxBreak);
        set => this.Set(nameof(this.TimerFocusShortBreak), Math.Clamp(value, MinBreak, MaxBreak));
    }

    /// <summary>A long break's length, in minutes.</summary>
    public double TimerFocusLongBreak
    {
        get => Math.Clamp(this.Double(nameof(this.TimerFocusLongBreak), 15), MinBreak, MaxBreak);
        set => this.Set(nameof(this.TimerFocusLongBreak), Math.Clamp(value, MinBreak, MaxBreak));
    }

    /// <summary>How many work phases finished earn a long break instead of a short one.</summary>
    public double TimerFocusLongEvery
    {
        get => Math.Clamp(Math.Round(this.Double(nameof(this.TimerFocusLongEvery), 4)), MinLongEvery, MaxLongEvery);
        set => this.Set(nameof(this.TimerFocusLongEvery), Math.Clamp(Math.Round(value), MinLongEvery, MaxLongEvery));
    }

    /// <summary>The next phase starts on its own when one ends; off, it waits for a click.</summary>
    public bool TimerFocusAutoStart
    {
        get => this.Bool(nameof(this.TimerFocusAutoStart), false);
        set => this.Set(nameof(this.TimerFocusAutoStart), value);
    }

    /// <summary>Work phases turn on Focus (Do Not Disturb), where the system lets Notcho. Off until turned on.</summary>
    public bool TimerFocusDoNotDisturb
    {
        get => this.Bool(nameof(this.TimerFocusDoNotDisturb), false);
        set => this.Set(nameof(this.TimerFocusDoNotDisturb), value);
    }

    /// <summary>A work phase holds Focus Notcho turned on, and hasn't let go yet: put right at the next start if it quit first.</summary>
    public bool TimerFocusRestore
    {
        get => this.Bool(nameof(this.TimerFocusRestore), false);
        set => this.Set(nameof(this.TimerFocusRestore), value, notify: false);
    }

    /// <summary>The day <see cref="TimerFocusSessions"/> and <see cref="TimerFocusMinutes"/> count, as yyyy-MM-dd in local time.</summary>
    public string TimerFocusDay
    {
        get => this.Text(nameof(this.TimerFocusDay)) ?? "";
        set => this.Set(nameof(this.TimerFocusDay), value, notify: false);
    }

    /// <summary>Work phases finished on <see cref="TimerFocusDay"/>.</summary>
    public double TimerFocusSessions
    {
        get => Math.Max(0, this.Double(nameof(this.TimerFocusSessions), 0));
        set => this.Set(nameof(this.TimerFocusSessions), Math.Max(0, value), notify: false);
    }

    /// <summary>Minutes worked in work phases on <see cref="TimerFocusDay"/>, finished or not.</summary>
    public double TimerFocusMinutes
    {
        get => Math.Max(0, this.Double(nameof(this.TimerFocusMinutes), 0));
        set => this.Set(nameof(this.TimerFocusMinutes), Math.Max(0, value), notify: false);
    }

    /// <summary>The Timer tab shows Focus rather than the plain countdown, as it was last left.</summary>
    public bool TimerFocusShown
    {
        get => this.Bool(nameof(this.TimerFocusShown), false);
        set => this.Set(nameof(this.TimerFocusShown), value, notify: false);
    }

    /// <summary>The lengths and rules a focus session runs by, as they're set now.</summary>
    public FocusPlan ReadPlan() => new(
        TimeSpan.FromMinutes(this.TimerFocusWork),
        TimeSpan.FromMinutes(this.TimerFocusShortBreak),
        TimeSpan.FromMinutes(this.TimerFocusLongBreak),
        (int)this.TimerFocusLongEvery,
        this.TimerFocusAutoStart);

    /// <summary>Today's tally as stored: the day it counts and what it counts.</summary>
    public FocusDay ReadDay() => new(FocusDay.ParseDay(this.TimerFocusDay), (int)this.TimerFocusSessions, this.TimerFocusMinutes);

    /// <summary>Keeps today's tally.</summary>
    public void WriteDay(FocusDay value)
    {
        this.TimerFocusDay = value.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        this.TimerFocusSessions = value.Sessions;
        this.TimerFocusMinutes = value.Minutes;
    }
}
