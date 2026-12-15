using Notcho.Services;

namespace Notcho.Chips;

/// <summary>An automatic update waits while the countdown or a focus session is going (paused counts): a restart would lose it.</summary>
sealed class TimerUpdateBlocker(CountdownService countdown, FocusSessionService focus, TimerUpdateBlockerLocalized l) : IUpdateBlocker
{
    public string? Blocking => countdown.IsActive || focus.IsActive ? l.TimerRunning : null;
}
