namespace Notcho.Platform;

/// <summary>How far a side (or the panel) is through pouring out: its height and width as shares of the whole, and its opacity.</summary>
public readonly record struct MotionFrame(double Height, double Width, double Opacity);

/// <summary>A row of a shelf as it drips in: how much of it shows, and how far above its place it still is, in points.</summary>
public readonly record struct MotionRow(double Opacity, double Offset);

/// <summary>
/// The motion of a side pouring out of its lip and folding back in, and of its rows dripping in after it, as one function of
/// time each, with no clock of its own: a view asks where it is at a moment and sets that, only while it's opening or folding,
/// so nothing runs while a side is still. The open panel's rows drip in by the same rule (<see cref="Row"/>).
/// </summary>
/// <remarks>
/// Pouring: the height grows out of the lip first (the first <see cref="HeightShare"/> of the time), then the width from the
/// edge, overlapping a little so it reads as one movement. Folding is the pour backwards, faster. Rows start one after
/// another from <see cref="RowsStart"/>, each <see cref="RowStep"/> after the last, at most <see cref="MostRowsStaggered"/>
/// of them apart; the rest come with the last.
/// </remarks>
public static class SideMotion
{
    /// <summary>How long a side takes to pour out.</summary>
    public static readonly TimeSpan Open = TimeSpan.FromMilliseconds(340);

    /// <summary>How long it takes to fold back in.</summary>
    public static readonly TimeSpan Fold = TimeSpan.FromMilliseconds(200);

    /// <summary>How long the rows take to drip in, from the start of the opening.</summary>
    public static readonly TimeSpan Rows = TimeSpan.FromMilliseconds(520);

    /// <summary>The share of the opening spent growing in height.</summary>
    public const double HeightShare = 0.55;

    /// <summary>Where the width starts growing, as a share of the opening: before the height is done.</summary>
    public const double WidthStart = 0.3;

    /// <summary>How tall it is at the very start, a share of its height: the lip's own, about.</summary>
    public const double LipShare = 0.12;

    /// <summary>How narrow it is at the very start.</summary>
    public const double EdgeShare = 0.04;

    /// <summary>Where the first row starts dripping in, as a share of <see cref="Rows"/>.</summary>
    public const double RowsStart = 0.25;

    /// <summary>Each row after the first starts this much later, as a share of <see cref="Rows"/>.</summary>
    public const double RowStep = 0.06;

    /// <summary>How long one row takes, as a share of <see cref="Rows"/>.</summary>
    public const double RowLength = 0.35;

    /// <summary>Rows past this many come in with the last of them, so a long list isn't waited for.</summary>
    public const int MostRowsStaggered = 6;

    /// <summary>How far above its place a row starts, in points.</summary>
    public const double RowDrop = 10;

    /// <summary>Slows into its end: a pour, not a slide.</summary>
    public static double EaseOut(double t)
    {
        var x = Math.Clamp(t, 0, 1);
        return 1 - Math.Pow(1 - x, 3);
    }

    /// <summary>Where a side is <paramref name="t"/> of the way through pouring out (0 to 1).</summary>
    public static MotionFrame At(double t)
    {
        var x = Math.Clamp(t, 0, 1);
        var height = LipShare + (1 - LipShare) * EaseOut(x / HeightShare);
        var width = EdgeShare + (1 - EdgeShare) * EaseOut((x - WidthStart) / (1 - WidthStart));
        var opacity = EaseOut(x / 0.2);
        return new MotionFrame(height, width, opacity);
    }

    /// <summary>Where a side is <paramref name="t"/> of the way through folding away: the pour backwards.</summary>
    public static MotionFrame Folding(double t) => At(1 - Math.Clamp(t, 0, 1));

    /// <summary>Row <paramref name="index"/> (from 0) at <paramref name="t"/> of the way through <see cref="Rows"/>.</summary>
    public static MotionRow Row(double t, int index)
    {
        var start = RowsStart + RowStep * Math.Min(Math.Max(index, 0), MostRowsStaggered);
        var x = EaseOut((Math.Clamp(t, 0, 1) - start) / RowLength);
        return new MotionRow(x, RowDrop * (1 - x));
    }

    /// <summary>The whole of it is still at <paramref name="t"/>: every row in its place.</summary>
    public static bool IsDone(double t) => t >= 1;
}
