using Notcho.Services;
using Notcho.Views;
namespace Notcho.Chips;

/// <summary>A countdown: its tab, its keys and dial on the deck.</summary>
public sealed class TimerChip : NotchoChip
{
    public override string Id => "timer";

    public override void Configure(ChipBuilder chip)
    {
        // This project's [Singleton]s (CountdownService) and strings, from its own generators.
        chip.Services.AddTimerChipServices();
        chip.Services.AddStronglyTypedLocalizations();

        chip.Tab<TimerTab>(t =>
        {
            t.Symbol = "timer";
            t.Name = sp => sp.GetRequiredService<TimerTabLocalized>().Timer;
            t.Keywords = sp => sp.GetRequiredService<TimerTabLocalized>().TimerKeywords;
            t.GroupOrder = 5;
            t.StripByDefault = 7;
            t.Id = "Timer";
            t.Group = TabGroup.Now;
            t.RebuildOn<CountdownService>((s, h) => s.StateChanged += h, (s, h) => s.StateChanged -= h);
        });
        chip.DeckActions<TimerDeckActions>();
        chip.Notch<TimerNotch>();
        chip.Item<TimerItem>();
    }
}

/// <summary>A finished countdown opens the timer to say so; a running one counts by the second, wherever it shows.</summary>
sealed class TimerNotch(CountdownService countdown) : NotchBehaviour
{
    /// <summary>How long a finished countdown holds the panel open when nobody is hovering it.</summary>
    static readonly TimeSpan FinishedHold = TimeSpan.FromSeconds(6);

    public override void Attach(INotch notch)
    {
        this.On(h => countdown.StateChanged += h, h => countdown.StateChanged -= h, notch.Tick);
        this.On(h => countdown.Finished += h, h => countdown.Finished -= h, () =>
        {
            // Opened to say so, not by a hover - so no pointer leaving will close it. Hovering it keeps it.
            notch.Open("Timer");
            notch.CloseSoon(FinishedHold);
        });
    }

    public override bool NeedsSeconds(INotch notch) => countdown.IsRunning;
}

/// <summary>The countdown, at the right end of the closed notch ahead of anything else; on the plate with a pause button.</summary>
sealed class TimerItem : NotchItem
{
    readonly CountdownService countdown;
    readonly TimerItemLocalized l;

    public TimerItem(CountdownService countdown, TimerItemLocalized l)
    {
        this.countdown = countdown;
        this.l = l;
        countdown.StateChanged += (_, _) => this.RaiseChanged();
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
    public override string Key => $"{this.countdown.IsActive}|{this.countdown.IsPaused}";

    public override PeekPart? Peek(PeekKit kit)
    {
        var c = this.countdown;
        if (!c.IsActive)
            return null;
        var part = PeekKit.RightEnd(c.IsPaused ? "pause.fill" : "timer", false, CountdownService.Format(c.Remaining), c.IsPaused ? Ui.Secondary : Ui.Orange, out var label);
        kit.Follow(() => label.Text = CountdownService.Format(c.Remaining));
        return part;
    }

    public override View? Plate(PlateKit kit)
    {
        var c = this.countdown;
        if (!c.IsActive)
            return null;
        var remaining = kit.Main(CountdownService.Format(c.Remaining), c.IsPaused ? Ui.Secondary : Ui.Orange, kit.Widest("8:88:88", kit.M.Title));
        kit.Tick(() => remaining.Text = CountdownService.Format(c.Remaining));
        var body = kit.Row(kit.Symbol(c.IsPaused ? "pause.fill" : "timer", c.IsPaused ? Ui.Secondary : Ui.Orange), kit.Lines(remaining, kit.Sub(this.l.Timer)));
        var button = Ui.SymbolButton(c.IsPaused ? "play.fill" : "pause.fill", c.TogglePause, kit.M.Symbol * 0.7, Ui.Text, this.l.PlayPause);
        return kit.Tile(this, body, null, button);
    }
}
