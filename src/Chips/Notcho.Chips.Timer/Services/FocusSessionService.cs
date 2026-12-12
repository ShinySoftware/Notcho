using Notcho.Chips;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>What a focus session does about Focus (Do Not Disturb) as it moves on.</summary>
public enum FocusHoldStep
{
    None,
    Hold,
    Release
}

/// <summary>
/// The Timer's focus sessions: work and breaks in turn (a <see cref="FocusSession"/>), a chime and the notch opening at
/// each phase's end as the plain countdown does, today's tally kept in <see cref="TimerSettings"/>, and Focus (Do Not
/// Disturb) held through <see cref="FocusModeService"/> while work runs, when that's turned on. A session and the plain
/// countdown never run together: starting one ends the other, so the ring, the peek and the plate show one thing.
/// </summary>
/// <remarks>
/// Nothing ticks here, as in <see cref="CountdownService"/>: one timer is set for the moment the running phase ends. Focus
/// is held and let go one call at a time, in order, each from what's wanted when it runs (a work phase skipped while its
/// shortcut still runs lets go once it's done).
/// </remarks>
[Singleton]
public sealed class FocusSessionService : IChipLifecycle, IDisposable
{
    /// <summary>The Timer's name among Focus's holders.</summary>
    public const string FocusOwner = "Timer";

    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly IPlatformShell shell;
    readonly TimerSettings settings;
    readonly CountdownService countdown;
    readonly FocusModeService focus;
    readonly FocusSession session = new();
    readonly ITimer finish;
    Task focusing = Task.CompletedTask;
    bool focusFailed;

    public FocusSessionService(IDispatcher dispatcher, TimeProvider time, IPlatformShell shell, TimerSettings settings, CountdownService countdown, FocusModeService focus)
    {
        this.dispatcher = dispatcher;
        this.time = time;
        this.shell = shell;
        this.settings = settings;
        this.countdown = countdown;
        this.focus = focus;
        // The callback comes on a thread-pool thread.
        this.finish = time.CreateTimer(_ => this.dispatcher.Dispatch(this.OnFinish), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        countdown.StateChanged += (_, _) => this.OnCountdownChanged();
        settings.Changed += (_, key) => this.OnSettingChanged(key);
    }

    /// <summary>Started, paused, resumed, moved to the next phase, stopped, or switched between the plain timer and Focus.</summary>
    public event EventHandler? StateChanged;

    /// <summary>A phase ran to its end: the notch opens to say so.</summary>
    public event EventHandler? PhaseEnded;

    public bool IsActive => this.session.IsActive;

    public bool IsRunning => this.session.IsRunning;

    public bool IsPaused => this.session.IsPaused;

    public bool IsWaiting => this.session.IsWaiting;

    public FocusPhase Phase => this.session.Phase;

    public TimeSpan Duration => this.session.Duration;

    public TimeSpan Remaining => this.session.Remaining(this.time.GetUtcNow());

    /// <summary>How much of the phase is left, 1 to 0.</summary>
    public double Fraction => this.session.Fraction(this.time.GetUtcNow());

    /// <summary>The lengths and rules a session runs by, as set now.</summary>
    public FocusPlan Plan => this.settings.ReadPlan();

    /// <summary>Work phases finished since the last long break, and how many earn one.</summary>
    public (int Done, int Every) Cycle => (this.session.SinceLongBreak, (int)this.settings.TimerFocusLongEvery);

    /// <summary>Today's work phases finished and minutes worked, read afresh: after midnight it's an empty tally.</summary>
    public FocusDay Today => this.settings.ReadDay().On(this.LocalToday());

    /// <summary>The system wouldn't turn Focus on for this work phase: the sentence it gave, shown in the tab until the phase ends.</summary>
    public string? FocusProblem { get; private set; }

    /// <summary>The tab shows Focus rather than the plain countdown: as last chosen, unless one of them is running.</summary>
    public bool Shown => this.IsActive || (!this.countdown.IsActive && this.settings.TimerFocusShown);

    /// <summary>Whether work phases can turn on Focus here.</summary>
    public bool CanDoNotDisturb => this.focus.IsSupported;

    /// <summary>Switches the tab between the plain countdown and Focus.</summary>
    public void Show(bool focus)
    {
        this.settings.TimerFocusShown = focus;
        this.Raise();
    }

    /// <summary>Starts a session on its first work phase, ending a plain countdown that runs.</summary>
    public void Start()
    {
        if (this.countdown.IsActive)
            this.countdown.Cancel();
        this.Tally(this.session.Stop(this.time.GetUtcNow()));
        this.settings.TimerFocusShown = true;
        this.session.Start(this.settings.ReadPlan(), this.time.GetUtcNow());
        this.Moved();
    }

    /// <summary>Pauses or resumes the phase, or starts the one waiting; starts a session when there's none.</summary>
    public void TogglePause()
    {
        if (!this.IsActive)
        {
            this.Start();
            return;
        }
        this.session.TogglePause(this.time.GetUtcNow());
        this.Moved();
    }

    /// <summary>Ends the phase now and starts the next.</summary>
    public void Skip()
    {
        var change = this.session.Skip(this.settings.ReadPlan(), this.time.GetUtcNow());
        if (change == null)
            return;
        this.Tally(change);
        this.Moved();
    }

    /// <summary>Ends the session, counting the work done in a phase part way.</summary>
    public void Stop()
    {
        var change = this.session.Stop(this.time.GetUtcNow());
        if (change == null)
            return;
        this.Tally(change);
        this.Moved();
    }

    /// <summary>
    /// What to do about Focus: hold it when work wants it and it isn't held (unless the system already refused it for this
    /// phase), let it go when it's held and nothing wants it.
    /// </summary>
    public static FocusHoldStep StepFor(bool wanted, bool held, bool refused) => (wanted, held) switch
    {
        (true, false) when !refused => FocusHoldStep.Hold,
        (false, true) => FocusHoldStep.Release,
        _ => FocusHoldStep.None
    };

    /// <summary>A Notcho that quit while work held Focus turns it off now (unless something else holds it already).</summary>
    public async Task StartAsync(CancellationToken ct)
    {
        if (!this.settings.TimerFocusRestore)
            return;
        await this.focus.PutBackLeftoverAsync(FocusOwner);
        this.settings.TimerFocusRestore = false;
    }

    /// <summary>At quit, Focus held by a work phase is let go there and then.</summary>
    public Task StopAsync(CancellationToken ct)
    {
        if (this.settings.TimerFocusRestore)
        {
            this.focus.PutBackNow(FocusOwner);
            this.settings.TimerFocusRestore = false;
        }
        return Task.CompletedTask;
    }

    void OnFinish()
    {
        var change = this.session.Elapse(this.settings.ReadPlan(), this.time.GetUtcNow());
        if (change == null)
        {
            // Woken early (the timer and the wall clock can disagree slightly, or the Mac slept): set it again.
            this.Arm();
            return;
        }
        this.Tally(change);
        this.Moved();
        this.shell.PlayAlert();
        this.PhaseEnded?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A plain countdown started while a session ran: the session ends, counted as stopped.</summary>
    void OnCountdownChanged()
    {
        if (this.countdown.IsActive && this.IsActive)
            this.Stop();
    }

    /// <summary>Do Not Disturb turned on or off mid-way: Focus follows now, not at the next phase.</summary>
    void OnSettingChanged(string key)
    {
        if (key == nameof(TimerSettings.TimerFocusDoNotDisturb))
            this.FollowFocus();
    }

    void Tally(FocusChange? change)
    {
        if (change != null)
            this.settings.WriteDay(this.settings.ReadDay().Add(this.LocalToday(), change));
    }

    /// <summary>The session moved: the timer, Focus and everyone watching follow.</summary>
    void Moved()
    {
        if (!this.session.WantsFocus)
        {
            this.focusFailed = false;
            this.FocusProblem = null;
        }
        this.Arm();
        this.FollowFocus();
        this.Raise();
    }

    void Raise() => this.StateChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>Sets the one timer for the phase's end, or stops it when nothing runs.</summary>
    void Arm() => this.finish.Change(this.IsRunning ? this.Remaining : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

    /// <summary>Done once Focus has caught up with the session: for tests, which can't wait on the system otherwise.</summary>
    internal Task FocusSettled => this.focusing;

    void FollowFocus() => this.focusing = this.FollowFocusAsync(this.focusing);

    async Task FollowFocusAsync(Task before)
    {
        // Each call follows the last, whatever became of it: every one reads what's wanted afresh.
        await before.ContinueWith(_ => { }, TaskScheduler.Default);
        var wanted = this.settings.TimerFocusDoNotDisturb && this.session.WantsFocus;
        var step = StepFor(wanted, this.focus.IsHeldBy(FocusOwner), this.focusFailed);
        if (step == FocusHoldStep.Hold)
        {
            // Written first: a crash between the change and the record would leave nothing to turn it off by.
            this.settings.TimerFocusRestore = true;
            var result = await this.focus.HoldAsync(FocusOwner);
            this.settings.TimerFocusRestore = result.Ours;
            this.focusFailed = result.Outcome is FocusHold.Failed or FocusHold.Unsupported;
            this.FocusProblem = result.Problem;
            if (result.Problem != null)
                this.Raise();
        }
        else if (step == FocusHoldStep.Release)
        {
            await this.focus.ReleaseAsync(FocusOwner);
            this.settings.TimerFocusRestore = false;
        }
    }

    DateOnly LocalToday() => DateOnly.FromDateTime(this.time.GetLocalNow().DateTime);

    public void Dispose() => this.finish.Dispose();
}
