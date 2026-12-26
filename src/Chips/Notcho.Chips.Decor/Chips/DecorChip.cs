using Notcho.Pages;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// Decorations: lights, cheese, icicles or bunting along the screen's edges for the time of year, something in the
/// corners, snow or the like falling on the desktop, and the closed notch dressed to match; and celebrations (confetti,
/// nachos, fireworks) played over everything on purpose. A tab to put them up, pick one and celebrate at a glance, its
/// page in Settings for the rest, and its deck keys.
/// </summary>
public sealed class DecorChip : NotchoChip
{
    /// <summary>Saved in people's settings: never renamed. Its Settings page has the same id.</summary>
    public const string TabId = DecorPage.PageId;

    public override string Id => "decor";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddStronglyTypedLocalizations();
        chip.Services.AddSingleton<DecorService>();
        chip.Services.AddSingleton<INotchDressing>(sp => sp.GetRequiredService<DecorService>());
        // Draw's celebration tools play them through this, knowing nothing of the decorations.
        chip.Services.AddSingleton<ICelebrationPlayer>(sp => sp.GetRequiredService<DecorService>());
        chip.Settings<DecorSettings>();
        chip.GuideStep(DecorGuide.Celebrated, GuideGoals.Present, s => s
            .Order(40)
            .Symbol("sparkles")
            .Title<DecorChipLocalized>(l => l.GuideCelebrate)
            .Detail<DecorChipLocalized>(l => l.GuideCelebrateDetail)
            .AvailableWhen(sp => sp.GetRequiredService<DecorService>().CanCelebrate)
            .DoIt<DecorChipLocalized>(l => l.GuideThrowConfetti, context =>
            {
                context.Services.GetRequiredService<DecorService>().Play(DecorCelebrationKind.Confetti);
                return Task.CompletedTask;
            })
            .New("7.1"));
        chip.Tab<DecorTab>(t =>
        {
            t.Id = TabId;
            t.Symbol = "sparkles";
            t.Name = sp => sp.GetRequiredService<DecorChipLocalized>().Decorations;
            t.Keywords = sp => sp.GetRequiredService<DecorChipLocalized>().DecorationsKeywords;
            t.About = sp => sp.GetRequiredService<DecorChipLocalized>().DecorationsAbout;
            t.Group = TabGroup.Info;
            t.GroupOrder = 95;
            // They're on the desktop already; a card of them there would be a decoration of decorations.
            t.CanBeWidget = false;
            t.RebuildOn<DecorService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            t.RebuildOnSettings<DecorSettings>(nameof(DecorSettings.DecorSchedule), nameof(DecorSettings.DecorTheme), nameof(DecorSettings.DecorMotion),
                nameof(DecorSettings.DecorBulbs), nameof(DecorSettings.DecorStyle), nameof(DecorSettings.DecorEdges));
        });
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
        yield return this.Celebration("decor.confetti", DecorCelebrationKind.Confetti, this.l.DecorConfetti, this.l.DecorConfettiShort, "rocket", Yellow);
        yield return this.Celebration("decor.nachos", DecorCelebrationKind.Nachos, this.l.DecorNachos, this.l.DecorNachosShort, "triangle", Orange);
        yield return this.Celebration("decor.fireworks", DecorCelebrationKind.Fireworks, this.l.DecorFireworks, this.l.DecorFireworksShort, "sun", Red);
    }

    /// <summary>A key that plays a celebration, there while it's switched on and this computer can play it.</summary>
    DeckAction Celebration(string id, DecorCelebrationKind kind, string name, string shortName, string icon, string accent) => new()
    {
        Id = id, Name = name, Group = this.l.Decorations, Look = Look(icon, accent: accent),
        Available = () => this.decor.CanPlay(kind),
        Run = (_, _) => Done(() => this.decor.Play(kind)),
        Describe = _ => shortName
    };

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
