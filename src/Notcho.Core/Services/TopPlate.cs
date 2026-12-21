using Notcho.Chips;
using Notcho.Platform;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// The wide part of the plate at the top of one display: a window right behind the notch's, as wide as Settings says, with
/// the widgets either side of the notch. Laid out from where the notch is (<see cref="TopPlateLayout"/>), so the notch never
/// moves for it. Put away while presenting or full screen, and moved aside, to reach what's under it, by resting on it with
/// the Option key down. Its ends can be dragged, both together, as Settings' width does. One for each <see cref="NotchController"/>, which opens what's clicked.
/// Solid and the whole width, it holds the closed notch itself (<see cref="HoldsNotch"/>), which the controller then gives
/// it (<see cref="ShowNotch"/>) rather than its own window.
/// </summary>
sealed class TopPlate(
    ITopPlateWindows windows,
    AppSettings settings,
    IDispatcher dispatcher,
    IPresentationMode? presentation,
    string? displayId,
    IReadOnlyList<INotchDressing> dressings,
    Action<NotchItem> pressed,
    Action<NotchItem> rested,
    Action<bool> pointerChanged,
    Action<bool> notchPointer,
    Action notchTapped,
    Action holdsNotchChanged) : IDisposable
{
    /// <summary>How often the pointer and the Option key are looked at, only while the pointer's on the plate or it's aside.</summary>
    static readonly TimeSpan AsideEvery = TimeSpan.FromMilliseconds(60);
    /// <summary>And while an end is dragged, which follows the pointer.</summary>
    static readonly TimeSpan DragEvery = TimeSpan.FromMilliseconds(25);

    Window? window;
    ContentPage? page;
    TopPlateView? view;
    TopPlateContent? content;
    string? shownKey;
    Window? notchWindow;
    IDispatcherTimer? watch;
    bool visible;
    bool aside;
    /// <summary>Moved aside by the shortcut, until it's pressed again, wherever the pointer goes.</summary>
    bool keyedAside;
    bool disposed;
    /// <summary>What it was last laid out from, to lay it out again as an end is dragged.</summary>
    (IReadOnlyList<NotchItem> Items, Rect Notch, Size Display)? from;
    /// <summary>The end the pointer rested on with the button up, which pressing then takes hold of.</summary>
    bool? grip;
    Drag? drag;

    /// <summary>An end being dragged: which, how far the pointer took hold from the plate's own end, and the width so far.</summary>
    sealed record Drag(bool Right, double Offset, double Share);

    /// <summary>Its window, to tell files dragged over it from those over others.</summary>
    public Window? Window => this.window;

    /// <summary>The items picked for it that there was no room for, which All Notchos lists first.</summary>
    public IReadOnlyList<NotchItem> LeftOut => !this.IsUp || this.content is not { } c ? [] : c.Items.Values.Where(i => c.Widgets.All(w => w.Id != i.Id)).ToList();

    /// <summary>It's wider than the notch and on screen (aside or not).</summary>
    public bool IsUp => this.window != null && this.visible;

    /// <summary>It's one shape with the notch, which popouts then hang from.</summary>
    public bool IsSolid => this.IsUp && this.content?.Style == TopPlateStyle.Solid;

    /// <summary>Where it is, in the display's points.</summary>
    public Rect Frame => this.content?.Plate ?? Rect.Zero;

    public bool IsPointerOver { get; private set; }

    /// <summary>The closed notch it was given to draw, while it holds it.</summary>
    HeldNotch? held;
    /// <summary>What <see cref="HoldsNotch"/> was last said to be.</summary>
    bool saidHolds;

    /// <summary>
    /// It draws the closed notch in its middle now (see <see cref="TopPlateLayout.HoldsNotch"/>): built, on screen and not
    /// aside. Aside, full screen or narrower, the notch is back in its own window.
    /// </summary>
    public bool HoldsNotch => this.view != null && this.visible && this.content is { HoldsNotch: true };

    /// <summary>
    /// The pointer is on the notch it holds. Worked out from where the pointer is rather than kept from hovering: the plate
    /// is built again with the notch in it, and a hover that was on the old one never hears the pointer leave.
    /// </summary>
    public bool IsPointerOverNotch => this.HoldsNotch && this.held is { Black: var black } && black.Inflate(2, 2).Contains(windows.PointerOn(displayId));

    /// <summary>
    /// Draws the closed notch in the plate's middle while it holds it: the view (null for just the camera), where its black
    /// is in the display's points, and how far the view reaches past that black. Builds the plate again for it, as for
    /// anything else that changes what's on it.
    /// </summary>
    public void ShowNotch(View? closed, Rect black, Thickness overhang)
    {
        var next = closed == null && black.Width <= 0 ? null : new HeldNotch(closed, black, overhang);
        if (next == this.held)
            return;
        this.held = next;
        if (this.view != null && this.visible && this.content is { HoldsNotch: true })
            this.Show();
    }

    /// <summary>Tells the controller once whether the plate holds the notch has changed, so the notch goes where it's drawn.</summary>
    void Announce()
    {
        var holds = this.HoldsNotch;
        if (holds == this.saidHolds)
            return;
        this.saidHolds = holds;
        dispatcher.Dispatch(holdsNotchChanged);
    }

    /// <summary>
    /// It wants a look every second while there is one, hidden or not: nothing says when an app fills the screen or stops
    /// (the plate on an edge looks as often).
    /// </summary>
    public bool NeedsSeconds => this.window != null;

    /// <summary>Wanted at all: wider than the notch in Settings, and not presenting.</summary>
    public bool IsWanted => settings.TopPlateWidth(displayId) > 0 && presentation?.IsOn != true;

    /// <summary>The widgets picked that this computer has, with each one's setting.</summary>
    public static IReadOnlyList<(TopPlateWidgetSetting Setting, NotchItem Item)> Picked(IReadOnlyList<TopPlateWidgetSetting> picked, IReadOnlyList<NotchItem> items) => picked
        .Select(w => (Setting: w, Item: items.FirstOrDefault(i => i.Id == w.Id && i.TopPlateOrder != null && i.IsAvailable)))
        .Where(w => w.Item != null)
        .Select(w => (w.Setting, w.Item!))
        .ToList();

    /// <summary>How far along the display the middle of an item's widget is; null for one that isn't showing.</summary>
    public double? CentreOf(NotchItem item) => this.IsUp ? this.content?.Widgets.FirstOrDefault(w => w.Id == item.Id)?.Frame.Center.X : null;

    /// <summary>Brings it up to date with Settings, its widgets and the notch, building it again only when something changed.</summary>
    /// <param name="notch">The notch's black, in the display's points.</param>
    public void Update(IReadOnlyList<NotchItem> items, Rect notch, Size display, Window? above)
    {
        if (this.disposed)
            return;
        this.notchWindow = above;
        this.from = (items, notch, display);
        var share = this.drag?.Share ?? settings.TopPlateWidth(displayId);
        if (!this.IsWanted || notch.Width <= 0 && notch.Height <= 0 || display.Width <= 0)
        {
            this.Close();
            return;
        }

        var style = settings.TopPlateStyle(displayId);
        var picked = Picked(settings.TopPlateWidgets, items);
        var key = String.Join('|', style, String.Join(',', dressings.Select(d => d.Key)), share, notch, display, Ui.ClosedFill.Serialize(), Ui.OpenFill.Serialize(),
            String.Join(',', picked.Select(p => p.Setting)), String.Join('|', picked.Select(p => p.Item.Key)));
        if (key != this.shownKey)
        {
            this.shownKey = key;
            this.Build(style, share, picked, notch, display);
        }
        this.UpdateVisibility();
        this.FollowMenuBar();
        this.Announce();
    }

    /// <summary>What was last asked of the head for the menu bar: watching for a push, and the band windows are kept out of.</summary>
    (bool Watching, double Below) menuBar;
    bool hearsPush;

    /// <summary>
    /// While the plate is the menu bar (<see cref="AppSettings.TopPlateIsMenuBar"/>) and up: a push up past it is watched for,
    /// and windows are kept from going under it when Settings says so (only at the whole width: a narrower plate leaves the
    /// rest of the top to them anyway).
    /// </summary>
    void FollowMenuBar()
    {
        var takes = this.window != null && settings.TopPlateIsMenuBar;
        var below = takes && settings.TopPlateKeepsWindowsClear && this.content is { ToLeftEdge: true, ToRightEdge: true } c ? c.Plate.Bottom : 0;
        if ((takes, below) == this.menuBar)
            return;
        if (takes && !this.hearsPush)
        {
            this.hearsPush = true;
            windows.MenuBarPushed += this.OnMenuBarPushed;
        }
        if (takes != this.menuBar.Watching)
            windows.WatchMenuBarPush(displayId, takes);
        if (below != this.menuBar.Below)
            windows.KeepWindowsClear(displayId, below);
        this.menuBar = (takes, below);
    }

    /// <summary>Pushed up past: aside, for the system's menu bar coming down under it, until the pointer leaves the top.</summary>
    void OnMenuBarPushed(string? on)
    {
        if (on != displayId || !this.IsUp || this.aside || this.keyedAside || this.open || this.drag != null)
            return;
        this.aside = true;
        this.UpdateVisibility();
        this.Watch();
    }

    void Build(TopPlateStyle style, double share, IReadOnlyList<(TopPlateWidgetSetting Setting, NotchItem Item)> picked, Rect notch, Size display)
    {
        var screen = new Rect(0, 0, display.Width, display.Height);
        var plate = TopPlateLayout.Frame(screen, notch, share);
        var pinned = picked
            .Where(p => p.Setting.Size == WidgetSize.Large && p.Item.IsPinnedWhenLarge)
            .Select(p => p.Item.PinOn(displayId) is { } pin ? TopPlateLayout.Pin(plate, notch, p.Item.Id, pin.X, pin.Width) : null)
            .OfType<PlacedWidget>()
            .ToList();
        var placed = pinned.ToList();
        foreach (var right in new[] { false, true })
        {
            var room = TopPlateLayout.RoomBeside(TopPlateLayout.SideRoom(screen, plate, notch, right, windows.HasCornerIndicator), notch, pinned, right) - TopPlateLayout.Ends(style);
            var side = picked.Where(p => p.Setting.Right == right && pinned.All(w => w.Id != p.Item.Id)).Select(p => Measure(p.Setting, p.Item)).ToList();
            placed.AddRange(TopPlateLayout.Arrange(notch, TopPlateLayout.Fit(side, room), right, style));
        }

        this.content = new TopPlateContent(style, plate, notch, placed, picked.ToDictionary(p => p.Item.Id, p => p.Item), plate.X <= 0, plate.Right >= display.Width, dressings.Select(d => d.PlateDress).FirstOrDefault(d => d != null), pressed, rested, this.OnPointer,
            TopPlateLayout.HoldsNotch(style, plate, display.Width), notchPointer, notchTapped);
        if (this.window == null)
        {
            this.Open();
            return;
        }
        this.Show();
    }

    static TopPlateWidget Measure(TopPlateWidgetSetting setting, NotchItem item) => new(
        item.Id,
        setting.Size,
        TopPlateView.WidthOf(item, WidgetSize.Small) ?? 0,
        setting.Size >= WidgetSize.Medium ? TopPlateView.WidthOf(item, WidgetSize.Medium) : null,
        setting.Size >= WidgetSize.Large && !item.IsPinnedWhenLarge ? TopPlateView.WidthOf(item, WidgetSize.Large) : null);

    void Open()
    {
        this.page = new ContentPage { BackgroundColor = Colors.Transparent, Padding = 0, SafeAreaEdges = SafeAreaEdges.None };
        var opened = new Window(this.page) { Title = "Notcho Top Plate", Width = this.Frame.Width, Height = this.Frame.Height };
        this.window = opened;
        this.visible = true;
        opened.HandlerChanged += (_, _) =>
        {
            if (opened.Handler?.PlatformView == null || this.window != opened)
                return;
            windows.Configure(opened);
            this.Show();
            // The head gives a new window its own size and place once more after this.
            dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(150), this.Place);
        };
        Application.Current?.OpenWindow(opened);
    }

    void Show()
    {
        if (this.page == null || this.content == null || this.window?.Handler?.PlatformView == null)
            return;
        var built = new TopPlateView(this.content, this.content.HoldsNotch ? this.held : null);
        built.Reshaped += () => this.Reshape(built);
        built.SetOpen(this.open, this.join);
        this.view = built;
        var showing = this.page;
        showing.Content = built;
        this.Place();
        // The AppKit head doesn't always lay out content swapped into a page already on screen (see NotchoPlate).
        ((IView)showing).InvalidateMeasure();
        dispatcher.Dispatch(() =>
        {
            if (showing.Content == built)
            {
                ((IView)built).InvalidateMeasure();
                ((IView)showing).InvalidateMeasure();
            }
        });
        this.Announce();
    }

    /// <summary>Cuts the window to the view's pieces, where the head has to.</summary>
    void Reshape(TopPlateView shaped)
    {
        if (this.view == shaped && this.window?.Handler?.PlatformView != null)
            windows.Shape(this.window, shaped.Shapes);
    }

    /// <summary>Where the plate starts down from the display's top (see <see cref="ITopPlateWindows.ClearTop"/>).</summary>
    public double ClearTop => windows.ClearTop(displayId);

    /// <summary>How far the system moved the top of the display down for this plate's window: the notch goes up by as much.</summary>
    public double TopInset => this.window != null ? windows.TopInset(displayId) : 0;

    void Place()
    {
        if (this.window?.Handler?.PlatformView != null)
        {
            if (this.view != null)
                windows.Shape(this.window, this.view.Shapes);
            windows.Place(this.window, displayId, this.Frame, this.notchWindow, this.content is { Style: TopPlateStyle.Solid, ToLeftEdge: true, ToRightEdge: true }, this.content is { ToLeftEdge: true, ToRightEdge: true });
            this.TellPlaces();
        }
    }

    /// <summary>The items told where their widgets are, to tell them again once they aren't.</summary>
    readonly HashSet<NotchItem> placed = [];

    /// <summary>Tells each widget where it is, and those that aren't showing any more that they aren't.</summary>
    void TellPlaces()
    {
        var showing = this.visible && this.content is { } c ? c.Widgets.ToDictionary(w => c.Items[w.Id]) : [];
        foreach (var gone in this.placed.Where(i => !showing.ContainsKey(i)).ToList())
        {
            this.placed.Remove(gone);
            gone.WidgetPlaced(displayId, null);
        }
        foreach (var (item, widget) in showing)
        {
            this.placed.Add(item);
            item.WidgetPlaced(displayId, new WidgetPlace(widget.Frame, widget.Size, this.OnPointer));
        }
    }

    bool open;
    PopoutJoin? join;

    /// <summary>Something's open under it, or not (see <see cref="TopPlateView.SetOpen"/>).</summary>
    public void SetOpen(bool isOpen, PopoutJoin? hanging)
    {
        this.open = isOpen;
        this.join = hanging;
        this.view?.SetOpen(isOpen, hanging);
    }

    /// <summary>Gone while an app is full screen, and while it's moved aside.</summary>
    void UpdateVisibility()
    {
        if (this.window?.Handler?.PlatformView == null)
            return;
        var show = !this.aside && !this.keyedAside && !windows.IsFullScreen(displayId);
        if (show == this.visible)
            return;
        this.visible = show;
        windows.SetVisible(this.window, show);
        if (show)
            this.Place();
        else
            this.TellPlaces();
        this.Announce();
    }

    void OnPointer(bool over)
    {
        this.IsPointerOver = over;
        pointerChanged(over);
        if (over)
            this.Watch();
    }

    void Watch()
    {
        if (this.watch == null)
        {
            this.watch = dispatcher.CreateTimer();
            this.watch.Interval = AsideEvery;
            this.watch.Tick += (_, _) => this.LookAside();
        }
        this.watch.Interval = AsideEvery;
        if (!this.watch.IsRunning)
            this.watch.Start();
    }

    /// <summary>Aside from when Option is down on the plate until the pointer leaves the top of the screen.</summary>
    void LookAside()
    {
        var at = windows.PointerOn(displayId);
        if (this.FollowDrag(at))
            return;
        var frame = this.Frame;
        var onTop = at.Y >= frame.Y && at.Y <= frame.Bottom;
        // Kept aside while one of the system's menus is open too: it hangs from the menu bar, which the plate would cover.
        if (this.aside)
            this.aside = onTop || windows.IsMenuOpen;
        else if (onTop && at.X >= frame.X && at.X <= frame.Right)
            this.aside = windows.IsAsideKeyDown && !this.open;
        else
            this.watch?.Stop();
        this.UpdateVisibility();
    }

    /// <summary>
    /// Takes hold of an end pressed, follows the pointer with it and lets go, true while one is held. Read from the pointer
    /// and the button rather than a gesture on the end: the end is built again at every width it's dragged to.
    /// </summary>
    bool FollowDrag(Point at)
    {
        var down = windows.IsButtonDown;
        if (this.drag is { } drag)
        {
            if (this.from is { } from)
            {
                var screen = new Rect(0, 0, from.Display.Width, from.Display.Height);
                var share = Math.Max(TopPlateLayout.LeastShare, TopPlateLayout.ShareOf(screen, from.Notch, at.X + drag.Offset, drag.Right));
                if (down)
                {
                    this.drag = drag with { Share = Math.Round(share, 3) };
                    this.Update(from.Items, from.Notch, from.Display, this.notchWindow);
                    this.view?.ShowGrip(drag.Right);
                    return true;
                }
                // The least it's shown at while held means just the notch once let go.
                this.drag = null;
                settings.SetTopPlateWidth(displayId, share <= TopPlateLayout.LeastShare ? 0 : TopPlateLayout.Settle(share));
                return true;
            }
            this.drag = null;
        }

        var on = this.open || this.aside || !this.IsUp ? null : TopPlateLayout.GripAt(at, this.Frame.Height, this.view?.LeftEnd, this.view?.RightEnd);
        // Pressed where it was already resting: not a click carried here from somewhere else.
        if (down && on != null && on == this.grip && this.watch != null)
        {
            this.drag = new Drag(on.Value, (on.Value ? this.Frame.Right : this.Frame.X) - at.X, settings.TopPlateWidth(displayId));
            this.watch.Interval = DragEvery;
            return true;
        }
        if (!down)
            this.grip = on;
        this.view?.ShowGrip(on);
        return false;
    }

    /// <summary>The shortcut: moves it aside, or brings it back.</summary>
    public void ToggleAside()
    {
        this.keyedAside = !this.keyedAside;
        this.UpdateVisibility();
    }

    /// <summary>Moves it aside as Option does, until the pointer next leaves the top (for DevFlow, without a key).</summary>
    internal void SetAside(bool away)
    {
        this.aside = away;
        this.UpdateVisibility();
    }

    /// <summary>What's up and where, for DevFlow.</summary>
    public string Describe() => this.content is { } c && this.window != null
        ? $"{c.Style} plate {c.Plate} notch {c.Notch} visible={this.visible} aside={this.aside} open={this.open} holdsNotch={this.HoldsNotch} | {String.Join(", ", c.Widgets.Select(w => $"{w.Id}:{w.Size}@{w.Frame.X:0}+{w.Frame.Width:0}"))}"
        : "just the notch";

    public void Tick() => this.view?.Tick();

    void Close()
    {
        if (this.window is not { } closing)
            return;
        this.watch?.Stop();
        this.window = null;
        this.page = null;
        this.view = null;
        this.content = null;
        this.shownKey = null;
        this.visible = false;
        this.TellPlaces();
        this.aside = false;
        this.keyedAside = false;
        this.grip = null;
        this.drag = null;
        this.IsPointerOver = false;
        this.FollowMenuBar();
        this.Announce();
        windows.Release(closing);
        Application.Current?.CloseWindow(closing);
    }

    public void Dispose()
    {
        this.disposed = true;
        this.Close();
        if (this.hearsPush)
            windows.MenuBarPushed -= this.OnMenuBarPushed;
    }
}
