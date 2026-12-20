using Notcho.Pages;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>Keep Awake: its tab and page, its keys and dial, the cup on the closed notch and its tile on the plate.</summary>
public sealed class AwakeChip : NotchoChip
{
    public override string Id => "awake";

    public override void Configure(ChipBuilder chip)
    {
        // Presentation mode's switch is on its tab.
        chip.Requires("presentation");
        chip.Services.AddAwakeChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<AwakeSettings>();
        chip.Tab<KeepAwakeTab>(t =>
        {
            t.Id = "Awake";
            t.Symbol = "cup.and.saucer.fill";
            t.Name = sp => sp.GetRequiredService<AwakeChipLocalized>().Awake;
            t.Keywords = sp => sp.GetRequiredService<AwakeChipLocalized>().AwakeKeywords;
            t.Group = TabGroup.Now;
            t.GroupOrder = 6;
            t.RebuildOn<KeepAwakeService>((s, h) => s.StateChanged += h, (s, h) => s.StateChanged -= h);
            // Presentation mode's chip on the tab.
            t.RebuildOn<IPresentationMode>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            t.RebuildOnSettings<AwakeSettings>(nameof(AwakeSettings.AwakeKeepDisplayOn));
        });
        chip.SettingsPage<AwakePage>();
        chip.Notch<AwakeNotch>();
        chip.Item<AwakeCup>();
        chip.Item<AwakeTile>();
        chip.DeckActions<AwakeDeckActions>();
        chip.PresentationStep<AwakePresentationStep>();
        chip.Services.AddSingleton<AwakeAtLaunch>();
        chip.Lifecycle<AwakeAtLaunch>();
        chip.UpdateBlocker<AwakeUpdateBlocker>();
    }
}

/// <summary>A timed session counts down on its tab.</summary>
sealed class AwakeNotch(KeepAwakeService awake) : NotchBehaviour
{
    public override void Attach(INotch notch) { }

    public override bool NeedsSeconds(INotch notch) => notch.IsShowing("Awake") && awake.IsActive && !awake.IsIndefinite;
}

/// <summary>Keeping awake from launch, when Settings asks.</summary>
sealed class AwakeAtLaunch(KeepAwakeService awake) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct)
    {
        awake.StartIfAskedAtLaunch();
        return Task.CompletedTask;
    }
}

/// <summary>A cup on the closed notch while keeping awake, unless Settings has turned it off.</summary>
sealed class AwakeCup : NotchItem
{
    readonly KeepAwakeService awake;
    readonly AwakeSettings settings;
    readonly AwakeChipLocalized l;

    public AwakeCup(KeepAwakeService awake, AwakeSettings settings, AwakeChipLocalized l)
    {
        this.awake = awake;
        this.settings = settings;
        this.l = l;
        awake.StateChanged += (_, _) => this.RaiseChanged();
        settings.Changed += (_, key) =>
        {
            if (key == nameof(AwakeSettings.AwakeShowInPeek))
                this.RaiseChanged();
        };
    }

    public override string Id => "AwakeCup";
    public override string Name => this.l.Awake;
    public override string Symbol => "cup.and.saucer.fill";
    public override Color Color => Ui.Yellow;
    public override string Tab => "Awake";
    public override bool AlwaysInPeek => true;
    public override int PeekOrder => 200;

    bool Shows => this.awake.IsActive && this.settings.AwakeShowInPeek;

    public override string Key => this.Shows.ToString();

    public override PeekPart? Peek(PeekKit kit)
    {
        if (!this.Shows)
            return null;
        return PeekKit.GlyphPart("cup.and.heat.waves.fill", Ui.Yellow);
    }
}

/// <summary>Keep Awake's tile on the plate: on or off, a timed session's time left; a click toggles it.</summary>
sealed class AwakeTile : NotchItem
{
    readonly KeepAwakeService awake;
    readonly AwakeChipLocalized l;

    public AwakeTile(KeepAwakeService awake, AwakeChipLocalized l)
    {
        this.awake = awake;
        this.l = l;
        awake.StateChanged += (_, _) => this.RaiseChanged();
    }

    public override string Id => "KeepAwake";
    public override string Name => this.l.ItemKeepAwake;
    public override string Symbol => "cup.and.saucer.fill";
    public override Color Color => Ui.Yellow;
    public override int? PlateSettingsOrder => 21;
    public override bool PlateOnByDefault => true;
    public override string Key => $"{this.awake.IsActive}|{this.awake.IsIndefinite}";

    /// <summary>The cup, lit while it's on; with how long is left when medium. A click turns it on or off.</summary>
    public override PeekPart? Widget(PeekKit kit, WidgetSize size)
    {
        var cup = PeekKit.GlyphPart(this.awake.IsActive ? "cup.and.heat.waves.fill" : this.Symbol, this.awake.IsActive ? Ui.Yellow : Ui.Secondary);
        if (size != WidgetSize.Medium)
            return size == WidgetSize.Small ? cup : null;
        string State() => !this.awake.IsActive ? this.l.Off : this.awake.IsIndefinite ? this.l.On : Durations.Format(this.awake.Remaining);
        var part = PeekKit.More(cup, State(), out var label, widest: this.awake.IsActive && !this.awake.IsIndefinite ? "8:88:88" : null);
        if (this.awake.IsActive && !this.awake.IsIndefinite)
            kit.Tick(label, State);
        return part;
    }

    public override bool WidgetPressed()
    {
        this.awake.Toggle();
        return true;
    }

    public override View? Plate(PlateKit kit)
    {
        var awake = this.awake;
        string State() => !awake.IsActive ? this.l.Off : awake.IsIndefinite ? this.l.On : Durations.Format(awake.Remaining);
        var state = kit.Main(State(), awake.IsActive ? Ui.Text : Ui.Secondary, kit.Widest("8:88:88", kit.M.Title));
        if (awake.IsActive && !awake.IsIndefinite)
            kit.Tick(() => state.Text = State());
        var body = kit.Row(kit.Symbol(this.Symbol, awake.IsActive ? Ui.Yellow : Ui.Tertiary), kit.Lines(state, kit.Sub(this.Name)));
        return kit.Tile(this, body, awake.Toggle);
    }
}

/// <summary>Keep Awake's keys and dial. Ids are saved in deck layouts: never renamed.</summary>
sealed class AwakeDeckActions : IDeckActionSource
{
    public int Order => 30;

    readonly KeepAwakeService awake;
    readonly AwakeChipLocalized l;
    readonly IReadOnlyList<DeckAction> actions;
    readonly IReadOnlyList<DeckDialAction> dials;

    /// <summary>What the dial sets while nothing is running; a press starts it.</summary>
    double nextMinutes = 60;

    public AwakeDeckActions(KeepAwakeService awake, AwakeChipLocalized l)
    {
        this.awake = awake;
        this.l = l;
        this.actions = this.BuildActions().ToList();
        this.dials = this.BuildDials().ToList();
        awake.StateChanged += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;

    public IEnumerable<DeckDialAction> Dials => this.dials;

    string? Label() => this.awake.IsActive && !this.awake.IsIndefinite ? Durations.Format(this.awake.Remaining) : null;

    IEnumerable<DeckAction> BuildActions()
    {
        yield return new DeckAction
        {
            Id = "awake.toggle", Name = this.l.AwakeToggle, Group = this.l.GroupAwake, Look = Look("coffee", "coffee", Yellow, stateful: true),
            Run = (_, _) => Done(this.awake.Toggle),
            State = _ => new DeckActionState(this.awake.IsActive, this.Label()),
            Describe = _ => this.l.Awake
        };
        DeckParameter awakeFor = new("minutes", this.l.Minutes, DeckParameterKind.Number, "60", "min", 1, 24 * 60);
        yield return new DeckAction
        {
            Id = "awake.start", Name = this.l.AwakeFor, Group = this.l.GroupAwake, Look = Look("coffee", "coffee", Yellow, stateful: true), Parameters = [awakeFor],
            Run = (k, _) => Done(() => this.awake.Start(TimeSpan.FromMinutes(this.MinutesOf(k)))),
            State = _ => new DeckActionState(this.awake.IsActive, this.Label()),
            Describe = k => Minutes(this.MinutesOf(k))
        };
    }

    double MinutesOf(Deck.DeckKey key) => this.actions.First(a => a.Id == "awake.start").Number(key, "minutes");

    IEnumerable<DeckDialAction> BuildDials()
    {
        var a = this.awake;
        yield return new DeckDialAction
        {
            Id = "dial.awake", Name = this.l.AwakeForDial, Look = Look("coffee", "coffee", Yellow, stateful: true),
            Minimum = () => 15, Maximum = () => 8 * 60, DefaultStep = 15,
            Value = () => a.IsActive && !a.IsIndefinite ? Math.Clamp(Math.Ceiling(a.Remaining.TotalMinutes), 15, 8 * 60) : this.nextMinutes,
            Format = v => a.IsIndefinite ? this.l.UntilStopped : a.IsActive ? Durations.Format(a.Remaining) : Minutes(v),
            Set = v => Done(() =>
            {
                this.nextMinutes = v;
                if (a.IsActive)
                    a.Start(TimeSpan.FromMinutes(v));
            }),
            IsActive = () => a.IsActive,
            Press = () => Done(() =>
            {
                if (a.IsActive)
                    a.Stop();
                else
                    a.Start(TimeSpan.FromMinutes(this.nextMinutes));
            })
        };
    }
}
