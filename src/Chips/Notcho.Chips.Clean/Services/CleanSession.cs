using Notcho.Platform;

namespace Notcho.Services;

/// <summary>Why a clean ended.</summary>
public enum CleanEnd
{
    /// <summary>Its time ran out.</summary>
    TimeUp,
    /// <summary>Esc was held, alone, for <see cref="CleanSession.HoldToFinish"/>.</summary>
    Escape,
    /// <summary>Finish was pressed: the indicator's button, the tab's, or a deck key.</summary>
    Finish,
    /// <summary>The head stopped by itself, or couldn't start.</summary>
    System
}

/// <summary>
/// One clean, as plain arithmetic over the time it's given, so it can be tested: how long is left, how far a hold of Esc
/// has got, and whether it's over. Nothing here blocks anything; <see cref="CleanService"/> asks it on every tick.
/// </summary>
/// <remarks>
/// Esc counts only held alone: another key while it's down spoils the hold until Esc is let go and pressed again, so a
/// palm across the keyboard while wiping it never finishes early. A repeat of Esc while it's held changes nothing.
/// </remarks>
public sealed class CleanSession
{
    /// <summary>How long Esc is held, with no other key, to finish early.</summary>
    public static readonly TimeSpan HoldToFinish = TimeSpan.FromSeconds(3);

    /// <summary>The longest a clean can be asked for, whatever's stored: nobody needs the keyboard off for longer.</summary>
    public static readonly TimeSpan Maximum = TimeSpan.FromMinutes(5);

    /// <summary>The shortest, so a stored nonsense value still leaves time to wipe.</summary>
    public static readonly TimeSpan Minimum = TimeSpan.FromSeconds(10);

    /// <summary>A minute, as most screens and keyboards need.</summary>
    public static readonly TimeSpan DefaultDuration = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How long past its end the head carries on blocking at most, should Notcho itself stop answering: the head's own
    /// limit (<see cref="Limit"/>) is the clean's length and this.
    /// </summary>
    public static readonly TimeSpan Backstop = TimeSpan.FromSeconds(5);

    /// <summary>The lengths the tab and Settings offer.</summary>
    public static readonly IReadOnlyList<TimeSpan> Durations =
        [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5)];

    DateTimeOffset? holdingSince;
    bool escapeDown;
    bool spoiled;

    public CleanSession(CleanMode mode, TimeSpan duration, DateTimeOffset startedAt)
    {
        this.Mode = mode;
        this.Duration = Clamp(duration);
        this.StartedAt = startedAt;
    }

    /// <summary>A length kept between <see cref="Minimum"/> and <see cref="Maximum"/>; none at all is the default.</summary>
    public static TimeSpan Clamp(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
            return DefaultDuration;
        if (duration < Minimum)
            return Minimum;
        return duration > Maximum ? Maximum : duration;
    }

    public CleanMode Mode { get; }

    public TimeSpan Duration { get; }

    public DateTimeOffset StartedAt { get; }

    public DateTimeOffset EndsAt => this.StartedAt + this.Duration;

    /// <summary>The head's own limit: past this it stops blocking whatever Notcho is doing. Never past the maximum and the backstop.</summary>
    public TimeSpan Limit => this.Duration + Backstop;

    /// <summary>What's left, never more than the whole (a clock set back) nor less than nothing.</summary>
    public TimeSpan Remaining(DateTimeOffset now)
    {
        var left = this.EndsAt - now;
        if (left > this.Duration)
            return this.Duration;
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    /// <summary>What's left in whole seconds, rounded up, as it's shown: 1:00 at the start, 0:01 in the last second.</summary>
    public TimeSpan Shown(DateTimeOffset now) => TimeSpan.FromSeconds(Math.Ceiling(this.Remaining(now).TotalSeconds));

    /// <summary>A key the blocker swallowed.</summary>
    public void Press(CleanKey key, DateTimeOffset now)
    {
        switch (key)
        {
            case CleanKey.EscapeDown:
                // A repeat while held, or a press after a spoiled hold that wasn't let go, starts nothing.
                if (!this.escapeDown && !this.spoiled)
                    this.holdingSince = now;
                this.escapeDown = true;
                break;
            case CleanKey.EscapeUp:
                this.escapeDown = false;
                this.spoiled = false;
                this.holdingSince = null;
                break;
            default:
                this.spoiled = this.escapeDown;
                this.holdingSince = null;
                break;
        }
    }

    /// <summary>How far a hold of Esc has got, 0 to 1; 0 while Esc isn't held alone.</summary>
    public double Hold(DateTimeOffset now)
    {
        if (this.holdingSince is not { } since)
            return 0;
        var held = (now - since) / HoldToFinish;
        return Math.Clamp(held, 0, 1);
    }

    /// <summary>Why it's over now, or null while it isn't: a full hold of Esc first, then the time.</summary>
    public CleanEnd? Over(DateTimeOffset now)
    {
        if (this.Hold(now) >= 1)
            return CleanEnd.Escape;
        return this.Remaining(now) <= TimeSpan.Zero ? CleanEnd.TimeUp : null;
    }
}
