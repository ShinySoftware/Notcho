using Notcho.Services;
using Notcho.Views;
using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>The timer's keys and dial, and the focus session's keys. Ids are saved in deck layouts: never renamed.</summary>
sealed class TimerDeckActions : IDeckActionSource
{
    public int Order => 35;

    readonly CountdownService countdown;
    readonly FocusSessionService focus;
    readonly TimerDeckActionsLocalized l;
    readonly IReadOnlyList<DeckAction> actions;
    readonly IReadOnlyList<DeckDialAction> dials;

    /// <summary>What the dial sets while nothing is running; a press starts it.</summary>
    double nextMinutes = 5;

    public TimerDeckActions(CountdownService countdown, FocusSessionService focus, TimerDeckActionsLocalized l)
    {
        this.countdown = countdown;
        this.focus = focus;
        this.l = l;
        this.actions = this.BuildActions().ToList();
        this.dials = this.BuildDials().ToList();
        countdown.StateChanged += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        focus.StateChanged += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;

    public IEnumerable<DeckDialAction> Dials => this.dials;

    /// <summary>The time left, drawn large on the timer's start key while it runs (the key's own label stays under it).</summary>
    string? Label() => this.countdown.IsActive ? Durations.Format(this.countdown.Remaining) : null;

    double MinutesOf(string id, Deck.DeckKey key) => this.actions.First(a => a.Id == id).Number(key, "minutes");

    IEnumerable<DeckAction> BuildActions()
    {
        DeckParameter startFor = new("minutes", this.l.Minutes, DeckParameterKind.Number, "5", "min", 1, 24 * 60);
        yield return new DeckAction
        {
            Id = "timer.start", Name = this.l.StartTimer, Group = this.l.GroupTimer, Look = Look("hourglass", "hourglass", Orange, stateful: true), Parameters = [startFor],
            Run = (k, _) => Done(() => this.countdown.Start(TimeSpan.FromMinutes(this.MinutesOf("timer.start", k)))),
            State = _ => new DeckActionState(this.countdown.IsActive, Value: this.Label()),
            Describe = k => Minutes(this.MinutesOf("timer.start", k))
        };
        DeckParameter add = new("minutes", this.l.Minutes, DeckParameterKind.Number, "1", "min", 1, 120);
        yield return new DeckAction
        {
            Id = "timer.add", Name = this.l.AddTime, Group = this.l.GroupTimer, Look = Look("plus"), Parameters = [add],
            Run = (k, _) => Done(() =>
            {
                if (this.countdown.IsActive)
                    this.countdown.Add(TimeSpan.FromMinutes(this.MinutesOf("timer.add", k)));
            }),
            Describe = k => "+" + Minutes(this.MinutesOf("timer.add", k))
        };
        yield return new DeckAction
        {
            Id = "timer.pause", Name = this.l.PauseTimer, Group = this.l.GroupTimer, Look = Look("pause", "play", Orange, stateful: true),
            Run = (_, _) => Done(() =>
            {
                if (this.countdown.IsActive)
                    this.countdown.TogglePause();
            }),
            State = _ => new DeckActionState(this.countdown.IsPaused, this.Label()),
            Describe = _ => this.l.Pause
        };
        yield return new DeckAction
        {
            Id = "timer.cancel", Name = this.l.CancelTimer, Group = this.l.GroupTimer, Look = Look("x-circle", null, Red),
            Run = (_, _) => Done(this.countdown.Cancel),
            Describe = _ => this.l.Cancel
        };
        yield return new DeckAction
        {
            Id = "timer.focus", Name = this.l.StartFocus, Group = this.l.GroupFocus, Look = Look("headphones", "pause", Red, stateful: true),
            Run = (_, _) => Done(this.focus.TogglePause),
            State = _ => new DeckActionState(this.focus.IsRunning, Value: this.FocusLabel()),
            Describe = _ => this.l.Focus
        };
        yield return new DeckAction
        {
            Id = "timer.focusskip", Name = this.l.SkipFocus, Group = this.l.GroupFocus, Look = Look("skip-forward"),
            Run = (_, _) => Done(this.focus.Skip),
            Describe = _ => this.l.Skip
        };
        yield return new DeckAction
        {
            Id = "timer.focusstop", Name = this.l.StopFocus, Group = this.l.GroupFocus, Look = Look("stop", null, Red),
            Run = (_, _) => Done(this.focus.Stop),
            Describe = _ => this.l.Stop
        };
    }

    /// <summary>The focus phase's time left, drawn large on its key while a session is under way.</summary>
    string? FocusLabel() => this.focus.IsActive ? Durations.Format(this.focus.Remaining) : null;

    IEnumerable<DeckDialAction> BuildDials()
    {
        var c = this.countdown;
        yield return new DeckDialAction
        {
            Id = "dial.timer", Name = this.l.Timer, Look = Look("hourglass", "hourglass", Orange, stateful: true),
            Minimum = () => 1, Maximum = () => 120, DefaultStep = 1,
            Value = () => c.IsActive ? Math.Max(1, Math.Ceiling(c.Remaining.TotalMinutes)) : this.nextMinutes,
            Format = v => !c.IsActive ? Minutes(v) : c.IsPaused ? this.l.PausedFormat(Durations.Format(c.Remaining)) : Durations.Format(c.Remaining),
            Set = v => Done(() =>
            {
                if (c.IsActive)
                    c.Add(TimeSpan.FromMinutes(v) - c.Remaining);
                else
                    this.nextMinutes = v;
            }),
            IsActive = () => c.IsActive,
            Press = () => Done(() =>
            {
                if (c.IsActive)
                    c.TogglePause();
                else
                    c.Start(TimeSpan.FromMinutes(this.nextMinutes));
            })
        };
    }
}
