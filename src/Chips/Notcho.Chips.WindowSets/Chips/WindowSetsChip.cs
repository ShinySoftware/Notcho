using Notcho.Deck;
using Notcho.Pages;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Window sets: what's open saved by a name and put back, its apps opened where they've quit. Opened from a side (its shelf),
/// the Deck or Settings ▸ Window sets. Through Snap's head service, so a Mac and Windows; none under Wayland, which lets no app
/// move another's windows.
/// </summary>
public sealed class WindowSetsChip : NotchoChip
{
    public override string Id => "windowsets";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddWindowSetsChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<WindowSetsSettings>();
        chip.SettingsPage<WindowSetsPage>();
        chip.SideShelf<WindowSetsShelf>();
        chip.DeckActions<WindowSetsDeckActions>();
    }
}

/// <summary>Window sets' keys: open one by name, save what's open. Ids are saved in deck layouts: never renamed.</summary>
sealed class WindowSetsDeckActions : IDeckActionSource
{
    readonly IReadOnlyList<DeckAction> actions;

    public WindowSetsDeckActions(WindowSetsService sets, WindowSetsChipLocalized l)
    {
        sets.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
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
            }
        ];
    }

    public int Order => 46;

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;

    public IEnumerable<DeckDialAction> Dials => [];
}
