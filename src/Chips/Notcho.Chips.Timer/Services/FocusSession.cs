using System.Globalization;

namespace Notcho.Services;

/// <summary>Which part of a focus session is running: work, or one of its breaks.</summary>
public enum FocusPhase
{
    Work,
    ShortBreak,
    LongBreak
}

/// <summary>What a focus session runs by: each phase's length, how many work phases earn a long break, and whether the next phase starts on its own.</summary>
public sealed record FocusPlan(TimeSpan Work, TimeSpan ShortBreak, TimeSpan LongBreak, int LongEvery, bool AutoStart)
{
    /// <summary>The usual Pomodoro: 25 minutes of work, 5 minute breaks and a 15 minute one after every fourth.</summary>
    public static readonly FocusPlan Default = new(TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), 4, false);

    public TimeSpan Length(FocusPhase phase) => phase switch
    {
        FocusPhase.Work => this.Work,
        FocusPhase.ShortBreak => this.ShortBreak,
        _ => this.LongBreak
    };
}

/// <summary>A phase ended, by running out, a skip or a stop: what it was, what comes next, and what it adds to today's tally.</summary>
/// <param name="Ended">The phase that ended.</param>
/// <param name="Next">The phase after it, or null when the session stopped.</param>
/// <param name="Completed">A work phase ran to its end: one more session today.</param>
/// <param name="Worked">Time spent in the work phase that ended, finished or not; zero for a break.</param>
public sealed record FocusChange(FocusPhase Ended, FocusPhase? Next, bool Completed, TimeSpan Worked);

/// <summary>
/// One focus session, as pure state: work and breaks in turn, paused, waiting for a click between phases, skipped and
/// stopped. It holds no clock: every call is given the time, and <see cref="FocusSessionService"/> sets a timer for
/// <see cref="EndsAt"/> and calls <see cref="Elapse"/>. Times are UTC, so a DST switch doesn't move a phase.
/// </summary>
public sealed class FocusSession
{
    DateTimeOffset endsAt;
    TimeSpan pausedRemaining;

    /// <summary>A session is under way: running, paused, or waiting to start its next phase.</summary>
    public bool IsActive { get; private set; }

    /// <summary>The phase is counting down.</summary>
    public bool IsRunning { get; private set; }

    /// <summary>The phase was paused part way.</summary>
    public bool IsPaused { get; private set; }

    /// <summary>A phase ended and the next waits for a click (the plan doesn't start it on its own): <see cref="Phase"/> is the next one.</summary>
    public bool IsWaiting => this.IsActive && !this.IsRunning && !this.IsPaused;

    /// <summary>The phase running, paused, or waiting to start.</summary>
    public FocusPhase Phase { get; private set; }

    /// <summary>The current phase's full length.</summary>
    public TimeSpan Duration { get; private set; }

    /// <summary>Work phases finished since the last long break: at the plan's <see cref="FocusPlan.LongEvery"/>, the next break is long.</summary>
    public int SinceLongBreak { get; private set; }

    /// <summary>When the running phase ends; only meaningful while <see cref="IsRunning"/>.</summary>
    public DateTimeOffset EndsAt => this.endsAt;

    /// <summary>
    /// Focus (Do Not Disturb) is wanted now: a work phase is running or paused. Not while waiting to start one, nor in a
    /// break, so notifications that piled up during work come through in the break.
    /// </summary>
    public bool WantsFocus => this.IsActive && this.Phase == FocusPhase.Work && !this.IsWaiting;

    public TimeSpan Remaining(DateTimeOffset now)
    {
        if (this.IsRunning)
        {
            var left = this.endsAt - now;
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
        return this.IsPaused ? this.pausedRemaining : this.Duration;
    }

    /// <summary>How much of the phase is left, 1 to 0.</summary>
    public double Fraction(DateTimeOffset now) => this.Duration > TimeSpan.Zero ? this.Remaining(now) / this.Duration : 0;

    /// <summary>Starts a new session on its first work phase. Whatever ran before is dropped without counting: stop it first to count it.</summary>
    public void Start(FocusPlan plan, DateTimeOffset now)
    {
        this.IsActive = true;
        this.SinceLongBreak = 0;
        this.Begin(FocusPhase.Work, plan, now, run: true);
    }

    /// <summary>Pauses a running phase, resumes a paused one, or starts the one waiting.</summary>
    public void TogglePause(DateTimeOffset now)
    {
        if (this.IsRunning)
        {
            this.pausedRemaining = this.Remaining(now);
            this.IsRunning = false;
            this.IsPaused = true;
        }
        else if (this.IsPaused)
        {
            this.endsAt = now + this.pausedRemaining;
            this.IsRunning = true;
            this.IsPaused = false;
        }
        else if (this.IsActive)
            this.Continue(now);
    }

    /// <summary>Starts the phase waiting for a click.</summary>
    public void Continue(DateTimeOffset now)
    {
        if (!this.IsWaiting)
            return;
        this.endsAt = now + this.Duration;
        this.IsRunning = true;
    }

    /// <summary>
    /// The timer fired: when the running phase has reached its end, it ends (a work phase counted as finished) and the next
    /// is set, started when the plan says so. Null when it isn't over yet (woken early) or nothing runs.
    /// </summary>
    public FocusChange? Elapse(FocusPlan plan, DateTimeOffset now)
    {
        if (!this.IsRunning || this.Remaining(now) > TimeSpan.Zero)
            return null;
        return this.Advance(plan, now, completed: true, run: plan.AutoStart);
    }

    /// <summary>
    /// Ends the phase now and starts the next one: a skipped work phase isn't counted as finished (nor towards the long
    /// break), though the time spent in it is. Skipping while waiting skips the phase waiting. Null when there's no session.
    /// </summary>
    public FocusChange? Skip(FocusPlan plan, DateTimeOffset now)
    {
        return this.IsActive ? this.Advance(plan, now, completed: false, run: true) : null;
    }

    /// <summary>Ends the session. The time spent in a work phase part way still counts towards today. Null when there's no session.</summary>
    public FocusChange? Stop(DateTimeOffset now)
    {
        if (!this.IsActive)
            return null;
        var change = new FocusChange(this.Phase, null, false, this.WorkedSoFar(now));
        this.IsActive = false;
        this.IsRunning = false;
        this.IsPaused = false;
        this.Phase = FocusPhase.Work;
        this.SinceLongBreak = 0;
        return change;
    }

    /// <summary>The phase after the one running: a break after work (long at the plan's count), work after any break.</summary>
    public FocusPhase NextAfter(FocusPhase phase, bool completed, FocusPlan plan)
    {
        if (phase != FocusPhase.Work)
            return FocusPhase.Work;
        var finished = this.SinceLongBreak + (completed ? 1 : 0);
        return finished >= Math.Max(1, plan.LongEvery) ? FocusPhase.LongBreak : FocusPhase.ShortBreak;
    }

    FocusChange Advance(FocusPlan plan, DateTimeOffset now, bool completed, bool run)
    {
        var ended = this.Phase;
        var spent = this.WorkedSoFar(now);
        var next = this.NextAfter(ended, completed, plan);
        if (ended == FocusPhase.Work && completed)
            this.SinceLongBreak++;
        if (next == FocusPhase.LongBreak)
            this.SinceLongBreak = 0;
        this.Begin(next, plan, now, run);
        return new FocusChange(ended, next, ended == FocusPhase.Work && completed, spent);
    }

    /// <summary>Time spent in the current phase when it's work: its length less what's left, nothing while it waits to start.</summary>
    TimeSpan WorkedSoFar(DateTimeOffset now)
        => this.Phase == FocusPhase.Work && !this.IsWaiting ? this.Duration - this.Remaining(now) : TimeSpan.Zero;

    void Begin(FocusPhase phase, FocusPlan plan, DateTimeOffset now, bool run)
    {
        this.Phase = phase;
        this.Duration = plan.Length(phase);
        this.pausedRemaining = this.Duration;
        this.endsAt = now + this.Duration;
        this.IsRunning = run;
        this.IsPaused = false;
    }
}

/// <summary>
/// Today's focus: work phases finished and minutes worked, for the day it counts (local time). A tally from another day
/// reads as nothing, so it starts again at midnight without anything having to run then.
/// </summary>
public readonly record struct FocusDay(DateOnly Day, int Sessions, double Minutes)
{
    /// <summary>The tally for <paramref name="today"/>: this one when it's today's, else an empty one.</summary>
    public FocusDay On(DateOnly today) => today == this.Day ? this : new FocusDay(today, 0, 0);

    /// <summary>Adds a phase that ended today: a session when it was finished work, and the minutes worked in it.</summary>
    public FocusDay Add(DateOnly today, FocusChange change)
    {
        var day = this.On(today);
        return day with { Sessions = day.Sessions + (change.Completed ? 1 : 0), Minutes = day.Minutes + change.Worked.TotalMinutes };
    }

    /// <summary>A stored day, or <see cref="DateOnly.MinValue"/> when there's none (an empty tally).</summary>
    public static DateOnly ParseDay(string text)
        => DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : DateOnly.MinValue;
}
