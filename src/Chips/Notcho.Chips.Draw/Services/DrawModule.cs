using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Deck;
using Notcho.Deck.Modules;
using Notcho.Platform;
using Shiny.UniversalHubs;

namespace Notcho.Services;

/// <summary>
/// The Draw page's module (<c>/api/p/draw</c>, a hub: <see cref="IDrawHub"/>): a paired phone drawing on this computer's screen with Draw's own tools,
/// pointing with a laser or spotlight, by finger or by tilting the phone, and magnifying with the loupe where its finger is. It goes straight to the overlay
/// (<see cref="IScreenDrawing.Sketch"/>, <see cref="IScreenDrawing.PointAt"/>), never through the mouse, so nothing below
/// is clicked and it needs none of the Remote page's mouse and keyboard permission. The phone's pad is the display in
/// miniature: a point on it is the same point on the screen, with the slide behind it while Notcho's slide show fills that
/// display. Settings ▸ Draw can refuse phones (<see cref="DrawSettings.DrawFromPhones"/>).
/// </summary>
/// <remarks>
/// A shape drawn with a tool whose drawings stay "until released" stays while the phone holds that tool (it's picked on
/// the page), and goes when another is picked or the page is left, as letting go of the tool's key does at the computer.
/// One phone's shape is drawn at a time: a second phone drawing at once takes over the shape in progress. A hub rather than
/// a socket of its own, so a phone whose browser won't open a WebSocket to the computer (iOS, with the Deck's certificate
/// not trusted) still draws, over the hub's server-sent events. The phone's magnifier is Draw's own loupe, shown through
/// <see cref="IScreenDrawing.PointAt"/> as the laser is, so it sits where the finger is rather than following the mouse;
/// it needs what the magnifier key needs (<see cref="DrawService.CanMagnify"/>), and the page is told why when that's
/// missing. Its zoom and lens are the phone's own, starting from the computer's magnifier tool's.
/// </remarks>
public sealed class DrawModule : IDeckHubModule
{
    /// <summary>Frames waiting to go to a slow phone; past this, the oldest are dropped, as the socket's outbox did.</summary>
    const int Outbox = 32;

    /// <summary>The air laser's look when there's no laser among the tools: Draw's red, at the laser's own size.</summary>
    static readonly DrawStyle DefaultLaser = new(DrawStyle.Default.Colour, PointerTools.Size(DrawTool.Laser).Default);

    readonly DrawService draw;
    readonly DrawSettings settings;
    readonly IScreenDrawing? drawing;
    readonly IShowWindows? windows;
    readonly ISlideShows? shows;
    readonly IDispatcher dispatcher;
    readonly ILogger logger;
    readonly DrawModuleLocalized l;
    readonly ConcurrentDictionary<string, Connection> connections = new();
    /// <summary>The displays, read on the main thread whenever they change (AppKit only answers there).</summary>
    volatile IReadOnlyList<ShowDisplay> displays = [];
    /// <summary>Whether the phones were last told the magnifier can see the screen, so a change to it is told at once.</summary>
    volatile bool toldCanMagnify;

    public DrawModule(
        DrawService draw,
        DrawSettings settings,
        IEnumerable<IScreenDrawing> drawings,
        IEnumerable<IShowWindows> windows,
        IServiceProvider services,
        IDispatcher dispatcher,
        ILogger<DrawModule> logger,
        Notcho.Services.DrawModuleLocalized l)
    {
        this.draw = draw;
        this.settings = settings;
        this.drawing = drawings.FirstOrDefault();
        this.windows = windows.FirstOrDefault();
        this.shows = SlideShows(services);
        this.dispatcher = dispatcher;
        this.logger = logger;
        this.l = l;
        // The hub reaches this module through the hub server's DI.
        // One call at a time, in the order the phone made them: a stroke's moves are drawn as they were made.
        this.Hub = DeckHub.For<DrawHub>(services => services.AddSingleton(this), hub => hub.CallsInOrder());

        this.OnMain(this.ReadDisplays);
        if (this.windows != null)
            this.windows.DisplaysChanged += (_, _) => this.OnMain(() =>
            {
                this.ReadDisplays();
                this.TellAll(full: true);
            });
        if (this.shows != null)
            this.shows.Changed += (_, _) => this.TellAll(full: false);
        this.toldCanMagnify = draw.CanMagnify;
        // Screen Recording allowed (or taken away) as Draw asked for it: the phones' Magnify follows.
        draw.Changed += (_, _) =>
        {
            if (draw.CanMagnify != this.toldCanMagnify)
                this.TellAll(full: true);
        };
        settings.Changed += (_, key) =>
        {
            if (key is nameof(DrawSettings.DrawFromPhones) or nameof(DrawSettings.DrawTools))
                this.TellAll(full: true);
        };
    }

    /// <summary>The Presentation chip's slide show, if it's running here; a chip that failed doesn't take this with it.</summary>
    static ISlideShows? SlideShows(IServiceProvider services)
    {
        try
        {
            return services.GetService<ISlideShows>();
        }
        catch (Exception)
        {
            return null;
        }
    }

    public string Id => DrawRoutes.Module;

    public DeckPageInfo Info => new(this.l.PageName, "scribble.variable");

    /// <summary>Only where the screen can be drawn on (macOS and Windows). Refused in Settings, the page stays and says so.</summary>
    public bool IsShown => this.drawing != null;

    /// <summary>Never raised: whether the screen can be drawn on doesn't change while Notcho runs.</summary>
    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public DeckHub Hub { get; }

    /// <summary>Each phone is allowed it (or not) in Settings ▸ Paired Devices; the server turns away one that isn't.</summary>
    public string? Grant => DrawGrant.GrantId;

    /// <summary>The phones joined now.</summary>
    public int Listeners => this.connections.Count;

    /// <summary>A phone joined: it's told where it stands now, then every change. Joining again starts it over.</summary>
    internal void Join(IDrawListener listener)
    {
        var connection = new Connection(listener);
        if (this.connections.TryRemove(listener.Id, out var before))
            this.End(before);
        this.connections[listener.Id] = connection;
        connection.Start();
        this.Tell(connection, full: true);
    }

    /// <summary>
    /// A phone's frames, oldest first: drawn in order. A phone that hasn't joined (or has left) draws nothing, and only the
    /// first <see cref="DrawFrame.MaxBatch"/> are taken.
    /// </summary>
    internal void Send(string id, IReadOnlyList<DrawFrame>? frames)
    {
        if (frames == null || !this.connections.TryGetValue(id, out var connection))
            return;
        foreach (var frame in frames.Take(DrawFrame.MaxBatch).Where(f => f != null))
            this.Handle(connection, frame);
    }

    /// <summary>A phone's connection ended (it went, was revoked, its page was hidden, or the server stopped).</summary>
    internal void Leave(string id)
    {
        if (this.connections.TryRemove(id, out var connection))
            this.End(connection);
    }

    void End(Connection connection)
    {
        connection.Close();
        this.LetGo(connection);
    }

    // ---------------------------------------------------------------------------------------------
    // What the phone sends
    // ---------------------------------------------------------------------------------------------

    void Handle(Connection c, DrawFrame frame)
    {
        if (this.drawing is not { } overlay || !this.settings.DrawFromPhones)
            return;
        try
        {
            switch (frame.T)
            {
                case DrawMessages.Tool:
                    this.Pick(c, frame.Id);
                    break;
                case DrawMessages.Screen:
                    lock (c)
                        c.ScreenId = frame.Id;
                    this.Tell(c, full: false);
                    break;
                case DrawMessages.Down:
                    this.Down(c, overlay, this.At(c, frame));
                    break;
                case DrawMessages.Move:
                    this.Move(c, overlay, this.At(c, frame));
                    break;
                case DrawMessages.Up:
                    this.Up(c, overlay);
                    break;
                case DrawMessages.Point:
                    this.Point(c, overlay, this.At(c, frame));
                    break;
                case DrawMessages.Hide:
                    Hide(c, overlay);
                    break;
                case DrawMessages.Magnify:
                    this.Magnify(c, overlay, frame);
                    break;
                case DrawMessages.Clear:
                    // Draw's own Clear, so its tab and keys know there's nothing drawn.
                    this.OnMain(this.draw.Clear);
                    break;
            }
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't draw what a phone sent ({Frame})", frame.T);
        }
    }

    /// <summary>Another tool picked: what the last one drew to stay only while held goes, as letting go of its key does.</summary>
    void Pick(Connection c, string? id)
    {
        var tool = this.Tools().FirstOrDefault(t => t.Id == id);
        if (tool == null)
            return;
        bool letGo;
        lock (c)
        {
            letGo = c.Holding && c.ToolId != tool.Id;
            c.ToolId = tool.Id;
            if (letGo)
                c.Holding = false;
        }
        if (letGo)
            this.drawing?.LetGoSketches();
    }

    void Down(Connection c, IScreenDrawing overlay, DrawPoint at)
    {
        var tool = this.ToolOf(c);
        if (tool == null)
            return;
        if (tool.FollowsPointer)
        {
            lock (c)
                c.Pointing = true;
            overlay.PointAt(tool.Type, tool.Style, at);
            return;
        }
        var stroke = new Stroke(tool, [at, at]);
        lock (c)
            c.Stroke = stroke;
        overlay.Sketch(stroke.Shape);
    }

    void Move(Connection c, IScreenDrawing overlay, DrawPoint at)
    {
        Stroke? stroke;
        bool pointing;
        lock (c)
        {
            stroke = c.Stroke;
            pointing = c.Pointing;
        }
        if (pointing && this.ToolOf(c) is { FollowsPointer: true } pointer)
        {
            overlay.PointAt(pointer.Type, pointer.Style, at);
            return;
        }
        if (stroke == null)
            return;
        if (stroke.Tool.Type.IsFreehand())
        {
            if (DrawGeometry.Keeps(stroke.Points[^1], at))
                stroke.Points.Add(at);
        }
        else
        {
            stroke.Points[1] = DrawGeometry.End(stroke.Tool.Type, stroke.Points[0], at, false);
        }
        overlay.Sketch(stroke.Shape);
    }

    void Up(Connection c, IScreenDrawing overlay)
    {
        Stroke? stroke;
        bool pointing;
        lock (c)
        {
            stroke = c.Stroke;
            pointing = c.Pointing;
            c.Stroke = null;
            c.Pointing = false;
        }
        if (pointing)
            overlay.PointAt(null, DrawStyle.Default, default);
        if (stroke == null)
            return;
        var lasts = stroke.Tool.Keep == DrawKeep.UntilCleared;
        overlay.EndSketch(lasts);
        if (!lasts)
        {
            lock (c)
                c.Holding = true;
        }
    }

    /// <summary>Pointing by tilting the phone: with the picked tool if it points, else the first laser, else Draw's red laser.</summary>
    void Point(Connection c, IScreenDrawing overlay, DrawPoint at)
    {
        var tools = this.Tools();
        var picked = this.ToolOf(c);
        var tool = picked is { FollowsPointer: true } ? picked : tools.FirstOrDefault(t => t.Type == DrawTool.Laser);
        lock (c)
            c.Pointing = true;
        if (tool != null)
            overlay.PointAt(tool.Type, tool.Style, at);
        else
            overlay.PointAt(DrawTool.Laser, DefaultLaser, at);
    }

    /// <summary>
    /// The phone's magnifier at a spot: Draw's loupe there, at the phone's zoom and lens, kept to what the overlay draws.
    /// A computer that can't see the screen shows nothing, and the phone is told again why, in case it missed it.
    /// </summary>
    void Magnify(Connection c, IScreenDrawing overlay, DrawFrame frame)
    {
        if (!this.draw.CanMagnify)
        {
            this.Tell(c, full: true);
            return;
        }
        var style = MagnifierStyle(this.MagnifierTool(), frame.Zoom, frame.Lens);
        lock (c)
            c.Pointing = true;
        overlay.PointAt(DrawTool.Magnifier, style, this.At(c, frame));
    }

    /// <summary>
    /// The loupe's style for a phone: the computer's magnifier tool's (or the magnifier's defaults) with the phone's zoom
    /// and lens where it gave them, kept to what the overlay draws.
    /// </summary>
    internal static DrawStyle MagnifierStyle(DrawToolEntry? tool, double? zoom, double? lens)
    {
        static double? Finite(double? value) => value is { } v && Double.IsFinite(v) ? v : null;
        var start = tool?.Style ?? new DrawStyle(DrawStyle.Default.Colour, PointerTools.Size(DrawTool.Magnifier).Default);
        return (start with { Width = Finite(zoom) ?? start.Width, Lens = Finite(lens) ?? start.Lens }).Clamped(DrawTool.Magnifier);
    }

    /// <summary>The computer's own magnifier, whose zoom and lens the phone starts from: the first that's on, else the first.</summary>
    DrawToolEntry? MagnifierTool()
    {
        var magnifiers = this.draw.Tools.Where(t => t.Type == DrawTool.Magnifier).ToList();
        return magnifiers.FirstOrDefault(t => t.On) ?? magnifiers.FirstOrDefault();
    }

    /// <summary>The magnifier as the phone shows it: whether it works here and why not, where it starts, and how far it goes.</summary>
    DrawMagnifierView MagnifierView()
    {
        var can = this.draw.CanMagnify;
        var style = MagnifierStyle(this.MagnifierTool(), null, null);
        var zoom = PointerTools.Size(DrawTool.Magnifier);
        var lens = PointerTools.Lens;
        var why = can ? null : this.l.MagnifierNeedsFormat(this.draw.MagnifierAccessName ?? this.l.ScreenAccess);
        return new DrawMagnifierView(can, why, style.Width, zoom.Min, zoom.Max, zoom.Step, style.Lens, lens.Min, lens.Max, lens.Step);
    }

    static void Hide(Connection c, IScreenDrawing overlay)
    {
        lock (c)
            c.Pointing = false;
        overlay.PointAt(null, DrawStyle.Default, default);
    }

    /// <summary>The phone went: its pointer, its shape in progress, and what it held, all go.</summary>
    void LetGo(Connection c)
    {
        if (this.drawing is not { } overlay)
            return;
        bool pointing, sketching, holding;
        lock (c)
        {
            pointing = c.Pointing;
            sketching = c.Stroke != null;
            holding = c.Holding;
        }
        if (pointing)
            overlay.PointAt(null, DrawStyle.Default, default);
        if (sketching)
            overlay.Sketch(null);
        if (holding)
            overlay.LetGoSketches();
    }

    // ---------------------------------------------------------------------------------------------
    // Where on the screen
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The display drawn on: the one the slide show fills while it runs, else the phone's pick, else the first. Null with
    /// no displays known (the head can't say).
    /// </summary>
    ShowDisplay? Target(Connection c)
    {
        if (this.shows?.Current != null && this.shows.Screen is { } showing)
            return showing;
        var all = this.displays;
        string? picked;
        lock (c)
            picked = c.ScreenId;
        return all.FirstOrDefault(d => d.Id == picked) ?? all.FirstOrDefault();
    }

    /// <summary>A point on the phone's pad (shares of the display) on the screen, measured as the displays are.</summary>
    DrawPoint At(Connection c, DrawFrame frame)
    {
        var display = this.Target(c);
        return display == null ? new DrawPoint(0, 0) : Place(display.Frame, frame.X, frame.Y);
    }

    /// <summary>A share across and down a display, kept on it, in the screen's points.</summary>
    internal static DrawPoint Place(Rect display, double x, double y)
    {
        var across = Double.IsFinite(x) ? Math.Clamp(x, 0, 1) : 0.5;
        var down = Double.IsFinite(y) ? Math.Clamp(y, 0, 1) : 0.5;
        return new DrawPoint(display.X + across * display.Width, display.Y + down * display.Height);
    }

    // ---------------------------------------------------------------------------------------------
    // What the phone's told
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The tools a phone can pick: every one, on or off (a phone has no keys to watch), but the magnifiers and rulers: the
    /// page has its own Magnify, with a zoom and a lens to change and a pin, which starts from the first magnifier's; and a
    /// ruler measures the screen's own pixels under the mouse, which a finger on a phone's picture of it can't point at.
    /// </summary>
    IReadOnlyList<DrawToolEntry> Tools() => this.draw.Tools.Where(t => t.Type is not (DrawTool.Magnifier or DrawTool.Ruler or DrawTool.Steps or DrawTool.Blur or DrawTool.Text) && !t.Type.PlaysOnce()).ToList();

    /// <summary>The phone's tool: its pick, or the first that draws.</summary>
    DrawToolEntry? ToolOf(Connection c)
    {
        var tools = this.Tools();
        string? id;
        lock (c)
            id = c.ToolId;
        return tools.FirstOrDefault(t => t.Id == id) ?? tools.FirstOrDefault(t => !t.FollowsPointer);
    }

    void TellAll(bool full)
    {
        foreach (var connection in this.connections.Values)
            this.Tell(connection, full);
    }

    /// <summary>
    /// Tells a phone where it stands: refused and why, or the tools and displays (when <paramref name="full"/>) and what's on
    /// the display drawn on. The slide is sent only when it changed, so the show's timer ticking sends nothing.
    /// </summary>
    void Tell(Connection c, bool full)
    {
        if (!this.settings.DrawFromPhones)
        {
            c.Post(new DrawFrame(DrawMessages.Denied, Message: this.l.Refused));
            return;
        }

        var target = this.Target(c);
        var show = this.shows?.Current;
        var behind = show != null && target != null && this.shows!.Screen?.Id == target.Id && show.Screen == ShowScreen.Slide ? (show.DeckId, (int?)show.Slide) : (null, null);
        var screen = (target?.Id, behind.Item1, behind.Item2);
        lock (c)
        {
            if (!full && c.Told == screen)
                return;
            c.Told = screen;
        }

        if (full)
            this.toldCanMagnify = this.draw.CanMagnify;
        var frame = full
            ? new DrawFrame(
                DrawMessages.Ready,
                Tools: [.. this.Tools().Select(this.View)],
                Screens: [.. this.displays.Select(d => new DrawScreenView(d.Id, d.Name, d.Frame.Width, d.Frame.Height))],
                Screen: target?.Id,
                Deck: behind.Item1,
                Slide: behind.Item2,
                Magnifier: this.MagnifierView())
            : new DrawFrame(DrawMessages.Screen, Screen: target?.Id, Deck: behind.Item1, Slide: behind.Item2);
        // Queued, never awaited on the network: the connection's outbox drops the oldest for a slow phone.
        c.Post(frame);
    }

    DrawToolView View(DrawToolEntry tool) => new(
        tool.Id,
        this.draw.NameOf(tool, this.KindName),
        tool.Type.ToString(),
        Hex(tool.Colour),
        tool.Style.Width,
        tool.Keep == DrawKeep.UntilCleared,
        tool.FollowsPointer);

    /// <summary>A colour as #RRGGBB, for the phone's CSS.</summary>
    internal static string Hex(Color colour)
    {
        static int Byte(float channel) => (int)Math.Round(Math.Clamp(channel, 0, 1) * 255);
        return $"#{Byte(colour.Red):X2}{Byte(colour.Green):X2}{Byte(colour.Blue):X2}";
    }

    string KindName(DrawTool tool) => tool switch
    {
        DrawTool.Arrow => this.l.Arrow,
        DrawTool.Circle => this.l.Circle,
        DrawTool.Rectangle => this.l.Rectangle,
        DrawTool.Spotlight => this.l.Spotlight,
        DrawTool.Magnifier => this.l.Magnifier,
        DrawTool.Laser => this.l.Laser,
        _ => this.l.Pen
    };

    void ReadDisplays() => this.displays = this.windows?.Displays ?? [];

    void OnMain(Action action)
    {
        if (this.dispatcher.IsDispatchRequired)
            this.dispatcher.Dispatch(action);
        else
            action();
    }

    /// <summary>A shape being drawn from a phone: its tool and its points so far (two for anything but the pen).</summary>
    sealed record Stroke(DrawToolEntry Tool, List<DrawPoint> Points)
    {
        public DrawShape Shape => new(this.Tool.Type, this.Tool.Style, [.. this.Points]);
    }

    /// <summary>
    /// One phone on the hub, and what it's doing. Its fields are read and written under its own lock. What goes to it waits
    /// in a bounded outbox, the oldest dropped when it's full, and is pushed one at a time, in order, so a slow phone never
    /// holds the module (or another phone) up.
    /// </summary>
    sealed class Connection(IDrawListener listener)
    {
        readonly Channel<DrawFrame> outbox = Channel.CreateBounded<DrawFrame>(new BoundedChannelOptions(Outbox) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });

        public string? ToolId { get; set; }
        public string? ScreenId { get; set; }
        public Stroke? Stroke { get; set; }
        public bool Pointing { get; set; }
        /// <summary>It drew with a tool whose drawings stay only while held, and hasn't let go of it since.</summary>
        public bool Holding { get; set; }
        /// <summary>The display and slide it was last told of.</summary>
        public (string? Screen, string? Deck, int? Slide)? Told { get; set; }

        public void Post(DrawFrame frame) => this.outbox.Writer.TryWrite(frame);

        public void Start() => _ = Task.Run(this.PumpAsync);

        public void Close() => this.outbox.Writer.TryComplete();

        async Task PumpAsync()
        {
            await foreach (var frame in this.outbox.Reader.ReadAllAsync())
            {
                try
                {
                    await listener.ToldAsync(frame);
                }
                catch (Exception)
                {
                    // The phone's link went mid-push: leaving ends this, and a phone that comes back is told afresh.
                }
            }
        }
    }
}

/// <summary>One phone on the Draw page, as the module pushes to it: its hub connection (or the tests' memory).</summary>
interface IDrawListener
{
    /// <summary>Its connection id.</summary>
    string Id { get; }

    /// <summary>Done once the frame has gone out (or been kept for a phone that dropped and may come back).</summary>
    Task ToldAsync(DrawFrame frame);
}

/// <summary>
/// The draw hub: a new one for every call, in the hub server's DI (the Deck server's, which checked the phone and its grant
/// before it got here). Everything it does is the module's.
/// </summary>
sealed class DrawHub(DrawModule module, IHubContext<DrawHub> context) : UniversalHub<IDrawHub>
{
    public Task Join()
    {
        module.Join(new Listener(this.Context.ConnectionId, context));
        return Task.CompletedTask;
    }

    public void Send(DrawFrame frame)
    {
        if (frame is { IsPointer: false })
            module.Send(this.Context.ConnectionId, [frame]);
    }

    public void Point(DrawFrame frame)
    {
        if (frame is { IsPointer: true })
            module.Send(this.Context.ConnectionId, [frame]);
    }

    public override Task OnDisconnectedAsync(HubConnection connection, HubDisconnect disconnect)
    {
        module.Leave(connection.Id);
        return Task.CompletedTask;
    }

    /// <summary>A phone's connection, pushed to through the hub's context (a hub itself lasts one call).</summary>
    sealed class Listener(string id, IHubContext<DrawHub> context) : IDrawListener
    {
        public string Id => id;

        public Task ToldAsync(DrawFrame frame) => context.Clients.Client(id).Told(frame);
    }
}
