using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// A countdown, and focus sessions (work and breaks in turn, turning on Focus during work when asked): its tab, its
/// Settings page, its keys and dial on the deck.
/// </summary>
public sealed class TimerChip : NotchoChip
{
    public override string Id => "timer";

    public override void Configure(ChipBuilder chip)
    {
        // This project's [Singleton]s (CountdownService, FocusSessionService) and strings, from its own generators.
        chip.Services.AddTimerChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<TimerSettings>();
        chip.Tab((sp, host) => new TimerTab(sp.GetRequiredService<CountdownService>(), sp.GetRequiredService<FocusSessionService>(), host, sp.GetRequiredService<TimerTabLocalized>()), t =>
        {
            t.Symbol = "timer";
            t.Name = sp => sp.GetRequiredService<TimerTabLocalized>().Timer;
            t.Keywords = sp => sp.GetRequiredService<TimerTabLocalized>().TimerKeywords;
            t.GroupOrder = 5;
            t.StripByDefault = 7;
            t.Id = "Timer";
            t.Group = TabGroup.Now;
            t.RebuildOn<CountdownService>((s, h) => s.StateChanged += h, (s, h) => s.StateChanged -= h);
            t.RebuildOn<FocusSessionService>((s, h) => s.StateChanged += h, (s, h) => s.StateChanged -= h);
        });
        chip.SettingsPage<TimerPage>();
        chip.Lifecycle<FocusSessionService>();
        chip.UpdateBlocker<TimerUpdateBlocker>();
        chip.DeckActions<TimerDeckActions>();
        chip.Notch<TimerNotch>();
        chip.Item<TimerItem>();
    }
}

/// <summary>
/// A finished countdown, or a focus phase run to its end, opens the timer to say so; a running one counts by the second,
/// wherever it shows.
/// </summary>
sealed class TimerNotch(CountdownService countdown, FocusSessionService focus) : NotchBehaviour
{
    /// <summary>How long a finished countdown holds the panel open when nobody is hovering it.</summary>
    static readonly TimeSpan FinishedHold = TimeSpan.FromSeconds(6);

    public override void Attach(INotch notch)
    {
        this.On(h => countdown.StateChanged += h, h => countdown.StateChanged -= h, notch.Tick);
        this.On(h => focus.StateChanged += h, h => focus.StateChanged -= h, notch.Tick);
        this.On(h => countdown.Finished += h, h => countdown.Finished -= h, () => Announce(notch));
        this.On(h => focus.PhaseEnded += h, h => focus.PhaseEnded -= h, () => Announce(notch));
    }

    /// <summary>Opened to say so, not by a hover - so no pointer leaving will close it. Hovering it keeps it.</summary>
    static void Announce(INotch notch)
    {
        notch.Open("Timer");
        notch.CloseSoon(FinishedHold);
    }

    public override bool NeedsSeconds(INotch notch) => countdown.IsRunning || focus.IsRunning;
}

/// <summary>
/// The countdown or the focus phase, at the right end of the closed notch ahead of anything else; on the plate with a
/// pause button.
/// </summary>
sealed class TimerItem : NotchItem
{
    readonly CountdownService countdown;
    readonly FocusSessionService focus;
    readonly TimerItemLocalized l;
    readonly TimerTabLocalized tab;

    public TimerItem(CountdownService countdown, FocusSessionService focus, TimerItemLocalized l, TimerTabLocalized tab)
    {
        this.tab = tab;
        this.countdown = countdown;
        this.focus = focus;
        this.l = l;
        countdown.StateChanged += (_, _) => this.RaiseChanged();
        focus.StateChanged += (_, _) => this.RaiseChanged();
    }

    public override string Id => "Timer";
    public override string Name => this.l.ItemTimer;
    public override string Symbol => "timer";
    public override Color Color => Ui.Orange;
    public override string Tab => "Timer";
    public override bool AlwaysInPeek => true;
    public override int? RightEndPriority => 3;
    public override int? PlateSettingsOrder => 22;
    public override bool PlateOnByDefault => true;

    public override string Key => $"{this.countdown.IsActive}|{this.countdown.IsPaused}|{this.focus.IsActive}|{this.focus.IsRunning}|{this.focus.Phase}";

    public override PeekPart? Peek(PeekKit kit)
    {
        if (this.focus.IsActive)
            return this.FocusPeek(kit);
        var c = this.countdown;
        if (!c.IsActive)
            return null;
        var part = PeekKit.RightEnd(c.IsPaused ? "pause.fill" : "timer", false, CountdownService.Format(c.Remaining), c.IsPaused ? Ui.Secondary : Ui.Orange, out var label);
        kit.Follow(() => label.Text = CountdownService.Format(c.Remaining));
        return part;
    }

    /// <summary>A countdown's own buttons; a focus session drops down the tab, which has its phases.</summary>
    public override PopoutPart? Popout(PopoutHost host)
        => this.countdown.IsActive && !this.focus.IsActive
            ? new PopoutPart(new TimerPopout(this.countdown, this.tab, host.OpenTab), TimerPopout.PopoutWidth)
            : null;

    /// <summary>The phase by its symbol and colour (grey while paused or waiting), and the time left in it.</summary>
    PeekPart FocusPeek(PeekKit kit)
    {
        var f = this.focus;
        var colour = f.IsRunning ? TimerTab.PhaseColour(f.Phase) : Ui.Secondary;
        var part = PeekKit.RightEnd(f.IsPaused ? "pause.fill" : TimerTab.PhaseSymbol(f.Phase), false, CountdownService.Format(f.Remaining), colour, out var label);
        kit.Follow(() => label.Text = CountdownService.Format(f.Remaining));
        return part;
    }

    public override View? Plate(PlateKit kit)
    {
        if (this.focus.IsActive)
            return this.FocusPlate(kit);
        var c = this.countdown;
        if (!c.IsActive)
            return null;
        var remaining = kit.Main(CountdownService.Format(c.Remaining), c.IsPaused ? Ui.Secondary : Ui.Orange, kit.Widest("8:88:88", kit.M.Title));
        kit.Tick(() => remaining.Text = CountdownService.Format(c.Remaining));
        var body = kit.Row(kit.Symbol(c.IsPaused ? "pause.fill" : "timer", c.IsPaused ? Ui.Secondary : Ui.Orange), kit.Lines(remaining, kit.Sub(this.l.Timer)));
        var button = Ui.SymbolButton(c.IsPaused ? "play.fill" : "pause.fill", c.TogglePause, kit.M.Symbol * 0.7, Ui.Text, this.l.PlayPause);
        return kit.Tile(this, body, null, button);
    }

    View FocusPlate(PlateKit kit)
    {
        var f = this.focus;
        var colour = f.IsRunning ? TimerTab.PhaseColour(f.Phase) : Ui.Secondary;
        var remaining = kit.Main(CountdownService.Format(f.Remaining), colour, kit.Widest("8:88:88", kit.M.Title));
        kit.Tick(() => remaining.Text = CountdownService.Format(f.Remaining));
        var phase = f.Phase switch
        {
            FocusPhase.Work => this.l.PhaseWork,
            FocusPhase.ShortBreak => this.l.PhaseShortBreak,
            _ => this.l.PhaseLongBreak
        };
        var body = kit.Row(kit.Symbol(f.IsPaused ? "pause.fill" : TimerTab.PhaseSymbol(f.Phase), colour), kit.Lines(remaining, kit.Sub(phase)));
        var button = Ui.SymbolButton(f.IsRunning ? "pause.fill" : "play.fill", f.TogglePause, kit.M.Symbol * 0.7, Ui.Text, this.l.PlayPause);
        return kit.Tile(this, body, null, button);
    }
}
