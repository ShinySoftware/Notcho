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
    const double TabSymbol = 16;
    const double TabText = 12;
    const double TabTextGap = 6;
    /// <summary>The selected tab's pill's padding either side.</summary>
    const double SelectedPadding = 8;
    /// <summary>The open tab's outline, which its pill's Border counts in its width.</summary>
    const double SelectedStroke = 1;
    /// <summary>
    /// How long a strip button's press shows before its tab is built: building happens on the UI thread and throws
    /// the strip away, so straight away the press never showed, and a tab slow to build (All tabs) looked unclicked.
    /// </summary>
    static readonly TimeSpan PressShows = TimeSpan.FromMilliseconds(30);
    const double MaxTabInset = 6;
    const double MinTabInset = 1;
    /// <summary>Below this, All tabs gives up its name so the favourites keep their room.</summary>
    const double ComfortableTabInset = 4;
    /// <summary>As small as a tab's symbol gets, with every tab on.</summary>
    const double MinTabSymbol = 10;
    /// <summary>A divider's room: a hairline with space either side, before a visiting tab and before All tabs.</summary>
    const double DividerWidth = 13;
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

    readonly Action<string> select;
    readonly Action<string> toggleStrip;
    readonly Action togglePin;
    readonly Action openSettings;
    readonly PanelResizing resizing;
    // Concave: black in the corner between the neck's side and the panel's top, cut away by a quarter circle.
    readonly Border leftFlare = Flare($"M {FlareRadius},0 L {FlareRadius},{FlareRadius} L 0,{FlareRadius} A {FlareRadius},{FlareRadius} 0 0 0 {FlareRadius},0 Z", LayoutOptions.Start);
    readonly Border rightFlare = Flare($"M 0,0 A {FlareRadius},{FlareRadius} 0 0 0 {FlareRadius},{FlareRadius} L 0,{FlareRadius} Z", LayoutOptions.End);
    /// <summary>Where the window can't be see-through beside the neck, the panel's colour across it (see <see cref="SeeThroughBesideNeck"/>).</summary>
    readonly Border? band = SeeThroughBesideNeck ? null : Band();
    // The body, the controls and the strip in the order Settings asks for, then the handle. No bottom
    // padding: the handle is the bottom edge.
    readonly Grid card = new()
    {
        RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)],
        RowSpacing = 10
    };
    /// <summary>The strip goes along the bottom, under the body and the controls, rather than at the top.</summary>
    bool stripAtBottom = true;
    readonly Border surface;
    /// <summary>Clear room under the panel while the handle is dragged (see <see cref="RoomBelowWhileDragging"/>).</summary>
    readonly BoxView roomBelow = new() { Color = Colors.Transparent, HeightRequest = 0, InputTransparent = true };
    readonly BoxView grabber;
    double width;
    /// <summary>The panel's own height below the neck, or null to fit each tab.</summary>
    double? height;
    View neck;
    View? strip;
    /// <summary>What's in the body's row: the body, or a fresh scroller holding it (see <see cref="Host"/>).</summary>
    View? bodyHost;
    /// <summary>Set while the handle is dragged.</summary>
    Drag? drag;

    /// <summary>The tab showing: the Teleprompter alone can be dragged shorter than its content.</summary>
    string selected = "";
    /// <summary>The open tab has a size of its own (the Teleprompter's): the handle changes that.</summary>
    bool exact;

    /// <summary>A drag on the handle: the height it started from, the range it can go, and where the pointer was on screen.</summary>
    sealed record Drag(double From, double Min, double Max, double? PointerFrom, double Base);

    /// <summary>The handle along the bottom edge: shown only where dragging can give the tab more to show.</summary>
    View? handle;

    /// <summary>The height asked for, kept while a tab's list is still filling in, to be applied again once it has.</summary>
    double? requested;

    /// <summary>What the body can show more of when the panel is taller (see <see cref="GrowingList"/>), if anything.</summary>
    GrowingList? List => GrowingList.Of(this.Body);

    public View Body { get; private set; } = null!;

    public ControlsBar Controls { get; private set; } = null!;

    /// <param name="neck">What the panel hangs from: the collapsed notch, or just the camera.</param>
    /// <param name="toggleStrip">Puts a tab on the strip (a visiting tab's star), or takes it off.</param>
    /// <param name="resizing">What the handle along the bottom edge reports.</param>
    public PanelView(View neck, Action<string> select, Action<string> toggleStrip, Action togglePin, Action openSettings, PanelResizing resizing)
    {
        this.neck = neck;
        this.select = select;
        this.toggleStrip = toggleStrip;
        this.togglePin = togglePin;
        this.openSettings = openSettings;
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
        this.card.Children.Add(this.Handle().At(row: 3));
    }

    /// <summary>
    /// Shows a tab, in place. Switching tabs swaps only the strip and the body (and the controls, when
    /// given): the notch around them stays, and reshapes to the new size by itself. Rebuilding the whole
    /// notch instead meant a new window page every time, which took a few hundred milliseconds.
    /// </summary>
    /// <param name="tabs">The favourites on the strip, in their order.</param>
    /// <param name="visiting">The open tab, when it isn't a favourite: it joins the end of the strip while it shows.</param>
    /// <param name="width">The panel's width: <see cref="Ui.PanelWidth"/>, unless the tab asks for more.</param>
    /// <param name="height">The panel's height below the neck, or null to fit the tab. Left alone while the handle is dragged.</param>
    /// <param name="controls">New controls, or null to keep the ones showing.</param>
    /// <param name="stripAtBottom">The strip goes along the bottom, above the handle, rather than at the top.</param>
    public void Show(string selected, IReadOnlyList<NotchTabInfo> tabs, NotchTabInfo? visiting, View body, ControlsBar? controls, double width, double? height, bool exact, bool pinned, bool stripAtBottom)
    {
        this.width = width;
        this.selected = selected;
        this.exact = exact;
        this.surface.WidthRequest = width;
        this.Fit();

        // Under the neck, the body wants a little more room than the strip's buttons do.
        this.stripAtBottom = stripAtBottom;
        this.card.Padding = new Thickness(Ui.PanelPadding / 2, stripAtBottom ? 12 : 8, Ui.PanelPadding / 2, 0);
        if (controls != null)
            this.Replace(this.Controls, this.Controls = controls, this.ControlsRow);
        else if (this.Controls != null)
            Grid.SetRow(this.Controls, this.ControlsRow);
        this.Replace(this.strip, this.strip = this.Strip(selected, tabs, visiting, width, pinned), this.StripRow);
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
            this.SetHeight(this.requested);
            this.ShowHandle();
        });
    }

    /// <summary>
    /// The strip again, with the body left as it is: a star in All tabs changes only which tabs are on it, and
    /// building the whole panel again for that was slow enough to make the stars feel hard to click.
    /// </summary>
    public void ShowStrip(IReadOnlyList<NotchTabInfo> tabs, NotchTabInfo? visiting, bool pinned)
        => this.Replace(this.strip, this.strip = this.Strip(this.selected, tabs, visiting, this.width, pinned), this.StripRow);

    /// <summary>
    /// The handle shows where dragging can do something: the Teleprompter's window, or a list with more in it than
    /// shows. Anything else is already as tall as it needs to be.
    /// </summary>
    void ShowHandle()
    {
        if (this.handle == null)
            return;
        var list = this.List;
        this.handle.IsVisible = this.IsExact || (list != null && (list.Extra > 0 || list.MaxExtra > 0));
    }

    int BodyRow => this.stripAtBottom ? 0 : 1;

    int ControlsRow => this.stripAtBottom ? 1 : 2;

    int StripRow => this.stripAtBottom ? 2 : 0;

    /// <summary>
    /// The Teleprompter's height is exact, shorter than its script if need be: it's a window onto a long text.
    /// Every other tab's is a least: the panel is never shorter than the tab's own content, and a taller one
    /// gives the body the room left over.
    /// </summary>
    bool IsExact => this.exact;

    /// <summary>
    /// A height of its own, or none to fit the tab. With one, the body's row takes what the rest leaves; only
    /// the Teleprompter's body is put in a scroller, since nothing else is ever given less than it needs.
    /// </summary>
    void SetHeight(double? height)
    {
        this.height = height;
        var exact = height != null && this.IsExact;
        this.surface.HeightRequest = exact ? height!.Value : -1;
        this.surface.MinimumHeightRequest = -1;
        for (var row = 0; row < this.card.RowDefinitions.Count; row++)
            this.card.RowDefinitions[row].Height = row == this.BodyRow && exact ? GridLength.Star : GridLength.Auto;
        if (exact != this.bodyHost is ScrollView)
        {
            this.Host(height);
            return;
        }

        // A list grows by what the height asks for beyond the tab's own size, as far as its content goes; any
        // other tab keeps its own size, since more room would only be empty space.
        if (!exact && this.List is { } list)
        {
            list.Grow(0);
            var natural = height is { } wanted ? this.ContentHeight() : 0;
            list.Grow(height is { } target ? target - natural : 0);
        }
    }

    /// <summary>
    /// Puts the body in its row: in a scroller when the Teleprompter has an exact height, else as it is. A
    /// fitted body isn't left in a scroller, since a ScrollView doesn't hear its content change size, and a
    /// tab that grows once its data comes in would be cut off at the size it was built at.
    /// </summary>
    void Host(double? height)
    {
        if (this.bodyHost is ScrollView old)
            old.Content = null;
        View host = height != null && this.IsExact ? new ScrollView { Content = this.Body } : this.Body;
        this.Replace(this.bodyHost, host, this.BodyRow);
        this.bodyHost = host;
        this.SetHeight(height);
    }

    /// <summary>
    /// The handle: a grabber centred along the bottom edge. Dragging it sets the panel's height, between the
    /// controls and strip plus a usable body and as tall as the display allows; a double-click goes back to
    /// fitting each tab.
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
        zone.GestureRecognizers.Add(new TapGestureRecognizer { NumberOfTapsRequired = 2, Command = new Command(() => this.resizing.Reset()) });
        return zone;
    }

    void OnPan(PanUpdatedEventArgs e)
    {
        switch (e.StatusType)
        {
            case GestureStatus.Started:
                // From the height it has now, fitted or not. The body can come down to a usable size, under
                // whatever the controls, the strip and the handle take; the display and the window set the top.
                var from = this.surface.Height;
                var chrome = from - (this.bodyHost?.Height ?? 0);
                var tallest = Math.Max(from, this.resizing.Tallest());
                var list = this.List;
                // The Teleprompter's window goes from a few lines to as tall as the display allows. A list goes from
                // the tab's own size to showing everything in it, and no further.
                var bottom = list != null && !this.IsExact ? from - list.Extra : from;
                var min = this.IsExact ? Math.Min(from, chrome + MinBodyHeight) : bottom;
                var max = this.IsExact || list == null ? tallest : Math.Min(tallest, Math.Max(from, bottom + list.MaxExtra));
                this.drag = new Drag(from, min, max, Ui.Platform.PointerY(), bottom);
                this.grabber.Color = Ui.Secondary;
                this.resizing.Started();
                if (this.IsExact)
                    this.SetHeight(from);
                else
                    this.height = from;
                this.roomBelow.HeightRequest = RoomBelowWhileDragging ? max - from : 0;
                break;

            case GestureStatus.Running when this.drag is { } drag:
                var height = Math.Round(Math.Clamp(drag.From + this.Travel(drag, e), drag.Min, drag.Max));
                if (height != this.height)
                {
                    if (this.IsExact)
                    {
                        this.SetHeight(height);
                        // The tab's content follows the edge as it moves (the Teleprompter's script), rather than at the end.
                        SizedTab.Of(this.Body)?.Invoke(height - drag.From);
                    }
                    else
                    {
                        this.height = height;
                        this.List?.Grow(height - drag.Base);
                    }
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

    /// <summary>The panel's height with nothing asked of it: what the tab's content needs.</summary>
    double ContentHeight()
    {
        var minimum = this.surface.MinimumHeightRequest;
        var exact = this.surface.HeightRequest;
        this.surface.MinimumHeightRequest = -1;
        this.surface.HeightRequest = -1;
        var needs = this.surface.Measure(this.surface.Width > 0 ? this.surface.Width : this.width, Double.PositiveInfinity).Height;
        this.surface.MinimumHeightRequest = minimum;
        this.surface.HeightRequest = exact;
        return needs;
    }

    void Replace(View? old, View now, int row)
    {
        if (old != null)
            this.card.Children.Remove(old);
        this.card.Children.Add(now.At(row: row));
    }

    /// <summary>
    /// Opens a tab from the strip once the press has been drawn (see <see cref="PressShows"/>), unless the panel
    /// has folded away in the meantime: a click on a panel that's gone shouldn't open it again.
    /// </summary>
    void Choose(string tab) => this.Dispatcher.DispatchDelayed(PressShows, () =>
    {
        if (this.Handler != null)
            this.select(tab);
    });

    /// <summary>
    /// How many of the favourites the strip shows at full size in a panel this wide (see <see cref="StripFit"/>), beside All
    /// tabs, the pin and Settings, each only a symbol.
    /// </summary>
    public static int Fits(IReadOnlyList<NotchTabInfo> favourites, double width)
    {
        if (favourites.Count == 0)
            return 0;
        var button = Ui.SymbolBox(TabSymbol) + 2 * ComfortableTabInset;
        var name = favourites.Max(t => Math.Ceiling(Ui.Platform.TextWidth(t.Name, TabText, bold: true)));
        var open = 2 * (SelectedPadding + SelectedStroke) + Ui.SymbolBox(TabSymbol) + TabTextGap + name;
        return StripFit.Count(favourites.Count, width - Ui.PanelPadding - DividerWidth - 3 * button, open, button);
    }

    /// <summary>
    /// The strip: the favourites that fit, then a visiting tab (open, but not one of those), with a star to keep it when it
    /// isn't a favourite, then All tabs; the pin and Settings at the far end.
    /// </summary>
    View Strip(string selected, IReadOnlyList<NotchTabInfo> favourites, NotchTabInfo? visiting, double width, bool pinned)
    {
        var fits = Fits(favourites, width);
        var tabs = favourites.Take(fits).ToList();
        // A favourite there was no room for joins the end while it's open, as any other tab does.
        var isFavourite = visiting == null;
        visiting ??= favourites.Skip(fits).FirstOrDefault(t => t.Id == selected);
        var selectedInfo = tabs.FirstOrDefault(t => t.Id == selected);
        var allSelected = selected == NotchTabInfo.AllTabsId;
        double NameWidth(string text) => Math.Ceiling(Ui.Platform.TextWidth(text, TabText, bold: true)) + TabTextGap;
        // All tabs carries its name while that leaves the favourites full size; when it's tight (a full strip
        // and a visiting tab) it's just its symbol, unless it's the one open.
        var allLabel = NameWidth(HostTabs.AllTabs.Name);

        // Buttons share the room across the panel, less what has a fixed width (the open tab's pill, a
        // visiting tab and its star, All tabs with its name, the dividers): the more there are, the less
        // padding each gets, and only once that's down to a point (beside a visiting tab with a long name) do the
        // symbols come down.
        // The plain buttons: the favourites not open, the pin and Settings (and All tabs, when it's only a symbol).
        var others = Math.Max(1, tabs.Count - (selectedInfo != null ? 1 : 0) + 2);
        var room = width - Ui.PanelPadding;
        var size = TabSymbol;
        var inset = InsetFor(size);
        var labelAll = allSelected || inset >= ComfortableTabInset;
        if (!labelAll)
        {
            allLabel = 0;
            inset = InsetFor(size);
        }
        while (inset < MinTabInset && size > MinTabSymbol)
        {
            size--;
            inset = InsetFor(size);
        }
        inset = Math.Max(inset, 0);

        // The padding each side of a plain button at this symbol size, once the fixed parts have their room.
        double InsetFor(double symbol)
        {
            // An open pill's outline is inside its Border's measure, either side: left out, a tight strip could come out
            // wider than its room, and All tabs, last on the left, would go under the pin, which is drawn over it.
            var pill = 2 * SelectedPadding + Ui.SymbolBox(symbol);
            var open = pill + 2 * SelectedStroke;
            var fixedWidth = (selectedInfo != null ? open + NameWidth(selectedInfo.Name) : 0)
                + (visiting != null ? open + NameWidth(visiting.Name) + Ui.SymbolBox(symbol) + 2 * MinTabInset + DividerWidth : 0)
                + (allLabel > 0 ? (allSelected ? open : pill) + allLabel : 0) + (tabs.Count > 0 && visiting == null ? DividerWidth : 0);
            var plain = others + (allLabel > 0 ? 0 : 1);
            return Math.Min(MaxTabInset, Math.Floor(((room - fixedWidth) / plain - Ui.SymbolBox(symbol)) / 2));
        }

        // The pin only changes colour, since it's a switch, not a place. The others are secondary grey, not
        // tertiary: on black, tertiary was too faint to find.
        View Tab(string symbol, Action tapped, bool on, string hint, Color? onColor = null)
            => Ui.SymbolButton(symbol, tapped, size, on ? onColor ?? Ui.Text : Ui.Secondary, hint, padding: new Thickness(inset, 4));

        // A tab with its name beside the symbol.
        // The open one sits on a pill in light blue (outline, symbol and name), so the strip says where you are.
        View Named(NotchTabInfo t, bool on)
        {
            var ink = on ? Ui.Teal : Ui.Secondary;
            var label = Ui.Label(t.Name, TabText, bold: true, color: ink);
            label.VerticalOptions = LayoutOptions.Center;
            var row = new HorizontalStackLayout { Spacing = TabTextGap, Children = { Ui.Symbol(t.Symbol, size, ink), label } };
            var pill = new Border
            {
                AutomationId = t.Id,
                StrokeThickness = on ? SelectedStroke : 0,
                Stroke = on ? Ui.Teal.WithAlpha(0.6f) : Colors.Transparent,
                StrokeShape = new RoundRectangle { CornerRadius = 8 },
                BackgroundColor = on ? Ui.Raised : Colors.Transparent,
                Padding = new Thickness(SelectedPadding, 4),
                VerticalOptions = LayoutOptions.Center,
                Content = row
            };
            return pill.Pressable(() => this.Choose(t.Id));
        }

        // Light enough to show on any fill: black, a colour or frosted glass.
        View Divider() => new BoxView { Color = Ui.Secondary.WithAlpha(0.45f), WidthRequest = 1, HeightRequest = 18, Margin = new Thickness((DividerWidth - 1) / 2, 0), VerticalOptions = LayoutOptions.Center };

        // No spacing: the favourites, a visiting tab and All tabs all have to fit across.
        var left = new HorizontalStackLayout { Spacing = 0, HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Center };
        foreach (var t in tabs)
        {
            var tab = t.Id;
            left.Children.Add(tab == selected ? Named(t, on: true) : Tab(t.Symbol, () => this.Choose(tab), false, t.Name));
        }

        // Open from All tabs, not a favourite: here while it shows, outlined, with a star to keep it on the strip.
        if (visiting != null)
        {
            left.Children.Add(Divider());
            left.Children.Add(Named(visiting, on: true));
            var keep = visiting.Id;
            if (!isFavourite)
                left.Children.Add(Ui.SymbolButton("star", () => this.toggleStrip(keep), size - 2, Ui.Teal, L.KeepOnStripFormat(visiting.Name), padding: new Thickness(MinTabInset, 4)));
        }

        if (tabs.Count > 0 && visiting == null)
            left.Children.Add(Divider());
        left.Children.Add(labelAll
            ? Named(HostTabs.AllTabs, on: allSelected)
            : Tab(HostTabs.AllTabs.Symbol, () => this.Choose(NotchTabInfo.AllTabsId), false, HostTabs.AllTabs.Name));

        var right = new HorizontalStackLayout { Spacing = 0, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center };
        right.Children.Add(Tab(pinned ? "pin.fill" : "pin", this.togglePin, pinned, pinned ? L.Unpin : L.KeepOpen, Ui.Orange).Tour("panel.pin"));
        right.Children.Add(Tab("gearshape.fill", this.openSettings, false, L.Settings).Tour("panel.settings"));

        var strip = new Grid { ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)] };
        strip.Children.Add(left.Tour("panel.tabs").At(column: 0));
        strip.Children.Add(right.At(column: 1));
        return strip;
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
        this.CatchUp();
    }

    /// <summary>
    /// A tab that had nothing more to show can have some a moment later (Processes, once its first sample is
    /// in, or a list that's been added to): it gets its handle, and the height asked for, when it does.
    /// </summary>
    void CatchUp()
    {
        if (this.drag != null || this.handle is not { IsVisible: false } || this.IsExact || this.List == null)
            return;
        this.ShowHandle();
        if (this.handle.IsVisible && this.requested != null)
            this.SetHeight(this.requested);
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
