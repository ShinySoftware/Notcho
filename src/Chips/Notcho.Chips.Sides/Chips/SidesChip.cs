using Notcho.Deck;
using Notcho.Pages;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;

namespace Notcho.Chips;

/// <summary>
/// Side notches: a lip on the left or right edge of the screen that slides a shelf out beside the work after a rest at the
/// edge, a shortcut or a Deck key. What a side holds comes from the chips (<see cref="ISideShelf"/>: Capture's Landed to
/// start with), picked in Settings ▸ Sides. A Mac, Windows, and Linux under X11; none under Wayland.
/// </summary>
public sealed class SidesChip : NotchoChip
{
    public const string ChipId = "sides";

    public override string Id => ChipId;

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<SidesSettings>();
        chip.Lifecycle<SideNotches>();
        chip.SettingsPage<SidesPage>();
        chip.DeckActions<SidesDeckActions>();
        chip.GuideStep(SideNotches.OpenedStep, GuideGoals.Files, s => s
            .Order(40)
            .Symbol("sidebar.left")
            .Title<SidesChipLocalized>(l => l.GuideTitle)
            .Detail<SidesChipLocalized>(l => l.GuideDetail)
            .AvailableWhen(sp => sp.GetRequiredService<SideNotches>().IsSupported)
            .DoItSettings<SidesChipLocalized>(l => l.GuideDoIt, SideNotches.SidesPageId)
            .New("8.3"));
    }
}

/// <summary>A Deck key for each side, lit while it's out. Ids are saved in deck layouts: never renamed.</summary>
sealed class SidesDeckActions : IDeckActionSource
{
    /// <summary>The side at the pointer's edge: a key bound to it is tapped there (Settings ▸ Sides ▸ At the edge).</summary>
    public const string HereId = "sides.here";

    readonly IReadOnlyList<DeckAction> actions;

    public SidesDeckActions(SideNotches sides, SidesChipLocalized l)
    {
        sides.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        this.actions =
        [
            Key("sides.left", l.LeftSide, "arrow-left", NotchSide.Left),
            Key("sides.right", l.RightSide, "arrow-right", NotchSide.Right),
            new DeckAction
            {
                Id = HereId, Name = l.SideHere, Group = l.Sides, Look = DeckKit.Look("arrows-left-right", "arrows-left-right", DeckKit.Blue),
                Available = () => sides.IsSupported,
                Run = (_, _) => DeckKit.Done(() => sides.ToggleHere("here")),
                Describe = _ => l.SideHere
            }
        ];

        DeckAction Key(string id, string name, string icon, NotchSide side) => new()
        {
            Id = id, Name = name, Group = l.Sides, Look = DeckKit.Look(icon, icon, DeckKit.Blue, stateful: true),
            Available = () => sides.IsSupported,
            Run = (_, _) => DeckKit.Done(() => sides.Toggle(side, "deck")),
            State = _ => new DeckActionState(sides.IsOpen(side)),
            Describe = _ => name
        };
    }

    public int Order => 45;

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;

    public IEnumerable<DeckDialAction> Dials => [];
}
