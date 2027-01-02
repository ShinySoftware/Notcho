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
    readonly IAppSwitcher? switcher;
    readonly IReadOnlyList<DeckAction> actions;

    /// <summary>Back to the app that was in front before this one.</summary>
    public const string LastAppId = "snap.lastapp";

    public SnapDeckActions(SnapService snap, SnapDeckActionsLocalized l, SnapNamesLocalized names, IEnumerable<IAppSwitcher> switchers)
    {
        this.snap = snap;
        this.l = l;
        this.names = names;
        this.switcher = switchers.FirstOrDefault(s => s.IsSupported);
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
            Id = SnapService.LayoutId, Name = this.l.SnapWindow, Group = this.l.Snap, Look = Look("expand", null, Blue), Parameters = [layout],
            Available = () => this.snap.IsSupported,
            // Its shortcuts are watched only while they're turned on in Settings ▸ Snap, as they always were.
            Pressable = _ => this.snap.KeysOn,
            Run = (k, _) => Done(() => this.snap.Snap(LayoutOf(k))),
            Describe = k => SnapNames.Of(LayoutOf(k), this.names)
        };
        var switcher = this.switcher;
        yield return new DeckAction
        {
            Id = LastAppId, Name = this.l.LastApp, Group = this.l.Snap, Look = Look("arrow-left", null, Blue),
            Available = () => switcher != null,
            Run = (_, _) => Done(() => switcher?.SwitchBack()),
            Describe = _ => this.l.LastApp
        };
    }

    /// <summary>The key's layout, or the left half for one it can't read.</summary>
    static SnapLayout LayoutOf(Deck.DeckKey key)
        => Enum.TryParse<SnapLayout>(key.Parameter(SnapService.LayoutParameter), out var layout) ? layout : SnapLayout.LeftHalf;
}

/// <summary>
/// Every layout's shortcut (<see cref="SnapSettings.SnapKeys"/>, each layout's default where it has no line) as a binding
/// of <c>snap.layout</c>, whether or not they were turned on: the switch stays Snap's (<see cref="SnapSettings.SnapKeysOn"/>),
/// and turning it on finds them there as before. What's left says none, so an older Notcho reading a backup has none either.
/// </summary>
sealed class SnapPressMigration(SnapSettings settings) : IPressMigration
{
    public string ChipId => "snap";

    public IReadOnlyList<string> Settings => [nameof(SnapSettings.SnapKeys)];

    public IEnumerable<MovedBinding> Move(PressKeysHere here)
    {
        var shortcuts = settings.Shortcuts;
        return here.Shortcuts
            ? SnapGeometry.All.Where(l => shortcuts[l] != null).Select(l => SnapService.Moved(l, shortcuts[l]!)).ToList()
            : [];
    }
}
