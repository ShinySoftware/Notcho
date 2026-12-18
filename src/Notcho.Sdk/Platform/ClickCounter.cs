namespace Notcho.Platform;

/// <summary>
/// The click count a button press carries: macOS only sees a double-click when the second down says it's the
/// second. The same button again soon enough, with the pointer not having wandered, counts up. For a phone's
/// touchpad and for another computer's mouse alike.
/// </summary>
public sealed class ClickCounter
{
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(500);

    /// <summary>How far, in pixels, the pointer may move between clicks that still count together.</summary>
    public const double Reach = 6;

    int button = -1;
    long lastDown = long.MinValue / 2;
    double travelled;
    int count;

    /// <summary>The pointer moved: far enough, and the next press starts over.</summary>
    public void Moved(double dx, double dy) => this.travelled += Math.Sqrt(dx * dx + dy * dy);

    /// <summary>The count for a press (1, 2, 3...), at <paramref name="milliseconds"/> on any steady clock.</summary>
    public int Down(int which, long milliseconds)
    {
        var again = which == this.button && milliseconds - this.lastDown <= Interval.TotalMilliseconds && this.travelled <= Reach;
        this.count = again ? this.count + 1 : 1;
        this.button = which;
        this.lastDown = milliseconds;
        this.travelled = 0;
        return this.count;
    }

    /// <summary>The count the matching up carries: the same as its down.</summary>
    public int Up(int which) => which == this.button ? Math.Max(1, this.count) : 1;
}
