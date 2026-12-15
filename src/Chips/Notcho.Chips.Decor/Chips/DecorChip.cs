using Notcho.Pages;
using Notcho.Services;
using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// Decorations: lights, cheese, icicles or bunting along the screen's edges for the time of year, something in the
/// corners, snow or the like falling on the desktop, and the closed notch dressed to match. No tab: its page in Settings,
/// and its deck keys.
/// </summary>
public sealed class DecorChip : NotchoChip
{
    public override string Id => "decor";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddStronglyTypedLocalizations();
        chip.Services.AddSingleton<DecorService>();
        chip.Services.AddSingleton<INotchDressing>(sp => sp.GetRequiredService<DecorService>());
        chip.Settings<DecorSettings>();
        chip.SettingsPage<DecorPage>();
        chip.Lifecycle<DecorService>(StartPhase.Late);
        chip.DeckActions<DecorDeckActions>();
    }
}

/// <summary>Decorations' keys. Ids are saved in deck layouts: never renamed.</summary>
sealed class DecorDeckActions : IDeckActionSource
{
    readonly DecorService decor;
    readonly DecorSettings settings;
    readonly DecorChipLocalized l;
    readonly IReadOnlyList<DeckAction> actions;

    public DecorDeckActions(DecorService decor, DecorSettings settings, DecorChipLocalized l)
    {
        this.decor = decor;
        this.settings = settings;
        this.l = l;
        this.actions = this.Build().ToList();
        decor.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public int Order => 88;

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;

    public IEnumerable<DeckDialAction> Dials => [];

    IEnumerable<DeckAction> Build()
    {
        yield return new DeckAction
        {
            Id = "decor.toggle", Name = this.l.DecorToggle, Group = this.l.Decorations, Look = Look("star", "star", Green, stateful: true),
            Run = (_, _) => Done(this.Toggle),
            State = _ => new DeckActionState(this.decor.IsShowing, null),
            Describe = _ => this.l.Decorations
        };
        yield return new DeckAction
        {
            Id = "decor.next", Name = this.l.DecorNext, Group = this.l.Decorations, Look = Look("refresh"),
            Run = (_, _) => Done(this.Next),
            Describe = _ => this.l.DecorNextShort
        };
        yield return new DeckAction
        {
            Id = "decor.confetti", Name = this.l.DecorConfetti, Group = this.l.Decorations, Look = Look("rocket", accent: Yellow),
            Available = () => this.decor.CanFall,
            Run = (_, _) => Done(this.decor.Celebrate),
            Describe = _ => this.l.DecorConfettiShort
        };
    }

    /// <summary>Off, or on again: through the year when something's in season today, else the theme picked for all year.</summary>
    void Toggle()
    {
        if (this.settings.DecorSchedule != DecorSchedule.Off)
        {
            this.settings.DecorSchedule = DecorSchedule.Off;
            return;
        }
        this.settings.DecorSchedule = DecorSchedule.Seasons;
        if (this.decor.Theme == null)
            this.settings.DecorSchedule = DecorSchedule.Always;
    }

    /// <summary>The next theme, kept up all year.</summary>
    void Next()
    {
        var themes = Enum.GetValues<DecorTheme>();
        var from = this.decor.Theme ?? this.settings.DecorTheme;
        this.settings.DecorTheme = themes[(Array.IndexOf(themes, from) + 1) % themes.Length];
        this.settings.DecorSchedule = DecorSchedule.Always;
    }
}
