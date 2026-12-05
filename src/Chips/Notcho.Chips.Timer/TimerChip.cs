namespace Notcho.Chips.Timer;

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
            t.Group = TabGroup.Now;
            t.Ticks = true;
            t.RebuildOn<CountdownService>((s, h) => s.StateChanged += h, (s, h) => s.StateChanged -= h);
        });
        chip.DeckActions<TimerDeckActions>();
    }
}
