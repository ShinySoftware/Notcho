using Notcho.Platform;

namespace Notcho.Services.Deck;

/// <summary>A pad's edge a finger slides along. Stored by name in bindings (<c>left</c>, <c>right</c>, <c>top</c>, <c>bottom</c>): never renamed.</summary>
public enum TouchEdge
{
    Left,
    Right,
    Top,
    Bottom
}

/// <summary>A pad's corner a finger taps twice. Stored by name in bindings (<c>top-left</c> and the rest): never renamed.</summary>
public enum TouchCorner
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight
}

/// <summary>Which part of a side edge a slide may start in: all of it, or only its lower or upper part. Stored by name.</summary>
public enum EdgePart
{
    Anywhere,
    LowerHalf,
    UpperHalf,
    LowerThreeQuarters,
    UpperThreeQuarters
}

/// <summary>What a pad's frames are read for now: the edges and corners something is bound to, and the feel.</summary>
/// <param name="Left">Where on the left edge a slide may start.</param>
/// <param name="Gated">Slides start only while <see cref="TouchModifiers.Gate"/> is held (Settings' Only while Fn or Control is held).</param>
/// <param name="GateHeld">It's held now.</param>
public sealed record TouchFeel(
    IReadOnlyCollection<TouchEdge> Edges,
    IReadOnlyCollection<TouchCorner> Corners,
    EdgePart Left = EdgePart.Anywhere,
    EdgePart Right = EdgePart.Anywhere,
    bool Gated = false,
    bool GateHeld = false)
{
    public static readonly TouchFeel Nothing = new([], []);
}

/// <summary>Something a finger did on a pad that a binding may press.</summary>
public abstract record TouchGesture(string PadId, TouchPadKind Kind);

/// <summary>A finger at an edge has moved far enough along it to be a slide (<see cref="TouchGestures.SlideStart"/>).</summary>
public sealed record SlideBegan(string PadId, TouchPadKind Kind, TouchEdge Edge) : TouchGesture(PadId, Kind);

/// <summary>A slide moved by <paramref name="By"/> of the pad along its edge since the last frame, up or right positive.</summary>
public sealed record Slid(string PadId, TouchPadKind Kind, TouchEdge Edge, double By) : TouchGesture(PadId, Kind);

/// <summary>A slide's finger lifted, or a second finger <paramref name="Cancelled"/> it.</summary>
public sealed record SlideEnded(string PadId, TouchPadKind Kind, TouchEdge Edge, bool Cancelled) : TouchGesture(PadId, Kind);

/// <summary>Two taps in a corner, close enough together.</summary>
public sealed record CornerTapped(string PadId, TouchPadKind Kind, TouchCorner Corner) : TouchGesture(PadId, Kind);

/// <summary>
/// Turns a pad's frames into edge slides and corner taps, one finger at a time: no clock of its own (a frame's time is the
/// pad's) and no view, so recorded frames test it. A finger starting within <see cref="EdgeBand"/> of an edge that's bound
/// is a slide once it has moved <see cref="SlideStart"/> along it (a brush is nothing, and one heading into the pad is the
/// pointer's); two quick, still taps in a corner within <see cref="CornerTapTime"/> are a corner tap. A second finger
/// cancels a slide, and nothing starts again until every finger has lifted. A palm (<see cref="PalmSize"/>) is passed over.
/// One instance reads every pad, each by its id.
/// </summary>
public sealed class TouchGestures
{
    /// <summary>How close to an edge a slide starts, of the pad's width (a side) or the same distance up (the top and bottom).</summary>
    public const double EdgeBand = 0.06;

    /// <summary>How far along its edge a finger moves before it's a slide, of the pad.</summary>
    public const double SlideStart = 0.10;

    /// <summary>How far a slide moves for each step of a relative dial or each press of an action, of the pad.</summary>
    public const double SlideStep = 0.05;

    /// <summary>How much of a slide along the pad takes an absolute dial from its lowest to its highest.</summary>
    public const double FullSlide = 0.5;

    /// <summary>How far in from a corner a tap counts as the corner's, of the pad's width (and as far up).</summary>
    public const double CornerSize = 0.08;

    /// <summary>The longest a corner's tap may last.</summary>
    public static readonly TimeSpan TapTime = TimeSpan.FromMilliseconds(250);

    /// <summary>The longest between a corner's first tap lifting and its second landing.</summary>
    public static readonly TimeSpan CornerTapTime = TimeSpan.FromMilliseconds(400);

    /// <summary>How far a tap may move and still be a tap, of the pad.</summary>
    public const double TapMove = 0.03;

    /// <summary>A contact this big across (millimetres) is a palm resting on the pad, not a finger.</summary>
    public const double PalmSize = 25;

    readonly Dictionary<string, Pad> pads = new();

    /// <summary>Reads one frame: what it comes to, in order; most frames come to nothing.</summary>
    public IReadOnlyList<TouchGesture> Feed(TouchFrame frame, TouchFeel feel)
    {
        if (!this.pads.TryGetValue(frame.PadId, out var pad))
        {
            pad = new Pad();
            this.pads[frame.PadId] = pad;
        }
        var said = new List<TouchGesture>();
        pad.Feed(frame, feel, said);
        return said;
    }

    /// <summary>Forgets every finger (presentation mode starting, the pads let go): a slide under way ends, cancelled.</summary>
    public IReadOnlyList<TouchGesture> Reset()
    {
        var said = new List<TouchGesture>();
        foreach (var (id, pad) in this.pads)
            pad.Reset(id, said);
        this.pads.Clear();
        return said;
    }

    /// <summary>A side edge's part, as a range of heights (0 the bottom) a slide may start in.</summary>
    public static (double Low, double High) Span(EdgePart part) => part switch
    {
        EdgePart.LowerHalf => (0, 0.5),
        EdgePart.UpperHalf => (0.5, 1),
        EdgePart.LowerThreeQuarters => (0, 0.75),
        EdgePart.UpperThreeQuarters => (0.25, 1),
        _ => (0, 1)
    };

    /// <summary>The corner a point is in, on a pad of that shape, or null.</summary>
    public static TouchCorner? CornerAt(double x, double y, double aspect)
    {
        var across = CornerSize;
        var up = Math.Min(0.5, CornerSize * Math.Max(aspect, 0.1));
        var left = x <= across;
        var right = x >= 1 - across;
        var bottom = y <= up;
        var top = y >= 1 - up;
        return (left, right, top, bottom) switch
        {
            (true, _, true, _) => TouchCorner.TopLeft,
            (_, true, true, _) => TouchCorner.TopRight,
            (true, _, _, true) => TouchCorner.BottomLeft,
            (_, true, _, true) => TouchCorner.BottomRight,
            _ => null
        };
    }

    /// <summary>The bound edge a finger landing here starts a slide on, or null.</summary>
    public static TouchEdge? EdgeAt(double x, double y, double aspect, TouchFeel feel)
    {
        var up = Math.Min(0.5, EdgeBand * Math.Max(aspect, 0.1));
        bool On(TouchEdge edge) => feel.Edges.Contains(edge);
        bool Within(EdgePart part)
        {
            var (low, high) = Span(part);
            return y >= low && y <= high;
        }
        if (x <= EdgeBand && On(TouchEdge.Left) && Within(feel.Left))
            return TouchEdge.Left;
        if (x >= 1 - EdgeBand && On(TouchEdge.Right) && Within(feel.Right))
            return TouchEdge.Right;
        if (y >= 1 - up && On(TouchEdge.Top))
            return TouchEdge.Top;
        if (y <= up && On(TouchEdge.Bottom))
            return TouchEdge.Bottom;
        return null;
    }

    static bool IsSide(TouchEdge edge) => edge is TouchEdge.Left or TouchEdge.Right;

    sealed class Pad
    {
        TouchPadKind kind;
        // The one finger being followed, where and when it landed, and what it may be.
        int? finger;
        double startX, startY, lastAlong, farthest;
        TimeSpan landed;
        TouchEdge? edge;
        TouchCorner? corner;
        bool sliding;
        // Nothing starts again until every finger has lifted.
        bool spoiled;
        // A corner's first tap, waiting for its second.
        TouchCorner? tapped;
        TimeSpan tappedAt;

        public void Feed(TouchFrame frame, TouchFeel feel, List<TouchGesture> said)
        {
            this.kind = frame.Kind;
            var fingers = frame.Contacts.Where(c => c.Size < PalmSize).ToList();
            var touching = fingers.Where(c => c.Touching).ToList();

            if (touching.Count > 1)
            {
                this.Spoil(frame, said);
                return;
            }
            if (touching.Count == 0)
            {
                // The followed finger lifted (its last frame, or gone from this one).
                if (this.finger is { } id)
                    this.Lift(frame, fingers.Where(c => c.Id == id).Select(c => (TouchContact?)c).FirstOrDefault(), feel, said);
                this.spoiled = false;
                return;
            }
            if (this.spoiled)
                return;

            var contact = touching[0];
            if (this.finger != contact.Id)
            {
                // A new finger (the last lifted in a frame we never saw): the old one's gesture ends as a lift would.
                if (this.finger != null)
                    this.Lift(frame, null, feel, said);
                this.Land(frame, contact, feel);
                return;
            }
            this.Move(frame, contact, feel, said);
        }

        public void Reset(string padId, List<TouchGesture> said)
        {
            if (this.sliding && this.edge is { } edge)
                said.Add(new SlideEnded(padId, this.kind, edge, Cancelled: true));
            this.finger = null;
            this.sliding = false;
        }

        void Land(TouchFrame frame, TouchContact contact, TouchFeel feel)
        {
            this.finger = contact.Id;
            this.startX = contact.X;
            this.startY = contact.Y;
            this.landed = frame.Time;
            this.lastAlong = 0;
            this.farthest = 0;
            this.sliding = false;
            this.edge = feel.Gated && !feel.GateHeld ? null : EdgeAt(contact.X, contact.Y, frame.Aspect, feel);
            var corner = CornerAt(contact.X, contact.Y, frame.Aspect);
            this.corner = corner is { } c && feel.Corners.Contains(c) ? c : null;
        }

        void Move(TouchFrame frame, TouchContact contact, TouchFeel feel, List<TouchGesture> said)
        {
            var dx = contact.X - this.startX;
            var dy = contact.Y - this.startY;
            this.farthest = Math.Max(this.farthest, Math.Sqrt(dx * dx + dy * dy));
            if (this.edge is not { } edge)
                return;

            var along = IsSide(edge) ? dy : dx;
            var across = IsSide(edge) ? Math.Abs(dx) : Math.Abs(dy) / Math.Max(frame.Aspect, 0.1);
            if (!this.sliding)
            {
                // Heading into the pad before it's gone far along the edge: the pointer's, not a slide.
                if (across > EdgeBand * 2)
                {
                    this.edge = null;
                    return;
                }
                if (Math.Abs(along) < SlideStart)
                    return;
                this.sliding = true;
                this.corner = null;
                this.lastAlong = along;
                said.Add(new SlideBegan(frame.PadId, frame.Kind, edge));
                return;
            }
            var by = along - this.lastAlong;
            this.lastAlong = along;
            if (by != 0)
                said.Add(new Slid(frame.PadId, frame.Kind, edge, by));
        }

        void Lift(TouchFrame frame, TouchContact? last, TouchFeel feel, List<TouchGesture> said)
        {
            if (last is { } contact)
                this.Move(frame, contact, feel, said);
            if (this.sliding && this.edge is { } edge)
                said.Add(new SlideEnded(frame.PadId, frame.Kind, edge, Cancelled: false));
            else if (this.corner is { } corner && frame.Time - this.landed <= TapTime && this.farthest <= TapMove)
                this.Tapped(frame, corner, said);
            this.finger = null;
            this.sliding = false;
            this.edge = null;
            this.corner = null;
        }

        void Tapped(TouchFrame frame, TouchCorner corner, List<TouchGesture> said)
        {
            if (this.tapped == corner && this.landed - this.tappedAt <= CornerTapTime)
            {
                this.tapped = null;
                said.Add(new CornerTapped(frame.PadId, frame.Kind, corner));
                return;
            }
            this.tapped = corner;
            this.tappedAt = frame.Time;
        }

        void Spoil(TouchFrame frame, List<TouchGesture> said)
        {
            if (this.sliding && this.edge is { } edge)
                said.Add(new SlideEnded(frame.PadId, frame.Kind, edge, Cancelled: true));
            this.spoiled = true;
            this.finger = null;
            this.sliding = false;
            this.edge = null;
            this.corner = null;
            this.tapped = null;
        }
    }
}

/// <summary>
/// One slide bound to something, as it moves: an absolute dial's value (from where it was, <see cref="TouchGestures.FullSlide"/>
/// of the pad taking it across its range), or the steps a relative dial or a pair of actions takes (one each
/// <see cref="TouchGestures.SlideStep"/>). The fine modifier makes a move a quarter as big. No clock, no view: tested.
/// </summary>
public sealed class EdgeSlide
{
    /// <summary>What a move counts for while the fine modifier's held.</summary>
    public const double FineFactor = 0.25;

    readonly double start, minimum, maximum;
    int steps;

    /// <param name="start">An absolute dial's value as the slide began; null for steps.</param>
    public EdgeSlide(double? start = null, double minimum = 0, double maximum = 1)
    {
        this.start = start ?? 0;
        this.minimum = minimum;
        this.maximum = maximum;
        this.IsValue = start != null;
    }

    /// <summary>It moves a value, not steps.</summary>
    public bool IsValue { get; }

    /// <summary>How far it's gone, of the pad, up or right positive, fine moves counted a quarter.</summary>
    public double Along { get; private set; }

    /// <summary>The value it's at now (an absolute dial's), clamped to the range.</summary>
    public double Value => Math.Clamp(this.start + this.Along / TouchGestures.FullSlide * (this.maximum - this.minimum), this.minimum, this.maximum);

    /// <summary>Moves by <paramref name="by"/> of the pad: the steps to take now (positive up or right), none for a value.</summary>
    public int Move(double by, bool fine)
    {
        this.Along += fine ? by * FineFactor : by;
        if (this.IsValue)
            return 0;
        var now = (int)(this.Along / TouchGestures.SlideStep);
        var step = now - this.steps;
        this.steps = now;
        return step;
    }
}
