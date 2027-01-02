using System.Globalization;
using Notcho.Deck;
using Notcho.Pages;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// On air: cards for a stream or a recording, over the screen and in shares: a lower third (a name and a second line low on
/// the main display) and a be-right-back card with a countdown. Every head with desktop widget windows.
/// </summary>
public sealed class OnAirChip : NotchoChip
{
    public const string TabId = "OnAir";

    public override string Id => "onair";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<OnAirSettings>();
        chip.Lifecycle<OnAirService>();
        // The lower third for other features' words (Presentation's questions from the audience), which never reference On air.
        chip.Services.AddSingleton<ILowerThird>(sp => sp.GetRequiredService<OnAirService>());
        chip.SettingsPage<OnAirPage>();
        chip.DeckActions<OnAirDeckActions>();
        chip.PressMigration<OnAirPressMigration>();
        chip.QuickTools<OnAirQuickTools>();
        chip.Tab((sp, host) => new OnAirTab(sp.GetRequiredService<OnAirService>(), sp.GetRequiredService<OnAirSettings>(), host, sp.GetRequiredService<OnAirTabLocalized>()), t =>
        {
            t.Id = TabId;
            t.Symbol = "dot.radiowaves.left.and.right";
            t.Name = sp => sp.GetRequiredService<OnAirChipLocalized>().OnAir;
            t.Keywords = sp => sp.GetRequiredService<OnAirChipLocalized>().OnAirKeywords;
            t.About = sp => sp.GetRequiredService<OnAirChipLocalized>().OnAirAbout;
            t.Group = TabGroup.Now;
            t.GroupOrder = 9;
            t.CanBeWidget = false;
            t.IsAvailable = sp => sp.GetRequiredService<OnAirService>().IsSupported;
            t.RebuildOn<OnAirService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
    }
}

/// <summary>On air's Deck keys, lit while their card is up. Ids are saved in deck layouts: never renamed.</summary>
sealed class OnAirDeckActions : IDeckActionSource
{
    readonly IReadOnlyList<DeckAction> actions;

    public OnAirDeckActions(OnAirService onAir, OnAirChipLocalized l)
    {
        onAir.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        var minutes = new DeckParameter("minutes", l.CountdownMinutes, DeckParameterKind.Number, "", "min", 0, 120);
        this.actions =
        [
            new DeckAction
            {
                Id = OnAirService.LowerThirdId, Name = l.LowerThird, Group = l.OnAir, Look = DeckKit.Look("subtitles", "subtitles", "#FF375F", stateful: true),
                Available = () => onAir.IsSupported,
                Run = (_, _) => DeckKit.Done(onAir.ToggleLowerThird),
                State = _ => new DeckActionState(onAir.LowerThirdShown),
                Describe = _ => l.LowerThird
            },
            new DeckAction
            {
                Id = OnAirService.BrbId, Name = l.BeRightBack, Group = l.OnAir, Look = DeckKit.Look("coffee", "coffee", "#FF9F0A", stateful: true),
                Parameters = [minutes],
                Available = () => onAir.IsSupported,
                Run = (k, _) => DeckKit.Done(() => onAir.ToggleBrb(MinutesOf(k))),
                State = _ => onAir.BackAt is { } back
                    ? new DeckActionState(true, OnAirRules.Clock(OnAirRules.Left(back, DateTimeOffset.UtcNow)))
                    : new DeckActionState(onAir.BrbShown),
                Describe = _ => l.BeRightBack
            }
        ];
    }

    /// <summary>The key's countdown in minutes; Settings' when it's left empty.</summary>
    static int? MinutesOf(DeckKey key)
        => key.Parameters.TryGetValue("minutes", out var text) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var m)
            ? (int)Math.Clamp(m, 0, 120)
            : null;

    public int Order => 88;

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;

    public IEnumerable<DeckDialAction> Dials => [];
}

/// <summary>On air's buttons for the bar under every tab and the closed notch, lit while their card is up.</summary>
sealed class OnAirQuickTools : IQuickToolSource
{
    readonly OnAirService onAir;
    readonly OnAirChipLocalized l;

    public OnAirQuickTools(OnAirService onAir, OnAirChipLocalized l)
    {
        this.onAir = onAir;
        this.l = l;
        onAir.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public string Id => "onair";

    public string Name => this.l.OnAir;

    public int Order => 35;

    public event EventHandler? Changed;

    public IReadOnlyList<QuickTool> Tools => this.onAir.IsSupported
        ?
        [
            new QuickTool("onair.lowerthird", this.l.LowerThird, "rectangle.bottomthird.inset.filled", Ui.Pink, _ => this.onAir.ToggleLowerThird()) { IsOn = this.onAir.LowerThirdShown },
            new QuickTool("onair.brb", this.l.BeRightBack, "cup.and.saucer.fill", Ui.Orange, _ => this.onAir.ToggleBrb(null)) { IsOn = this.onAir.BrbShown }
        ]
        : [];
}

/// <summary>The cards' shortcuts (<see cref="OnAirSettings.OnAirLowerThirdKey"/>, <see cref="OnAirSettings.OnAirBrbKey"/>, none to start with) as bindings of their actions.</summary>
sealed class OnAirPressMigration(OnAirSettings settings) : IPressMigration
{
    public string ChipId => "onair";

    public IReadOnlyList<string> Settings => [nameof(OnAirSettings.OnAirLowerThirdKey), nameof(OnAirSettings.OnAirBrbKey)];

    public IEnumerable<MovedBinding> Move(PressKeysHere here)
    {
        var lower = KeyShortcuts.Normalise(settings.OnAirLowerThirdKey);
        var brb = KeyShortcuts.Normalise(settings.OnAirBrbKey);
        settings.OnAirLowerThirdKey = "";
        settings.OnAirBrbKey = "";
        if (!here.Shortcuts)
            return [];
        return new[] { (lower, OnAirService.LowerThirdId), (brb, OnAirService.BrbId) }
            .Where(k => k.Item1 != null)
            .Select(k => MovedBinding.ForKey(k.Item1!, k.Item2))
            .ToList();
    }
}
