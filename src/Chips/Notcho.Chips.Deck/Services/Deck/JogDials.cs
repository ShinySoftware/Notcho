using Notcho.Deck;

namespace Notcho.Services.Deck;

/// <summary>
/// What the jog dials press for each notch they're turned, kept apart from the keyboard so it can be tested: the frames
/// dial an arrow key a notch, the scroll dial a few lines of the mouse wheel, and the shuttle J, K and L as video editors
/// (Final Cut Pro, Premiere Pro, DaVinci Resolve, Avid) all take them.
/// </summary>
public static class JogDials
{
    /// <summary>The frames dial's ids, and the rest: saved in decks, so never renamed.</summary>
    public const string Frames = "dial.jog.frames";
    public const string Scroll = "dial.jog.scroll";
    public const string Shuttle = "dial.jog.shuttle";
    public const string Slides = "dial.jog.slides";

    /// <summary>The most keys one turn presses, however fast the wheel was spun: a slow app catches up rather than drowning.</summary>
    public const int MaxPresses = 48;

    /// <summary>The pixels one line of scrolling is, about what a mouse wheel's notch moves a page.</summary>
    public const double PixelsPerLine = 12;

    public static readonly KeyCombo Next = new("ArrowRight", []);
    public static readonly KeyCombo Previous = new("ArrowLeft", []);
    public static readonly KeyCombo PlayPause = new("Space", []);
    public static readonly KeyCombo Forward = new("KeyL", []);
    public static readonly KeyCombo Stop = new("KeyK", []);
    public static readonly KeyCombo Backward = new("KeyJ", []);

    /// <summary>
    /// The steps a turn of some notches takes, for a dial whose step is <paramref name="step"/>: rounded, but never to
    /// nothing for a notch that was turned, and never past <see cref="MaxPresses"/> either way.
    /// </summary>
    public static int Steps(int notches, double step)
    {
        if (notches == 0)
            return 0;
        var size = step > 0 && Double.IsFinite(step) ? step : 1;
        var steps = (int)Math.Round(Math.Min(Math.Abs(notches) * size, MaxPresses), MidpointRounding.AwayFromZero);
        return Math.Sign(notches) * Math.Max(1, steps);
    }

    /// <summary>The arrow keys a turn of the frames dial presses: → a step forward, ← a step back.</summary>
    public static IReadOnlyList<KeyCombo> FrameKeys(int steps)
        => Enumerable.Repeat(steps > 0 ? Next : Previous, Math.Min(Math.Abs(steps), MaxPresses)).ToList();

    /// <summary>How far a turn of the scroll dial scrolls, in pixels: positive is down, as a page moves under the wheel.</summary>
    public static double ScrollPixels(int lines) => Math.Clamp(lines, -MaxPresses, MaxPresses) * PixelsPerLine;
}

/// <summary>
/// The shuttle dial's speed, as a video editor sees it: turned clockwise it plays forward (L), faster a notch at a time
/// (L again, which every editor doubles), and anticlockwise slows down, stops and plays backward (J) the same way; a
/// press stops (K). Editors differ in what J does while playing forward, so going slower or turning back presses K
/// first and then L or J as many times as the new speed needs, which lands on the same speed in all of them.
/// </summary>
public sealed class ShuttleState
{
    /// <summary>The fastest either way: 1×, 2×, 4× and 8× in most editors.</summary>
    public const int MaxSpeed = 4;

    readonly Lock gate = new();

    /// <summary>Where the shuttle is: 0 stopped, positive forward, negative backward, each a doubling.</summary>
    public int Speed { get; private set; }

    /// <summary>Moves the shuttle by some steps, and says which keys get the editor there.</summary>
    public IReadOnlyList<KeyCombo> Turn(int steps)
    {
        lock (this.gate)
        {
            var from = this.Speed;
            var to = Math.Clamp(from + steps, -MaxSpeed, MaxSpeed);
            this.Speed = to;
            return Keys(from, to);
        }
    }

    /// <summary>Stops it (a press): K.</summary>
    public IReadOnlyList<KeyCombo> Halt()
    {
        lock (this.gate)
        {
            this.Speed = 0;
            return [JogDials.Stop];
        }
    }

    /// <summary>The keys from one speed to another.</summary>
    public static IReadOnlyList<KeyCombo> Keys(int from, int to)
    {
        if (from == to)
            return [];
        if (to == 0)
            return [JogDials.Stop];
        var key = to > 0 ? JogDials.Forward : JogDials.Backward;
        // Faster the same way: just press again.
        var faster = (from == 0 || Math.Sign(from) == Math.Sign(to)) && Math.Abs(to) > Math.Abs(from);
        if (faster)
            return Enumerable.Repeat(key, Math.Abs(to) - Math.Abs(from)).ToList();
        // Slower, or the other way: stop, then press up to the new speed.
        return [JogDials.Stop, .. Enumerable.Repeat(key, Math.Abs(to))];
    }

    /// <summary>The speed as an editor shows it: 1×, 2×, 4×, 8×; 0 when stopped.</summary>
    public static int Times(int speed) => speed == 0 ? 0 : 1 << (Math.Abs(speed) - 1);
}
