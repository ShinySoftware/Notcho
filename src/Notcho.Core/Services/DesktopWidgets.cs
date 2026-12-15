using Shiny;
using Microsoft.Maui.Controls.Shapes;
using Notcho.Platform;
using Notcho.Views;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>
/// The tabs shown on the desktop: a window each, turned on in Settings independently of the notch, so a
/// tab can be in the notch, on the desktop, both or neither. Each is the tab's own body on a card of the
/// open notch's colour, with a header to drag it by, built again whenever what it shows changes, and left
/// where it was put.
/// </summary>
/// <remarks>
/// Without an <see cref="IDesktopWidgetWindows"/> for the platform there are no widgets, and Settings
/// doesn't offer them.
/// </remarks>
[Singleton]
public sealed class DesktopWidgets
{
    /// <summary>The widgets sample by the second (a clock, the System tab) and refresh feeds by the minute.</summary>
    static readonly TimeSpan TickEvery = TimeSpan.FromSeconds(1);
    const int RefreshEveryTicks = 60;
    /// <summary>Where the first widget goes with no place saved, in from the work area's top left, and how far each next one steps.</summary>
    const double Inset = 40;
    const double Cascade = 32;

    readonly AppSettings settings;
    readonly TabFactory tabs;
    readonly IDesktopWidgetWindows? windows;
    readonly IDispatcher dispatcher;
    /// <summary>The widgets' button tips, in the language Notcho shows.</summary>
    readonly DesktopWidgetsLocalized l;
    readonly Dictionary<string, Widget> open = new();
    readonly IPresentationMode? presentation;
    IDispatcherTimer? timer;
    /// <summary>Presentation mode is on: every widget is off the desktop until it stops (see <see cref="Presenting"/>).</summary>
    bool presenting;
    int ticks;
    bool started;

    /// <param name="presentation">Presentation mode, where a chip gives one: the widgets step aside while it's on.</param>
    public DesktopWidgets(AppSettings settings, TabFactory tabs, IEnumerable<IDesktopWidgetWindows> windows, IDispatcher dispatcher, Notcho.Services.DesktopWidgetsLocalized l, IEnumerable<IPresentationMode> presentation)
    {
        this.presentation = presentation.FirstOrDefault();
        this.l = l;
        this.settings = settings;
        this.tabs = tabs;
        this.windows = windows.FirstOrDefault();
        this.dispatcher = dispatcher;
    }

    /// <summary>The platform can put widgets on the desktop.</summary>
    public bool IsSupported => this.windows != null;

    /// <summary>Opens Settings, from a widget's gear or a tab's "Add ... in Settings". Set by the app.</summary>
    public Action? OpenSettings { get; set; }

    /// <summary>Opens the widgets turned on in Settings, and follows Settings from then on.</summary>
    public void Start(IReadOnlyList<NotchTabInfo> available)
    {
        if (this.started || this.windows == null)
            return;
        this.started = true;
        this.Available = available;

        this.settings.Changed += (_, key) =>
        {
            if (key == nameof(AppSettings.DesktopWidgets))
                this.Reconcile();
            if (key == nameof(AppSettings.WidgetsOnTop))
            {
                foreach (var widget in this.open.Values.Where(w => !w.FromPlate))
                    widget.Layer();
            }
        };
        if (this.presentation != null)
        {
            this.presenting = this.presentation.IsOn;
            this.presentation.Changed += (_, _) => this.dispatcher.Dispatch(this.Presenting);
        }
        this.Reconcile();
    }

    /// <summary>
    /// Presentation mode started or stopped: the widgets leave the desktop while it's on, so nothing of Notcho's is on a
    /// shared or projected screen, and come back where they were when it stops. Settings isn't changed.
    /// </summary>
    void Presenting()
    {
        var on = this.presentation?.IsOn == true;
        if (on == this.presenting)
            return;
        this.presenting = on;
        this.Reconcile();
    }

    /// <summary>The tabs this platform has; only those that can be widgets are opened.</summary>
    IReadOnlyList<NotchTabInfo> Available { get; set; } = [];

    /// <summary>Opens the widgets turned on and closes the ones turned off.</summary>
    void Reconcile()
    {
        var wanted = this.Available
            .Where(t => !this.presenting && this.tabs.CanBeWidget(t.Id) && this.settings.DesktopWidgets.Contains(t.Id))
            .ToList();

        // Presenting, one opened from the plate goes too.
        foreach (var fromPlate in this.open.Where(kv => this.presenting && kv.Value.FromPlate).Select(kv => kv.Key).ToList())
            this.Close(fromPlate);
        // A widget opened from the plate isn't Settings' to close; one turned on in Settings while it's open stays, as Settings' now.
        foreach (var gone in this.open.Where(kv => !kv.Value.FromPlate && wanted.All(w => w.Id != kv.Key)).Select(kv => kv.Key).ToList())
            this.Close(gone);
        foreach (var kept in wanted.Where(w => this.open.TryGetValue(w.Id, out var widget) && widget.FromPlate))
            this.Adopt(this.open[kept.Id]);
        foreach (var info in wanted.Where(w => !this.open.ContainsKey(w.Id)))
            this.Open(info);

        this.UpdateTimer();
    }

    void Open(NotchTabInfo info)
    {
        var widget = new Widget(info, this, null);
        this.open[info.Id] = widget;
        widget.Show();
    }

    /// <summary>
    /// Opens a tab's widget from a plate tile, placed by <paramref name="place"/> from its size (above the tile).
    /// Clicking the tile again, or anywhere else, puts it away; dragged off by its header, it stays on the desktop
    /// as an ordinary widget, turned on in Settings. A tab already on the desktop just comes forward.
    /// </summary>
    /// <returns>False when the platform has no widgets, or the tab can't be one: the caller opens it in the notch instead.</returns>
    public bool OpenFromPlate(NotchTabInfo info, Func<Size, Point> place)
    {
        if (this.windows == null || this.presenting || !this.tabs.CanBeWidget(info.Id))
            return false;
        if (this.open.TryGetValue(info.Id, out var showing))
        {
            if (showing.FromPlate)
                this.Close(info.Id);
            else
                this.windows.Present(showing.Window, null);
            return true;
        }
        // The click on the tile took the keyboard from the widget it opened a moment ago, which put it away: that
        // click was to put it away, not to open it again.
        if (this.putAway is { } last && last.Tab == info.Id && DateTimeOffset.UtcNow - last.At < PutAwayGuard)
            return true;

        var widget = new Widget(info, this, place);
        this.open[info.Id] = widget;
        widget.Show();
        this.UpdateTimer();
        return true;
    }

    /// <summary>A widget opened from the plate is showing: a revealed plate stays up under it.</summary>
    public bool ShowsPlateWidget => this.open.Values.Any(w => w.FromPlate);

    /// <summary>A plate widget lost the keyboard: put away, unless it was dragged off, when it stays.</summary>
    void LostFocus(Widget widget)
    {
        if (!widget.FromPlate || !this.open.TryGetValue(widget.Tab, out var current) || current != widget)
            return;
        if (widget.WasMoved())
        {
            this.Adopt(widget);
            return;
        }
        this.putAway = (widget.Tab, DateTimeOffset.UtcNow);
        this.Close(widget.Tab);
    }

    /// <summary>A plate widget dragged off: an ordinary widget from now on, turned on in Settings where it was left.</summary>
    void Adopt(Widget widget)
    {
        widget.Keep();
        widget.Layer();
        this.SavePosition(widget);
        var name = widget.Tab;
        if (!this.settings.DesktopWidgets.Contains(name))
            this.settings.DesktopWidgets = this.settings.DesktopWidgets.Append(name).ToList();
    }

    /// <summary>Whether a widget is pinned over app windows (see <see cref="AppSettings.WidgetsOnTop"/>).</summary>
    bool IsOnTop(string tab) => this.settings.WidgetsOnTop.Contains(tab);

    /// <summary>Pins a widget over app windows, or puts it back behind them, from the pin on its header.</summary>
    void ToggleOnTop(string tab)
        => this.settings.WidgetsOnTop = this.IsOnTop(tab)
            ? this.settings.WidgetsOnTop.Where(t => t != tab).ToList()
            : this.settings.WidgetsOnTop.Append(tab).ToList();

    /// <summary>A click this soon after a plate widget was put away was the click that put it away.</summary>
    static readonly TimeSpan PutAwayGuard = TimeSpan.FromMilliseconds(400);
    (string Tab, DateTimeOffset At)? putAway;

    void Close(string tab)
    {
        if (!this.open.Remove(tab, out var widget))
            return;
        this.SavePosition(widget);
        widget.Dispose();
    }

    /// <summary>Takes a widget off the desktop from its own close button: the same as turning it off in Settings.</summary>
    void TurnOff(string tab)
    {
        // One opened from the plate isn't in Settings, so turning it off there wouldn't close it: it's put away here.
        if (this.open.TryGetValue(tab, out var widget) && widget.FromPlate)
        {
            this.Close(tab);
            this.UpdateTimer();
            return;
        }
        this.settings.DesktopWidgets = this.settings.DesktopWidgets.Where(t => t != tab.ToString()).ToList();
    }

    void UpdateTimer()
    {
        if (this.open.Count == 0)
        {
            this.timer?.Stop();
            return;
        }
        if (this.timer == null)
        {
            this.timer = this.dispatcher.CreateTimer();
            this.timer.Interval = TickEvery;
            this.timer.Tick += (_, _) => this.Tick();
        }
        if (!this.timer.IsRunning)
            this.timer.Start();
    }

    void Tick()
    {
        var refresh = this.ticks++ % RefreshEveryTicks == 0;
        foreach (var widget in this.open.Values.ToList())
        {
            widget.Tick();
            if (refresh)
                this.tabs.Refresh(widget.Tab);
            if (widget.FromPlate && widget.WasMoved())
                this.Adopt(widget);
            this.SavePosition(widget);
        }
    }

    /// <summary>Remembers where a widget is, when it has moved: dragged there by its header.</summary>
    void SavePosition(Widget widget)
    {
        if (widget.FromPlate || this.windows?.GetPosition(widget.Window) is not { } at)
            return;
        var key = widget.Tab;
        var saved = this.settings.WidgetPositions;
        if (saved.TryGetValue(key, out var was) && Math.Abs(was.X - at.X) < 1 && Math.Abs(was.Y - at.Y) < 1)
            return;
        var positions = saved.ToDictionary(kv => kv.Key, kv => kv.Value);
        positions[key] = at;
        this.settings.WidgetPositions = positions;
    }

    /// <summary>Where a widget opens: where it was left, or stepped down from the work area's top left.</summary>
    Point PlaceFor(string tab)
    {
        if (this.settings.WidgetPositions.TryGetValue(tab.ToString(), out var saved))
            return saved;
        var area = this.windows!.WorkArea;
        var step = Cascade * (this.open.Count - 1);
        return new Point(area.X + Inset + step, area.Y + Inset + step);
    }

    /// <summary>One widget: its window, the tab's body in it, and what rebuilds it.</summary>
    sealed class Widget : IDisposable
    {
        const double CardRadius = 22;
        const double HeaderSymbol = 13;

        readonly DesktopWidgets owner;
        readonly NotchTabInfo info;
        readonly Border card;
        readonly Grid layout;
        readonly IDisposable watch;
        /// <summary>Holds the pin, drawn again as it's pinned and unpinned.</summary>
        readonly ContentView pin = new() { VerticalOptions = LayoutOptions.Center };
        /// <summary>Places a plate widget from its size; null for one Settings turned on, which opens where it was left.</summary>
        Func<Size, Point>? place;
        /// <summary>Where a plate widget was last put, to tell a drag from it.</summary>
        Point? placed;
        View body;
        bool rebuildQueued;
        bool disposed;

        public Widget(NotchTabInfo info, DesktopWidgets owner, Func<Size, Point>? place)
        {
            this.owner = owner;
            this.info = info;
            this.place = place;

            this.DrawPin();
            var handle = this.Header(out var buttons);
            var header = new Grid
            {
                ColumnSpacing = 6,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                Children = { handle.At(column: 0), buttons.At(column: 1) }
            };

            this.body = this.Build();
            this.layout = new Grid
            {
                RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)],
                RowSpacing = 8,
                Children = { header.At(row: 0), this.body.At(row: 1) }
            };
            this.card = new Border
            {
                StrokeThickness = 0,
                // Windows rounds the window itself, to its own radius: a rounder card inside it left the backdrop showing at the corners.
                StrokeShape = new RoundRectangle { CornerRadius = OperatingSystem.IsWindows() ? 0 : CardRadius },
                WidthRequest = Ui.PanelWidth,
                Padding = new Thickness(Ui.PanelPadding / 2, 10, Ui.PanelPadding / 2, 16),
                VerticalOptions = LayoutOptions.Start,
                Content = this.layout
            };
            Ui.Paint(this.card, Ui.OpenFill);

            // A stack lays the card out at its own height, whatever the window's, so the window can follow it.
            // No room kept for a title bar: the window has none to show, though AppKit still reports one.
            var page = new ContentPage
            {
                BackgroundColor = Colors.Transparent,
                Padding = 0,
                SafeAreaEdges = SafeAreaEdges.None,
                Content = new VerticalStackLayout { SafeAreaEdges = SafeAreaEdges.None, Children = { this.card } }
            };
            this.Window = new Window(page)
            {
                Title = $"Notcho {info.Name}",
                Width = Ui.PanelWidth,
                Height = 200
            };
            this.card.SizeChanged += (_, _) => this.Fit();
            this.Window.HandlerChanged += (_, _) =>
            {
                if (this.Window.Handler?.PlatformView == null || this.disposed)
                    return;
                owner.windows!.Configure(this.Window, handle);
                if (this.place == null)
                {
                    owner.windows.SetPosition(this.Window, owner.PlaceFor(info.Id));
                    this.Layer();
                }
                this.Fit();
                if (this.place != null)
                    owner.windows.Present(this.Window, () => owner.LostFocus(this));
                // Again once the first layout has happened: before it the card has no height, and nothing
                // else would size the window if the card's size never changes after that.
                owner.dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(150), this.Fit);
                owner.dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(600), this.Fit);
            };
            this.watch = owner.tabs.Watch(info.Id, this.QueueRebuild);
        }

        public string Tab => this.info.Id;

        /// <summary>Opened from the plate, and not dragged off yet.</summary>
        public bool FromPlate => this.place != null;

        /// <summary>No longer the plate's: it stays where it is.</summary>
        public void Keep()
        {
            this.place = null;
            this.placed = null;
        }

        /// <summary>A plate widget has been dragged from where it was put.</summary>
        public bool WasMoved()
            => this.placed is { } at && this.owner.windows!.GetPosition(this.Window) is { } now && (Math.Abs(now.X - at.X) > 3 || Math.Abs(now.Y - at.Y) > 3);

        public Window Window { get; }

        public void Show() => Application.Current?.OpenWindow(this.Window);

        public void Tick() => (this.body as ILiveView)?.Tick();

        /// <summary>
        /// Puts the widget over app windows when it's pinned, or behind them, and draws its pin to match. One opened from
        /// the plate is over them anyway, until it's put away or dragged off.
        /// </summary>
        void DrawPin()
        {
            var onTop = this.owner.IsOnTop(this.info.Id);
            this.pin.Content = Ui.SymbolButton(onTop ? "pin.fill" : "pin", () => this.owner.ToggleOnTop(this.info.Id), 10, onTop ? Ui.Yellow : Ui.Tertiary,
                onTop ? this.owner.l.PutBehind : this.owner.l.KeepOnTop, padding: new Thickness(5), id: $"Widget{this.info.Id}-OnTop");
        }

        public void Layer()
        {
            this.DrawPin();
            if (this.FromPlate || this.Window.Handler?.PlatformView == null)
                return;
            if (this.owner.IsOnTop(this.info.Id))
                this.owner.windows!.Float(this.Window);
            else
                this.owner.windows!.Rest(this.Window);
        }

        /// <summary>The tab icon and name: what the widget is dragged by.</summary>
        View Header(out View buttons)
        {
            var title = Ui.Label(this.info.Name, 12, bold: true, color: Ui.Secondary);
            title.VerticalOptions = LayoutOptions.Center;
            var handle = new HorizontalStackLayout
            {
                Spacing = 6,
                BackgroundColor = Colors.Transparent,
                VerticalOptions = LayoutOptions.Center,
                Children = { Ui.Symbol(this.info.Symbol, HeaderSymbol, Ui.Secondary), title }
            };

            buttons = new HorizontalStackLayout
            {
                Spacing = 2,
                VerticalOptions = LayoutOptions.Center,
                Children =
                {
                    this.pin,
                    Ui.SymbolButton("gearshape.fill", () => this.owner.OpenSettings?.Invoke(), 11, Ui.Tertiary, this.owner.l.Settings, padding: new Thickness(5)),
                    Ui.SymbolButton("xmark", () => this.owner.TurnOff(this.info.Id), 10, Ui.Tertiary, this.owner.l.TakeOff, padding: new Thickness(5))
                }
            };
            // The whole width of the header is dragged by, not just the words in it.
            return new Grid { BackgroundColor = Colors.Transparent, Children = { handle } };
        }

        View Build() => this.owner.tabs.Build(this.info.Id, new TabHost(() => this.owner.OpenSettings?.Invoke(), this.QueueRebuild, () => { }));

        /// <summary>Builds the body again once the current burst of changes is done.</summary>
        void QueueRebuild()
        {
            if (this.rebuildQueued || this.disposed)
                return;
            this.rebuildQueued = true;
            this.owner.dispatcher.Dispatch(() =>
            {
                this.rebuildQueued = false;
                if (this.disposed)
                    return;
                var old = this.body;
                this.body = this.Build();
                this.layout.Children.Remove(old);
                this.layout.Children.Add(this.body.At(row: 1));
                (old as IDisposable)?.Dispose();
                // A taller (or shorter) body: the card's laid-out size can't say, as it follows the window.
                this.owner.dispatcher.Dispatch(this.Fit);
            });
        }

        /// <summary>Sizes the window to the card.</summary>
        void Fit()
        {
            if (this.disposed || this.Window.Handler?.PlatformView == null)
                return;
            // The card's own height, measured: laid out, it's only ever as tall as the window already is, so
            // sizing the window to that would never let it grow.
            var height = this.card.Measure(Ui.PanelWidth, double.PositiveInfinity).Height;
            if (height <= 0)
                return;
            // Down to the card's bottom edge, wherever it starts: AppKit keeps room for the hidden title bar
            // above the page whatever the page asks (see-through), so the window is that much taller.
            var top = Math.Max(Math.Max(0, this.card.Y), this.owner.windows!.TopInset(this.Window));
            var size = new Size(Ui.PanelWidth, Math.Ceiling(top + height));
            if (Math.Abs(this.Window.Height - size.Height) >= 1)
                this.owner.windows.SetSize(this.Window, size);
            // From the plate: placed above its tile, again for each new size, until it's dragged off.
            if (this.place != null && !this.WasMoved())
            {
                var at = this.place(size);
                this.owner.windows.SetPosition(this.Window, at);
                this.placed = this.owner.windows.GetPosition(this.Window) ?? at;
            }
        }

        public void Dispose()
        {
            if (this.disposed)
                return;
            this.disposed = true;
            this.watch.Dispose();
            (this.body as IDisposable)?.Dispose();
            Application.Current?.CloseWindow(this.Window);
        }
    }
}
