namespace Notcho.Platform;

/// <summary>
/// A picture for the screen's decorations: premultiplied 0xAARRGGBB, a <c>uint</c> per pixel, rows from the top. In
/// memory that's blue, green, red, alpha, the order Skia's <c>Bgra8888</c> and Core Graphics' little-endian
/// premultiplied-first images take as they are, so a head hands the pixels over without converting them.
/// </summary>
public sealed class DecorImage
{
    public DecorImage(int width, int height, uint[] pixels)
    {
        if (width < 1 || height < 1)
            throw new ArgumentOutOfRangeException(nameof(width), "A picture is at least a pixel each way.");
        if (pixels.Length != width * height)
            throw new ArgumentException($"{width}×{height} needs {width * height} pixels, not {pixels.Length}.", nameof(pixels));
        this.Width = width;
        this.Height = height;
        this.Pixels = pixels;
    }

    public int Width { get; }
    public int Height { get; }
    public uint[] Pixels { get; }

    /// <summary>
    /// Turned a quarter turn clockwise <paramref name="quarterTurns"/> times (negative turns the other way): a piece
    /// painted hanging down from the top edge, turned to hang in from another.
    /// </summary>
    public DecorImage Turned(int quarterTurns)
    {
        var turns = ((quarterTurns % 4) + 4) % 4;
        if (turns == 0)
            return this;
        var (w, h) = (this.Width, this.Height);
        var (tw, th) = turns == 2 ? (w, h) : (h, w);
        var turned = new uint[tw * th];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var (nx, ny) = turns switch
                {
                    1 => (h - 1 - y, x),
                    2 => (w - 1 - x, h - 1 - y),
                    _ => (y, w - 1 - x)
                };
                turned[ny * tw + nx] = this.Pixels[y * w + x];
            }
        }
        return new DecorImage(tw, th, turned);
    }

    /// <summary>Mirrored left to right and/or top to bottom: a corner piece painted for the top left, put in another corner.</summary>
    public DecorImage Flipped(bool across, bool down)
    {
        if (!across && !down)
            return this;
        var (w, h) = (this.Width, this.Height);
        var flipped = new uint[w * h];
        for (var y = 0; y < h; y++)
        {
            var from = down ? h - 1 - y : y;
            for (var x = 0; x < w; x++)
                flipped[y * w + x] = this.Pixels[from * w + (across ? w - 1 - x : x)];
        }
        return new DecorImage(w, h, flipped);
    }
}

/// <summary>An edge of the screen a strip of decorations runs along.</summary>
public enum DecorEdge { Top, Bottom, Left, Right }

/// <summary>Which edges are decorated. Stored by name: never renamed.</summary>
public enum DecorEdges { Top, Bottom, TopAndBottom, AllAround }

/// <summary>
/// One kind of piece (a bulb of one colour, the wire's swag between two, a cobweb for a corner): its size in points,
/// painted for the top edge, hanging down from it, and how to paint it at a scale. A head asks for it at its display's
/// scale and edge; each is painted once and kept, so a hundred bulbs of one colour share one picture.
/// </summary>
public sealed class DecorSprite
{
    readonly Func<double, DecorImage> paint;
    readonly Dictionary<(double, DecorEdge, int), DecorImage> painted = [];
    readonly Lock gate = new();

    /// <param name="id">Names it among the scene's pieces, for a head that keys what it's made by it.</param>
    /// <param name="paint">Paints it at a scale (pixels to a point), hanging from the top edge.</param>
    public DecorSprite(string id, double width, double height, Func<double, DecorImage> paint)
    {
        this.Id = id;
        this.Width = width;
        this.Height = height;
        this.paint = paint;
    }

    public string Id { get; }

    /// <summary>Its width in points, along the top edge.</summary>
    public double Width { get; }

    /// <summary>How far it hangs down from the top edge, in points.</summary>
    public double Height { get; }

    /// <summary>Its size on an edge, in points: the sides turn it.</summary>
    public (double Width, double Height) SizeOn(DecorEdge edge) => edge is DecorEdge.Left or DecorEdge.Right ? (this.Height, this.Width) : (this.Width, this.Height);

    /// <summary>Painted at <paramref name="scale"/> and turned to hang in from <paramref name="edge"/>, once.</summary>
    public DecorImage Image(double scale, DecorEdge edge) => this.Image(scale, edge, 0);

    /// <summary>
    /// A corner piece, painted for the top left, in a corner: 0 top left, 1 top right, 2 bottom left, 3 bottom right.
    /// </summary>
    public DecorImage Corner(double scale, int corner) => this.Image(scale, DecorEdge.Top, 1 + corner);

    DecorImage Image(double scale, DecorEdge edge, int corner)
    {
        lock (this.gate)
        {
            if (this.painted.TryGetValue((scale, edge, corner), out var done))
                return done;
            var image = this.painted.TryGetValue((scale, DecorEdge.Top, 0), out var top) ? top : this.paint(scale);
            this.painted[(scale, DecorEdge.Top, 0)] = image;
            var made = corner > 0
                ? image.Flipped(across: (corner - 1) % 2 == 1, down: corner - 1 >= 2)
                : image.Turned(edge switch
                {
                    DecorEdge.Bottom => 2,
                    DecorEdge.Left => -1,
                    DecorEdge.Right => 1,
                    _ => 0
                });
            this.painted[(scale, edge, corner)] = made;
            return made;
        }
    }
}

/// <summary>How a piece's brightness moves. Stored by name in the settings that choose it: never renamed.</summary>
public enum DecorBlinkKind
{
    /// <summary>Lit, and staying lit.</summary>
    Steady,
    /// <summary>Easing down to <see cref="DecorBlink.Low"/> and back up, each piece on a period and phase of its own.</summary>
    Twinkle,
    /// <summary>Lit in turn: a piece is lit for one of every <see cref="DecorBlink.Steps"/> steps, and dim the rest.</summary>
    Chase
}

/// <summary>
/// A piece's brightness over time, as an opacity from <see cref="Low"/> to 1 worked out from the clock alone, so a
/// head that animates it itself (Core Animation) and one that draws frames on a timer agree.
/// </summary>
/// <param name="Period">Seconds for a whole twinkle, or a whole chase round.</param>
/// <param name="Phase">How far through its period the piece starts, from 0 to 1.</param>
/// <param name="Low">Its opacity at its dimmest.</param>
/// <param name="Steps">A chase's steps a round (3: every third piece lit at once).</param>
public readonly record struct DecorBlink(DecorBlinkKind Kind, double Period, double Phase, double Low, int Steps = 3)
{
    /// <summary>Lit, and staying lit.</summary>
    public static readonly DecorBlink Steady = new(DecorBlinkKind.Steady, 1, 0, 1);

    /// <summary>A twinkle drawn on a timer needs no more than this many frames a second to look smooth.</summary>
    public const double TwinkleFramesPerSecond = 8;

    /// <summary>Its opacity <paramref name="seconds"/> into the clock.</summary>
    public double OpacityAt(double seconds)
    {
        if (this.Kind == DecorBlinkKind.Steady || this.Period <= 0)
            return 1;
        var through = Fraction(seconds / this.Period + this.Phase);
        if (this.Kind == DecorBlinkKind.Chase)
            return (int)(through * Math.Max(1, this.Steps)) == 0 ? 1 : this.Low;
        // A cosine: lit at the top of its period, dimmest half way.
        return this.Low + (1 - this.Low) * (0.5 + 0.5 * Math.Cos(2 * Math.PI * through));
    }

    /// <summary>
    /// How often a head that draws frames has to draw again for this piece to look right: never for a steady one, at each
    /// step for a chase, a few times a second for a twinkle.
    /// </summary>
    public TimeSpan? Interval => this.Kind switch
    {
        DecorBlinkKind.Steady => null,
        DecorBlinkKind.Chase => TimeSpan.FromSeconds(this.Period / Math.Max(1, this.Steps)),
        _ => this.Period <= 0 ? null : TimeSpan.FromSeconds(1 / TwinkleFramesPerSecond)
    };

    static double Fraction(double value) => value - Math.Floor(value);
}

/// <summary>
/// The string along each decorated edge: beads (bulbs, drips, bats) a set distance apart, taken in turn from
/// <see cref="Beads"/>, and the swag of wire (or bunting, or cheese) between each two.
/// </summary>
/// <param name="Spacing">From one bead's middle to the next one's, in points.</param>
/// <param name="Swag">Hung between each two beads, <see cref="Spacing"/> wide; none for beads that stand alone.</param>
/// <param name="Blink">How the bead at an index (from 0, along each edge) blinks.</param>
/// <param name="Unlit">
/// Steady under each bead, taken in turn as the beads are: a bulb's glass unlit and its socket, so a bulb that dims to
/// nothing still shows; none where the whole bead may fade.
/// </param>
public sealed record DecorString(IReadOnlyList<DecorSprite> Beads, double Spacing, DecorSprite? Swag, Func<int, DecorBlink> Blink, IReadOnlyList<DecorSprite>? Unlit = null);

/// <summary>
/// Pieces falling from the top of the screen to the bottom (snow, chips, leaves), or once (a celebration's confetti):
/// where each one is worked out from the clock alone, so a head that draws frames needs no state, and its pictures can
/// stay painted. A head that has a particle system of its own (Core Animation's emitter) uses the numbers instead.
/// </summary>
/// <param name="Flakes">The pieces, taken in turn.</param>
/// <param name="Density">How many are falling at once on a million square points (a laptop's screen is about 1.3).</param>
/// <param name="Speed">How fast they fall, in points a second, on average: each is between 0.6 and 1.4 times it.</param>
/// <param name="Sway">How far each drifts either side as it falls, in points.</param>
/// <param name="Spin">The most turns a second a piece spins (a head without spinning ignores it).</param>
/// <param name="Once">Falls once, from just above the top, and is gone: a celebration.</param>
public sealed record DecorFall(IReadOnlyList<DecorSprite> Flakes, double Density, double Speed, double Sway, double Spin, bool Once = false)
{
    /// <summary>The most pieces falling at once on one display, however big: what keeps a head that moves each one cheap.</summary>
    public const int MaxCount = 48;

    /// <summary>How many fall at once on a display this size, in points.</summary>
    public int CountFor(double width, double height)
        => Math.Clamp((int)Math.Round(this.Density * width * height / 1_000_000), 1, MaxCount);

    /// <summary>For <see cref="Once"/>: how long until the last piece has fallen past the bottom.</summary>
    public TimeSpan Lasts(double height) => TimeSpan.FromSeconds((height * (1 + StaggerOnce) + this.Biggest * 2) / (this.Speed * 0.6));

    /// <summary>A burst's pieces start up to this many screen heights above the top, so they don't all arrive at once.</summary>
    const double StaggerOnce = 0.35;

    double Biggest => this.Flakes.Count == 0 ? 0 : this.Flakes.Max(f => Math.Max(f.Width, f.Height));

    /// <summary>
    /// Where the piece at <paramref name="index"/> is <paramref name="seconds"/> in, on a display of the size given, in
    /// points from its top left (its picture's top left). Falling for good, each comes round again from above the top at
    /// a new place across; once, it's off the bottom for good when it's fallen.
    /// </summary>
    public DecorFlake At(int index, double seconds, double width, double height)
    {
        if (this.Flakes.Count == 0)
            return new DecorFlake(0, 0, 0, 0);
        var sprite = index % this.Flakes.Count;
        var size = Math.Max(this.Flakes[sprite].Width, this.Flakes[sprite].Height);
        var speed = this.Speed * (0.6 + 0.8 * Unit(index, 1));
        var travel = height + size * 2;
        var swayPhase = Unit(index, 2);
        var swayRate = 0.08 + 0.12 * Unit(index, 3);

        double fallen;
        long lap;
        if (this.Once)
        {
            fallen = seconds * speed - Unit(index, 4) * height * StaggerOnce;
            lap = 0;
        }
        else
        {
            // Spread round the loop to start with, so the screen begins full rather than with a wave from the top.
            var run = seconds * speed + Unit(index, 4) * travel;
            lap = (long)Math.Floor(run / travel);
            fallen = run - lap * travel;
        }

        var across = Unit(index, 5 + lap * 7) * width;
        var x = across + this.Sway * Math.Sin(2 * Math.PI * (seconds * swayRate + swayPhase)) - this.Flakes[sprite].Width / 2;
        var y = fallen - size;
        var gone = this.Once && (y > height || fallen < 0);
        return new DecorFlake(sprite, x, y, gone ? 0 : 1);
    }

    /// <summary>A number from 0 to 1 that's always the same for the same piece and salt (splitmix64).</summary>
    static double Unit(int index, long salt)
    {
        var z = unchecked((ulong)index * 0x9E3779B97F4A7C15UL + (ulong)salt * 0xBF58476D1CE4E5B9UL + 0x94D049BB133111EBUL);
        z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
        z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
        z ^= z >> 31;
        return (z >> 11) * (1.0 / (1UL << 53));
    }
}

/// <summary>A falling piece at a moment: which of the fall's pictures, its top left in points, and 0 once it's gone.</summary>
public readonly record struct DecorFlake(int Sprite, double X, double Y, double Opacity);

/// <summary>
/// What's on the screen: the string along the edges asked for, a piece in each of their corners, and what falls behind
/// the windows. Made by the Decorations chip, shown by the head's <see cref="IScreenDecor"/>.
/// </summary>
/// <param name="Key">Says whether two scenes are the same, so showing the one already shown does nothing.</param>
/// <param name="Corner">Painted for the top left corner; mirrored into the others.</param>
/// <param name="Fall">Falls behind the windows, on the desktop; only where <see cref="IScreenDecor.CanFall"/>.</param>
/// <param name="Displays">
/// The displays it goes on, by <see cref="DecorDisplay.Id"/>; null for every display. Picked displays that aren't connected
/// are passed over, and with none of them connected it goes on the main display (see <see cref="On{T}"/>).
/// </param>
/// <param name="OverWindows">The edges sit over app windows (never over a full screen app); otherwise on the desktop behind them.</param>
/// <param name="InShares">Left in screen shares, screenshots and recordings; otherwise asked to be left out.</param>
public sealed record DecorScene(string Key, DecorString? String, DecorSprite? Corner, DecorFall? Fall, DecorEdges Edges, IReadOnlyList<string>? Displays, bool OverWindows, bool InShares)
{
    /// <summary>
    /// Of the displays connected, those it goes on: every one when <see cref="Displays"/> is null; otherwise those picked,
    /// in the order given, or the main display when none of them is connected (never nowhere, while one is).
    /// </summary>
    /// <param name="connected">The displays connected now, in the head's own terms.</param>
    /// <param name="id">A display's <see cref="DecorDisplay.Id"/>.</param>
    /// <param name="isPrimary">The main display: the one with the menu bar, or the taskbar's.</param>
    public IReadOnlyList<T> On<T>(IReadOnlyList<T> connected, Func<T, string> id, Func<T, bool> isPrimary)
        => Chosen(connected, this.Displays, id, isPrimary);

    /// <summary>The rule <see cref="On{T}"/> follows, for Settings to show the same displays switched on as are decorated.</summary>
    public static IReadOnlyList<T> Chosen<T>(IReadOnlyList<T> connected, IReadOnlyCollection<string>? picked, Func<T, string> id, Func<T, bool> isPrimary)
    {
        if (picked == null)
            return connected;
        var chosen = connected.Where(d => picked.Contains(id(d))).ToList();
        if (chosen.Count > 0)
            return chosen;
        var main = connected.Where(isPrimary).Take(1).ToList();
        return main.Count > 0 ? main : connected.Take(1).ToList();
    }

    /// <summary>
    /// How often a head that draws its strips in frames has to draw them again: the shortest of the beads' intervals, or
    /// null when nothing moves (steady lights are drawn once).
    /// </summary>
    public TimeSpan? StripInterval(int beads)
    {
        if (this.String is not { } line)
            return null;
        var intervals = Enumerable.Range(0, Math.Max(1, Math.Min(beads, 64))).Select(i => line.Blink(i).Interval).Where(i => i != null).Select(i => i!.Value).ToList();
        return intervals.Count == 0 ? null : intervals.Min();
    }
}

/// <summary>A display the decorations can go on, as Settings lists it.</summary>
/// <param name="Id">
/// The same id the notch gives the display (<c>NotchDisplay.Id</c>): on macOS its vendor, model and serial number; on
/// Windows its device name (<c>\\.\DISPLAY1</c>); on Linux its connector (<c>HDMI-1</c>). Stored in settings.
/// </param>
/// <param name="Name">What to call it, such as "Built-in Retina Display" or "DELL U2720Q".</param>
/// <param name="IsPrimary">The main display: the one with the menu bar, or the taskbar's.</param>
public sealed record DecorDisplay(string Id, string Name, bool IsPrimary);

/// <summary>A strip's piece: its picture, the edge it hangs from, its top left in points within the strip, and its blink.</summary>
public sealed record DecorPiece(DecorSprite Sprite, DecorEdge Edge, double X, double Y, DecorBlink Blink, int Corner = -1)
{
    public double Width => this.Sprite.SizeOn(this.Edge).Width;
    public double Height => this.Sprite.SizeOn(this.Edge).Height;

    /// <summary>Its picture at a scale, turned for its edge, or mirrored into its corner.</summary>
    public DecorImage Image(double scale) => this.Corner >= 0 ? this.Sprite.Corner(scale, this.Corner) : this.Sprite.Image(scale, this.Edge);
}

/// <summary>A strip along one edge: where it is in points within the area decorated, and its pieces.</summary>
public sealed record DecorStrip(DecorEdge Edge, Rect Frame, IReadOnlyList<DecorPiece> Pieces);

/// <summary>
/// Lays a scene's string along the edges of an area (a display's work area, clear of the menu bar, Dock or taskbar):
/// a strip per edge, as thin as its pieces, so a head's windows cover only the edges and never the whole screen. The
/// sides run between the top and bottom strips. Corners go in the top and bottom strips, or the sides' ends when those
/// are all there is.
/// </summary>
public static class DecorLayout
{
    /// <summary>The edges a choice decorates.</summary>
    public static IReadOnlyList<DecorEdge> EdgesOf(DecorEdges edges) => edges switch
    {
        DecorEdges.Bottom => [DecorEdge.Bottom],
        DecorEdges.TopAndBottom => [DecorEdge.Top, DecorEdge.Bottom],
        DecorEdges.AllAround => [DecorEdge.Top, DecorEdge.Bottom, DecorEdge.Left, DecorEdge.Right],
        _ => [DecorEdge.Top]
    };

    /// <summary>The strips for an area <paramref name="width"/> by <paramref name="height"/> points, each in the area's points.</summary>
    public static IReadOnlyList<DecorStrip> Strips(DecorScene scene, double width, double height)
    {
        if (scene.String == null && scene.Corner == null)
            return [];
        var edges = EdgesOf(scene.Edges);
        var corner = scene.Corner is { } c ? Math.Max(c.Width, c.Height) : 0;
        var deep = Thickness(scene);
        var top = edges.Contains(DecorEdge.Top) ? deep : 0;
        var bottom = edges.Contains(DecorEdge.Bottom) ? deep : 0;

        var strips = new List<DecorStrip>();
        foreach (var edge in edges)
        {
            var across = edge is DecorEdge.Top or DecorEdge.Bottom;
            // The sides run between the top and bottom strips.
            var length = across ? width : height - top - bottom;
            if (length > 0)
                strips.Add(Strip(scene, edge, width, height, length, deep, corner, top));
        }
        return strips;
    }

    static DecorStrip Strip(DecorScene scene, DecorEdge edge, double width, double height, double length, double deep, double corner, double top)
    {
        var frame = edge switch
        {
            DecorEdge.Top => new Rect(0, 0, width, deep),
            DecorEdge.Bottom => new Rect(0, height - deep, width, deep),
            DecorEdge.Left => new Rect(0, top, deep, length),
            _ => new Rect(width - deep, top, deep, length)
        };
        var pieces = new List<DecorPiece>();
        // Corners belong to the top and bottom strips; the sides have none of their own.
        var corners = edge is DecorEdge.Top or DecorEdge.Bottom && scene.Corner != null;
        var margin = corners ? corner : 0;
        if (scene.String is { } line)
            pieces.AddRange(Beads(line, edge, length, deep, margin));
        if (corners)
        {
            var first = edge == DecorEdge.Top ? 0 : 2;
            pieces.Add(Corner(scene.Corner!, edge, first, 0, deep));
            pieces.Add(Corner(scene.Corner!, edge, first + 1, width - scene.Corner!.Width, deep));
        }
        return new DecorStrip(edge, frame, pieces);
    }

    /// <summary>How deep every strip is: its deepest piece.</summary>
    public static double Thickness(DecorScene scene)
    {
        var deep = 0.0;
        if (scene.String is { } line)
            deep = line.Beads.Select(b => b.Height).Append(line.Swag?.Height ?? 0).Max();
        if (scene.Corner is { } corner)
            deep = Math.Max(deep, Math.Max(corner.Width, corner.Height));
        return Math.Ceiling(deep);
    }

    /// <summary>
    /// The beads along an edge, from <paramref name="margin"/> in from each end and never past it, centred, and a swag between each two:
    /// first the swags, so the beads hang over the wire.
    /// </summary>
    static IEnumerable<DecorPiece> Beads(DecorString line, DecorEdge edge, double length, double deep, double margin)
    {
        if (line.Beads.Count == 0 || line.Spacing <= 0)
            yield break;
        // Room for the middles of the beads: half the widest in from each end, so none hangs past the strip.
        var half = line.Beads.Concat(line.Unlit ?? []).Max(b => b.Width) / 2;
        var room = length - (margin + half) * 2;
        if (room < 0)
            yield break;
        var count = (int)Math.Floor(room / line.Spacing) + 1;
        var start = margin + half + (room - (count - 1) * line.Spacing) / 2;

        if (line.Swag is { } swag)
        {
            for (var i = 0; i < count - 1; i++)
                yield return Place(swag, edge, start + i * line.Spacing, deep, DecorBlink.Steady);
        }
        for (var i = 0; i < count; i++)
        {
            var middle = start + i * line.Spacing;
            if (line.Unlit is { Count: > 0 } unlit)
            {
                var under = unlit[i % unlit.Count];
                yield return Place(under, edge, middle - under.Width / 2, deep, DecorBlink.Steady);
            }
            var bead = line.Beads[i % line.Beads.Count];
            yield return Place(bead, edge, middle - bead.Width / 2, deep, line.Blink(i));
        }
    }

    /// <summary>A piece <paramref name="along"/> points along its edge (from the left, or the top for the sides), hanging in from it.</summary>
    static DecorPiece Place(DecorSprite sprite, DecorEdge edge, double along, double deep, DecorBlink blink) => edge switch
    {
        DecorEdge.Top => new DecorPiece(sprite, edge, along, 0, blink),
        DecorEdge.Bottom => new DecorPiece(sprite, edge, along, deep - sprite.Height, blink),
        DecorEdge.Left => new DecorPiece(sprite, edge, 0, along, blink),
        _ => new DecorPiece(sprite, edge, deep - sprite.Height, along, blink)
    };

    static DecorPiece Corner(DecorSprite sprite, DecorEdge edge, int corner, double x, double deep)
        => new(sprite, DecorEdge.Top, x, edge == DecorEdge.Top ? 0 : deep - sprite.Height, DecorBlink.Steady, corner);
}

/// <summary>
/// The screen's decorations (Settings ▸ Decorations): strings of lights or the like along the edges of each display, a
/// piece in each corner, and snow or the like falling on the desktop behind the windows. Never focused, every click going
/// through, on every Space or desktop, and asked to be left out of screen shares unless the scene says otherwise.
/// </summary>
/// <remarks>
/// Made to cost next to nothing while it shows: the edges are strips no deeper than their pieces, never the whole
/// screen; every picture is painted once; and what moves is animated by the system's compositor where there is one (Core
/// Animation on a Mac), or drawn only as often as it changes (a chase's steps, a twinkle at
/// <see cref="DecorBlink.TwinkleFramesPerSecond"/>, a steady string once). A head holds it still while the displays sleep or
/// the screen's locked, and leaves what falls alone while windows cover it. On macOS, Windows, and Linux under X11 (no
/// falling there); none under Wayland, which lets no app keep a click-through window over the others.
/// </remarks>
public interface IScreenDecor
{
    /// <summary>
    /// The displays connected now, the main one first, for Settings to offer: ids as the notch gives them, so they last
    /// across launches. Empty where the head can't say, and Settings then offers only every display or the main one.
    /// </summary>
    IReadOnlyList<DecorDisplay> Displays => [];

    /// <summary>What falls can be shown here (<see cref="DecorScene.Fall"/>, <see cref="Burst"/>).</summary>
    bool CanFall { get; }

    /// <summary>
    /// The system asks for less on screen now: Reduce Motion, Low Power Mode or Battery Saver. The scene shown is then
    /// steady, with nothing falling.
    /// </summary>
    bool PrefersStill => false;

    /// <summary><see cref="PrefersStill"/> changed. Any thread.</summary>
    event EventHandler? PrefersStillChanged
    {
        add { }
        remove { }
    }

    /// <summary>Shows the scene, or changes to it from the one showing. Any thread.</summary>
    void Show(DecorScene scene);

    /// <summary>Takes it all away, and lets go of what it was drawn with. Any thread.</summary>
    void Hide();

    /// <summary>
    /// Pieces falling once over the windows on every display the scene's on (confetti for a celebration), gone by
    /// themselves; nothing where <see cref="CanFall"/> is false. Any thread.
    /// </summary>
    void Burst(DecorFall burst);
}
