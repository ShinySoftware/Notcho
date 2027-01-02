using Microsoft.Maui.Controls.Shapes;
using Shiny.Maui.Controls.Desktop.FileDrop;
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
/// display a full-screen app has. Without an <see cref="ISideWindows"/> for the head (Linux under Wayland) there are none, and Settings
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
    readonly IReadOnlyList<ISideShelfSource> sources;
    /// <summary>The shelves whose Changed is listened to: a source's come and go.</summary>
    readonly HashSet<ISideShelf> heard = [];
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly IPlatformShell shell;
    readonly IPresentationMode? presentation;
    readonly IGlobalKey? keys;
    readonly INotches notches;
    readonly SideNotchesLocalized l;
    readonly GuideMarks? guide;
    readonly IFileDropService? fileDrop;
    readonly IFileDrag? drag;
    readonly SidePeeks? peeks;
    /// <summary>The open card allowed the keyboard (its shelf has keys), so it's let go of as the side folds or is made again.</summary>
    View? typing;
    readonly Dictionary<string, SideRest> rests = [];
    /// <summary>Drags are noted (<see cref="IFileDrag.Watch"/>) while a side that's on holds a shelf taking files.</summary>
    bool watchingDrags;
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
    /// <summary>The side that's out: where, which half of a split lip, its shelf's frame and what it holds; null while every side is folded away.</summary>
    (SideSpot Spot, SideHalf Half, Rect Frame, ISideShelf? Shelf)? open;
    /// <summary>The open shelf's view, ticked every second when it's live.</summary>
    View? body;
    IDispatcherTimer? ticker;
    /// <summary>When the pointer left the open side: it folds away once it's been gone <see cref="LeaveDelay"/>.</summary>
    DateTimeOffset? leftAt;
    bool held;
    bool watchingEscape;
    /// <summary>Counts foldings, so one finishing after the side opened again leaves its window alone.</summary>
    int folding;

    /// <param name="presentation">Presentation mode, where a chip gives one: no side while it's on.</param>
    /// <param name="guide">Tells Get started when a side has been opened at the edge.</param>
    public SideNotches(
        SidesSettings settings,
        IEnumerable<ISideWindows> windows,
        IEnumerable<ISideShelf> shelves,
        IEnumerable<ISideShelfSource> sources,
        IDispatcher dispatcher,
        IPlatformShell shell,
        IEnumerable<IPresentationMode> presentation,
        IEnumerable<IGlobalKey> keys,
        INotches notches,
        SideNotchesLocalized l,
        IEnumerable<IFileDropService> fileDrop,
        IEnumerable<IFileDrag> drags,
        TimeProvider? time = null,
        GuideMarks? guide = null,
        SidePeeks? peeks = null)
    {
        this.settings = settings;
        this.windows = windows.FirstOrDefault();
        this.shelves = shelves.ToList();
        this.sources = sources.ToList();
        this.dispatcher = dispatcher;
        this.shell = shell;
        this.presentation = presentation.FirstOrDefault();
        this.keys = keys.FirstOrDefault();
        this.notches = notches;
        this.l = l;
        this.fileDrop = fileDrop.FirstOrDefault();
        this.drag = drags.FirstOrDefault();
        this.time = time ?? TimeProvider.System;
        this.guide = guide;
        this.peeks = peeks;
    }

    /// <summary>The head can put sides on its displays.</summary>
    public bool IsSupported => this.windows != null;

    /// <summary>The shortcuts can be watched here.</summary>
    public bool CanWatchKeys => this.keys is { CanWatchShortcuts: true };

    /// <summary>A shortcut another feature has (its owner isn't <paramref name="owner"/>), so it isn't offered.</summary>
    public bool KeyTaken(string shortcut, string owner)
        => this.keys?.Watched.Any(w => w.Key != owner && KeyShortcuts.Normalise(w.Value) == KeyShortcuts.Normalise(shortcut)) == true;

    /// <summary>What the chips offer for a side, those the head can show.</summary>
    public IReadOnlyList<ISideShelf> Shelves
    {
        get
        {
            var all = this.shelves.Concat(this.sources.SelectMany(s => s.Shelves)).Where(s => s.IsAvailable).OrderBy(s => s.Order).ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (this.started)
            {
                foreach (var shelf in all.Where(this.heard.Add))
                    shelf.Changed += (_, _) => this.dispatcher.Dispatch(() => this.ShelfChanged(shelf));
            }
            return all;
        }
    }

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
        this.WatchKeys();
        if (this.fileDrop != null)
            this.fileDrop.Dropped += (_, e) => this.dispatcher.Dispatch(() => this.Dropped(e));
        if (this.peeks != null)
            this.peeks.Asked += (_, shelfId) => this.Peek(shelfId);
        // Every shelf offered now is listened to; one a source adds later is as it's first offered.
        _ = this.Shelves;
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
            if (this.watchingDrags)
            {
                this.watchingDrags = false;
                this.drag?.Watch(false);
            }
        });
        return Task.CompletedTask;
    }

    void SettingChanged(string key)
    {
        if (key is nameof(SidesSettings.SideNotchLeftKey) or nameof(SidesSettings.SideNotchRightKey))
            this.WatchKeys();
        else if (key == nameof(SidesSettings.SideNotchShelves))
        {
            this.drawn = [];
            this.WatchDrags();
            if (this.open is { } open)
                this.Show(open.Spot, open.Half, this.ShelfFor(open.Spot.Side, open.Half));
            else if (this.windows != null)
                this.DrawLips(this.windows.PointerPosition);
        }
        else if (key is nameof(SidesSettings.SideNotchEdges) or nameof(SidesSettings.SideNotchDisplays) or nameof(SidesSettings.SideNotchPlaces) or nameof(SidesSettings.SideNotchLip) or nameof(SidesSettings.SideNotchLook))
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
        this.WatchDrags();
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
            var half = this.settings.IsSplit(spot.Side) ? SideEdge.Half(spot.Span, pointer.Y) : SideHalf.Top;
            // A button held is a window dragged to Snap's half, and no rest; unless it's files carried to a shelf that takes them.
            var carrying = button && atEdge && this.CarriesFiles(spot.Side, half);
            if (this.RestOf(spot).Update(atEdge, button && !carrying, now, rest))
            {
                this.Open(spot, half, carrying ? "drag" : "rest");
                return;
            }
        }
    }

    /// <summary>Files are being dragged, and the shelf at this edge (and half) takes them.</summary>
    bool CarriesFiles(NotchSide side, SideHalf half)
        => this.watchingDrags && this.ShelfFor(side, half) is { TakesFiles: true } && this.drag?.Dragged().Count > 0;

    /// <summary>Notes drags while a side that's on holds a shelf that takes files, and only then.</summary>
    void WatchDrags()
    {
        if (this.drag == null)
            return;
        var want = this.Live().Any(s => this.ShelfFor(s.Side, SideHalf.Top) is { TakesFiles: true } || (this.settings.IsSplit(s.Side) && this.ShelfFor(s.Side, SideHalf.Bottom) is { TakesFiles: true }));
        if (want == this.watchingDrags)
            return;
        this.watchingDrags = want;
        this.drag.Watch(want);
    }

    /// <summary>Files dropped on the open side's window go to its shelf, when it takes them.</summary>
    void Dropped(FileDropEventArgs e)
    {
        if (this.window == null || e.Window != this.window || this.open is not { Shelf: { TakesFiles: true } shelf })
            return;
        var paths = e.Files.Select(f => f.FullPath).OfType<string>().ToList();
        if (paths.Count == 0)
            return;
        shelf.Drop(paths);
        Usage.Action("sides.drop", ("shelf", shelf.Id), ("files", paths.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)));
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

    /// <summary>
    /// The lips as the pointer has them swollen, drawn only when one changed; none when the lip's turned off. An edge with
    /// two shelves has a pill for each half, each swelling on its own.
    /// </summary>
    void DrawLips(Point pointer)
    {
        if (this.windows == null)
            return;
        var showing = this.settings.SideNotchLip ? this.Live().ToList() : [];
        var pills = showing
            .SelectMany(s => this.settings.IsSplit(s.Side)
                ? [(Spot: s, Half: (SideHalf?)SideHalf.Top, Span: SideEdge.HalfOf(s.Span, SideHalf.Top)), (Spot: s, Half: (SideHalf?)SideHalf.Bottom, Span: SideEdge.HalfOf(s.Span, SideHalf.Bottom))]
                : new[] { (Spot: s, Half: (SideHalf?)null, Span: s.Span) })
            .Select(p => (p.Spot, p.Span, Key: p.Half is { } half ? $"{p.Spot.Key}|{half}" : p.Spot.Key,
                Swell: this.open is { } o && o.Spot.Key == p.Spot.Key && (p.Half == null || p.Half == o.Half) ? 1 : SideEdge.Swell(p.Spot.Display, p.Spot.Side, p.Span, pointer)))
            .ToList();
        var swells = pills.ToDictionary(p => p.Key, p => p.Swell);
        if (swells.Count == this.drawn.Count && swells.All(kv => this.drawn.TryGetValue(kv.Key, out var was) && was == kv.Value))
            return;
        this.drawn = swells;
        var colour = LipColour(this.settings.Look);
        this.windows.ShowLips(pills
            .Select(p => new SideLip(
                p.Key,
                SideEdge.Area(p.Spot.Display, p.Spot.Side, p.Span),
                SideEdge.Pill(p.Spot.Display, p.Spot.Side, p.Span, p.Swell),
                colour.Red, colour.Green, colour.Blue,
                0.6 + 0.4 * p.Swell))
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

    ISideShelf? ShelfFor(NotchSide side, SideHalf half)
    {
        var id = this.settings.Shelf(side, half);
        var offered = this.Shelves;
        return offered.FirstOrDefault(s => s.Id == id) ?? offered.FirstOrDefault();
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
        if (spot == null)
            return;
        this.Open(spot, SideHalf.Top, from);
        // A shortcut's side takes the keyboard for its shelf at once, as the key at the edge's does.
        if (from == "key" && this.typing != null)
            Ui.Platform.TakeKeyboard(this.typing);
    }

    /// <summary>
    /// Opens or folds away the side whose edge the pointer is at or near (within <see cref="SideEdge.SwellReach"/> of its
    /// lip, where it swells): a key tapped there, so a side is reached at once, and where Keyboard and Mouse would cross before
    /// a rest could count. Opened by a key, its shelf has the keyboard at once when it takes keys. False when no side is there.
    /// </summary>
    public bool ToggleHere(string from)
    {
        if (this.windows == null)
            return false;
        if (this.open != null)
        {
            this.Close();
            return true;
        }
        var pointer = this.windows.PointerPosition;
        var spot = this.Live()
            .Select(s => (Spot: s, Distance: SideEdge.Distance(s.Display, s.Side, s.Span, pointer)))
            .Where(s => s.Distance < SideEdge.SwellReach)
            .OrderBy(s => s.Distance)
            .Select(s => s.Spot)
            .FirstOrDefault();
        if (spot == null)
            return false;
        var half = this.settings.IsSplit(spot.Side) ? SideEdge.Half(spot.Span, pointer.Y) : SideHalf.Top;
        this.Open(spot, half, from);
        if (this.typing != null)
            Ui.Platform.TakeKeyboard(this.typing);
        return true;
    }

    /// <summary>
    /// A shelf asked to peek out (something landed): the side holding it slides out, and folds away after
    /// <see cref="SidePeeks.For"/> unless the pointer comes onto it. Only while no side is out, on the pointer's display first.
    /// </summary>
    void Peek(string shelfId)
    {
        if (this.windows == null || this.open != null)
            return;
        var pointer = this.windows.PointerPosition;
        var under = SideEdge.Under(this.displays, pointer);
        var found = this.Live()
            .OrderBy(s => s.Display.Id == under?.Id ? 0 : 1)
            .SelectMany(s => new[] { (Spot: s, Half: SideHalf.Top), (Spot: s, Half: SideHalf.Bottom) }.Where(h => h.Half == SideHalf.Top || this.settings.IsSplit(s.Side)))
            .FirstOrDefault(h => this.ShelfFor(h.Spot.Side, h.Half)?.Id == shelfId);
        if (found.Spot == null)
            return;
        Usage.Action("sides.peek", ("shelf", shelfId));
        this.Show(found.Spot, found.Half, this.ShelfFor(found.Spot.Side, found.Half), pour: true);
        // Counted as gone from the start, so it folds after the peek's time unless the pointer arrives.
        this.leftAt = this.time.GetUtcNow() + SidePeeks.For - LeaveDelay;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    void Open(SideSpot spot, SideHalf half, string from)
    {
        var shelf = this.ShelfFor(spot.Side, half);
        Usage.Action("sides.open", ("from", from), ("side", spot.Side.ToString()), ("shelf", shelf?.Id ?? "none"));
        if (from == "rest")
            this.guide?.Mark(OpenedStep);
        this.Show(spot, half, shelf, pour: true);
        this.WatchEscape(true);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The shelf made for the side and slid out beside its lip, in the side's one window.</summary>
    /// <param name="pour">It's opening, not being made again: it pours out of its lip (see <see cref="SideMotion"/>).</param>
    void Show(SideSpot spot, SideHalf half, ISideShelf? shelf, bool pour = false)
    {
        if (this.windows == null)
            return;
        // The shelf before, if another, is done with.
        if (this.open is { Shelf: { } before } && before != shelf)
            before.Closed();
        var span = this.settings.IsSplit(spot.Side) ? SideEdge.HalfOf(spot.Span, half) : spot.Span;
        var frame = SideEdge.Shelf(spot.Display, spot.Side, span, new Size(ShelfWidth, ShelfHeight));
        this.open = (spot, half, frame, shelf);
        this.Tick(true);
        this.leftAt = null;
        this.held = false;
        this.drawn = [];
        var content = this.Card(spot.Side, shelf, frame);
        this.LetType(shelf is { TakesKeys: true } ? content : null);
        this.folding++;
        if (pour)
            this.Pour(content, spot.Side, Math.Clamp(((span.From + span.To) / 2 - frame.Y) / frame.Height, 0, 1));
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
            ? shelf.Create(new SideShelfContext(inner.Width, inner.Height, this.Close, hold => this.held = hold, this.notches.OpenPinned))
            : Ui.Label(this.l.NothingToHold, 12, color: Ui.Secondary);
        this.body = body;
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
        Ui.Paint(card, this.settings.Look);
        Breadcrumbs.Named(card, "sides.shelf");
        return card;
    }

    /// <summary>
    /// The card whose shelf has keys may take the keyboard, and its keys go to the shelf; the one before is let go of. The
    /// window takes it only once clicked, or at once when the side was opened by a key (<see cref="ToggleHere"/>), and
    /// gives it back to the app before as the side folds away.
    /// </summary>
    void LetType(View? card)
    {
        var before = this.typing;
        this.typing = card;
        if (card != null)
        {
            Ui.Platform.AllowTyping(card, true);
            Ui.Platform.TrackKeys(card, name => this.open?.Shelf is { TakesKeys: true } shelf && shelf.Key(name));
        }
        if (before != null && before != card)
            Ui.Platform.AllowTyping(before, false);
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
        this.Tick(false);
        this.LetType(null);
        this.body = null;
        open.Shelf?.Closed();
        this.FoldAway();
        this.drawn = [];
        if (this.windows != null)
            this.DrawLips(this.windows.PointerPosition);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The card pours out of its lip: tall first from the lip's height, then out from the edge, its rows dripping in after,
    /// all from <see cref="SideMotion"/>, set for each frame only while it moves. At once where the system asks for less motion.
    /// </summary>
    void Pour(View card, NotchSide side, double anchorY)
    {
        if (Ui.Platform.PrefersReducedMotion)
            return;
        card.AnchorX = side == NotchSide.Left ? 0 : 1;
        card.AnchorY = anchorY;
        var rows = MotionKit.Rows(this.body);
        var whole = SideMotion.Rows.TotalMilliseconds;
        var open = SideMotion.Open.TotalMilliseconds;
        void Set(double v)
        {
            var frame = SideMotion.At(v * whole / open);
            card.ScaleY = frame.Height;
            card.ScaleX = frame.Width;
            card.Opacity = frame.Opacity;
            for (var i = 0; i < rows.Count; i++)
            {
                var row = SideMotion.Row(v, i);
                rows[i].Opacity = row.Opacity;
                rows[i].TranslationY = -row.Offset;
            }
        }
        Set(0);
        new Animation(Set, 0, 1).Commit(card, MotionName, 16, (uint)whole, Easing.Linear, (_, _) => Set(1));
    }

    /// <summary>
    /// The open card folds back into its lip, the pour backwards, and then the window hides and the shelf's view is let go of
    /// (it's made again for the next opening); at once where the system asks for less motion. A side opened again meanwhile
    /// keeps its window.
    /// </summary>
    void FoldAway()
    {
        var token = ++this.folding;
        void Hide()
        {
            if (token != this.folding || this.open != null)
                return;
            if (this.window != null && this.windows != null && this.window.Handler?.PlatformView != null)
                this.windows.SetVisible(this.window, false);
            if (this.page != null)
                this.page.Content = null;
        }
        if (this.page?.Content is not View card || Ui.Platform.PrefersReducedMotion || this.window?.Handler?.PlatformView == null)
        {
            Hide();
            return;
        }
        card.AbortAnimation(MotionName);
        new Animation(v =>
        {
            var frame = SideMotion.Folding(v);
            card.ScaleY = frame.Height;
            card.ScaleX = frame.Width;
            card.Opacity = frame.Opacity;
        }, 0, 1).Commit(card, MotionName, 16, (uint)SideMotion.Fold.TotalMilliseconds, Easing.Linear, (_, _) => Hide());
    }

    const string MotionName = "sides.motion";

    /// <summary>
    /// The lip's colour in the side's look: a solid's own colour, and a glass's tint made solid (a lip is too thin to see
    /// through), its darkest a raised grey so it's seen on a dark desktop.
    /// </summary>
    static Color LipColour(NotchFill look)
    {
        var painted = look.For(Ui.Platform.CanFrost, Ui.Platform.CanLiquidGlass);
        var colour = painted.Kind is NotchFillKind.Glass or NotchFillKind.LiquidGlass ? painted.From.WithAlpha(1) : painted.Top.WithAlpha(1);
        return colour.GetLuminosity() < 0.1f ? Ui.Raised : colour;
    }

    /// <summary>What the open side holds changed: it's made again where it is.</summary>
    void ShelfChanged(ISideShelf shelf)
    {
        if (this.open is { } open && open.Shelf == shelf)
            this.Show(open.Spot, open.Half, shelf);
    }

    /// <summary>
    /// Ticks the open shelf every second while one's out, when it's live (the readings, a tab that samples by the second),
    /// as the panel ticks its tab; nothing ticks while every side is folded away.
    /// </summary>
    void Tick(bool on)
    {
        if (!on)
        {
            this.ticker?.Stop();
            return;
        }
        if (this.ticker == null)
        {
            this.ticker = this.dispatcher.CreateTimer();
            this.ticker.Interval = TimeSpan.FromSeconds(1);
            this.ticker.Tick += (_, _) => Live(this.body)?.Tick();
        }
        if (!this.ticker.IsRunning)
            this.ticker.Start();
    }

    /// <summary>The live view a shelf made: itself, or what its scroller holds.</summary>
    static ILiveView? Live(View? view) => view switch
    {
        ILiveView live => live,
        ScrollView { Content: ILiveView inside } => inside,
        _ => null
    };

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
