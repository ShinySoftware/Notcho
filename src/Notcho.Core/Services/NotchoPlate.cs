using Notcho.Chips.Weather; // SPIKE: host reaching into a chip
using Notcho.Chips.Timer; // SPIKE: host reaching into a chip
using Shiny;
using Notcho.Platform;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// The Notcho Plate: a bar of tiles along the bottom of the screen, above the Dock or taskbar, turned on in
/// Settings ▸ Plate and independent of the notch. Opens its window when turned on and closes it when off, places it
/// (above the Dock, revealed at the edge, or floating), keeps windows clear of it or not, ticks it every second, builds
/// it again when what it shows changes shape, and opens a tile's tab as a desktop widget above it.
/// </summary>
/// <remarks>Without an <see cref="IPlateWindows"/> for the platform (Linux) there's no plate, and Settings doesn't offer it.</remarks>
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
    readonly PeekReader reader;
    readonly INowPlayingService media;
    readonly WeatherService weather;
    readonly SportsService sports;
    readonly CountdownService countdown;
    readonly CalendarService calendar;
    readonly KeepAwakeService awake;
    readonly SystemStatsService stats;
    readonly SystemControlsService controls;
    readonly VoiceNotesService notes;
    readonly CaptureService capture;
    readonly TeleprompterService prompter;
    readonly TasksService tasks;
    readonly CodeService code;
    readonly StocksService stocks;
    readonly DesktopWidgets widgets;
    readonly Notches notches;
    readonly IPlatformShell shell;
    readonly VoiceTypingService dictation;
    readonly PlateHistory history = new();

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
        PeekReader reader,
        INowPlayingService media,
        WeatherService weather,
        SportsService sports,
        CountdownService countdown,
        CalendarService calendar,
        KeepAwakeService awake,
        SystemStatsService stats,
        SystemControlsService controls,
        VoiceNotesService notes,
        CaptureService capture,
        TeleprompterService prompter,
        TasksService tasks,
        CodeService code,
        StocksService stocks,
        DesktopWidgets widgets,
        Notches notches,
        IPlatformShell shell,
        VoiceTypingService dictation)
    {
        this.dictation = dictation;
        this.settings = settings;
        this.windows = windows.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.time = time;
        this.reader = reader;
        this.media = media;
        this.weather = weather;
        this.sports = sports;
        this.countdown = countdown;
        this.calendar = calendar;
        this.awake = awake;
        this.stats = stats;
        this.controls = controls;
        this.notes = notes;
        this.capture = capture;
        this.prompter = prompter;
        this.tasks = tasks;
        this.code = code;
        this.stocks = stocks;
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
        return $"on | frame {this.frame} | screen {this.screen} | mode {this.mode} (asked {this.settings.PlateWindowMode}, can reserve {this.CanReserve}) | position {this.settings.PlatePosition} | visible {this.visible} | tiles {String.Join(',', tiles)}";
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
            else if (key is nameof(AppSettings.PlatePosition))
            {
                this.revealed = false;
                this.Restyle();
            }
            else if (key is nameof(AppSettings.PlateItems) or nameof(AppSettings.PlateSize) or nameof(AppSettings.PlateFill) or nameof(AppSettings.PlateTileBackgrounds)
                or nameof(AppSettings.PlateDisplay) or nameof(AppSettings.PlateWindowMode) or nameof(AppSettings.PlateHideInFullScreen) or nameof(AppSettings.StripTabs))
                this.Restyle();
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

        // What changes the plate's shape at once, rather than at the next second's tick.
        void Changed(object? sender, EventArgs e) => this.QueueRefresh();
        this.media.Changed += Changed;
        this.awake.StateChanged += Changed;
        this.countdown.StateChanged += Changed;
        this.weather.Changed += Changed;
        this.sports.Changed += Changed;
        this.calendar.Changed += Changed;
        this.tasks.Changed += Changed;
        this.notes.Changed += Changed;
        this.capture.Changed += Changed;
        this.prompter.StateChanged += Changed;
        this.code.Changed += Changed;
        this.stocks.Changed += Changed;
        this.controls.ChangedExternally += (_, _) => this.QueueRefresh();
        this.dictation.Changed += Changed;

        this.Reconcile();
    }

    void Reconcile()
    {
        if (this.settings.PlateOn && this.window == null)
            this.Open();
        else if (!this.settings.PlateOn && this.window != null)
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
        this.history.Clear();
        this.stats.Begin();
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

    IReadOnlyList<PlateItem> Items => PlateItemInfo.Shown(this.settings.PlateItems)
        .Where(i => i != PlateItem.ScreenRecording || this.capture.IsAvailable)
        .ToList();

    PlateContext Context()
    {
        var items = this.Items;
        var peek = items.Select(i => PlateItemInfo.For(i).Peek).OfType<PeekItem>().ToHashSet();
        var launchers = this.settings.StripTabs
            .Select(name => this.available.FirstOrDefault(t => t.Tab.ToString() == name))
            .OfType<NotchTabInfo>()
            .ToList();
        return new PlateContext(
            this.settings.PlateSize,
            this.settings.PlatePosition == PlatePosition.Floating,
            this.settings.PlateFill,
            this.settings.PlateTileBackgrounds,
            items,
            this.reader.Read(peek),
            launchers,
            this.media,
            this.weather,
            this.sports,
            this.countdown,
            this.calendar,
            this.awake,
            this.stats,
            this.history,
            this.controls,
            this.notes,
            this.capture,
            this.prompter,
            this.tasks,
            this.time,
            this.OpenTab,
            () => this.OpenSettings?.Invoke());
    }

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
        var width = PlateLayout.Width(screen, this.view.WantedWidth);
        var height = PlateLayout.Height(this.settings.PlateSize);
        var saved = this.settings.PlateFloatingPositions.TryGetValue(screen.Id ?? "", out var at) ? at : (Point?)null;
        var frame = PlateLayout.Place(screen, position, width, height, saved);
        this.screen = screen;
        this.frame = frame;
        this.windows.SetFrame(this.window, frame);

        var mode = this.EffectiveMode;
        if (mode != this.mode)
            this.windows.SetMode(this.window, mode);
        this.mode = mode;
        if (mode == PlateWindowMode.KeepClear)
            this.windows.Reserve(this.window, screen, PlateLayout.ReservedBand(screen, frame));
        else
            this.windows.Release(this.window);

        this.UpdatePointerWatch();
        this.UpdateVisibility();
    }

    void Tick()
    {
        if (this.window == null)
            return;
        if (this.visible && this.Items.Any(i => PlateItemInfo.For(i).IsReading))
            this.history.Add(this.stats.Sample());
        if (this.visible)
            this.view?.Tick();
        if (++this.ticks % SourcesEveryTicks == 0)
            this.RefreshSources();
        // Hidden (at the edge, or under a full-screen app), it's built again as it comes back instead.
        if (this.visible)
            this.Refresh();
        this.FollowDrag();
        this.UpdateVisibility();
    }

    /// <summary>Notifications, CI runs, the stock and a picked game, while their tiles are on.</summary>
    void RefreshSources()
    {
        var items = this.Items;
        var inbox = items.Contains(PlateItem.Inbox);
        var builds = items.Contains(PlateItem.Builds);
        if (inbox || builds)
            _ = this.code.RefreshForPeekAsync(inbox, builds);
        if (items.Contains(PlateItem.Stock))
            _ = this.stocks.RefreshAsync();
        if (items.Contains(PlateItem.Sports) && this.sports.PinnedKey != null)
            _ = this.sports.RefreshAsync();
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
            if (!PlateLayout.Reveals(screen, frame, at))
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

        if (PlateLayout.KeepsRevealed(screen, frame, at) || this.widgets.ShowsPlateWidget)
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
    /// A tile was clicked: its tab's desktop widget opens above it. A tab that can't be a widget (or a platform without
    /// widgets) opens in the notch instead, pinned.
    /// </summary>
    void OpenTab(NotchTab tab, View tile)
    {
        if (this.available.FirstOrDefault(t => t.Tab == tab) is not { } info)
            return;
        if (this.screen is not { } screen || this.frame is not { } frame)
            return;
        var centre = frame.X + OffsetX(tile) + tile.Width / 2;
        if (!this.widgets.OpenFromPlate(info, size => PlateLayout.WidgetTopLeft(screen, centre, frame, size)))
            this.notches.OpenPinned(tab);
    }

    /// <summary>How far in from the plate window's left edge a view is.</summary>
    static double OffsetX(View view)
    {
        var x = 0.0;
        Element? at = view;
        while (at is VisualElement visual and not Page)
        {
            x += visual.X;
            if (at is ScrollView scroll)
                x -= scroll.ScrollX;
            at = at.Parent;
        }
        return x;
    }
}
