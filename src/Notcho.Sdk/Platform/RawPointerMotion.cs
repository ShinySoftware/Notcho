namespace Notcho.Platform;

/// <summary>
/// A mouse's raw movement (Windows' Raw Input, which keeps coming while the pointer is held still) turned into how far
/// the pointer would have gone, in pixels. A mouse reports counts of its own (mickeys); Windows moves the pointer by them
/// times the pointer speed set in Settings, so the same speed is used here. A tablet, a remote session or a virtual
/// machine reports absolute places instead (0 to 65535 across the screen), so the movement is the change from the last.
/// </summary>
/// <remarks>
/// Pure arithmetic, so it's tested without a mouse. "Enhance pointer precision" (Windows' acceleration curve) isn't added:
/// the other computer moves its own pointer by what it's sent, absolutely, and adds none of its own either. Not
/// thread-safe: used on the capture's thread alone.
/// </remarks>
public sealed class RawPointerMotion
{
    /// <summary>The largest absolute place Windows reports, at the far edge of the screen.</summary>
    public const double AbsoluteRange = 65535;

    /// <summary>Windows' pointer speeds, 1 to 20, as what a count is multiplied by (10, the middle, moves a pixel a count).</summary>
    static readonly double[] Multipliers =
    [
        1 / 32.0, 1 / 16.0, 1 / 8.0, 2 / 8.0, 3 / 8.0, 4 / 8.0, 5 / 8.0, 6 / 8.0, 7 / 8.0, 1,
        1.25, 1.5, 1.75, 2, 2.25, 2.5, 2.75, 3, 3.25, 3.5
    ];

    (int X, int Y)? lastAbsolute;

    /// <summary>What a count is multiplied by at a pointer speed from Settings (1 to 20, kept within them; 10 when unknown).</summary>
    public static double SpeedMultiplier(int speed) => Multipliers[Math.Clamp(speed <= 0 ? 10 : speed, 1, 20) - 1];

    /// <summary>A relative report: its counts in pixels at this speed's multiplier.</summary>
    public (double Dx, double Dy) Relative(int x, int y, double multiplier)
    {
        this.lastAbsolute = null;
        return (x * multiplier, y * multiplier);
    }

    /// <summary>
    /// An absolute report (0 to <see cref="AbsoluteRange"/> across a screen this wide and high, in pixels): the change from
    /// the last one, in pixels. The first after a relative one, or after <see cref="Reset"/>, is only where it starts.
    /// </summary>
    public (double Dx, double Dy) Absolute(int x, int y, double width, double height)
    {
        var last = this.lastAbsolute;
        this.lastAbsolute = (x, y);
        if (last is not { } from)
            return (0, 0);
        return ((x - from.X) * width / AbsoluteRange, (y - from.Y) * height / AbsoluteRange);
    }

    /// <summary>Starting over: the next absolute report is only where it starts.</summary>
    public void Reset() => this.lastAbsolute = null;
}
