using Notcho.Deck;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// This computer driven from another: the frames from home turned into this computer's own pointer, clicks, scrolls and
/// keys, through <see cref="IRemoteInput"/>. One home at a time; another is told it's busy. Everything it pressed is kept
/// track of and let go of when the pointer leaves, home says so, the stream goes quiet or closes, or the person here
/// takes their own keyboard or mouse back, so a key is never left held down.
/// </summary>
/// <remarks>
/// The pointer is kept here from home's moves (points, made this computer's units), on this computer's displays, and put
/// there absolutely, so this computer's own acceleration isn't added to home's. Not thread-safe: the service calls it
/// under its own lock.
/// </remarks>
public sealed class KvmGuest(IRemoteInput input, Func<KvmScreens> screens, Func<long> milliseconds)
{
    /// <summary>How long a driven computer waits without a frame before letting go of everything.</summary>
    public const long Quiet = 1000;

    /// <summary>How long files dragged over the edge are looked out for after the drag crossed: a big folder takes a while.</summary>
    public const long FilesFor = 10 * 60 * 1000;

    readonly HashSet<string> keys = [];
    readonly HashSet<int> buttons = [];
    readonly ClickCounter clicks = new();
    Point at;
    KvmEdge facing;
    long last;
    /// <summary>The computer whose dragged files are on their way, and when the drag crossed.</summary>
    string? filesFrom;
    long filesAt;

    /// <summary>The computer driving this one now, by id; null when none is.</summary>
    public string? Driver { get; private set; }

    /// <summary>A frame from a home: what to send back to it.</summary>
    public IReadOnlyList<KvmFrame> Received(string from, KvmFrame frame)
    {
        if (frame.Kind == KvmFrameKind.Enter)
            return this.Enter(from, frame);
        if (from != this.Driver)
            return [];
        this.last = milliseconds();
        switch (frame.Kind)
        {
            case KvmFrameKind.Move:
                return this.Move(frame.X, frame.Y);
            case KvmFrameKind.Button when frame.Number is >= 0 and <= 4:
                this.Button(frame.Number, frame.Down);
                return [];
            case KvmFrameKind.Wheel:
                input.Scroll(frame.X, frame.Y, frame.Lines);
                return [];
            case KvmFrameKind.Key when InputKeys.Find(frame.Code) is { } key:
                this.Press(key, frame.Down);
                return [];
            case KvmFrameKind.Ping:
                return [KvmFrame.Pong(frame.Number)];
            case KvmFrameKind.Release:
                this.LetGo();
                return [];
            case KvmFrameKind.Files when frame.Number > 0:
                // The drag's button went down at home before the crossing: nothing's pressed for it here, so its up
                // (which home keeps) has nothing to let go of. The files come through Notcho Drop.
                this.filesFrom = from;
                this.filesAt = milliseconds();
                return [];
            default:
                return [];
        }
    }

    IReadOnlyList<KvmFrame> Enter(string from, KvmFrame frame)
    {
        if (this.Driver != null && this.Driver != from)
            return [KvmFrame.Busy];
        var displays = screens().Displays;
        this.Driver = from;
        this.facing = frame.Edge;
        this.last = milliseconds();
        this.at = KvmLayout.Nearest(displays, new Point(frame.X, frame.Y));
        input.MoveTo(this.at.X, this.at.Y);
        return [];
    }

    /// <summary>A move from home: on, or out over the edge that faces home (when it's already there and pushed on).</summary>
    IReadOnlyList<KvmFrame> Move(double dx, double dy)
    {
        var here = screens();
        var x = dx * here.UnitsPerPoint;
        var y = dy * here.UnitsPerPoint;
        if (KvmLayout.PushedEdge(here.Displays, this.at, x, y, KvmLayout.CornerPoints * here.UnitsPerPoint) == this.facing)
        {
            var along = this.facing.IsUpright() ? this.at.Y : this.at.X;
            this.LetGo();
            return [KvmFrame.Leave(this.facing, along, KvmLeaving.Edge)];
        }
        this.clicks.Moved(x, y);
        this.at = KvmLayout.Nearest(here.Displays, new Point(this.at.X + x, this.at.Y + y));
        input.MoveTo(this.at.X, this.at.Y);
        return [];
    }

    void Button(int which, bool down)
    {
        if (down)
            this.buttons.Add(which);
        else
            this.buttons.Remove(which);
        var count = down ? this.clicks.Down(which, milliseconds()) : this.clicks.Up(which);
        input.Button(which, down, count);
    }

    void Press(InputKey key, bool down)
    {
        if (down)
            this.keys.Add(key.Code);
        else
            this.keys.Remove(key.Code);
        input.Press(key, down);
    }

    /// <summary>
    /// The person here used their own keyboard or mouse: whatever home had pressed is let go of, and home is told, so its
    /// pointer comes back there. Null when nobody's driving.
    /// </summary>
    public (string To, KvmFrame Frame)? TakenBack()
    {
        if (this.Driver is not { } driver)
            return null;
        var along = this.facing.IsUpright() ? this.at.Y : this.at.X;
        this.LetGo();
        return (driver, KvmFrame.Leave(this.facing, along, KvmLeaving.TakenBack));
    }

    /// <summary>On a clock: a driver gone quiet for <see cref="Quiet"/> is let go of. True when it was.</summary>
    public bool Tick()
    {
        if (this.Driver == null || milliseconds() - this.last < Quiet)
            return false;
        this.LetGo();
        return true;
    }

    /// <summary>
    /// Files from a computer reached this one's tray: true when they're the ones dragged over the edge from it (so the
    /// tray is shown), once. Kept whether or not it's still driving, as the pointer may be back before they land.
    /// </summary>
    public bool Landed(string from)
    {
        if (this.filesFrom != from || milliseconds() - this.filesAt > FilesFor)
            return false;
        this.filesFrom = null;
        return true;
    }

    /// <summary>A home's stream closed: if it was driving, everything it held is let go of.</summary>
    public void Closed(string from)
    {
        if (from == this.Driver)
            this.LetGo();
    }

    /// <summary>Every key and button home pressed, let go of, and nobody driving.</summary>
    public void LetGo()
    {
        foreach (var code in this.keys.ToList())
            input.Press(InputKeys.Find(code)!, false);
        foreach (var which in this.buttons.ToList())
            input.Button(which, false, this.clicks.Up(which));
        this.keys.Clear();
        this.buttons.Clear();
        this.Driver = null;
    }
}
