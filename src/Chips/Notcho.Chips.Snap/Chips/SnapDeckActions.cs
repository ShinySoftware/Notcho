using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// One deck key for Snap, with the layout picked in the editor (every layout, Restore and the displays either side among
/// them): a press snaps the window in front, as its shortcut would. One action rather than nineteen, so the editor's list
/// stays short. The id, and the layouts' names it stores, are saved in deck layouts: never renamed.
/// </summary>
sealed class SnapDeckActions : IDeckActionSource
{
    readonly SnapService snap;
    readonly SnapDeckActionsLocalized l;
    readonly SnapNamesLocalized names;
    readonly IReadOnlyList<DeckAction> actions;

    public SnapDeckActions(SnapService snap, SnapDeckActionsLocalized l, SnapNamesLocalized names)
    {
        this.snap = snap;
        this.l = l;
        this.names = names;
        this.actions = this.Build().ToList();
    }

    /// <summary>With the other keys that do something on the computer.</summary>
    public int Order => 88;

    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public IEnumerable<DeckAction> Actions => this.actions;

    IEnumerable<DeckAction> Build()
    {
        DeckParameter layout = new("layout", this.l.Layout, DeckParameterKind.Choice, nameof(SnapLayout.LeftHalf))
        {
            Choices = () => [.. SnapGeometry.All.Select(s => new DeckChoice(s.ToString(), SnapNames.Of(s, this.names)))]
        };
        yield return new DeckAction
        {
            Id = "snap.layout", Name = this.l.SnapWindow, Group = this.l.Snap, Look = Look("window", null, Blue), Parameters = [layout],
            Available = () => this.snap.IsSupported,
            Run = (k, _) => Done(() => this.snap.Snap(LayoutOf(k))),
            Describe = k => SnapNames.Of(LayoutOf(k), this.names)
        };
    }

    /// <summary>The key's layout, or the left half for one it can't read.</summary>
    static SnapLayout LayoutOf(Deck.DeckKey key)
        => Enum.TryParse<SnapLayout>(key.Parameter("layout"), out var layout) ? layout : SnapLayout.LeftHalf;
}
