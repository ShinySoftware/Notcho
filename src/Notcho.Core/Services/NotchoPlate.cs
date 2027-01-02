using Shiny;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// The Notcho Plate: a bar of tiles along an edge of the screen (the bottom, above the Dock or taskbar, unless moved to
/// the top, left or right), turned on in Settings ▸ Plate and independent of the notch. Opens its window when turned on
/// and closes it when off, places it (docked on its edge, revealed at the edge, or floating), keeps windows clear of it or not, ticks it every second, builds
/// it again when what it shows changes shape, and opens a tile's tab as a desktop widget above it.
/// </summary>
/// <remarks>Without an <see cref="IPlateWindows"/> for the platform (Linux under Wayland) there's no plate, and Settings doesn't offer it.</remarks>
[Singleton]
public sealed class NotchoPlate
{
    static readonly TimeSpan TickEvery = TimeSpan.FromSeconds(1);
    /// <summary>How often the pointer is looked at while the plate is revealed at the edge.</summary>
    static readonly TimeSpan PointerEvery = TimeSpan.FromMilliseconds(80);
    /// <summary>Notifications, CI runs, the stock and the scores are asked for again this often (each service decides what's stale).</summary>
    const int SourcesEveryTicks = 60;
    /// <summary>A display change arrives as a burst of notifications; act once it settles.</summary>
    static readonly TimeSpan ScreensSettleDelay = TimeSpan.FromMilliseconds(400);

    readonly AppSettings settings;
    readonly IPlateWindows? windows;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly ChipRegistry chips;
    readonly SystemControlsService controls;
    readonly DesktopWidgets widgets;
    readonly Notches notches;
    readonly IPlatformShell shell;
    readonly IPresentationMode? presentation;
    IReadOnlyList<NotchItem> items = [];
    /// <summary>Presentation mode is on: the plate is off the desktop until it stops.</summary>
    bool presenting;

    IReadOnlyList<NotchTabInfo> available = [];
    Window? window;
    ContentPage? page;
    PlateView? view;
    string? shownKey;
    PlateScreen? screen;
    Rect? frame;
    PlateWindowMode? mode;
    IDispatcherTimer? clock;
    IDispatcherTimer? pointer;
    bool started;
    bool refreshQueued;
    bool revealed;
    bool visible;
    int ticks;
    int screensToken;
    /// <summary>When the pointer reached the reveal band, or left the plate: the delay counts from then.</summary>
    DateTimeOffset? pointerSince;

    public NotchoPlate(
        AppSettings settings,
        IEnumerable<IPlateWindows> windows,
        IDispatcher dispatcher,
        TimeProvider time,
        ChipRegistry chips,
        SystemControlsService controls,
        DesktopWidgets widgets,
        Notches notches,
        IPlatformShell shell,
        IEnumerable<IPresentationMode> presentation)
    {
        this.presentation = presentation.FirstOrDefault();
        this.settings = settings;
        this.windows = windows.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.time = time;
        this.chips = chips;
        this.controls = controls;
        this.widgets = widgets;
        this.notches = notches;
        this.shell = shell;
    }

    /// <summary>The platform can show the plate.</summary>
    public bool IsSupported => this.windows != null;

    /// <summary>Other windows can be kept clear of the plate now (a Mac needs Accessibility).</summary>
    public bool CanReserve => this.windows?.CanReserve == true;

    /// <summary>Asks for what keeping windows clear needs (Accessibility on a Mac).</summary>
    public void AskToReserve() => this.windows?.AskToReserve();

    /// <summary>The window mode in effect, which can differ from the one asked for (see <see cref="PlateLayout.Effective"/>).</summary>
    public PlateWindowMode EffectiveMode => PlateLayout.Effective(this.settings.PlateWindowMode, this.settings.PlatePosition, this.CanReserve);

    /// <summary>Opens Settings at Plate, from the plate's gear. Set by the app.</summary>
    public Action? OpenSettings { get; set; }

    /// <summary>The plate's window, while it's open (for DevFlow).</summary>
    public Window? Window => this.window;

    /// <summary>Where the plate is, while it's open (for DevFlow).</summary>
    public string Describe()
    {
        if (this.window == null)
            return "off";
        var tiles = this.view?.Tiles is Layout row ? row.Children.OfType<View>().Select(v => v.AutomationId).Where(id => id != null) : [];
        return $"on | frame {this.frame} | screen {this.screen} | mode {this.mode} (asked {this.settings.PlateWindowMode}, can reserve {this.CanReserve}) | position {this.settings.PlatePosition} | edge {this.settings.PlateEdge} | visible {this.visible} | tiles {String.Join(',', tiles)}";
    }

    /// <summary>Opens the plate when it's turned on, and follows Settings, the displays and the services from then on.</summary>
    public void Start(IReadOnlyList<NotchTabInfo> available)
    {
        if (this.started || this.windows == null)
            return;
        this.started = true;
        this.available = available;

        this.settings.Changed += (_, key) =>
        {
            if (key == nameof(AppSettings.PlateOn))
                this.Reconcile();
            else if (key is nameof(AppSettings.PlatePosition) or nameof(AppSettings.PlateEdge))
            {
                this.revealed = false;
                this.Restyle();
            }
            else if (key is nameof(AppSettings.PlateItems) or nameof(AppSettings.PlateSize) or nameof(AppSettings.PlateFill) or nameof(AppSettings.PlateTileBackgrounds)
                or nameof(AppSettings.PlateDisplay) or nameof(AppSettings.PlateWindowMode) or nameof(AppSettings.PlateHideInFullScreen) or nameof(AppSettings.StripTabs))
                this.Restyle();
            else if (key is nameof(AppSettings.StandInCameraHeight) or nameof(AppSettings.NotchExtraHeight) or nameof(AppSettings.NotchDisplays))
                // A plate along the top sits below the notch. Once the notches have followed the change themselves.
                this.dispatcher.DispatchDelayed(ScreensSettleDelay, this.Place);
        };
        this.shell.ScreensChanged += (_, _) =>
        {
            var token = ++this.screensToken;
            this.dispatcher.DispatchDelayed(ScreensSettleDelay, () =>
            {
                if (token == this.screensToken)
                    this.Place();
            });
        };
        this.windows.CanReserveChanged += (_, _) => this.dispatcher.Dispatch(this.Place);

        // What changes the plate's shape at once, rather than at the next second's tick: any item's news.
        this.items = this.chips.Items();
        foreach (var item in this.items)
            item.Changed += (_, _) => this.QueueRefresh();
        this.controls.ChangedExternally += (_, _) => this.QueueRefresh();

        if (this.presentation != null)
        {
            this.presenting = this.presentation.IsOn;
            this.presentation.Changed += (_, _) => this.dispatcher.Dispatch(() =>
            {
                var on = this.presentation.IsOn;
                if (on == this.presenting)
                    return;
                this.presenting = on;
                this.Reconcile();
            });
        }

        this.Reconcile();
    }

    /// <summary>
    /// Open while it's turned on, except in presentation mode: then it's closed (giving back the room it kept clear), so
    /// nothing of Notcho's is on a shared or projected screen, and opens again when the mode stops.
    /// </summary>
    void Reconcile()
    {
        var wanted = this.settings.PlateOn && !this.presenting;
        if (wanted && this.window == null)
            this.Open();
        else if (!wanted && this.window != null)
            this.Close();
    }

    void Open()
    {
        this.page = new ContentPage
        {
            BackgroundColor = Colors.Transparent,
            Padding = 0,
            SafeAreaEdges = SafeAreaEdges.None
        };
        var window = new Window(this.page)
        {
            Title = "Notcho Plate",
            Width = 600,
            Height = PlateLayout.Height(this.settings.PlateSize)
        };
        window.HandlerChanged += (_, _) =>
        {
            if (window.Handler?.PlatformView == null || this.window != window)
                return;
            this.windows!.Configure(window);
            this.Rebuild();
            // Again once the first layout has happened: before it the tiles have no width.
            this.dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(150), this.Place);
            this.dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(600), this.Place);
        };
        this.window = window;
        this.visible = true;
        this.revealed = false;
        Application.Current?.OpenWindow(window);

        if (this.clock == null)
        {
            this.clock = this.dispatcher.CreateTimer();
            this.clock.Interval = TickEvery;
            this.clock.Tick += (_, _) => this.Tick();
        }
        this.clock.Start();
        this.ticks = 0;
        this.RefreshSources();
    }

    void Close()
    {
        this.clock?.Stop();
        this.pointer?.Stop();
        if (this.window is { } window)
        {
            this.windows?.Release(window);
            Application.Current?.CloseWindow(window);
        }
        this.window = null;
        this.page = null;
        this.view = null;
        this.shownKey = null;
        this.frame = null;
        this.mode = null;
    }

    /// <summary>The tiles turned on, in Settings' order: only those this platform has.</summary>
    IReadOnlyList<NotchItem> Items => Shown(this.items, this.settings.PlateItems);

    /// <summary>The tiles named, in that order, once each: only those that are tiles and this platform has.</summary>
    public static IReadOnlyList<NotchItem> Shown(IReadOnlyList<NotchItem> items, IReadOnlyList<string> names) => names
        .Distinct()
        .Select(id => items.FirstOrDefault(i => i.Id == id && i.PlateSettingsOrder != null && i.IsAvailable))
        .OfType<NotchItem>()
        .ToList();

    PlateContext Context() => new(
        this.settings.PlateSize,
        this.settings.PlatePosition == PlatePosition.Floating,
        PlateLayout.IsVertical(this.settings.PlateEdge),
        this.settings.PlateFill,
        this.settings.PlateTileBackgrounds,
        this.Items,
        this.items.Where(i => i.PlateBadge).OrderBy(i => i.PlateBadgeOrder).ToList(),
        this.items.Where(i => i.PlateStandsInFor != null).ToList(),
        this.OpenTab,
        () => this.OpenSettings?.Invoke());

    /// <summary>Builds the plate again once the current burst of changes is done, if what it shows changed shape.</summary>
    void QueueRefresh()
    {
        if (this.refreshQueued || this.window == null)
            return;
        this.refreshQueued = true;
        this.dispatcher.Dispatch(() =>
        {
            this.refreshQueued = false;
            this.Refresh();
        });
    }

    void Refresh()
    {
        if (this.window?.Handler?.PlatformView == null)
            return;
        var context = this.Context();
        if (PlateView.Key(context) != this.shownKey)
            this.Rebuild(context);
    }

    /// <summary>A look or a place changed in Settings: built again whole, and placed again.</summary>
    void Restyle()
    {
        if (this.window?.Handler?.PlatformView == null)
            return;
        this.Rebuild();
    }

    void Rebuild(PlateContext? context = null)
    {
        if (this.page == null || this.window == null)
            return;
        context ??= this.Context();
        var view = PlateView.Create(context);
        this.shownKey = PlateView.Key(context);
        this.view = view;
        this.page.Content = view;
        // The AppKit head doesn't always lay out content swapped into a page already on screen: the new tiles
        // stayed unmeasured (no size at all) and the plate went blank until it was turned off and on.
        var page = this.page;
        ((IView)page).InvalidateMeasure();
        this.dispatcher.Dispatch(() =>
        {
            if (page.Content == view)
            {
                ((IView)view).InvalidateMeasure();
                ((IView)page).InvalidateMeasure();
            }
        });
        if (view.Grip is { } grip)
            this.windows!.AttachDrag(this.window, grip);
        this.Place();
        // The tiles' width is only known once they're laid out.
        this.dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(60), this.Place);
    }

    /// <summary>Sizes and places the plate on its display, at the level its mode wants, keeping windows clear or not.</summary>
    void Place()
    {
        if (this.window?.Handler?.PlatformView == null || this.view == null || this.windows == null)
            return;
        var screen = this.windows.GetScreen(this.settings.PlateDisplay);
        var position = this.settings.PlatePosition;
        var edge = this.settings.PlateEdge;
        var size = PlateLayout.SizeFor(screen, edge, this.settings.PlateSize, this.view.WantedSize);
        var saved = this.settings.PlateFloatingPositions.TryGetValue(screen.Id ?? "", out var at) ? at : (Point?)null;
        // Along the top, below the notch; the band kept clear of windows still starts at the top of the display.
        var room = edge == PlateEdge.Top ? PlateLayout.BelowNotch(screen, this.notches.ClosedHeight(screen.Id)) : screen;
        var frame = PlateLayout.Place(room, position, size.Width, size.Height, saved, edge);
        this.screen = screen;
        this.frame = frame;
        this.windows.SetFrame(this.window, frame);

        var mode = this.EffectiveMode;
        if (mode != this.mode)
            this.windows.SetMode(this.window, mode);
        this.mode = mode;
        if (mode == PlateWindowMode.KeepClear)
            this.windows.Reserve(this.window, screen, PlateLayout.ReservedBand(screen, frame, edge), edge);
        else
            this.windows.Release(this.window);

        this.UpdatePointerWatch();
        this.UpdateVisibility();
    }

    void Tick()
    {
        if (this.window == null)
            return;
        if (this.visible)
            this.view?.Tick();
        if (++this.ticks % SourcesEveryTicks == 0)
            this.RefreshSources();
        // No looking for changes here: each tile raises Changed when what it shows changes, and Settings when the tiles
        // do; the second's tick only updates what ticks in place (the clock, the readings).
        this.FollowDrag();
        this.UpdateVisibility();
    }

    /// <summary>What the tiles turned on show (notifications, CI runs, the stock, a picked game): their services decide what's stale.</summary>
    void RefreshSources()
    {
        foreach (var item in this.Items)
            item.Refresh(null);
    }

    /// <summary>A floating plate dragged by its grip: remembered where it was left, on that display.</summary>
    void FollowDrag()
    {
        if (this.settings.PlatePosition != PlatePosition.Floating || this.window == null || this.frame is not { } was || this.windows?.GetFrame(this.window) is not { } now)
            return;
        if (Math.Abs(now.X - was.X) < 1 && Math.Abs(now.Y - was.Y) < 1)
            return;
        this.frame = now;
        var key = this.screen?.Id ?? "";
        var positions = this.settings.PlateFloatingPositions.ToDictionary(kv => kv.Key, kv => kv.Value);
        positions[key] = new Point(now.X, now.Y);
        this.settings.PlateFloatingPositions = positions;
    }

    /// <summary>Shown unless a full-screen app has the display, or it's revealed at the edge and not brought up.</summary>
    void UpdateVisibility()
    {
        if (this.window == null || this.windows == null || this.screen is not { } screen)
            return;
        var fullScreen = this.settings.PlateHideInFullScreen && this.windows.IsFullScreen(screen);
        // Nothing to bring up over a full-screen app: the pointer is let be until it's gone (the clock looks every second).
        if (fullScreen)
            this.pointer?.Stop();
        else
            this.UpdatePointerWatch();
        var show = !fullScreen && (this.settings.PlatePosition != PlatePosition.Reveal || this.revealed);
        if (show == this.visible)
            return;
        this.visible = show;
        this.windows.SetVisible(this.window, show);
        if (show)
        {
            // Not built while it was hidden: caught up before it's seen.
            this.Refresh();
            this.view?.Tick();
        }
    }

    /// <summary>Revealed at the edge: the pointer is watched while the plate's open, to bring it up and send it away.</summary>
    void UpdatePointerWatch()
    {
        var watching = this.window != null && this.settings.PlatePosition == PlatePosition.Reveal;
        if (!watching)
        {
            this.pointer?.Stop();
            return;
        }
        if (this.pointer == null)
        {
            this.pointer = this.dispatcher.CreateTimer();
            this.pointer.Interval = PointerEvery;
            this.pointer.Tick += (_, _) => this.WatchPointer();
        }
        if (!this.pointer.IsRunning)
            this.pointer.Start();
    }

    void WatchPointer()
    {
        if (this.windows == null || this.screen is not { } screen || this.frame is not { } frame)
            return;
        var at = this.windows.PointerPosition;
        var now = this.time.GetUtcNow();
        if (!this.revealed)
        {
            if (!PlateLayout.Reveals(screen, frame, at, this.settings.PlateEdge))
            {
                this.pointerSince = null;
                return;
            }
            this.pointerSince ??= now;
            if (now - this.pointerSince.Value < TimeSpan.FromMilliseconds(this.settings.PlateShowDelay))
                return;
            this.pointerSince = null;
            this.revealed = true;
            this.UpdateVisibility();
            return;
        }

        if (PlateLayout.KeepsRevealed(screen, frame, at, this.settings.PlateEdge) || this.widgets.ShowsPlateWidget)
        {
            this.pointerSince = null;
            return;
        }
        this.pointerSince ??= now;
        if (now - this.pointerSince.Value < TimeSpan.FromMilliseconds(this.settings.PlateHideDelay))
            return;
        this.pointerSince = null;
        this.revealed = false;
        this.UpdateVisibility();
    }

    /// <summary>
    /// A tile was clicked: its tab's desktop widget opens beside it, on the side away from the plate's edge. A tab that can't be a widget (or a platform without
    /// widgets) opens in the notch instead, pinned.
    /// </summary>
    void OpenTab(string tab, View tile)
    {
        if (this.available.FirstOrDefault(t => t.Id == tab) is not { } info)
            return;
        if (this.screen is not { } screen || this.frame is not { } frame)
            return;
        var edge = this.settings.PlateEdge;
        var offset = Offset(tile);
        var centre = PlateLayout.IsVertical(edge) ? frame.Y + offset.Y + tile.Height / 2 : frame.X + offset.X + tile.Width / 2;
        if (!this.widgets.OpenFromPlate(info, size => PlateLayout.WidgetTopLeft(screen, centre, frame, size, edge)))
            this.notches.OpenPinned(tab);
    }

    /// <summary>How far in from the plate window's top left a view is.</summary>
    static Point Offset(View view)
    {
        var x = 0.0;
        var y = 0.0;
        Element? at = view;
        while (at is VisualElement visual and not Page)
        {
            x += visual.X;
            y += visual.Y;
            if (at is ScrollView scroll)
            {
                x -= scroll.ScrollX;
                y -= scroll.ScrollY;
            }
            at = at.Parent;
        }
        return new Point(x, y);
    }
}
