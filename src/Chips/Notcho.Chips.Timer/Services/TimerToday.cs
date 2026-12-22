using System.Globalization;
using Notcho.Chips;
using Notcho.Views;
using Shiny;

namespace Notcho.Services;

/// <summary>The countdown and the focus session while they run, for the top of Today: when each ends, and pausing it.</summary>
public sealed class TimerToday(CountdownService countdown, FocusSessionService focus, TimeProvider time, Notcho.Services.TimerTodayLocalized l) : ITodaySource
{
    public string Id => "timer";

    public int Order => 40;

    public event EventHandler? Changed
    {
        add
        {
            countdown.StateChanged += value;
            focus.StateChanged += value;
        }
        remove
        {
            countdown.StateChanged -= value;
            focus.StateChanged -= value;
        }
    }

    public IEnumerable<TodayEntry> Entries(DateOnly today, DateTime now)
    {
        if (countdown.IsActive)
            yield return this.Running("timer:countdown", l.Timer, "timer", Ui.Orange, countdown.IsPaused, countdown.Remaining, today, countdown.TogglePause);
        if (focus.IsActive && !focus.IsWaiting)
        {
            var title = focus.Phase == FocusPhase.Work ? l.Focus : l.Break;
            yield return this.Running("timer:focus", title, "brain", Ui.Purple, focus.IsPaused, focus.Remaining, today, focus.TogglePause);
        }
    }

    TodayEntry Running(string key, string title, string symbol, Color tint, bool paused, TimeSpan remaining, DateOnly today, Action toggle)
    {
        var ends = time.GetLocalNow().DateTime + remaining;
        var culture = CultureInfo.CurrentCulture;
        return new TodayEntry(key, TodayKind.Running, title, today, symbol, tint)
        {
            End = paused ? null : ends,
            Detail = paused ? l.PausedFormat(CountdownService.Format(remaining)) : l.EndsFormat(ends.ToString(culture.DateTimeFormat.ShortTimePattern, culture)),
            Tab = "Timer",
            Action = paused ? new TodayAction(l.Resume, "play.fill", toggle) : new TodayAction(l.Pause, "pause.fill", toggle)
        };
    }
}
