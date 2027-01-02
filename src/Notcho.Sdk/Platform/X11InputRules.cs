namespace Notcho.Platform;

/// <summary>
/// What the Linux head's X11 input capture reads XInput2's raw events by, kept here so it's tested: which slave devices
/// are XTest's (what Notcho, or another tool, posts, as against the person's own hands), X11's buttons as Notcho's, and
/// the wheel's buttons as notches.
/// </summary>
public static class X11InputRules
{
    /// <summary>The slave devices the X server makes for XTest ("Virtual core XTEST pointer", "Virtual core XTEST keyboard").</summary>
    public static bool IsXTest(string deviceName) => deviceName.Contains("XTEST", StringComparison.Ordinal);

    /// <summary>X11's button as Notcho's (0 left, 1 right, 2 middle, 3 back, 4 forward); null for one it hasn't, the wheel's included.</summary>
    public static int? ButtonOf(int x11) => x11 switch
    {
        1 => 0,
        2 => 2,
        3 => 1,
        8 => 3,
        9 => 4,
        _ => null
    };

    /// <summary>The wheel's buttons as a notch the way the page moves, as <see cref="CapturedInput.Scroll"/> takes it: 4 up, 5 down, 6 left, 7 right.</summary>
    public static (int Dx, int Dy)? Wheel(int x11) => x11 switch
    {
        4 => (0, -1),
        5 => (0, 1),
        6 => (-1, 0),
        7 => (1, 0),
        _ => null
    };
}
