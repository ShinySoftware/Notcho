using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Deck;
using Notcho.Deck.Modules;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// The Draw page's module (<c>/api/p/draw</c>): a paired phone drawing on this computer's screen with Draw's own tools,
/// and pointing with a laser or spotlight, by finger or by tilting the phone. It goes straight to the overlay
/// (<see cref="IScreenDrawing.Sketch"/>, <see cref="IScreenDrawing.PointAt"/>), never through the mouse, so nothing below
/// is clicked and it needs none of the Remote page's mouse and keyboard permission. The phone's pad is the display in
/// miniature: a point on it is the same point on the screen, with the slide behind it while Notcho's slide show fills that
/// display. Settings ▸ Draw can refuse phones (<see cref="DrawSettings.DrawFromPhones"/>).
/// </summary>
/// <remarks>
/// A shape drawn with a tool whose drawings stay "until released" stays while the phone holds that tool (it's picked on
/// the page), and goes when another is picked or the page is left, as letting go of the tool's key does at the computer.
/// One phone's shape is drawn at a time: a second phone drawing at once takes over the shape in progress.
/// </remarks>
public sealed class DrawModule : IDeckSocketModule
{
    static readonly DeckSocketOptions SocketOptions = new() { MaxFrame = 4 * 1024, Outbox = 32 };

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
    readonly ConcurrentDictionary<Connection, byte> connections = new();
    /// <summary>The displays, read on the main thread whenever they change (AppKit only answers there).</summary>
    volatile IReadOnlyList<ShowDisplay> displays = [];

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

        this.OnMain(this.ReadDisplays);
        if (this.windows != null)
            this.windows.DisplaysChanged += (_, _) => this.OnMain(() =>
            {
                this.ReadDisplays();
                this.TellAll(full: true);
            });
        if (this.shows != null)
            this.shows.Changed += (_, _) => this.TellAll(full: false);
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

    public DeckSocketOptions Socket => SocketOptions;

    /// <summary>Each phone is allowed it (or not) in Settings ▸ Paired Devices; the server turns away one that isn't.</summary>
    public string? Grant => DrawGrant.GrantId;

    public async Task RunAsync(IDeckPeer peer, CancellationToken closed)
    {
        var connection = new Connection(peer);
        this.connections[connection] = 0;
        this.Tell(connection, full: true);
        try
        {
            await foreach (var frame in peer.ReceiveAsync(DrawJson.Default.DrawFrame))
                this.Handle(connection, frame);
        }
        finally
        {
            this.connections.TryRemove(connection, out _);
            this.LetGo(connection);
        }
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
        if (stroke.Tool.Type == DrawTool.Pen)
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

    /// <summary>The tools a phone can pick: every one, on or off (a phone has no keys to watch), but a magnifier that can't see the screen.</summary>
    IReadOnlyList<DrawToolEntry> Tools() => this.draw.Tools.Where(t => t.Type != DrawTool.Magnifier || this.draw.CanMagnify).ToList();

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
        foreach (var connection in this.connections.Keys)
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
            _ = c.Peer.SendAsync(new DrawFrame(DrawMessages.Denied, Message: this.l.Refused), DrawJson.Default.DrawFrame);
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

        var frame = full
            ? new DrawFrame(
                DrawMessages.Ready,
                Tools: [.. this.Tools().Select(this.View)],
                Screens: [.. this.displays.Select(d => new DrawScreenView(d.Id, d.Name, d.Frame.Width, d.Frame.Height))],
                Screen: target?.Id,
                Deck: behind.Item1,
                Slide: behind.Item2)
            : new DrawFrame(DrawMessages.Screen, Screen: target?.Id, Deck: behind.Item1, Slide: behind.Item2);
        // Queued, never awaited on the network: the server's outbox drops the oldest for a slow phone.
        _ = c.Peer.SendAsync(frame, DrawJson.Default.DrawFrame);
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

    /// <summary>One phone on the socket, and what it's doing. Its fields are read and written under its own lock.</summary>
    sealed class Connection(IDeckPeer peer)
    {
        public IDeckPeer Peer { get; } = peer;
        public string? ToolId { get; set; }
        public string? ScreenId { get; set; }
        public Stroke? Stroke { get; set; }
        public bool Pointing { get; set; }
        /// <summary>It drew with a tool whose drawings stay only while held, and hasn't let go of it since.</summary>
        public bool Holding { get; set; }
        /// <summary>The display and slide it was last told of.</summary>
        public (string? Screen, string? Deck, int? Slide)? Told { get; set; }
    }
}
