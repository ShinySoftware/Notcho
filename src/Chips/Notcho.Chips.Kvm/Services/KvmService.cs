using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Notcho.Deck;
using Notcho.Platform;

using Notcho.Services.Deck;

namespace Notcho.Services;

/// <summary>
/// Keyboard and Mouse: this computer's keyboard and mouse driving the person's other computers, each put against an edge
/// of this one's screens. The pointer pushed over an edge where another computer is put crosses onto it (home); from
/// then on every key, click, scroll and move is captured here (<see cref="IInputCapture"/>) and sent down a stream to it,
/// until the pointer comes back over the edge, a key brings it home, the person at the other computer takes it back, or
/// the other computer stops answering. The other way round, this computer is driven from another (guest, see
/// <see cref="KvmGuest"/>). A feature of Notcho pairing, off for a computer until it's turned on.
/// </summary>
/// <remarks>
/// Events from the capture come on the head's own thread and never wait on the main thread: a frame is queued, and a
/// sender sends it, so a slow network never holds up a key. Changed is raised on the main thread.
/// </remarks>
[Singleton(AsSelf = true)]
public sealed class KvmService : IChipLifecycle, IDisposable
{
    public const string FeatureId = "kvm";
    public const string StreamId = "kvm";
    public const string ChannelId = "kvm";
    public const string TabId = "Kvm";

    /// <summary>
    /// The Clipboard chip's own feature, by its stored id: a computer it's on for already has every copy as it's made, so
    /// the clipboard isn't sent again with the pointer.
    /// </summary>
    public const string ClipboardFeatureId = "clipboard";

    /// <summary>The File Tray's tab, popped open for a moment when files dragged over the edge land in it.</summary>
    public const string TrayTabId = "Tray";

    /// <summary>How long the main thread has to say what's being dragged before the pointer crosses without it.</summary>
    static readonly TimeSpan DragAskFor = TimeSpan.FromMilliseconds(500);

    /// <summary>How long a capture lasts without the other computer answering a ping: then the pointer comes home by itself.</summary>
    static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(1500);
    static readonly TimeSpan PingEvery = TimeSpan.FromMilliseconds(250);

    readonly INotchoPairing pairing;
    readonly KvmSettings settings;
    readonly IInputCapture? capture;
    readonly IRemoteInput? input;
    /// <summary>This computer's displays: the snapper's, or the head's layout where it has no snapper (Linux).</summary>
    readonly Func<IReadOnlyList<SnapDisplay>>? displays;
    readonly IGlobalKey? keys;
    /// <summary>
    /// Where its shortcuts are: bindings of <c>kvm.home</c>, <c>kvm.next</c> and <c>kvm.lock</c>, which it catches itself
    /// (<see cref="DeckAction.CatchesOwnKeys"/>): in the capture's handler while it drives, so they work whatever the other
    /// computer is doing, and Next and Lock through its own watch at home.
    /// </summary>
    readonly IPressBindings? presses;
    readonly IDispatcher dispatcher;
    readonly GuideMarks? guide;
    readonly ClipboardService clipboard;
    readonly IFileDrag? drag;
    readonly IComputerFiles? files;
    readonly ILogger<KvmService> logger;
    readonly Lock gate = new();
    readonly KvmPush push;
    readonly KvmKeys held = new();
    readonly KvmGuest guest;
    readonly KvmClipboard clips = new();
    /// <summary>Each other computer's displays, as it last said, and its system.</summary>
    readonly Dictionary<string, (KvmScreens Screens, string? Os)> others = [];
    /// <summary>The streams this computer opened to the ones it drives, kept open between crossings.</summary>
    readonly Dictionary<string, INotchoPipe> outgoing = [];
    /// <summary>The streams from the computers driving this one.</summary>
    readonly Dictionary<string, INotchoPipe> incoming = [];
    readonly long started = Environment.TickCount64;
    KvmScreens own = new([]);
    IDispatcherTimer? timer;
    volatile Crossing? away;
    /// <summary>Where the pointer can cross to, worked out on the main thread for the capture's thread to read.</summary>
    volatile IReadOnlyList<(KvmPlacement Place, KvmScreens Screens)> targets = [];
    int ping;
    int ticks;
    string homeKey = "";
    string nextKey = "";
    string lockKey = "";
    bool watching;
    IReadOnlyList<KvmBarrier> edges = [];

    public KvmService(
        INotchoPairing pairing,
        KvmSettings settings,
        IEnumerable<IInputCapture> captures,
        IEnumerable<IRemoteInput> inputs,
        IEnumerable<IWindowSnapper> snappers,
        IEnumerable<IDisplayLayout> layouts,
        IEnumerable<IGlobalKey> keys,
        IDispatcher dispatcher,
        ClipboardService clipboard,
        IEnumerable<IFileDrag> drags,
        IEnumerable<IComputerFiles> files,
        ILogger<KvmService> logger,
        GuideMarks? guide = null,
        IPressBindings? presses = null)
    {
        this.presses = presses;
        this.clipboard = clipboard;
        this.drag = drags.FirstOrDefault();
        this.files = files.FirstOrDefault();
        this.pairing = pairing;
        this.settings = settings;
        this.capture = captures.FirstOrDefault(c => c.IsSupported);
        this.input = inputs.FirstOrDefault(i => i.IsAvailable);
        var snapper = snappers.FirstOrDefault();
        var layout = layouts.FirstOrDefault();
        this.displays = snapper != null ? snapper.Displays : layout != null ? layout.Displays : null;
        this.keys = keys.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.guide = guide;
        this.logger = logger;
        this.push = new KvmPush(() => settings.KvmCrossWhen);
        this.guest = new KvmGuest(this.input ?? new NoInput(), () => this.own, () => Environment.TickCount64 - this.started);
    }

    /// <summary>Something below changed. On the main thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Files dragged over the edge from the computer driving this one reached the tray. On the main thread.</summary>
    public event EventHandler? FilesLanded;

    /// <summary>Files dragged to an edge can go across: this head sees a drag's files, and Notcho Drop runs to send them.</summary>
    public bool CanDragFiles => this.drag != null && this.files != null;

    /// <summary>This computer can drive others: it can capture, and see its own displays.</summary>
    public bool CanDrive => this.capture != null && this.displays != null;

    /// <summary>This computer can be driven: it can move its pointer and press keys.</summary>
    public bool CanBeDriven => this.input != null && this.displays != null;

    public bool IsSupported => this.CanDrive || this.CanBeDriven;

    /// <summary>The system lets Notcho take and give input now (Accessibility, on a Mac).</summary>
    public bool IsTrusted => (this.capture?.IsTrusted ?? true) && (this.input?.IsTrusted ?? true);

    /// <summary>
    /// Asks for what isn't allowed yet: the capture's first (Accessibility, which on a Mac is the input's too), else the
    /// input's (the desktop's remote desktop dialog, on Linux).
    /// </summary>
    public void RequestTrust()
    {
        if (this.capture is { IsTrusted: false } capture)
            capture.RequestTrust();
        else if (this.input is { IsTrusted: false } input)
            input.RequestTrust();
    }

    /// <summary>The computer the pointer is on now, when it's away from this one.</summary>
    public NotchoComputer? Away => this.away is { } a ? this.Computer(a.Id) : null;

    /// <summary>The computer driving this one now.</summary>
    public NotchoComputer? DrivenFrom
    {
        get
        {
            lock (this.gate)
                return this.guest.Driver is { } id ? this.Computer(id) : null;
        }
    }

    /// <summary>The last computer that turned this one away because another was driving it, and when.</summary>
    public (NotchoComputer Computer, DateTimeOffset At)? LastBusy { get; private set; }

    /// <summary>This computer's own displays, as the arrangement shows them.</summary>
    public KvmScreens OwnScreens => this.own;

    public string OsName => OperatingSystem.IsMacOS() ? "macos" : OperatingSystem.IsWindows() ? "windows" : "linux";

    /// <summary>The paired computers with this feature on for them, by name.</summary>
    public IReadOnlyList<NotchoComputer> Computers
        => this.pairing.Computers.Where(c => this.pairing.IsFeatureOn(c.Id, FeatureId)).ToList();

    /// <summary>A computer's displays and system, as it last said.</summary>
    public (KvmScreens Screens, string? Os)? ScreensOf(string computerId)
    {
        lock (this.gate)
            return this.others.TryGetValue(computerId, out var known) ? known : null;
    }

    public IReadOnlyList<KvmPlacement> Placements => this.settings.Placements;

    /// <summary>Puts a computer against an edge, or takes it away (null), and tells it, so it puts this one on its own side.</summary>
    public void Place(string computerId, KvmPlacement? place)
    {
        this.settings.Place(computerId, place);
        var message = place == null
            ? new KvmMessage(KvmMessages.Unplace)
            : new KvmMessage(KvmMessages.Place, Edge: place.Edge.Opposite(), Offset: -place.Offset);
        _ = this.SendAsync(computerId, message);
        this.Refresh();
    }

    /// <summary>Whether ⌘ and Ctrl are swapped for a computer: as set, else between a Mac and anything else.</summary>
    public bool Swapped(string computerId) => this.settings.Swapped(computerId, KvmKeys.SwapsByDefault(this.OsName, this.ScreensOf(computerId)?.Os));

    public void SetSwapped(string computerId, bool on) => this.settings.SetSwapped(computerId, on);

    public bool Locked
    {
        get => this.settings.KvmLocked;
        set
        {
            this.settings.KvmLocked = value;
            this.Refresh();
        }
    }

    /// <summary>The pointer home from whichever computer it's on. From any thread.</summary>
    public void GoHome() => this.Home(null, release: true);

    /// <summary>The pointer on to the next computer along, or home after the last. From any thread.</summary>
    public void GoNext() => _ = Task.Run(() => this.NextAsync(this.away?.Id));

    /// <summary>Keeps the pointer here, or lets it go again. From any thread.</summary>
    public void ToggleLock() => this.dispatcher.Dispatch(() => this.Locked = !this.Locked);

    // ---------------------------------------------------------------------------------------------
    // Starting
    // ---------------------------------------------------------------------------------------------

    public Task StartAsync(CancellationToken ct)
    {
        if (!this.IsSupported)
            return Task.CompletedTask;
        this.ReadKeys();
        this.settings.Changed += (_, _) => this.Refresh();
        if (this.presses != null)
        {
            this.presses.Changed += (_, _) =>
            {
                this.ReadKeys();
                this.WatchKeys();
                this.Refresh();
            };
        }
        this.pairing.Changed += (_, _) =>
        {
            this.AskForScreens();
            this.Refresh();
        };
        if (this.capture != null)
        {
            this.capture.PointerMoved += this.OnPointerMoved;
            this.capture.Captured += this.OnCaptured;
            this.capture.Ended += (_, _) => this.Home(null, release: true);
            this.capture.OwnInput += this.OnOwnInput;
        }
        if (this.keys != null)
            this.keys.Changed += this.OnGlobalKey;
        // What's on the clipboard here, copied or put there from another computer, to take across with the pointer.
        this.clipboard.Copied += (_, copy) => this.clips.Now(KvmClip.From(copy.Text, copy.Png));
        this.clipboard.Received += (_, copy) => this.clips.Now(KvmClip.From(copy.Text, copy.Png));
        if (this.files != null)
            this.files.Arrived += this.OnFilesArrived;

        this.ReadOwnScreens();
        this.timer = this.dispatcher.CreateTimer();
        this.timer.Interval = PingEvery;
        this.timer.Tick += (_, _) => this.Tick();
        this.timer.Start();
        this.WatchKeys();
        this.AskForScreens();
        this.Refresh();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        this.Dispose();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        this.timer?.Stop();
        this.Home(null, release: true);
        lock (this.gate)
            this.guest.LetGo();
        this.capture?.WatchPointer(false);
        this.capture?.WatchOwnInput(false);
        this.keys?.Stop("Kvm.Next");
        this.keys?.Stop("Kvm.Lock");
    }

    void ReadKeys()
    {
        this.homeKey = this.KeyOf(KvmActions.Home);
        this.nextKey = this.KeyOf(KvmActions.Next);
        this.lockKey = this.KeyOf(KvmActions.Lock);
    }

    /// <summary>An action's first shortcut that's on, or empty for none.</summary>
    string KeyOf(string actionId) => this.presses?.KeysFor(actionId).FirstOrDefault(b => b.On && b.Trigger == PressTriggers.Shortcut)?.Place ?? "";

    /// <summary>Next and Lock watched at home too, where the capture isn't running to catch them.</summary>
    void WatchKeys()
    {
        if (this.keys is not { CanWatchShortcuts: true } global)
            return;
        var any = this.Computers.Count > 0;
        foreach (var (owner, binding) in new[] { ("Kvm.Next", this.nextKey), ("Kvm.Lock", this.lockKey) })
        {
            if (any && KeyShortcuts.Normalise(binding) is { } shortcut)
                global.Watch(owner, shortcut);
            else
                global.Stop(owner);
        }
    }

    void OnGlobalKey(object? sender, GlobalKeyEventArgs e)
    {
        if (e.Event != GlobalKeyEvent.Down || this.away != null)
            return;
        if (e.Owner == "Kvm.Lock")
            this.Locked = !this.Locked;
        else if (e.Owner == "Kvm.Next")
            _ = Task.Run(() => this.NextAsync(null));
    }

    /// <summary>Four times a second: the guest's watchdog, a ping to the computer being driven, the displays looked at now and then.</summary>
    void Tick()
    {
        bool letGo;
        lock (this.gate)
            letGo = this.guest.Tick();
        if (letGo)
            this.DrivenChanged();
        if (this.away is { } crossing)
            crossing.Send(KvmFrame.Ping(Interlocked.Increment(ref this.ping)));
        // Every few seconds: a display plugged in or taken away, said to the others.
        if (++this.ticks % 20 == 0)
            this.ReadOwnScreens();
    }

    // ---------------------------------------------------------------------------------------------
    // The displays
    // ---------------------------------------------------------------------------------------------

    /// <summary>This computer's displays, read on the main thread; the others told when they've changed.</summary>
    void ReadOwnScreens()
    {
        if (this.displays == null)
            return;
        var displays = this.displays();
        // Windows' frames are in pixels: a point is the monitors' scale of them.
        var unitsPerPoint = OperatingSystem.IsWindows() && displays.Count > 0 ? displays.Max(d => d.Scale) : 1;
        var screens = new KvmScreens(displays.Select(d => d.Frame).ToList(), unitsPerPoint);
        var changed = !screens.Displays.SequenceEqual(this.own.Displays) || screens.UnitsPerPoint != this.own.UnitsPerPoint;
        this.own = screens;
        if (!changed)
            return;
        this.WatchEdges();
        foreach (var computer in this.Computers.Where(c => c.IsOnline))
            _ = this.SendAsync(computer.Id, this.ScreensMessage());
    }

    KvmMessage ScreensMessage() => new(KvmMessages.Screens, this.own.Displays.Select(KvmRect.From).ToList(), this.own.UnitsPerPoint, this.OsName);

    /// <summary>Each online computer with this feature on whose displays aren't known yet is asked for them.</summary>
    void AskForScreens()
    {
        foreach (var computer in this.Computers.Where(c => c.IsOnline && this.ScreensOf(c.Id) == null))
            _ = this.AskAsync(computer.Id);
    }

    async Task AskAsync(string computerId)
    {
        var reply = await this.SendAsync(computerId, new KvmMessage(KvmMessages.Ask));
        if (reply is { T: KvmMessages.Screens } screens)
            this.Heard(computerId, screens);
    }

    void Heard(string computerId, KvmMessage screens)
    {
        var displays = (screens.Displays ?? []).Select(d => d.ToRect()).ToList();
        lock (this.gate)
            this.others[computerId] = (new KvmScreens(displays, screens.UnitsPerPoint > 0 ? screens.UnitsPerPoint : 1), screens.Os);
        this.dispatcher.Dispatch(this.Refresh);
    }

    async Task<KvmMessage?> SendAsync(string computerId, KvmMessage message)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(message, KvmJson.Default.KvmMessage);
        var reply = await this.pairing.SendAsync(computerId, ChannelId, body);
        return reply is { Length: > 0 } ? Parse(reply) : null;
    }

    static KvmMessage? Parse(byte[] body)
    {
        try
        {
            return JsonSerializer.Deserialize(body, KvmJson.Default.KvmMessage);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>A message on the channel, from a computer with this feature on: the reply's bytes, or null for none.</summary>
    internal byte[]? Received(NotchoComputer from, byte[] body)
    {
        var message = Parse(body);
        switch (message?.T)
        {
            case KvmMessages.Ask:
                return JsonSerializer.SerializeToUtf8Bytes(this.ScreensMessage(), KvmJson.Default.KvmMessage);
            case KvmMessages.Screens:
                this.Heard(from.Id, message);
                return null;
            case KvmMessages.Place:
                this.dispatcher.Dispatch(() =>
                {
                    this.settings.Place(from.Id, new KvmPlacement(from.Id, message.Edge, message.Offset));
                    this.Refresh();
                });
                return null;
            case KvmMessages.Unplace:
                this.dispatcher.Dispatch(() =>
                {
                    this.settings.Place(from.Id, null);
                    this.Refresh();
                });
                return null;
            case KvmMessages.Clip:
                return this.TakeClip(from, message);
            default:
                return null;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Home: the edges
    // ---------------------------------------------------------------------------------------------

    /// <summary>The computers the pointer could cross to now: put somewhere, online, on, their displays known. On the main thread.</summary>
    IReadOnlyList<(KvmPlacement Place, KvmScreens Screens)> Targets()
    {
        var online = this.Computers.Where(c => c.IsOnline).Select(c => c.Id).ToHashSet();
        lock (this.gate)
        {
            return this.settings.Placements
                .Where(p => online.Contains(p.ComputerId) && this.others.ContainsKey(p.ComputerId))
                .Select(p => (p, this.others[p.ComputerId].Screens))
                .ToList();
        }
    }

    /// <summary>
    /// The edges watched while there's somewhere to go: a computer put beside this one and reachable, crossing not kept
    /// back, and this one not being driven itself. On the main thread.
    /// </summary>
    void Refresh()
    {
        bool driven;
        lock (this.gate)
            driven = this.guest.Driver != null;
        this.targets = this.Targets();
        var watch = this.CanDrive && this.IsTrusted && !this.Locked && !driven && this.targets.Count > 0;
        if (watch != this.watching)
        {
            this.watching = watch;
            this.capture?.WatchPointer(watch);
            this.drag?.Watch(watch);
        }
        this.WatchEdges();
        this.WatchKeys();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The capture told where a computer is beyond the edges (none while not watching), for a head whose system stops the
    /// pointer only there. On the main thread.
    /// </summary>
    void WatchEdges()
    {
        if (this.capture == null)
            return;
        var edges = this.watching ? KvmLayout.Barriers(this.own, this.targets, KvmLayout.CornerPoints * this.own.UnitsPerPoint) : [];
        if (edges.SequenceEqual(this.edges))
            return;
        this.edges = edges;
        this.capture.WatchEdges(edges);
    }

    /// <summary>The pointer moved, on the capture's thread: pushed against an edge with a computer beyond it, it crosses.</summary>
    void OnPointerMoved(PointerMove move)
    {
        if (this.away != null || this.capture == null)
            return;
        var screens = this.own;
        var corner = KvmLayout.CornerPoints * screens.UnitsPerPoint;
        if (KvmLayout.PushedEdge(screens.Displays, move.At, move.Dx, move.Dy, corner) is not { } edge)
            return;
        var outward = (edge.IsUpright() ? move.Dx : move.Dy) / screens.UnitsPerPoint;
        if (!this.push.Pushed(edge, outward, Environment.TickCount64))
            return;
        if (KvmLayout.Cross(screens, this.targets, edge, move.At) is not { } crossing || this.capture.IsSecureInput)
            return;
        _ = Task.Run(() => this.CrossAsync(crossing, move.At));
    }

    /// <summary>
    /// Crosses onto another computer: its stream (kept open from last time, or opened now), the capture started, and the
    /// place it comes in at sent first.
    /// </summary>
    async Task CrossAsync(KvmCrossing crossing, Point from)
    {
        var pipe = await this.PipeToAsync(crossing.ComputerId);
        if (pipe == null || this.capture == null)
            return;
        var next = new Crossing(crossing.ComputerId, pipe, from, this.Swapped(crossing.ComputerId), this.logger);
        lock (this.gate)
        {
            if (this.away != null)
                return;
            this.away = next;
        }
        this.held.Clear();
        // Files dragged to the edge go across instead: the drag is called off here before the capture takes the mouse.
        var dragged = await this.DraggedAsync(crossing.ComputerId);
        // Brought home (or on) while the drag was asked about: this crossing is over before it began.
        if (this.away != next)
        {
            next.Dispose();
            return;
        }
        if (!this.capture.Start(Limit))
        {
            this.away = null;
            next.Dispose();
            return;
        }
        next.Send(KvmFrame.Enter(crossing.Entry, crossing.EntryEdge));
        if (dragged.Count > 0)
        {
            next.Send(KvmFrame.Files(dragged.Count));
            _ = Task.Run(() => this.SendFilesAsync(crossing.ComputerId, dragged));
        }
        _ = Task.Run(() => this.ShareClipboardAsync(crossing.ComputerId));
        Usage.Action("kvm.cross", ("from", this.OsName), ("to", this.ScreensOf(crossing.ComputerId)?.Os));
        this.guide?.Mark(KvmGuide.Crossed);
        this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));
    }

    /// <summary>The stream to a computer, opened if it isn't, and read for its answers.</summary>
    async Task<INotchoPipe?> PipeToAsync(string computerId)
    {
        lock (this.gate)
        {
            if (this.outgoing.TryGetValue(computerId, out var open) && open.IsOpen)
                return open;
        }
        var pipe = await this.pairing.OpenStreamAsync(computerId, StreamId);
        if (pipe == null)
            return null;
        lock (this.gate)
            this.outgoing[computerId] = pipe;
        _ = Task.Run(() => this.ReadAnswersAsync(computerId, pipe));
        return pipe;
    }

    /// <summary>What a driven computer says back: pongs keep the capture going; leaving brings the pointer home.</summary>
    async Task ReadAnswersAsync(string computerId, INotchoPipe pipe)
    {
        await foreach (var bytes in pipe.ReceiveAllAsync())
        {
            if (KvmWire.Read(bytes.Span) is { } frame && this.away?.Id == computerId)
                this.Answered(computerId, frame);
        }
        lock (this.gate)
        {
            if (this.outgoing.GetValueOrDefault(computerId) == pipe)
                this.outgoing.Remove(computerId);
        }
        if (this.away?.Id == computerId)
            this.Home(null, release: false);
    }

    void Answered(string computerId, KvmFrame frame)
    {
        switch (frame.Kind)
        {
            case KvmFrameKind.Pong:
                this.capture?.Extend(Limit);
                break;
            case KvmFrameKind.Leave:
                this.Left(computerId, frame);
                break;
            case KvmFrameKind.Busy:
                this.Turned(computerId);
                break;
        }
    }

    /// <summary>The pointer left the computer it was on: back over the edge it went by, or where it left this one if taken back.</summary>
    void Left(string computerId, KvmFrame leave)
    {
        var place = this.settings.Placements.FirstOrDefault(p => p.ComputerId == computerId);
        var screens = this.ScreensOf(computerId)?.Screens;
        Point? at = leave.Leaving == KvmLeaving.Edge && place != null && screens != null
            ? KvmLayout.Back(this.own, place, screens, leave.X)
            : null;
        this.Home(at, release: false);
    }

    void Turned(string computerId)
    {
        if (this.Computer(computerId) is { } computer)
            this.LastBusy = (computer, DateTimeOffset.Now);
        this.Home(null, release: false);
    }

    /// <summary>
    /// The pointer comes home: the capture stopped, the pointer at <paramref name="at"/> or where it crossed, and the other
    /// computer told to let go of everything unless it already has. From any thread, the capture's own included.
    /// </summary>
    void Home(Point? at, bool release)
    {
        Crossing? was;
        lock (this.gate)
        {
            was = this.away;
            this.away = null;
        }
        if (was == null)
            return;
        if (release)
            was.Send(KvmFrame.Release);
        was.Dispose();
        this.capture?.Stop(at ?? was.From);
        this.held.Clear();
        this.push.Reset();
        this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));
    }

    /// <summary>The pointer to the next computer along (by name), or home after the last; from home, to the first.</summary>
    async Task NextAsync(string? fromId)
    {
        var targets = this.targets;
        var order = this.Computers.Where(c => targets.Any(t => t.Place.ComputerId == c.Id)).ToList();
        var index = order.FindIndex(c => c.Id == fromId);
        var from = this.away?.From;
        this.Home(null, release: true);
        if (index + 1 >= order.Count || this.capture == null)
            return;
        var next = targets.First(t => t.Place.ComputerId == order[index + 1].Id);
        var bounds = next.Screens.Bounds;
        var middle = KvmLayout.Nearest(next.Screens.Displays, new Point(bounds.Center.X, bounds.Center.Y));
        await this.CrossAsync(new KvmCrossing(next.Place.ComputerId, middle, next.Place.Edge.Opposite()), from ?? this.Middle());
    }

    Point Middle()
    {
        var bounds = this.own.Bounds;
        return new Point(bounds.Center.X, bounds.Center.Y);
    }

    // ---------------------------------------------------------------------------------------------
    // Home: what's captured
    // ---------------------------------------------------------------------------------------------

    /// <summary>Something captured, on the capture's thread: one of the shortcuts acted on, anything else sent.</summary>
    void OnCaptured(CapturedInput taken)
    {
        if (this.away is not { } crossing)
            return;
        switch (taken.Kind)
        {
            case CapturedKind.Move:
                crossing.Moved(taken.X, taken.Y);
                break;
            case CapturedKind.Button:
                crossing.Send(KvmFrame.Button(taken.Button, taken.Down));
                break;
            case CapturedKind.Wheel:
                crossing.Send(KvmFrame.Wheel(taken.X, taken.Y, taken.Lines));
                break;
            case CapturedKind.Key when taken.Key is { } key:
                this.Key(crossing, key, taken.Down);
                break;
        }
    }

    void Key(Crossing crossing, InputKey key, bool down)
    {
        switch (this.held.Pressed(key, down, this.homeKey, this.nextKey, this.lockKey))
        {
            case KvmKeyAction.Home:
                this.Home(null, release: true);
                break;
            case KvmKeyAction.Lock:
                this.Home(null, release: true);
                this.dispatcher.Dispatch(() => this.Locked = true);
                break;
            case KvmKeyAction.Next:
                _ = Task.Run(() => this.NextAsync(crossing.Id));
                break;
            default:
                crossing.Send(KvmFrame.Key(KvmKeys.Swap(key, crossing.Swapped).Code, down));
                break;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Guest: driven from another computer
    // ---------------------------------------------------------------------------------------------

    /// <summary>A computer opened its stream to drive this one: its frames played here until it closes.</summary>
    internal async Task RunGuestAsync(NotchoComputer from, INotchoPipe pipe, CancellationToken cancellationToken)
    {
        if (!this.CanBeDriven)
            return;
        lock (this.gate)
            this.incoming[from.Id] = pipe;
        try
        {
            await foreach (var bytes in pipe.ReceiveAllAsync(cancellationToken))
                await this.PlayAsync(from, pipe, bytes);
        }
        finally
        {
            lock (this.gate)
            {
                this.guest.Closed(from.Id);
                if (this.incoming.GetValueOrDefault(from.Id) == pipe)
                    this.incoming.Remove(from.Id);
            }
            this.DrivenChanged();
        }
    }

    async Task PlayAsync(NotchoComputer from, INotchoPipe pipe, ReadOnlyMemory<byte> bytes)
    {
        if (KvmWire.Read(bytes.Span) is not { } frame)
            return;
        IReadOnlyList<KvmFrame> answers;
        string? before;
        string? after;
        lock (this.gate)
        {
            before = this.guest.Driver;
            answers = this.guest.Received(from.Id, frame);
            after = this.guest.Driver;
        }
        foreach (var answer in answers)
            await pipe.SendAsync(KvmWire.Write(answer));
        if (before == after)
            return;
        this.DrivenChanged();
        // The pointer went back over the edge, or home called it back: the clipboard here goes with it.
        if (before == from.Id && after == null)
            _ = Task.Run(() => this.ShareClipboardAsync(from.Id));
    }

    /// <summary>Being driven started or stopped: the person's own hands watched only while it is, and the edges not watched.</summary>
    void DrivenChanged()
    {
        bool driven;
        lock (this.gate)
            driven = this.guest.Driver != null;
        this.capture?.WatchOwnInput(driven);
        this.dispatcher.Dispatch(this.Refresh);
    }

    /// <summary>The person here used their own keyboard or mouse while driven: the computer driving it is told, and lets go.</summary>
    void OnOwnInput()
    {
        (string To, KvmFrame Frame)? taken;
        INotchoPipe? pipe = null;
        lock (this.gate)
        {
            taken = this.guest.TakenBack();
            if (taken is { } t)
                pipe = this.incoming.GetValueOrDefault(t.To);
        }
        if (taken is not { } back)
            return;
        if (pipe != null)
            _ = pipe.SendAsync(KvmWire.Write(back.Frame)).AsTask();
        this.DrivenChanged();
        _ = Task.Run(() => this.ShareClipboardAsync(back.To));
    }

    // ---------------------------------------------------------------------------------------------
    // Files dragged over the edge
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The files being dragged as the pointer crosses, asked on the main thread, the drag called off here when there are
    /// some; none when it's off, the head can't see drags, Drop can't reach the computer, or the main thread is too slow
    /// to say (the drag then stays as it is).
    /// </summary>
    async Task<IReadOnlyList<string>> DraggedAsync(string computerId)
    {
        if (this.drag is not { } drag || this.files is not { } files || !this.settings.KvmSendDraggedFiles || !files.CanSend(computerId))
            return [];
        IReadOnlyList<string> dragged = [];
        using var late = new CancellationTokenSource();
        var asked = this.dispatcher.DispatchAsync(() =>
        {
            if (late.IsCancellationRequested)
                return;
            dragged = drag.Dragged();
            if (dragged.Count > 0)
                drag.Cancel();
        });
        try
        {
            await asked.WaitAsync(DragAskFor);
            return dragged;
        }
        catch (TimeoutException)
        {
            late.Cancel();
            return [];
        }
    }

    /// <summary>Files dragged over the edge, sent through Notcho Drop into the other computer's tray.</summary>
    async Task SendFilesAsync(string computerId, IReadOnlyList<string> dragged)
    {
        try
        {
            var sent = await this.files!.SendAsync(computerId, dragged);
            Usage.Action("kvm.files", ("count", dragged.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("sent", sent ? "yes" : "no"));
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Keyboard and Mouse: files dragged over the edge didn't reach {Computer}", computerId);
        }
    }

    /// <summary>Files reached the tray here: the ones dragged over the edge from the computer driving this one pop it open.</summary>
    void OnFilesArrived(object? sender, ComputerFilesArrived arrived)
    {
        bool landed;
        lock (this.gate)
            landed = this.guest.Landed(arrived.ComputerId);
        if (landed)
            this.FilesLanded?.Invoke(this, EventArgs.Empty);
    }

    // ---------------------------------------------------------------------------------------------
    // The clipboard, with the pointer
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The clipboard here sent to a computer the pointer is going to or coming back from, if it's changed since that
    /// computer last had it: not when it's off, nor to a computer the Clipboard switch already shares every copy with.
    /// Off the main thread: a picture can be megabytes.
    /// </summary>
    async Task ShareClipboardAsync(string computerId)
    {
        if (!this.settings.KvmShareClipboard || this.pairing.IsFeatureOn(computerId, ClipboardFeatureId))
            return;
        if (this.clips.ToSend(computerId) is not { } clip)
            return;
        try
        {
            var message = new KvmMessage(KvmMessages.Clip, Clip: clip.IsImage ? KvmClipKinds.Png : KvmClipKinds.Text, Data: clip.Bytes);
            var reply = await this.SendAsync(computerId, message);
            if (reply?.T != KvmMessages.Clip)
                this.clips.NotSent(computerId, clip);
        }
        catch (Exception ex)
        {
            this.clips.NotSent(computerId, clip);
            this.logger.LogInformation(ex, "Keyboard and Mouse: the clipboard didn't reach {Computer}", computerId);
        }
    }

    /// <summary>Another computer's clipboard, with the pointer: put on the clipboard here, on the main thread, and answered.</summary>
    byte[]? TakeClip(NotchoComputer from, KvmMessage message)
    {
        if (!this.settings.KvmShareClipboard)
            return null;
        var clip = message.Clip switch
        {
            KvmClipKinds.Png => KvmClip.From(null, message.Data),
            KvmClipKinds.Text when message.Data != null => KvmClip.From(System.Text.Encoding.UTF8.GetString(message.Data), null),
            _ => null
        };
        if (clip == null)
            return null;
        this.clips.Received(from.Id, clip);
        this.dispatcher.Dispatch(() =>
        {
            if (clip.IsImage)
                this.clipboard.ReceiveImage(clip.Bytes, from.Name);
            else
                this.clipboard.Receive(clip.Text, from.Name);
        });
        return JsonSerializer.SerializeToUtf8Bytes(new KvmMessage(KvmMessages.Clip), KvmJson.Default.KvmMessage);
    }

    NotchoComputer? Computer(string id) => this.pairing.Computers.FirstOrDefault(c => c.Id == id);

    /// <summary>
    /// One crossing: the computer the pointer's on, its stream, where the pointer left this one, and a sender that sends
    /// frames in the order they were taken, moves gathered up between them so a fast mouse never queues up.
    /// </summary>
    sealed class Crossing : IDisposable
    {
        readonly Channel<KvmFrame?> queue = Channel.CreateUnbounded<KvmFrame?>(new UnboundedChannelOptions { SingleReader = true });
        readonly Lock moves = new();
        readonly ILogger logger;
        double dx;
        double dy;
        bool moveQueued;

        public Crossing(string id, INotchoPipe pipe, Point from, bool swapped, ILogger logger)
        {
            this.Id = id;
            this.Pipe = pipe;
            this.From = from;
            this.Swapped = swapped;
            this.logger = logger;
            _ = Task.Run(this.SendAllAsync);
        }

        public string Id { get; }
        public INotchoPipe Pipe { get; }
        public Point From { get; }
        public bool Swapped { get; }

        /// <summary>A move, added to the one waiting to go (a null in the queue stands for it).</summary>
        public void Moved(double x, double y)
        {
            lock (this.moves)
            {
                this.dx += x;
                this.dy += y;
                if (this.moveQueued)
                    return;
                this.moveQueued = true;
                this.queue.Writer.TryWrite(null);
            }
        }

        /// <summary>A frame, after any move gathered before it.</summary>
        public void Send(KvmFrame frame)
        {
            lock (this.moves)
            {
                if (this.dx != 0 || this.dy != 0)
                    this.queue.Writer.TryWrite(KvmFrame.Move(this.dx, this.dy));
                this.dx = 0;
                this.dy = 0;
                this.moveQueued = false;
                this.queue.Writer.TryWrite(frame);
            }
        }

        async Task SendAllAsync()
        {
            try
            {
                await foreach (var next in this.queue.Reader.ReadAllAsync())
                {
                    var frame = next ?? this.TakeMove();
                    if (frame is { } send)
                        await this.Pipe.SendAsync(KvmWire.Write(send));
                }
            }
            catch (Exception ex)
            {
                this.logger.LogInformation(ex, "Keyboard and Mouse: sending to {Computer} stopped", this.Id);
            }
        }

        KvmFrame? TakeMove()
        {
            lock (this.moves)
            {
                var move = this.dx != 0 || this.dy != 0 ? KvmFrame.Move(this.dx, this.dy) : (KvmFrame?)null;
                this.dx = 0;
                this.dy = 0;
                this.moveQueued = false;
                return move;
            }
        }

        /// <summary>No more frames: what's queued still goes, then the sender ends. The stream stays open for next time.</summary>
        public void Dispose() => this.queue.Writer.TryComplete();
    }

    /// <summary>Where nothing can be driven, a guest with nowhere to press anything.</summary>
    sealed class NoInput : IRemoteInput
    {
        public bool IsAvailable => false;
        public bool IsTrusted => false;
        public string? TrustLocation => null;
        public void RequestTrust() { }
        public void Move(double dx, double dy) { }
        public void Button(int which, bool down, int clicks) { }
        public void Wheel(double dx, double dy) { }
        public void Key(InputKey key, IReadOnlyList<string> modifiers) { }
        public void Text(string text) { }
    }
}

/// <summary>Keyboard and Mouse's Get started steps. Stored: never renamed.</summary>
public static class KvmGuide
{
    public const string TurnedOn = "kvm.on";
    public const string Placed = "kvm.place";
    public const string Crossed = "kvm.cross";
}
