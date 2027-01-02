using Notcho.Deck;
using Notcho.Pages;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Window sets: what's open saved by a name and put back, its apps opened where they've quit, opened from a side (its shelf),
/// the Deck or Settings ▸ Window sets; and joined windows, which move, resize and minimise together. Through the head's
/// <see cref="Platform.IAppWindows"/>: a Mac, Windows and Linux under X11; none under Wayland, which lets no app move another's
/// windows.
/// </summary>
public sealed class WindowSetsChip : NotchoChip
{
    public override string Id => "windowsets";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddWindowSetsChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<WindowSetsSettings>();
        chip.Lifecycle<JoinedWindows>();
        chip.AiTools<WindowSetsAiTools>();
        chip.SettingsPage<WindowSetsPage>();
        chip.SideShelf<WindowSetsShelf>();
        chip.DeckActions<WindowSetsDeckActions>();
    }
}

/// <summary>Window sets' keys: open one by name, save what's open. Ids are saved in deck layouts: never renamed.</summary>
sealed class WindowSetsDeckActions : IDeckActionSource
{
    readonly IReadOnlyList<DeckAction> actions;

    public WindowSetsDeckActions(WindowSetsService sets, JoinedWindows joined, WindowSetsChipLocalized l)
    {
        sets.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        DeckParameter layout = new("layout", l.Layout, DeckParameterKind.Choice)
        {
            Choices = () => [new DeckChoice("", l.NextLayout), .. Enum.GetValues<Platform.JoinLayout>().Select(j => new DeckChoice(j.ToString(), WindowSetsPage.LayoutName(j, l.LayoutColumns, l.LayoutGrid, l.LayoutMainStack, l.LayoutBento)))]
        };
        DeckParameter set = new("set", l.Set, DeckParameterKind.Choice)
        {
            Choices = () => sets.Sets.Select(s => new DeckChoice(s.Name, s.Name)).ToList()
        };
        this.actions =
        [
            new DeckAction
            {
                Id = "windowsets.open", Name = l.OpenSet, Group = l.WindowSets, Look = DeckKit.Look("window", null, DeckKit.Green),
                Parameters = [set], Available = () => sets.IsSupported,
                Run = (k, ct) => k.Parameter("set") is { Length: > 0 } name ? sets.OpenAsync(name, "deck", ct) : Task.CompletedTask,
                Describe = k => k.Parameter("set") is { Length: > 0 } name ? name : l.OpenSet
            },
            new DeckAction
            {
                Id = "windowsets.save", Name = l.SaveOpen, Group = l.WindowSets, Look = DeckKit.Look("save", null, DeckKit.Green),
                Available = () => sets.IsSupported,
                Run = (_, _) => DeckKit.Done(() => sets.Save(WindowSetRules.NextName(sets.Sets, n => l.SetFormat(n)))),
                Describe = _ => l.SaveOpen
            },
            new DeckAction
            {
                Id = "windowsets.arrange", Name = l.ArrangeJoined, Group = l.WindowSets, Look = DeckKit.Look("expand", null, DeckKit.Green),
                Parameters = [layout], Available = () => joined.IsSupported,
                Run = (k, _) => DeckKit.Done(() => joined.Rearrange(layout: k.Parameter("layout") is { Length: > 0 } name ? JoinedWindows.ReadLayout(name) : null)),
                Describe = _ => l.ArrangeJoined
            },
            new DeckAction
            {
                Id = "windowsets.unjoin", Name = l.Unjoin, Group = l.WindowSets, Look = DeckKit.Look("collapse", null, DeckKit.Green),
                Available = () => joined.IsSupported,
                Run = (_, _) => DeckKit.Done(() => joined.LetGo()),
                Describe = _ => l.Unjoin
            }
        ];
    }

    public int Order => 46;

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;

    public IEnumerable<DeckDialAction> Dials => [];
}
