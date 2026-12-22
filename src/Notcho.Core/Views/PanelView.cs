using Microsoft.Maui.Controls.Shapes;
using Path = Microsoft.Maui.Controls.Shapes.Path;
using Notcho.Services;
using Notcho.Chips;

namespace Notcho.Views;

/// <summary>The tabs' names before chips, kept with the strip for its own pieces (see <see cref="HostTabs"/>).</summary>
sealed class TabNames;

/// <summary>Notcho's own pieces of the strip and All tabs: the launcher's button, and the groups' names.</summary>
public static class HostTabs
{
    /// <summary>The names, in the language Notcho shows: a static list, so not from the container (see <see cref="Strings"/>).</summary>
    static readonly TabNamesLocalized L = new(Strings.For<TabNames>());

    /// <summary>The closed notch's strings, for the music buttons' names. Before <see cref="MusicButtons"/>, which reads them as it's made.</summary>
    static readonly PeekViewLocalized P = new(Strings.For<PeekView>());

    /// <summary>The launcher's button at the end of the strip. Not a tab of its own, and never kept as the last tab.</summary>
    public static readonly NotchTabInfo AllTabs = new(NotchTabInfo.AllTabsId, "square.grid.3x3", L.AllTabs, TabGroup.Tools);

    /// <summary>The music buttons the closed notch can carry, in order (Settings ▸ Notch, when it opens on a click). Kept by these ids.</summary>
    public static readonly IReadOnlyList<(string Id, string Name, string Symbol)> MusicButtons =
    [
        ("Previous", P.Previous, "backward.fill"),
        ("PlayPause", P.PlayPause, "playpause.fill"),
        ("Next", P.Next, "forward.fill")
    ];

    /// <summary>
    /// A group's colour, on its tabs' symbols in All tabs, so where a tab belongs shows at a glance. Never the only sign of
    /// it, and never on the strip, where light blue is the open tab and orange the pin.
    /// </summary>
    public static Color GroupColor(TabGroup group) => group switch
    {
        TabGroup.Now => Color.FromArgb("#FF6482"),
        TabGroup.Info => Color.FromArgb("#409CFF"),
        TabGroup.Tools => Ui.Green,
        TabGroup.Files => Ui.Orange,
        _ => Color.FromArgb("#DA8FFF")
    };

    /// <summary>A group's name in All tabs.</summary>
    public static string GroupName(TabGroup group) => group switch
    {
        TabGroup.Now => L.GroupNow,
        TabGroup.Info => L.GroupInfo,
        TabGroup.Tools => L.GroupTools,
        TabGroup.Files => L.GroupFiles,
        _ => L.GroupSystem
    };
}

/// <summary>What the panel's resize handle tells the notch it hangs from.</summary>
/// <param name="Tallest">The tallest the panel can be below its neck on this display, in points.</param>
/// <param name="Started">A drag on the handle began: the panel has to stay open until it ends, wherever the pointer goes.</param>
/// <param name="Ended">The drag ended, with the panel's height below the neck when it began and now.</param>
/// <param name="Reset">The handle was double-clicked: back to fitting each tab.</param>
sealed record PanelResizing(Func<double> Tallest, Action Started, Action<double, double> Ended, Action Reset);

/// <summary>
/// The expanded notch. The collapsed notch stays in the band beside the camera exactly as it was - its
/// size and what it shows - and the panel hangs below it, as wide as it needs. So however wide the panel,
/// what's in the menu bar is no wider than the closed notch: either side of that neck the window is
/// see-through. The tab strip (pin and settings close it) goes along the bottom unless Settings puts it at
/// the top: along the bottom, the selected tab's body comes first, right under the neck, then the
/// <see cref="ControlsBar"/>, then the strip; at the top, the strip heads the panel, then the body and the
/// controls. Either way the very bottom edge is the handle that drags the panel taller or shorter. The
/// strip sits above the handle rather than below it, so the edge being dragged is the panel's own.
/// </summary>
/// <remarks>
/// Without a height of its own the panel fits each tab, as it always has. Dragged to one, a tab with more
/// to show than fits (see <see cref="GrowingList"/>) grows to that height, as far as what it has to show
/// goes; every other tab keeps its own size. The Teleprompter has a size of its own in Settings, so the
/// handle changes that instead.
/// </remarks>
sealed class PanelView : Grid, ILiveView, IDisposable
{
    const double CornerRadius = 22;
    /// <summary>The curves the neck's sides flare out on into the panel's top edge.</summary>
    const double FlareRadius = 12;
    /// <summary>The strip along the bottom edge that takes a drag: taller than the grabber, so it's easy to catch.</summary>
    const double HandleHeight = 16;
    /// <summary>As short as the body gets when the panel is dragged shorter: a few rows of any tab.</summary>
    const double MinBodyHeight = 120;

    /// <summary>
    /// The window can be see-through below the panel, so while the handle is dragged it's made as tall as the
    /// panel can get and stays that size: only the panel inside it changes, in step with the pointer, rather
    /// than the window chasing every move with its morph. A WinUI window can't be see-through (it's cut to
    /// the notch's outline), so there the window follows the panel instead.
    /// </summary>
    static readonly bool RoomBelowWhileDragging = !OperatingSystem.IsWindows();

    /// <summary>
    /// Either side of the neck the window is see-through, so the panel seems to hang from the closed notch. A WinUI
    /// window can't be see-through, but the Windows head cuts its window's region to the panel's <see cref="Outline"/>
    /// (NotchWindowCutout), which leaves those parts out of the window altogether. Off, the band beside the neck is the
    /// panel's own colour and the panel is one piece with square top corners: kept for a head that can do neither.
    /// </summary>
    static readonly bool SeeThroughBesideNeck = true;

    /// <summary>
    /// The panel's shape may have changed: its size, or the neck it hangs from. For a head that cuts its window to the
    /// <see cref="Outline"/> rather than being see-through beside the neck (Windows).
    /// </summary>
    internal static event Action<PanelView>? Reshaped;

    /// <summary>
    /// Where the panel draws beside its neck, in points from its own top left: all a head needs to leave the rest out of
    /// a window that can't be see-through. Null before it's laid out.
    /// </summary>
    internal NeckOutline? Outline
    {
        get
        {
            if (this.Width <= 0 || this.surface.Width <= 0)
                return null;
            var wings = this.neck is IWinged winged ? winged.Wings : new Wings(0, 0, this.neck.WidthRequest);
            var side = (this.Width - wings.Width) / 2;
            return new NeckOutline(
                this.surface.Y,
                side + wings.LeftInset,
                this.Width - side - wings.RightInset,
                this.leftFlare.IsVisible ? FlareRadius : 0,
                this.rightFlare.IsVisible ? FlareRadius : 0,
                this.surface.Bounds,
                this.band == null ? PeekView.CornerRadius : 0);
        }
    }

    /// <summary>
    /// GTK measures a drag from where it started in the dragged widget's own coordinates, and the handle moves
    /// down with the edge it drags, so its offsets come up short by however far the handle has gone. AppKit's
    /// and WinUI's are the pointer's own travel.
    /// </summary>
    static readonly bool OffsetFollowsHandle = OperatingSystem.IsLinux();

    /// <summary>Its strings: built by the notch's controller with <c>new</c>, so looked up here (see <see cref="Strings"/>).</summary>
    static readonly PanelViewLocalized L = new(Strings.For<PanelView>());

    readonly PanelResizing resizing;
    /// <summary>The list is folded away, so its button slides it out over the tab.</summary>
    bool listFolded;
    readonly Action<bool> foldList;
    static readonly TimeSpan SlideTime = TimeSpan.FromMilliseconds(170);
    // Concave: black in the corner between the neck's side and the panel's top, cut away by a quarter circle.
    readonly Border leftFlare = Flare($"M {FlareRadius},0 L {FlareRadius},{FlareRadius} L 0,{FlareRadius} A {FlareRadius},{FlareRadius} 0 0 0 {FlareRadius},0 Z", LayoutOptions.Start);
    readonly Border rightFlare = Flare($"M 0,0 A {FlareRadius},{FlareRadius} 0 0 0 {FlareRadius},{FlareRadius} L 0,{FlareRadius} Z", LayoutOptions.End);
    /// <summary>Where the window can't be see-through beside the neck, the panel's colour across it (see <see cref="SeeThroughBesideNeck"/>).</summary>
    readonly Border? band = SeeThroughBesideNeck ? null : Band();
    // The menu's header, the area with the tab in it, the header's other place, then the handle. No bottom padding: the
    // handle is the bottom edge.
    readonly Grid card = new()
    {
        RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)],
        RowSpacing = 10
    };
    /// <summary>The list of tabs, and beside it the tab and the controls.</summary>
    readonly PanelArea area = new();
    const int AreaRow = 1;
    const double TopPadding = 12;
    readonly Border surface;
    /// <summary>Clear room under the panel while the handle is dragged (see <see cref="RoomBelowWhileDragging"/>).</summary>
    readonly BoxView roomBelow = new() { Color = Colors.Transparent, HeightRequest = 0, InputTransparent = true };
    readonly BoxView grabber;
    double width;
    /// <summary>The panel's width without the list: the tab's own.</summary>
    double bodyWidth;
    /// <summary>The panel's height below the neck, or null for the Teleprompter's own.</summary>
    double? height;
    View neck;
    /// <summary>What's in the body's row: the body, or a fresh scroller holding it (see <see cref="Host"/>).</summary>
    View? bodyHost;
    /// <summary>Set while the handle is dragged.</summary>
    Drag? drag;

    /// <summary>The tab showing: the Teleprompter alone can be dragged shorter than its content.</summary>
    string selected = "";
    /// <summary>The open tab has a size of its own (the Teleprompter's): the handle changes that.</summary>
    bool exact;

    /// <summary>A drag on the handle: the height it started from, the range it can go, and where the pointer was on screen.</summary>
    sealed record Drag(double From, double Min, double Max, double? PointerFrom);

    /// <summary>The handle along the bottom edge: on every tab, since the panel's height is every tab's.</summary>
    View? handle;

    /// <summary>The height asked for.</summary>
    double? requested;

    /// <summary>The body's being fitted, or is about to be: what that changes in it isn't a reason to fit it again.</summary>
    bool fitting;
    bool fitQueued;
    /// <summary>How much taller than its own size the body's list was last asked to be.</summary>
    double? askedExtra;
    /// <summary>How much more it had to show then.</summary>
    double askedMax;

    /// <summary>What the body can show more of when the panel is taller (see <see cref="GrowingList"/>), if anything.</summary>
    GrowingList? List => GrowingList.Of(this.Body);

    public View Body { get; private set; } = null!;

    /// <summary>The way to everything else, down the side and along the top: the same one while the panel's open.</summary>
    public PanelMenu Menu { get; }

    public ControlsBar Controls { get; private set; } = null!;

    /// <param name="neck">What the panel hangs from: the collapsed notch, or just the camera.</param>
    /// <param name="resizing">What the handle along the bottom edge reports.</param>
    /// <param name="listFolded">The list starts folded away.</param>
    /// <param name="foldList">The list was folded away, or kept beside the tab again: to be remembered.</param>
    public PanelView(View neck, PanelMenu menu, PanelResizing resizing, bool listFolded, Action<bool> foldList)
    {
        this.listFolded = listFolded;
        this.foldList = foldList;
        this.neck = neck;
        this.Menu = menu;
        this.resizing = resizing;
        this.RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)];
        if (this.band != null)
            this.Children.Add(this.band.At(row: 0));
        this.Children.Add(this.leftFlare.At(row: 0));
        this.Children.Add(this.rightFlare.At(row: 0));
        this.Children.Add(this.neck.At(row: 0));

        // The neck runs straight on into the top edge, so the top corners are the closed notch's; under a band, the
        // band's, which are square.
        var top = this.band == null ? PeekView.CornerRadius : 0;
        this.surface = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(top, top, CornerRadius, CornerRadius) },
            HorizontalOptions = LayoutOptions.Center,
            Content = this.card
        };
        Ui.Paint(this.surface, Ui.OpenFill);
        this.Children.Add(this.surface.At(row: 1));
        this.Children.Add(this.roomBelow.At(row: 2));
        this.surface.SizeChanged += (_, _) => Reshaped?.Invoke(this);

        this.grabber = new BoxView
        {
            Color = Ui.Secondary.WithAlpha(0.5f),
            WidthRequest = 36,
            HeightRequest = 4,
            CornerRadius = 2,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            InputTransparent = true
        };
        this.card.Children.Add(menu.Header.At(row: 0));
        this.area.Side = menu.Side;
        this.area.Found = menu.Found;
        this.card.Children.Add(this.area.At(row: AreaRow));
        this.card.Children.Add(this.Handle().At(row: 3));
        menu.Searched = () =>
        {
            this.area.Searching = menu.IsSearching;
            if (menu.IsSearching)
                this.SlideListAway();
            this.ShowHandle();
        };
        menu.ListAsked = this.OnListAsked;
        menu.ListDone = this.SlideListAway;
        menu.ListKept = () => this.FoldList(false);
        this.area.ShadePressed = this.SlideListAway;
        this.Unloaded += (_, _) => menu.Leave();
    }

    /// <summary>
    /// The list's button: folds it away beside the tab; folded away, slides it out over the tab, and pressed again keeps it
    /// beside it. On a tab with the panel to itself, where it can't be kept, it slides back.
    /// </summary>
    void OnListAsked()
    {
        switch (this.area.Place)
        {
            case PanelArea.SidePlace.Beside:
                this.FoldList(true);
                break;
            case PanelArea.SidePlace.Over when this.exact:
                this.SlideListAway();
                break;
            case PanelArea.SidePlace.Over:
                this.FoldList(false);
                break;
            default:
                this.Menu.ShowOver(true, canKeep: !this.exact);
                this.area.SideHeight = this.Menu.SideHeight;
                this.Menu.Side.TranslationX = -PanelArea.SideWidth;
                this.area.Place = PanelArea.SidePlace.Over;
                _ = this.Menu.Side.TranslateToAsync(0, 0, (uint)SlideTime.TotalMilliseconds, Easing.CubicOut);
                break;
        }
    }

    /// <summary>The list slid out over the tab goes back: something was picked, or the tab was pressed.</summary>
    async void SlideListAway()
    {
        if (this.area.Place != PanelArea.SidePlace.Over)
            return;
        await this.Menu.Side.TranslateToAsync(-PanelArea.SideWidth, 0, (uint)SlideTime.TotalMilliseconds, Easing.CubicIn);
        // Kept beside the tab while it was on its way.
        if (this.area.Place == PanelArea.SidePlace.Over)
            this.PlaceList();
    }

    /// <summary>Folds the list away, or keeps it beside the tab, from now on.</summary>
    void FoldList(bool folded)
    {
        this.listFolded = folded;
        this.foldList(folded);
        this.PlaceList();
        this.FitWidth();
        this.SetHeight(this.requested);
        this.ShowHandle();
    }

    /// <summary>The list where it belongs on the open tab: beside it, unless it's folded away or the tab has the panel to itself.</summary>
    void PlaceList()
    {
        this.Menu.Side.CancelAnimations();
        this.Menu.Side.TranslationX = 0;
        this.Menu.ShowOver(false, canKeep: false);
        this.area.SideHeight = this.Menu.SideHeight;
        this.area.Place = this.exact || this.listFolded ? PanelArea.SidePlace.Hidden : PanelArea.SidePlace.Beside;
    }

    /// <summary>
    /// Shows a tab, in place. Switching tabs swaps only the body (and the controls, when
    /// given): the notch around them stays, and reshapes to the new size by itself. Rebuilding the whole
    /// notch instead meant a new window page every time, which took a few hundred milliseconds.
    /// </summary>
    /// <param name="width">The tab's own width: <see cref="Ui.PanelWidth"/>, unless it asks for more. The list is beside that.</param>
    /// <param name="height">The panel's height below the neck, or null for a tab with a size of its own. Left alone while the handle is dragged.</param>
    /// <param name="exact">The tab has a size of its own (the Teleprompter), and the panel to itself, close under the camera: the list
    /// waits behind a button and the header goes underneath.</param>
    /// <param name="settings">The body is the tab's settings, rather than the tab.</param>
    /// <param name="notchoSettings">The body is Notcho's own settings, which aren't the tab's.</param>
    /// <param name="controls">New controls, or null to keep the ones showing.</param>
    public void Show(string selected, View body, ControlsBar? controls, double width, double? height, bool exact, bool pinned, bool settings, bool notchoSettings)
    {
        // Slid out over the tab, the list stays while that tab does: it's only being built again.
        var stays = selected == this.selected && this.area.Place == PanelArea.SidePlace.Over;
        this.selected = selected;
        this.exact = exact;
        if (!stays)
            this.PlaceList();
        this.bodyWidth = width;
        this.FitWidth();

        this.PlaceBar();
        this.Menu.TallestPanel = this.resizing.Tallest();
        this.Menu.Show(selected, pinned, settings, notchoSettings);
        this.area.SideHeight = this.Menu.SideHeight;
        this.area.Searching = this.Menu.IsSearching;
        if (controls != null)
            this.area.Controls = this.Controls = controls;
        this.Body = body;
        this.requested = this.drag != null ? this.height : height;
        this.Host(this.requested);
        this.ShowHandle();

        // A list fills in batches once it's on screen: what it can grow to is known a moment later.
        var shown = body;
        this.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(700), () =>
        {
            if (!ReferenceEquals(this.Body, shown) || this.drag != null)
                return;
            this.FitBody();
        });
    }

    /// <summary>The bar with the search, the pin and Settings goes along the bottom, over the handle. Moved in place, with the body left as it is.</summary>
    public bool BarAtBottom
    {
        get;
        set
        {
            if (field == value)
                return;
            field = value;
            this.PlaceBar();
            this.FitBody();
        }
    }

    /// <summary>The bar's row: under the area at the bottom, and always there on a tab that's close under the camera (the Teleprompter).</summary>
    void PlaceBar()
    {
        Grid.SetRow(this.Menu.Header, this.exact || this.BarAtBottom ? AreaRow + 1 : 0);
        // The empty row over the area still has the gap after it, which stands for most of the padding.
        var top = this.BarAtBottom && !this.exact ? TopPadding - this.card.RowSpacing : TopPadding;
        this.card.Padding = new Thickness(Ui.PanelPadding / 2, top, Ui.PanelPadding / 2, 0);
    }

    /// <summary>Other controls, with the body left as it is: a slider turned on or off in the settings it's showing.</summary>
    public void ShowControls(ControlsBar controls)
    {
        this.area.Controls = this.Controls = controls;
        this.FitBody();
    }

    /// <summary>
    /// The favourites as they are now, with the body left as it is: building the whole panel again for a star was slow
    /// enough to make it feel hard to click.
    /// </summary>
    public void ShowFavourites(IReadOnlyList<string> favourites)
    {
        this.Menu.ShowFavourites(favourites);
        this.area.SideHeight = this.Menu.SideHeight;
    }

    /// <summary>As wide as the tab, and the list beside it while it shows.</summary>
    void FitWidth()
    {
        this.width = this.bodyWidth + (this.area.Place == PanelArea.SidePlace.Beside ? PanelArea.SideWidth + PanelArea.Gap : 0);
        this.surface.WidthRequest = this.width;
        this.Fit();
    }

    /// <summary>The handle shows on every tab; only the Teleprompter's, which sizes its own window, goes while a search covers it.</summary>
    void ShowHandle() => this.handle?.IsVisible = !this.IsExact || !this.area.Searching;

    /// <summary>The Teleprompter's height is its own, shorter than its script if need be: it's a window onto a long text.</summary>
    bool IsExact => this.exact;

    /// <summary>
    /// The panel's height, the same whatever the tab: the area takes what the header and the handle leave, and the body is
    /// fitted to that (<see cref="FitBody"/>). Null only for the Teleprompter, whose height is its own until it's dragged.
    /// </summary>
    void SetHeight(double? height)
    {
        this.height = height;
        this.surface.HeightRequest = height ?? -1;
        for (var row = 0; row < this.card.RowDefinitions.Count; row++)
            this.card.RowDefinitions[row].Height = row == AreaRow && height != null ? GridLength.Star : GridLength.Auto;
        this.area.FillsTab = height != null;
        if (this.IsExact && height != null != this.bodyHost is ScrollView)
            this.Host(height);
        else
            this.FitBody();
    }

    /// <summary>
    /// Puts the body in its place: in a scroller, so one taller than the panel can be scrolled to its end. A tab's settings
    /// scroll by themselves and have the room as it is, and so does the Teleprompter at its own size.
    /// </summary>
    void Host(double? height)
    {
        if (this.bodyHost is ScrollView old)
            old.Content = null;
        this.askedExtra = null;
        View host = this.Body;
        if (this.IsExact && height != null)
            host = new ScrollView { Content = this.Body };
        else if (!this.IsExact && this.Body is not PanelSettings)
            host = this.Scroller(this.Body);
        this.area.Tab = this.bodyHost = host;
        this.SetHeight(height);
    }

    /// <summary>A scroller for a body, its scroll bar in the panel's own padding, so a body that scrolls is as wide as one that doesn't.</summary>
    ScrollView Scroller(View body)
    {
        // From the top on every tab: one that asked for the middle, when the panel fitted it, would float there.
        body.VerticalOptions = LayoutOptions.Start;
        var bar = Math.Min(Ui.Platform.ScrollBarRoom, Ui.PanelPadding / 2);
        var scroller = new ScrollView { Content = body, Padding = new Thickness(0, 0, bar, 0), Margin = new Thickness(0, 0, -bar, 0) };
        scroller.SizeChanged += (_, _) => this.FitBody();
        // A scroller doesn't hear its content change size: a tab whose data comes in later would be cut off where it was.
        body.MeasureInvalidated += (_, _) =>
        {
            if (this.fitting || this.fitQueued || !ReferenceEquals(this.Body, body))
                return;
            this.fitQueued = true;
            this.Dispatcher.Dispatch(() =>
            {
                this.fitQueued = false;
                this.FitBody();
            });
        };
        return scroller;
    }

    /// <summary>
    /// Fits the body to the room there is: its list, if it has one, grows into what's left or gets shorter, and whatever's
    /// still too tall scrolls.
    /// </summary>
    void FitBody()
    {
        if (this.fitting || this.IsExact || this.bodyHost is not ScrollView { Height: > 0 } scroller)
            return;
        this.fitting = true;
        try
        {
            if (this.List is { } list)
            {
                var natural = this.Body.Measure(scroller.Width - scroller.Padding.HorizontalThickness, Double.PositiveInfinity).Height - list.Extra;
                var extra = Math.Floor(scroller.Height - natural);
                var most = list.MaxExtra;
                // Asked again for the same only when what there is to show has changed.
                if (extra != this.askedExtra || most != this.askedMax)
                {
                    this.askedExtra = extra;
                    this.askedMax = most;
                    list.Grow(extra);
                }
            }
            ((IView)scroller).InvalidateMeasure();
        }
        finally
        {
            this.fitting = false;
        }
    }

    /// <summary>
    /// The handle: a grabber centred along the bottom edge. Dragging it sets the panel's height, between the
    /// header and controls plus a usable body and as tall as the display allows; a double-click goes back to
    /// the height it starts with.
    /// </summary>
    Grid Handle()
    {
        var zone = new Grid { HeightRequest = HandleHeight, BackgroundColor = Colors.Transparent, Children = { this.grabber } };
        this.handle = zone;
        ToolTipProperties.SetText(zone, L.HandleHint);
        Ui.Platform.TrackHover(zone, over => this.grabber.Color = over || this.drag != null ? Ui.Secondary : Ui.Secondary.WithAlpha(0.5f));

        var pan = new PanGestureRecognizer();
        pan.PanUpdated += (_, e) => this.OnPan(e);
        zone.GestureRecognizers.Add(pan);
        zone.GestureRecognizers.Add(new TapGestureRecognizer { NumberOfTapsRequired = 2, Command = new Command(() =>
        {
            Breadcrumbs.Tapped("panel.height-reset");
            this.resizing.Reset();
        }) });
        return zone;
    }

    void OnPan(PanUpdatedEventArgs e)
    {
        switch (e.StatusType)
        {
            case GestureStatus.Started:
                // From the height it has now. The Teleprompter's body can come down to a few lines, under whatever the header,
                // the controls and the handle take; the display and the window set the top.
                var from = this.surface.Height;
                var chrome = from - (this.bodyHost?.Height ?? 0);
                var max = Math.Max(from, this.resizing.Tallest());
                var min = Math.Min(from, this.IsExact ? chrome + MinBodyHeight : AppSettings.MinPanelHeight);
                this.drag = new Drag(from, min, max, Ui.Platform.PointerY());
                this.grabber.Color = Ui.Secondary;
                this.resizing.Started();
                this.SetHeight(from);
                this.roomBelow.HeightRequest = RoomBelowWhileDragging ? max - from : 0;
                break;

            case GestureStatus.Running when this.drag is { } drag:
                var height = Math.Round(Math.Clamp(drag.From + this.Travel(drag, e), drag.Min, drag.Max));
                if (height != this.height)
                {
                    this.SetHeight(height);
                    // The tab's content follows the edge as it moves (the Teleprompter's script), rather than at the end.
                    if (this.IsExact)
                        SizedTab.Of(this.Body)?.Invoke(height - drag.From);
                    if (RoomBelowWhileDragging)
                        this.roomBelow.HeightRequest = drag.Max - height;
                }
                break;

            case GestureStatus.Completed or GestureStatus.Canceled when this.drag is { } drag:
                this.drag = null;
                this.grabber.Color = Ui.Secondary.WithAlpha(0.5f);
                this.roomBelow.HeightRequest = 0;
                this.resizing.Ended(drag.From, this.height ?? drag.From);
                break;
        }
    }

    /// <summary>
    /// How far down the pointer has gone since the drag began. Read from the pointer's place on screen where
    /// the head can say, because a gesture's offsets are measured in the handle's own coordinates, and the
    /// handle moves with the edge it drags: on AppKit the offsets came out shrinking whichever way it went.
    /// </summary>
    double Travel(Drag drag, PanUpdatedEventArgs e)
    {
        if (drag.PointerFrom is { } start && Ui.Platform.PointerY() is { } now)
            return now - start;
        var moved = OffsetFollowsHandle ? (this.height ?? drag.From) - drag.From : 0;
        return e.TotalY + moved;
    }

    /// <summary>
    /// The neck, swapped in place when what the closed notch shows has changed. The panel itself isn't
    /// rebuilt: the window is already as wide as the panel, so only the band changes.
    /// </summary>
    public View Neck
    {
        get => this.neck;
        set
        {
            this.Children.Remove(this.neck);
            this.neck = value;
            this.Children.Add(this.neck.At(row: 0));
            this.Fit();
        }
    }

    /// <summary>
    /// Centred on the camera, like the closed notch; the panel is as wide as the wider of it and the body.
    /// The flares sit either side of the neck's black, which a winged neck draws over only part of its width.
    /// </summary>
    void Fit()
    {
        this.neck.HorizontalOptions = LayoutOptions.Center;
        var wings = this.neck is IWinged winged ? winged.Wings : new Wings(0, 0, this.neck.WidthRequest);
        var whole = Math.Max(this.width, wings.Width);
        this.WidthRequest = whole;

        // From the window's edges to the black's, and to the panel's straight top edge (past its corners).
        var side = (whole - wings.Width) / 2;
        var card = (whole - this.width) / 2 + PeekView.CornerRadius;
        var leftRoom = side + wings.LeftInset - card;
        var rightRoom = side + wings.RightInset - card;
        this.leftFlare.IsVisible = this.band == null && leftRoom >= FlareRadius;
        this.leftFlare.Margin = new Thickness(side + wings.LeftInset - FlareRadius, 0, 0, 0);
        this.rightFlare.IsVisible = this.band == null && rightRoom >= FlareRadius;
        this.rightFlare.Margin = new Thickness(0, 0, side + wings.RightInset - FlareRadius, 0);
        if (this.band != null)
            this.band.WidthRequest = this.width;
        Reshaped?.Invoke(this);
    }

    /// <summary>The band beside the neck, under it, as wide as the panel (set in <see cref="Fit"/>).</summary>
    static Border Band()
    {
        var band = new Border
        {
            StrokeThickness = 0,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Fill,
            InputTransparent = true
        };
        Ui.Paint(band, Ui.OpenFill.TopOnly());
        return band;
    }

    /// <summary>A Border cut to the curve rather than a Path, so frosted glass can blur behind it like the rest.</summary>
    static Border Flare(string data, LayoutOptions side)
    {
        var flare = new Border
        {
            StrokeShape = new Path((Geometry)new PathGeometryConverter().ConvertFromInvariantString(data)!),
            StrokeThickness = 0,
            WidthRequest = FlareRadius,
            HeightRequest = FlareRadius,
            HorizontalOptions = side,
            VerticalOptions = LayoutOptions.End,
            InputTransparent = true
        };
        Ui.Paint(flare, Ui.OpenFill.TopOnly());
        return flare;
    }

    public void Tick()
    {
        (this.neck as ILiveView)?.Tick();
        (this.Body as ILiveView)?.Tick();
        this.Controls.Tick();
        // A list can have come to have more to show since (Processes, once its first sample is in).
        if (this.drag == null && this.List != null)
            this.FitBody();
    }

    public void Dispose() => (this.Body as IDisposable)?.Dispose();
}

/// <summary>
/// Where the open panel draws beside its neck, in points from the panel's top left (see <see cref="PanelView.Outline"/>):
/// the neck's black from <paramref name="BlackLeft"/> to <paramref name="BlackRight"/> down to <paramref name="SurfaceTop"/>,
/// a flare of the given radius at either foot (0 for none), and the panel's surface under it with top corners of
/// <paramref name="TopRadius"/>. Anything else in the panel's bounds is see-through.
/// </summary>
readonly record struct NeckOutline(double SurfaceTop, double BlackLeft, double BlackRight, double LeftFlare, double RightFlare, Rect Surface, double TopRadius);
