namespace Notcho.Chips;

/// <summary>A part of the closed notch: its view, and how wide it is, so the parts can be split evenly across the camera.</summary>
public sealed record PeekPart(View View, double Width);

/// <summary>A part's own popout: its view, and how wide it is. The popout is as tall as the view needs.</summary>
public sealed record PopoutPart(View View, double Width);

/// <summary>What a part's popout can ask of the notch it dropped down from.</summary>
/// <param name="OpenTab">Opens the feature's whole tab in the notch, in the popout's place; nothing for a part without one.</param>
/// <param name="Close">Puts the popout away.</param>
public sealed record PopoutHost(Action OpenTab, Action Close);

/// <summary>
/// Something the closed notch and the plate can show: what's playing, the weather, a reading, a recording under way.
/// Each is a part of the closed notch, a tile on the plate, or both; turned on in Settings, or shown whenever it has
/// something to say. Registered with <see cref="ChipBuilder.Item{T}"/>.
/// </summary>
public abstract class NotchItem
{
    /// <summary>Kept in Settings' lists (PeekItems, PlateItems): never renamed. Today's names ("Music", "Cpu").</summary>
    public abstract string Id { get; }

    /// <summary>Its name in Settings, in the language Notcho shows.</summary>
    public abstract string Name { get; }

    public abstract string Symbol { get; }

    public abstract Color Color { get; }

    /// <summary>The short name a percentage goes by on the closed notch ("CPU 23%"); null for anything else.</summary>
    public virtual string? Tag => null;

    /// <summary>The tab a click on it opens; null for one that acts itself, has only a popout, or opens nothing.</summary>
    public virtual string? Tab => null;

    // ---------------------------------------------------------------------------------------------
    // The closed notch
    // ---------------------------------------------------------------------------------------------

    /// <summary>Where Settings ▸ Notch lists it, to turn on; null when it isn't turned on there.</summary>
    public virtual int? PeekSettingsOrder => null;

    /// <summary>A line under its switch in Settings ▸ Notch, saying what it needs or does; null for none.</summary>
    public virtual string? PeekSettingsNote => null;

    /// <summary>On the closed notch whatever's turned on, whenever it has something to say (dictation, a download).</summary>
    public virtual bool AlwaysInPeek => false;

    /// <summary>Its place along the closed notch, from the left wing's outer edge round to the right's.</summary>
    public virtual int PeekOrder => 0;

    /// <summary>
    /// It goes at the right wing's outer edge, the place the countdown, a meeting and the weather take turns at: the
    /// highest with something to show has it.
    /// </summary>
    public virtual int? RightEndPriority => null;

    /// <summary>Its part of the closed notch, or null with nothing to show now.</summary>
    public virtual PeekPart? Peek(PeekKit kit) => null;

    /// <summary>
    /// Its part was clicked. True when it acted itself (the screen recording's red dot stops it, the download's badge
    /// opens Settings): then the click opens nothing, however the notch opens.
    /// </summary>
    public virtual bool PeekPressed() => false;

    /// <summary>
    /// What drops down from its part when it's clicked, when that's something smaller than its tab: the countdown and its
    /// buttons. Null (as now, for most) drops down the tab itself; a part with neither opens nothing. Built again whenever
    /// <see cref="Key"/> changes while it's open, and ticked every second if it's an <c>ILiveView</c>.
    /// </summary>
    public virtual PopoutPart? Popout(PopoutHost host) => null;

    // ---------------------------------------------------------------------------------------------
    // The top plate, either side of the notch
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Its widget on the top plate at a size, or null when it has none of its own at that size and the next smaller is
    /// drawn. Small starts as its part of the closed notch, and is its symbol when that has nothing to show, so a widget
    /// put there is always there to click.
    /// </summary>
    public virtual PeekPart? Widget(PeekKit kit, Services.WidgetSize size)
        => size == Services.WidgetSize.Small ? this.Peek(kit) ?? PeekKit.GlyphPart(this.Symbol, this.Color) : null;

    /// <summary>Its widget was clicked: true when it acted itself (Keep Awake turns on), and no popout opens.</summary>
    public virtual bool WidgetPressed() => this.PeekPressed();

    /// <summary>Where Settings lists it for the top plate; null when it isn't a widget there. Most are tiles too.</summary>
    public virtual int? TopPlateOrder => this.PlateSettingsOrder;

    /// <summary>
    /// The size Settings offers to add it at once the plate covers what it stands in for (the app's menus, the status
    /// items); null for anything else.
    /// </summary>
    public virtual Services.WidgetSize? StandsInAt => null;

    /// <summary>When large, it's drawn only where <see cref="PinOn"/> says, over what's really there, and at medium where it can't be.</summary>
    public virtual bool IsPinnedWhenLarge => false;

    /// <summary>Exactly where it has to be along a display; null when it can't be there now.</summary>
    public virtual WidgetPin? PinOn(string? displayId) => null;

    /// <summary>Where its widget is on a display, each time that changes, or null once it isn't showing.</summary>
    public virtual void WidgetPlaced(string? displayId, WidgetPlace? place) { }

    // ---------------------------------------------------------------------------------------------
    // The plate
    // ---------------------------------------------------------------------------------------------

    /// <summary>Where Settings ▸ Plate lists it, to turn on and order; null when it isn't a tile.</summary>
    public virtual int? PlateSettingsOrder => null;

    /// <summary>
    /// On a plate set up for the first time even when it isn't on the closed notch (Keep Awake, the timer, the clock).
    /// Every tile that's on the closed notch starts on the plate too: the plate's list starts from the notch's.
    /// </summary>
    public virtual bool PlateOnByDefault => false;

    /// <summary>A line under its row in Settings ▸ Plate; null for none.</summary>
    public virtual string? PlateSettingsNote => null;

    /// <summary>On the plate after its tiles whatever's turned on, whenever it has something to say (the notch's always-on parts).</summary>
    public virtual bool PlateBadge => false;

    /// <summary>Its place among the plate's badges.</summary>
    public virtual int PlateBadgeOrder => 0;

    /// <summary>Its tile, or null with nothing to show now.</summary>
    public virtual View? Plate(PlateKit kit) => null;

    /// <summary>
    /// A tile this one fills in for when that one has nothing to show: the next meeting, in the timer's place while no
    /// countdown runs. Not a tile of its own in Settings.
    /// </summary>
    public virtual string? PlateStandsInFor => null;

    // ---------------------------------------------------------------------------------------------
    // Both
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// What its part and tile are built from: when this changes, they're built again. Not what ticks in place (a
    /// length, a reading), which the kit updates every second.
    /// </summary>
    public virtual string Key => "";

    /// <summary>
    /// Asked every minute, whatever's open, while the item is turned on: fetch what it shows. The service decides
    /// what's stale. <paramref name="notch"/> says what's showing, so an item doesn't fetch twice with its tab open;
    /// null when it's the plate asking.
    /// </summary>
    public virtual void Refresh(INotch? notch) { }

    /// <summary>The platform has it (a screen recording only where the screen can be captured): Settings offers it only then.</summary>
    public virtual bool IsAvailable => true;

    /// <summary>What it shows changed between the minutes: the closed notch is drawn again at once.</summary>
    public event EventHandler? Changed;

    protected void RaiseChanged() => this.Changed?.Invoke(this, EventArgs.Empty);
}

/// <summary>The stretch of a display's top edge, in its points, that a widget has to be drawn over.</summary>
public readonly record struct WidgetPin(double X, double Width)
{
    public double Right => this.X + this.Width;
}

/// <summary>A widget where it's drawn on the top plate, in the display's points.</summary>
/// <param name="PointerChanged">To say the pointer came over it or left, for one whose clicks are caught in front of the plate.</param>
public sealed record WidgetPlace(Rect Frame, Services.WidgetSize Size, Action<bool> PointerChanged);

/// <summary>
/// Where files dragged over the notch can go: the tray, the converter, trusting an app. While files are dragged in,
/// the tab that <see cref="TabOptions"/> marks as the drop tab opens with every target that wants them.
/// </summary>
public interface IFileDropTarget
{
    string Id { get; }

    /// <summary>Its place among the targets.</summary>
    int Order { get; }

    string Symbol { get; }

    Color Tint { get; }

    string Title { get; }

    string Detail { get; }

    /// <summary>A tab that, while it shows, takes every drop itself (the Converter's).</summary>
    string? TakesDropsOn => null;

    /// <summary>It wants these files: offered while they're dragged.</summary>
    bool Offers(IReadOnlyList<string> paths);

    /// <summary>They were dropped on it. <paramref name="notch"/> opens what shows them.</summary>
    void Drop(IReadOnlyList<string> paths, INotch notch);
}

/// <summary>A tab that draws the drop targets while files are dragged over it (the tray's).</summary>
public interface IDropTargetsView
{
    /// <summary>The target under <paramref name="position"/>, in the notch window's points; null for the tab's own.</summary>
    string? TargetAt(Point position);

    void DragMoved(Point position);
}
