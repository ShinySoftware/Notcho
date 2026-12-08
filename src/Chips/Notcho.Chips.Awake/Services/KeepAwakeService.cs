using Shiny;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// Keeps the computer awake until it's stopped, or for a while. The screen stays on too unless Settings
/// says otherwise, and a change there applies to a session already running.
/// </summary>
/// <remarks>
/// Like the countdown, nothing ticks here: one timer is set for the moment a timed session ends, and moved
/// when it is extended or stopped. The notch draws the time left on its own clock while it shows it.
/// </remarks>
[Singleton]
public sealed class KeepAwakeService : IDisposable
{
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly IKeepAwake platform;
    readonly AwakeSettings settings;
    readonly ITimer finish;
    // UTC, so a DST switch or a time zone change doesn't move a session that's running.
    DateTimeOffset endsAt;
    /// <summary>The screen kept on (or not) for this session whatever Settings says.</summary>
    bool? displayOverride;
    /// <summary>A session started by hand (from the tab, the deck, at launch), as against the presentation's hold.</summary>
    bool sessionActive;
    /// <summary>
    /// Presentation mode's own hold, kept apart from any session: one started during the talk doesn't let the screen
    /// sleep, and the talk ending takes away only its hold, never a session started by hand.
    /// </summary>
    bool presenting;

    public KeepAwakeService(IDispatcher dispatcher, TimeProvider time, IKeepAwake platform, AwakeSettings settings)
    {
        this.dispatcher = dispatcher;
        this.time = time;
        this.platform = platform;
        this.settings = settings;
        // The callback comes on a thread-pool thread.
        this.finish = time.CreateTimer(_ => this.dispatcher.Dispatch(this.OnFinish), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        this.settings.Changed += (_, key) =>
        {
            if (key == nameof(AwakeSettings.AwakeKeepDisplayOn) && this.IsActive)
                this.platform.Hold(this.KeepsDisplayOn);
        };
    }

    /// <summary>A session is running, or a presentation is holding the computer awake.</summary>
    public bool IsActive => this.sessionActive || this.presenting;

    /// <summary>Whether the screen stays on: always while presenting, else as this session or Settings says.</summary>
    bool KeepsDisplayOn => this.presenting || (this.displayOverride ?? this.settings.AwakeKeepDisplayOn);

    /// <summary>How long the session was asked for (and extended by); null until it's stopped.</summary>
    public TimeSpan? Duration { get; private set; }

    /// <summary>Running until it's stopped, rather than for a while.</summary>
    public bool IsIndefinite => this.IsActive && this.Duration == null;

    /// <summary>When a timed session ends, in the computer's own time zone; null for any other.</summary>
    public DateTimeOffset? EndsAt => this.IsActive && this.Duration != null
        ? TimeZoneInfo.ConvertTime(this.endsAt, this.time.LocalTimeZone)
        : null;

    /// <summary>What's left of a timed session; zero for any other.</summary>
    public TimeSpan Remaining
    {
        get
        {
            if (!this.IsActive || this.Duration == null)
                return TimeSpan.Zero;

            var left = this.endsAt - this.time.GetUtcNow();
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }

    /// <summary>How much of a timed session is left, 1 to 0; 1 for one that runs until it's stopped.</summary>
    public double Fraction => !this.IsActive ? 0
        : this.Duration is { } duration && duration > TimeSpan.Zero ? this.Remaining / duration
        : 1;

    /// <summary>Started, extended, stopped or run out.</summary>
    public event EventHandler? StateChanged;

    /// <summary>Starts a session, or starts over the one running.</summary>
    /// <param name="duration">How long for; null runs until it's stopped.</param>
    /// <param name="keepDisplayOn">The screen stays on (or doesn't) for this session whatever Settings says; null follows Settings.</param>
    public void Start(TimeSpan? duration, bool? keepDisplayOn = null) => this.Change(() =>
    {
        this.Duration = duration;
        if (duration is { } d)
            this.endsAt = this.time.GetUtcNow() + d;
        this.displayOverride = keepDisplayOn;
        this.sessionActive = true;
    });

    /// <summary>Presentation mode starting: the computer and the screen stay awake until <see cref="ReleasePresentation"/>.</summary>
    public void HoldForPresentation() => this.Change(() => this.presenting = true);

    /// <summary>Presentation mode ending: its hold goes, and a session started by hand carries on as it was.</summary>
    public void ReleasePresentation()
    {
        if (this.presenting)
            this.Change(() => this.presenting = false);
    }

    /// <summary>More time on a timed session, or a timed session of that long when none is running.</summary>
    public void Add(TimeSpan amount)
    {
        if (!this.sessionActive)
        {
            this.Start(amount);
            return;
        }
        if (this.Duration is not { } duration)
            return;

        this.endsAt += amount;
        this.Duration = duration + amount;
        this.Arm();
        this.StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>On until it's stopped, or off.</summary>
    public void Toggle()
    {
        if (this.IsActive)
            this.Stop();
        else
            this.Start(null);
    }

    /// <summary>Off, by hand: the presentation's hold too, as asked (there's then nothing left for it to stop).</summary>
    public void Stop()
    {
        if (!this.IsActive)
            return;

        this.Change(() =>
        {
            this.presenting = false;
            this.EndSession();
        });
    }

    void EndSession()
    {
        this.sessionActive = false;
        this.Duration = null;
        this.displayOverride = null;
    }

    /// <summary>
    /// Makes a change to the session or the presentation's hold, then holds, re-holds (the screen's part changed)
    /// or releases the platform's assertion to match, moves the timer and says so.
    /// </summary>
    void Change(Action change)
    {
        var held = this.IsActive;
        var display = this.KeepsDisplayOn;
        change();
        if (!this.IsActive)
        {
            if (held)
                this.platform.Release();
        }
        else if (!held || display != this.KeepsDisplayOn)
        {
            this.platform.Hold(this.KeepsDisplayOn);
        }
        this.Arm();
        this.StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Settings asks for the computer to stay awake for as long as the app runs.</summary>
    public void StartIfAskedAtLaunch()
    {
        if (this.settings.AwakeOnLaunch && !this.IsActive)
            this.Start(null);
    }

    /// <summary>Sets the one timer for a timed session's end, or stops it otherwise.</summary>
    void Arm() => this.finish.Change(this.sessionActive && this.Duration != null ? this.Remaining : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

    void OnFinish()
    {
        if (!this.sessionActive || this.Duration == null)
            return;

        // Woken early (the timer and the wall clock can disagree slightly): set it again.
        if (this.Remaining > TimeSpan.Zero)
        {
            this.Arm();
            return;
        }

        // Only the session: a presentation still going keeps its hold.
        this.Change(this.EndSession);
    }


    public void Dispose()
    {
        this.finish.Dispose();
        if (this.IsActive)
            this.platform.Release();
    }
}
