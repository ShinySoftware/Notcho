namespace Notcho.Platform;

/// <summary>
/// A celebration's piece at a moment: its middle in points from the display's top left, how far it's turned (radians,
/// clockwise, its picture drawn pointing right), how big it is against its picture, and its opacity, 0 while it isn't
/// there (not yet launched, or gone).
/// </summary>
public readonly record struct DecorSpark(double X, double Y, double Angle, double Scale, double Opacity)
{
    /// <summary>Not on the screen now.</summary>
    public static readonly DecorSpark Gone = new(0, 0, 0, 1, 0);
}

/// <summary>
/// Something played over everything for a few seconds on purpose (confetti, nachos raining down, fireworks), then taken
/// away: pieces whose pictures are painted once and shared by every piece alike, each placed by the clock alone
/// (<see cref="At"/>), so a head keeps nothing but a window and a layer or tiny window a piece, and moves them on a timer
/// while it plays. Made by the Decorations chip, played by the head's <see cref="IScreenDecor.Celebrate"/>.
/// </summary>
/// <remarks>
/// It's brief, so it moves at <see cref="SmoothFrames"/> a second where the steady decorations move at twenty; and it's
/// capped at <see cref="MaxPieces"/> on a display, however big, which is what keeps a head that moves each one cheap.
/// Held still (<see cref="Still"/>: Reduce Motion, Low Power Mode, Battery Saver) its pieces don't move at all: they
/// appear where they'd be, and fade in and out.
/// </remarks>
public abstract class DecorCelebration
{
    /// <summary>The most pieces on one display, however big.</summary>
    public const int MaxPieces = 160;

    /// <summary>Frames a second while it moves: smooth on any display, for the few seconds it plays.</summary>
    public const double SmoothFrames = 60;

    /// <summary>Frames a second held still, when only opacities change.</summary>
    public const double StillFrames = 15;

    protected DecorCelebration(IReadOnlyList<DecorSprite> sprites, TimeSpan length, bool still)
    {
        if (sprites.Count == 0)
            throw new ArgumentException("A celebration needs a picture.", nameof(sprites));
        this.Sprites = sprites;
        this.Length = length;
        this.Still = still;
    }

    /// <summary>The pictures, painted once a scale and shared: each piece is one of them (<see cref="SpriteOf"/>).</summary>
    public IReadOnlyList<DecorSprite> Sprites { get; }

    /// <summary>How long it plays: every piece is gone by then, and the head takes it all away.</summary>
    public TimeSpan Length { get; }

    /// <summary>Held still: nothing moves, pieces only fade in and out.</summary>
    public bool Still { get; }

    /// <summary>How often a head moves the pieces.</summary>
    public double FramesPerSecond => this.Still ? StillFrames : SmoothFrames;

    /// <summary>It's over <paramref name="seconds"/> in: the head takes it away.</summary>
    public bool IsOver(double seconds) => seconds >= this.Length.TotalSeconds;

    /// <summary>How many pieces on a display this size, in points: never more than <see cref="MaxPieces"/>.</summary>
    public abstract int CountFor(double width, double height);

    /// <summary>Which of <see cref="Sprites"/> the piece at an index is, all the way through.</summary>
    public abstract int SpriteOf(int index);

    /// <summary>Where the piece at <paramref name="index"/> is <paramref name="seconds"/> in, on a display of the size given, in points.</summary>
    public abstract DecorSpark At(int index, double seconds, double width, double height);

    /// <summary>
    /// How much of a piece shows while held still: in over <paramref name="fadeIn"/> seconds from <paramref name="from"/>,
    /// out over <paramref name="fadeOut"/> seconds to <paramref name="to"/>, and nothing outside them.
    /// </summary>
    public static double Envelope(double seconds, double from, double to, double fadeIn, double fadeOut)
    {
        if (seconds < from || seconds >= to)
            return 0;
        var rise = fadeIn <= 0 ? 1 : (seconds - from) / fadeIn;
        var fall = fadeOut <= 0 ? 1 : (to - seconds) / fadeOut;
        return Math.Clamp(Math.Min(rise, fall), 0, 1);
    }
}

/// <summary>
/// Pieces raining down once from above the top to past the bottom (confetti, nachos and their fixins), tumbling and
/// drifting as they go, each starting at a moment of its own so they don't arrive as one wave, and all gone by
/// <see cref="DecorCelebration.Length"/>. Held still, each piece appears where it would be on its way down, turned as it
/// would be, and fades in and out.
/// </summary>
public sealed class DecorRain : DecorCelebration
{
    readonly double density;
    readonly double fall;
    readonly double drift;
    readonly double spin;
    readonly double sway;
    readonly bool accelerates;
    readonly int most;

    /// <param name="pieces">The pictures, taken in turn: a picture in the list twice falls twice as often.</param>
    /// <param name="density">How many fall on a million square points (a laptop's screen is about 1.3).</param>
    /// <param name="length">How long it plays.</param>
    /// <param name="fall">Seconds a piece takes from the top to the bottom, on average: each takes 0.7 to 1.3 times it.</param>
    /// <param name="drift">How far a piece may drift across on its way down, either way, in points.</param>
    /// <param name="spin">The most turns a piece makes on its way down, either way.</param>
    /// <param name="sway">How far a piece sways either side as it flutters down (confetti), in points; 0 for none.</param>
    /// <param name="accelerates">Falls faster as it goes, as something heavy does (a chip); otherwise steadily (paper).</param>
    /// <param name="most">The most on a display, at most <see cref="DecorCelebration.MaxPieces"/>.</param>
    public DecorRain(IReadOnlyList<DecorSprite> pieces, double density, TimeSpan length, double fall, double drift, double spin, double sway, bool accelerates, bool still, int most = MaxPieces)
        : base(pieces, length, still)
    {
        this.density = density;
        this.fall = fall;
        this.drift = drift;
        this.spin = spin;
        this.sway = sway;
        this.accelerates = accelerates;
        this.most = Math.Clamp(most, 1, MaxPieces);
    }

    public override int CountFor(double width, double height)
        => Math.Clamp((int)Math.Round(this.density * width * height / 1_000_000), 1, this.most);

    public override int SpriteOf(int index) => index % this.Sprites.Count;

    /// <summary>How long the piece at an index takes to fall: never so long it couldn't be done in time.</summary>
    public double FallSeconds(int index) => Math.Min(this.fall * (0.7 + 0.6 * DecorRandom.Unit(index, 11)), this.Length.TotalSeconds * 0.8);

    /// <summary>When the piece at an index sets off: any time that still lets it reach the bottom before the end.</summary>
    public double Delay(int index) => DecorRandom.Unit(index, 12) * Math.Max(0, this.Length.TotalSeconds - this.FallSeconds(index));

    public override DecorSpark At(int index, double seconds, double width, double height)
    {
        var sprite = this.Sprites[this.SpriteOf(index)];
        var size = Math.Max(sprite.Width, sprite.Height);
        var across = DecorRandom.Unit(index, 13) * (width + 80) - 40;
        var turns = (DecorRandom.Unit(index, 15) - 0.5) * 2 * this.spin;
        if (this.Still)
        {
            // Where it would be part of the way down, and seen for a while of its own.
            var at = this.Delay(index) * 0.5;
            var seen = 1.2 + 0.8 * DecorRandom.Unit(index, 17);
            var opacity = Envelope(seconds, at, Math.Min(at + seen, this.Length.TotalSeconds), 0.35, 0.6);
            var still = new DecorSpark(Math.Clamp(across, size / 2, width - size / 2), size + DecorRandom.Unit(index, 18) * Math.Max(0, height - size * 2),
                2 * Math.PI * DecorRandom.Unit(index, 19), 1, opacity);
            return opacity <= 0 ? DecorSpark.Gone : still;
        }

        var through = (seconds - this.Delay(index)) / this.FallSeconds(index);
        if (through < 0 || through > 1)
            return DecorSpark.Gone;
        var down = this.accelerates ? Accelerating(through) : through;
        var drifted = (DecorRandom.Unit(index, 14) - 0.5) * 2 * this.drift * down;
        var swayed = this.sway * Math.Sin(2 * Math.PI * (through * this.FallSeconds(index) * (0.6 + 0.5 * DecorRandom.Unit(index, 16)) + DecorRandom.Unit(index, 20)));
        return new DecorSpark(across + drifted + swayed, -size + (height + size * 2) * down, 2 * Math.PI * turns * down, 1, 1);
    }

    /// <summary>
    /// Slow to start and quicker as it goes, as something dropped is: 0 to 1 over 0 to 1, never going back up, and
    /// still moving at the bottom.
    /// </summary>
    public static double Accelerating(double t)
    {
        var p = Math.Clamp(t, 0, 1);
        return p * p * (2.2 - 1.2 * p);
    }
}

/// <summary>
/// Fireworks: rockets rising from below the bottom, slowing as they climb, each bursting at the top of its climb into a
/// ring of sparks in its colours that fly out, slow, fall a little and fade with a flicker. Launched one after another
/// over <see cref="DecorCelebration.Length"/>, so the last burst has faded by the end. Each rocket and its sparks are a
/// run of pieces (<see cref="PiecesPerRocket"/>): the rocket first, then its sparks. Held still, nothing rises or flies:
/// each burst appears as a ring, all at once, and fades away.
/// </summary>
public sealed class DecorFireworks : DecorCelebration
{
    /// <summary>The sparks in each burst.</summary>
    public const int SparksPerRocket = 15;

    /// <summary>A rocket and its sparks.</summary>
    public const int PiecesPerRocket = SparksPerRocket + 1;

    /// <summary>The most rockets a display gets: as many as fit in <see cref="DecorCelebration.MaxPieces"/>.</summary>
    public const int MaxRockets = MaxPieces / PiecesPerRocket;

    /// <summary>The longest a rocket climbs, in seconds.</summary>
    public const double LongestClimb = 1.3;

    /// <summary>The longest a spark lasts after its burst, in seconds.</summary>
    public const double LongestSpark = 2.0;

    /// <summary>How quickly a spark slows: its speed falls by e every <c>1 / Drag</c> seconds.</summary>
    const double Drag = 2.6;

    readonly double density;
    readonly int colours;

    /// <param name="rocket">The rocket climbing, its picture pointing right.</param>
    /// <param name="sparks">A spark in each colour, its picture pointing right (the way it flies).</param>
    /// <param name="density">How many rockets go up on a million square points.</param>
    public DecorFireworks(DecorSprite rocket, IReadOnlyList<DecorSprite> sparks, double density, TimeSpan length, bool still)
        : base([rocket, .. sparks], length, still)
    {
        if (sparks.Count == 0)
            throw new ArgumentException("Fireworks need a spark.", nameof(sparks));
        this.density = density;
        this.colours = sparks.Count;
    }

    /// <summary>How many rockets go up on a display this size: at least two, at most <see cref="MaxRockets"/>.</summary>
    public int RocketsFor(double width, double height) => Math.Clamp((int)Math.Round(this.density * width * height / 1_000_000), 2, MaxRockets);

    public override int CountFor(double width, double height) => this.RocketsFor(width, height) * PiecesPerRocket;

    public override int SpriteOf(int index)
    {
        var (rocket, part) = (index / PiecesPerRocket, index % PiecesPerRocket);
        if (part == 0)
            return 0;
        var colour = (int)(DecorRandom.Unit(rocket, 30) * this.colours);
        // Some bursts are two colours, every other spark.
        var twoTone = this.colours > 1 && DecorRandom.Unit(rocket, 31) < 0.5 && part % 2 == 1;
        return 1 + (twoTone ? (colour + 1) % this.colours : colour);
    }

    /// <summary>How long the rocket at an index climbs, in seconds.</summary>
    public static double Climb(int rocket) => 1.0 + (LongestClimb - 1.0) * DecorRandom.Unit(rocket, 32);

    /// <summary>
    /// When the rocket at an index goes up, of <paramref name="rockets"/>: spread evenly over the time that leaves the
    /// last burst room to fade, a little early or late each.
    /// </summary>
    public double Launch(int rocket, int rockets)
    {
        var room = Math.Max(0, this.Length.TotalSeconds - LongestClimb - LongestSpark);
        var slot = room / Math.Max(1, rockets);
        return Math.Min(room, rocket * slot + 0.6 * slot * DecorRandom.Unit(rocket, 33));
    }

    /// <summary>Where the rocket at an index starts (below the bottom) and bursts, in points.</summary>
    public static (double X, double Y, double BurstX, double BurstY) Path(int rocket, double width, double height)
    {
        var x = width * (0.12 + 0.76 * DecorRandom.Unit(rocket, 34));
        var burstX = x + width * 0.1 * (DecorRandom.Unit(rocket, 35) - 0.5);
        var burstY = height * (0.14 + 0.3 * DecorRandom.Unit(rocket, 36));
        return (x, height + 12, burstX, burstY);
    }

    /// <summary>How far a burst's sparks fly, in points: wider on a bigger display, and a little different each.</summary>
    public static double Reach(int rocket, double width, double height)
        => Math.Clamp(Math.Min(width, height) * 0.2, 110, 420) * (0.8 + 0.4 * DecorRandom.Unit(rocket, 37));

    public override DecorSpark At(int index, double seconds, double width, double height)
    {
        var (rocket, part) = (index / PiecesPerRocket, index % PiecesPerRocket);
        var rockets = this.RocketsFor(width, height);
        var (x, y, burstX, burstY) = Path(rocket, width, height);
        var climb = Climb(rocket);
        var reach = Reach(rocket, width, height);
        var angle = 2 * Math.PI * (part - 1 + 0.25 * (DecorRandom.Unit(index, 38) - 0.5)) / SparksPerRocket;
        var speed = 0.75 + 0.25 * DecorRandom.Unit(index, 39);
        var life = LongestSpark * (0.8 + 0.2 * DecorRandom.Unit(index, 40));

        if (this.Still)
        {
            // Each ring in its turn, where its sparks would be part of the way out, fading in and away.
            if (part == 0)
                return DecorSpark.Gone;
            var room = Math.Max(0, this.Length.TotalSeconds - 1.6);
            var from = room * rocket / Math.Max(1, rockets);
            var opacity = Envelope(seconds, from, Math.Min(from + 1.6, this.Length.TotalSeconds), 0.25, 0.9);
            if (opacity <= 0)
                return DecorSpark.Gone;
            var distance = reach * speed * 0.75;
            return new DecorSpark(burstX + Math.Cos(angle) * distance, burstY + Math.Sin(angle) * distance, angle, 0.8, opacity);
        }

        var launched = seconds - this.Launch(rocket, rockets);
        if (part == 0)
        {
            if (launched < 0 || launched >= climb)
                return DecorSpark.Gone;
            // Slowing as it climbs, pointing along its way up.
            var through = launched / climb;
            var rise = 1 - (1 - through) * (1 - through);
            var tilt = Math.Atan2(burstY - y, burstX - x);
            return new DecorSpark(x + (burstX - x) * through, y + (burstY - y) * rise, tilt, 1 - 0.3 * through, 1);
        }

        var age = launched - climb;
        if (age < 0 || age >= life)
            return DecorSpark.Gone;
        var spread = reach * speed;
        var slowing = Math.Exp(-Drag * age);
        var gravity = reach * 0.45;
        // Out to its reach as it slows (it would get there in time), and falling more and more as it goes.
        var sx = burstX + Math.Cos(angle) * spread * (1 - slowing);
        var sy = burstY + Math.Sin(angle) * spread * (1 - slowing) + 0.5 * gravity * age * age;
        var vx = Math.Cos(angle) * spread * Drag * slowing;
        var vy = Math.Sin(angle) * spread * Drag * slowing + gravity * age;
        return new DecorSpark(sx, sy, Math.Atan2(vy, vx), 0.65 + 0.35 * Math.Exp(-1.5 * age), SparkOpacity(age, life, index));
    }

    /// <summary>A spark's opacity: lit, then fading over the last of its life with a flicker, gone at the end.</summary>
    public static double SparkOpacity(double age, double life, int index)
    {
        var through = age / life;
        if (through < 0 || through >= 1)
            return 0;
        if (through < 0.5)
            return 1;
        var fade = 1 - (through - 0.5) / 0.5;
        var flicker = 0.7 + 0.3 * Math.Cos(37 * age + 5 * index);
        return Math.Clamp(fade * flicker, 0, 1);
    }
}
