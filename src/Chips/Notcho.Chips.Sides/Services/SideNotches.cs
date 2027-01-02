using Microsoft.Maui.Controls.Shapes;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// The side notches: a lip on the left or right edge of the displays picked, which swells as the pointer nears and slides a
/// shelf out over the apps after a rest at the edge, a shortcut or a Deck key; folded away once the pointer has left and
/// nothing holds it, on Esc, or by the shortcut again. What a side holds is an <see cref="ISideShelf"/> a chip offers,
/// picked per edge in Settings ▸ Sides, so the side knows no chip.
/// </summary>
/// <remarks>
/// <para>
/// The pointer is looked at on a timer only while a side is on, slowly while it's far from every lip and often near one,
/// and the lips are drawn again only when their swelling changes: nothing moves, and nothing's drawn, while the pointer is
/// elsewhere. The arithmetic is <see cref="SideEdge"/>'s and <see cref="SideRest"/>'s.
/// </para>
/// <para>
/// No side while presentation mode is on (the lips go and an open side folds away, back as they were when it stops), nor on a
/// display a full-screen app has. Without an <see cref="ISideWindows"/> for the head (Linux) there are none, and Settings
/// doesn't offer them.
/// </para>
/// </remarks>
public sealed class SideNotches : IChipLifecycle
{
    public const string LeftKeyOwner = "SideNotch.Left";
    public const string RightKeyOwner = "SideNotch.Right";
    /// <summary>Whose Esc it is while a side is out (every key's handed on through <see cref="IGlobalKey.WatchAll"/>).</summary>
    const string EscapeOwner = "SideNotch";

    /// <summary>Get started's step for a side opened at the edge (stored once done: never renamed).</summary>
    public const string OpenedStep = "sides.opened";

    /// <summary>The pointer's looked at this often while it's near a lip or a side is out, so the lip swells smoothly.</summary>
    static readonly TimeSpan NearEvery = TimeSpan.FromMilliseconds(40);
    /// <summary>And this often while it's far from every lip.</summary>
    static readonly TimeSpan FarEvery = TimeSpan.FromMilliseconds(200);
    /// <summary>A full-screen app is looked for this often (the window list isn't read at every look at the pointer).</summary>
    static readonly TimeSpan FullScreenEvery = TimeSpan.FromSeconds(1);
    /// <summary>The displays are read again this often, beside when the system says they changed: the Dock may have moved.</summary>
    static readonly TimeSpan DisplaysEvery = TimeSpan.FromSeconds(3);
    /// <summary>How long the pointer may be away before an open side folds away.</summary>
    static readonly TimeSpan LeaveDelay = TimeSpan.FromMilliseconds(350);
    /// <summary>A display change arrives as a burst of notifications; act once it settles.</summary>
    static readonly TimeSpan ScreensSettleDelay = TimeSpan.FromMilliseconds(400);

    /// <summary>The shelf's width, in points: narrower than the panel, as a side sits beside the work.</summary>
    public const double ShelfWidth = 340;
    /// <summary>The tallest a shelf is.</summary>
    public const double ShelfHeight = 600;
    const double HeaderHeight = 30;
    const double Padding = 12;

    readonly SidesSettings settings;
    readonly ISideWindows? windows;
    readonly IReadOnlyList<ISideShelf> shelves;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly IPlatformShell shell;
    readonly IPresentationMode? presentation;
    readonly IGlobalKey? keys;
    readonly INotches notches;
    readonly SideNotchesLocalized l;
    readonly GuideMarks? guide;
    readonly Dictionary<string, SideRest> rests = [];
    IReadOnlyList<SideDisplay> displays = [];
    IReadOnlyList<SideSpot> spots = [];
    /// <summary>The lips as last drawn, by key: their swelling, so they're drawn again only when it changes.</summary>
    Dictionary<string, double> drawn = [];
    HashSet<string> fullScreen = [];
    IDispatcherTimer? timer;
    DateTimeOffset displaysAt = DateTimeOffset.MinValue;
    DateTimeOffset fullScreenAt = DateTimeOffset.MinValue;
    bool started;
    bool presenting;
    int screensToken;
    Window? window;
    ContentPage? page;
    /// <summary>The side that's out: where, its shelf's frame and what it holds; null while every side is folded away.</summary>
    (SideSpot Spot, Rect Frame, ISideShelf? Shelf)? open;
    /// <summary>When the pointer left the open side: it folds away once it's been gone <see cref="LeaveDelay"/>.</summary>
    DateTimeOffset? leftAt;
    bool held;
    bool watchingEscape;

    /// <param name="presentation">Presentation mode, where a chip gives one: no side while it's on.</param>
    /// <param name="guide">Tells Get started when a side has been opened at the edge.</param>
    public SideNotches(
        SidesSettings settings,
        IEnumerable<ISideWindows> windows,
        IEnumerable<ISideShelf> shelves,
        IDispatcher dispatcher,
        IPlatformShell shell,
        IEnumerable<IPresentationMode> presentation,
        IEnumerable<IGlobalKey> keys,
        INotches notches,
        SideNotchesLocalized l,
        TimeProvider? time = null,
        GuideMarks? guide = null)
    {
        this.settings = settings;
        this.windows = windows.FirstOrDefault();
        this.shelves = shelves.OrderBy(s => s.Order).ToList();
        this.dispatcher = dispatcher;
        this.shell = shell;
        this.presentation = presentation.FirstOrDefault();
        this.keys = keys.FirstOrDefault();
        this.notches = notches;
        this.l = l;
        this.time = time ?? TimeProvider.System;
        this.guide = guide;
    }

    /// <summary>The head can put sides on its displays.</summary>
    public bool IsSupported => this.windows != null;

    /// <summary>The shortcuts can be watched here.</summary>
    public bool CanWatchKeys => this.keys is { CanWatchShortcuts: true };

    /// <summary>A shortcut another feature has (its owner isn't <paramref name="owner"/>), so it isn't offered.</summary>
    public bool KeyTaken(string shortcut, string owner)
        => this.keys?.Watched.Any(w => w.Key != owner && KeyShortcuts.Normalise(w.Value) == KeyShortcuts.Normalise(shortcut)) == true;

    /// <summary>What the chips offer for a side, those the head can show.</summary>
    public IReadOnlyList<ISideShelf> Shelves => this.shelves.Where(s => s.IsAvailable).ToList();

    /// <summary>Every display, as the side sees them now (for Settings).</summary>
    public IReadOnlyList<SideDisplay> Displays => this.windows?.Displays() ?? [];

    /// <summary>A side is out on this edge (on any display), for the Deck's keys.</summary>
    public bool IsOpen(NotchSide side) => this.open?.Spot.Side == side;

    /// <summary>A side opened or folded away. On the main thread.</summary>
    public event EventHandler? Changed;

    public Task StartAsync(CancellationToken ct)
    {
        if (this.windows == null)
            return Task.CompletedTask;
        this.started = true;
        this.settings.Changed += (_, key) => this.dispatcher.Dispatch(() => this.SettingChanged(key));
        this.shell.ScreensChanged += (_, _) =>
        {
            var token = ++this.screensToken;
            this.dispatcher.DispatchDelayed(ScreensSettleDelay, () =>
            {
                if (token == this.screensToken)
                    this.Relayout(readDisplays: true);
            });
        };
        if (this.presentation != null)
        {
            this.presenting = this.presentation.IsOn;
            this.presentation.Changed += (_, _) => this.dispatcher.Dispatch(() =>
            {
                var on = this.presentation.IsOn;
                if (on == this.presenting)
                    return;
                this.presenting = on;
                this.Relayout(readDisplays: false);
            });
        }
        if (this.keys != null)
        {
            this.keys.Changed += this.OnKey;
            this.keys.Typed += this.OnTyped;
        }
        foreach (var shelf in this.shelves)
            shelf.Changed += (_, _) => this.dispatcher.Dispatch(() => this.ShelfChanged(shelf));
        this.WatchKeys();
        // Chips start before the app has a window of its own; the lips wait a moment, as the desktop's other windows do.
        this.dispatcher.DispatchDelayed(TimeSpan.FromSeconds(2), () => this.Relayout(readDisplays: true));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        this.keys?.Stop(LeftKeyOwner);
        this.keys?.Stop(RightKeyOwner);
        this.dispatcher.Dispatch(() =>
        {
            this.Close();
            this.timer?.Stop();
            this.windows?.ShowLips([]);
        });
        return Task.CompletedTask;
    }

    void SettingChanged(string key)
    {
        if (key is nameof(SidesSettings.SideNotchLeftKey) or nameof(SidesSettings.SideNotchRightKey))
            this.WatchKeys();
        else if (key == nameof(SidesSettings.SideNotchShelves) && this.open is { } open)
            this.Show(open.Spot, this.ShelfFor(open.Spot.Side));
        else if (key is nameof(SidesSettings.SideNotchEdges) or nameof(SidesSettings.SideNotchDisplays) or nameof(SidesSettings.SideNotchPlaces) or nameof(SidesSettings.SideNotchLip))
            this.Relayout(readDisplays: false);
    }

    /// <summary>
    /// Works out every side again (the displays read again when they may have changed), folds away one that's gone, draws
    /// the lips and starts or stops looking at the pointer.
    /// </summary>
    void Relayout(bool readDisplays)
    {
        if (this.windows == null || !this.started)
            return;
        if (readDisplays || this.displays.Count == 0)
            this.ReadDisplays();
        this.spots = this.presenting ? [] : SideEdge.Spots(this.displays, this.settings.SideNotchDisplays, this.settings.SideNotchEdges, (d, side) => this.settings.Place(d.Id, side));
        foreach (var gone in this.rests.Keys.Where(k => this.spots.All(s => s.Key != k)).ToList())
            this.rests.Remove(gone);
        if (this.open is { } open && this.spots.All(s => s.Key != open.Spot.Key))
            this.Close();
        this.drawn = [];
        this.DrawLips(this.windows.PointerPosition);
        if (this.spots.Count == 0)
        {
            this.timer?.Stop();
            return;
        }
        this.timer ??= this.MakeTimer();
        if (!this.timer.IsRunning)
            this.timer.Start();
    }

    void ReadDisplays()
    {
        this.displays = this.windows?.Displays() ?? [];
        this.displaysAt = this.time.GetUtcNow();
    }

    IDispatcherTimer MakeTimer()
    {
        var timer = this.dispatcher.CreateTimer();
        timer.Interval = FarEvery;
        timer.Tick += (_, _) => this.Look();
        return timer;
    }

    /// <summary>Each look at the pointer: the lips' swelling, a rest at an edge, and whether the open side is left.</summary>
    void Look()
    {
        if (this.windows == null || this.spots.Count == 0)
            return;
        var now = this.time.GetUtcNow();
        if (now - this.displaysAt >= DisplaysEvery)
        {
            var before = this.displays;
            this.ReadDisplays();
            if (!before.SequenceEqual(this.displays))
            {
                this.Relayout(readDisplays: false);
                return;
            }
        }
        if (now - this.fullScreenAt >= FullScreenEvery)
        {
            this.fullScreenAt = now;
            var covered = this.spots.Select(s => s.Display).Distinct().Where(this.windows.IsFullScreen).Select(d => d.Id).ToHashSet();
            if (!covered.SetEquals(this.fullScreen))
            {
                this.fullScreen = covered;
                this.drawn = [];
                if (this.open is { } shown && covered.Contains(shown.Spot.Display.Id))
                    this.Close();
            }
        }

        var pointer = this.windows.PointerPosition;
        this.DrawLips(pointer);
        var near = this.open != null || this.spots.Any(s => SideEdge.Distance(s.Display, s.Side, s.Span, pointer) < SideEdge.SwellReach * 2);
        var every = near ? NearEvery : FarEvery;
        if (this.timer != null && this.timer.Interval != every)
            this.timer.Interval = every;

        if (this.open is { } open)
        {
            this.FollowOpen(open.Spot, open.Frame, pointer, now);
            return;
        }
        var button = this.windows.IsButtonDown;
        var rest = TimeSpan.FromMilliseconds(this.settings.SideNotchRest);
        foreach (var spot in this.Live())
        {
            var atEdge = SideEdge.AtEdge(spot.Display, spot.Side, spot.Span, pointer);
            if (this.RestOf(spot).Update(atEdge, button, now, rest))
            {
                this.Open(spot, "rest");
                return;
            }
        }
    }

    /// <summary>The sides that can open now: not on a display a full-screen app has.</summary>
    IEnumerable<SideSpot> Live() => this.spots.Where(s => !this.fullScreen.Contains(s.Display.Id));

    SideRest RestOf(SideSpot spot)
    {
        if (!this.rests.TryGetValue(spot.Key, out var rest))
        {
            rest = new SideRest();
            this.rests[spot.Key] = rest;
        }
        return rest;
    }

    /// <summary>The lips as the pointer has them swollen, drawn only when one changed; none when the lip's turned off.</summary>
    void DrawLips(Point pointer)
    {
        if (this.windows == null)
            return;
        var showing = this.settings.SideNotchLip ? this.Live().ToList() : [];
        var swells = showing.ToDictionary(s => s.Key, s => this.open?.Spot.Key == s.Key ? 1 : SideEdge.Swell(s.Display, s.Side, s.Span, pointer));
        if (swells.Count == this.drawn.Count && swells.All(kv => this.drawn.TryGetValue(kv.Key, out var was) && was == kv.Value))
            return;
        this.drawn = swells;
        var colour = Ui.OpenFill.Top;
        this.windows.ShowLips(showing
            .Select(s => new SideLip(
                s.Key,
                SideEdge.Area(s.Display, s.Side, s.Span),
                SideEdge.Pill(s.Display, s.Side, s.Span, swells[s.Key]),
                colour.Red, colour.Green, colour.Blue,
                0.6 + 0.4 * swells[s.Key]))
            .ToList());
    }

    /// <summary>An open side folds away once the pointer has been off it a moment, unless its shelf holds it.</summary>
    void FollowOpen(SideSpot spot, Rect frame, Point pointer, DateTimeOffset now)
    {
        if (this.held || SideEdge.KeepsOpen(spot.Display, spot.Side, frame, pointer))
        {
            this.leftAt = null;
            return;
        }
        this.leftAt ??= now;
        if (now - this.leftAt.Value >= LeaveDelay)
            this.Close();
    }

    ISideShelf? ShelfFor(NotchSide side)
    {
        var id = this.settings.Shelf(side);
        return this.Shelves.FirstOrDefault(s => s.Id == id) ?? this.Shelves.FirstOrDefault();
    }

    /// <summary>
    /// Opens or folds away the side on an edge (a shortcut, a Deck key): the one on the display the pointer's on when it has
    /// that edge, else the first display's that does.
    /// </summary>
    public void Toggle(NotchSide side, string from)
    {
        if (this.open?.Spot.Side == side)
        {
            this.Close();
            return;
        }
        var pointer = this.windows?.PointerPosition ?? Point.Zero;
        var under = this.windows == null ? null : SideEdge.Under(this.displays, pointer);
        var spot = this.Live().Where(s => s.Side == side).OrderBy(s => s.Display.Id == under?.Id ? 0 : 1).FirstOrDefault();
        if (spot != null)
            this.Open(spot, from);
    }

    void Open(SideSpot spot, string from)
    {
        var shelf = this.ShelfFor(spot.Side);
        Usage.Action("sides.open", ("from", from), ("side", spot.Side.ToString()), ("shelf", shelf?.Id ?? "none"));
        if (from == "rest")
            this.guide?.Mark(OpenedStep);
        this.Show(spot, shelf);
        this.WatchEscape(true);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The shelf made for the side and slid out beside its lip, in the side's one window.</summary>
    void Show(SideSpot spot, ISideShelf? shelf)
    {
        if (this.windows == null)
            return;
        var frame = SideEdge.Shelf(spot.Display, spot.Side, spot.Span, new Size(ShelfWidth, ShelfHeight));
        this.open = (spot, frame, shelf);
        this.leftAt = null;
        this.held = false;
        this.drawn = [];
        var content = this.Card(spot.Side, shelf, frame);
        if (this.window == null || this.page == null)
        {
            this.page = new ContentPage { BackgroundColor = Colors.Transparent, Padding = 0, SafeAreaEdges = SafeAreaEdges.None, Content = content };
            var made = new Window(this.page) { Title = "Notcho Side", Width = frame.Width, Height = frame.Height };
            made.HandlerChanged += (_, _) =>
            {
                if (made.Handler?.PlatformView == null || made != this.window)
                    return;
                this.windows.Configure(made);
                this.Place();
            };
            this.window = made;
            Application.Current?.OpenWindow(made);
            return;
        }
        this.page.Content = content;
        ((IView)this.page).InvalidateMeasure();
        this.Place();
    }

    /// <summary>The window where the open side's shelf goes, shown; hidden when no side is out.</summary>
    void Place()
    {
        if (this.window?.Handler?.PlatformView == null || this.windows == null)
            return;
        if (this.open is not { } open)
        {
            this.windows.SetVisible(this.window, false);
            return;
        }
        this.windows.SetFrame(this.window, open.Frame);
        this.windows.SetVisible(this.window, true);
    }

    /// <summary>
    /// The shelf on a card in the panel's look, rounded on the side away from the edge, under its name; or, with nothing to
    /// hold (no chip offers a shelf here), a line saying where one's picked.
    /// </summary>
    View Card(NotchSide side, ISideShelf? shelf, Rect frame)
    {
        var inner = new Size(frame.Width - Padding * 2, frame.Height - Padding * 2 - HeaderHeight);
        View body = shelf != null
            ? shelf.Create(new SideShelfContext(inner.Width, inner.Height, this.Close, hold => this.held = hold))
            : Ui.Label(this.l.NothingToHold, 12, color: Ui.Secondary);
        var title = Ui.Label(shelf?.Name ?? this.l.Side, 13, bold: true);
        title.VerticalOptions = LayoutOptions.Center;
        var symbol = Ui.Symbol(shelf?.Symbol ?? "sidebar.left", 13, Ui.Secondary);
        symbol.VerticalOptions = LayoutOptions.Center;
        var settings = Ui.SymbolButton("gearshape.fill", () =>
        {
            this.Close();
            this.notches.OpenSettings(SidesPageId);
        }, 12, Ui.Tertiary, this.l.Settings);
        var header = new Grid
        {
            HeightRequest = HeaderHeight,
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { symbol.At(column: 0), title.At(column: 1), settings.At(column: 2) }
        };
        var radius = OperatingSystem.IsWindows() ? 8 : 16;
        var card = new Border
        {
            StrokeThickness = 0,
            // Flat against the edge it comes out of, rounded where it meets the work.
            StrokeShape = new RoundRectangle
            {
                CornerRadius = side == NotchSide.Left ? new CornerRadius(0, radius, 0, radius) : new CornerRadius(radius, 0, radius, 0)
            },
            Padding = new Thickness(Padding),
            WidthRequest = frame.Width,
            HeightRequest = frame.Height,
            Content = new Grid
            {
                RowDefinitions = [new RowDefinition(HeaderHeight), new RowDefinition(GridLength.Star)],
                Children = { header.At(row: 0), body.At(row: 1) }
            }
        };
        Ui.Paint(card, Ui.OpenFill);
        Breadcrumbs.Named(card, "sides.shelf");
        return card;
    }

    /// <summary>The Settings page's id (this chip's).</summary>
    public const string SidesPageId = "Sides";

    /// <summary>Folds the open side away, and waits for the pointer to leave the edge before a rest opens it again.</summary>
    public void Close()
    {
        if (this.open is not { } open)
            return;
        this.open = null;
        this.leftAt = null;
        this.held = false;
        this.RestOf(open.Spot).Disarm();
        this.WatchEscape(false);
        open.Shelf?.Closed();
        if (this.window != null && this.windows != null && this.window.Handler?.PlatformView != null)
            this.windows.SetVisible(this.window, false);
        // The shelf's view is let go of: it's made again for the next opening.
        if (this.page != null)
            this.page.Content = null;
        this.drawn = [];
        if (this.windows != null)
            this.DrawLips(this.windows.PointerPosition);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>What the open side holds changed: it's made again where it is.</summary>
    void ShelfChanged(ISideShelf shelf)
    {
        if (this.open is { } open && open.Shelf == shelf)
            this.Show(open.Spot, shelf);
    }

    void WatchKeys()
    {
        if (this.keys is not { CanWatchShortcuts: true } global)
            return;
        Watch(global, LeftKeyOwner, this.settings.SideNotchLeftKey);
        Watch(global, RightKeyOwner, this.settings.SideNotchRightKey);
    }

    static void Watch(IGlobalKey global, string owner, string key)
    {
        if (KeyShortcuts.Normalise(key) is { } shortcut)
            global.Watch(owner, shortcut);
        else
            global.Stop(owner);
    }

    /// <summary>Esc folds an open side away: every key is handed on while one's out (and only then), Esc among them.</summary>
    void WatchEscape(bool on)
    {
        if (this.keys == null || on == this.watchingEscape)
            return;
        this.watchingEscape = on;
        if (on)
            this.keys.WatchAll(EscapeOwner);
        else
            this.keys.StopAll(EscapeOwner);
    }

    void OnKey(object? sender, GlobalKeyEventArgs e)
    {
        if (e.Event == GlobalKeyEvent.Escape)
        {
            this.Close();
            return;
        }
        if (e.Event != GlobalKeyEvent.Down)
            return;
        if (e.Owner == LeftKeyOwner)
            this.Toggle(NotchSide.Left, "key");
        else if (e.Owner == RightKeyOwner)
            this.Toggle(NotchSide.Right, "key");
    }

    void OnTyped(object? sender, KeyStroke stroke)
    {
        if (this.open != null && stroke.Modifiers == KeyStrokeModifiers.None && String.Equals(stroke.Key, "Escape", StringComparison.OrdinalIgnoreCase))
            this.Close();
    }
}
