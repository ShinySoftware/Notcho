namespace Notcho.Platform;

/// <summary>The Dock's edge of its display, told from where its icons are.</summary>
public enum DockEdge
{
    Bottom,
    Left,
    Right
}

/// <summary>
/// The arithmetic of what resting the pointer over the menu bar's icons and the Dock's apps shows, with no windows or clock
/// so it's tested: which icon the pointer is over, where the Dock is, and where the little window goes.
/// </summary>
public static class HoverRules
{
    /// <summary>How far from an icon the pointer may be and still be over it, as icons sit a little apart.</summary>
    public const double Slop = 2;

    /// <summary>The gap between an icon and the window beside it.</summary>
    public const double Gap = 6;

    /// <summary>How near a display's edge the pointer is for the icons there to be looked for at all.</summary>
    public const double EdgeBand = 96;

    /// <summary>The first of <paramref name="items"/> whose frame holds the pointer, a little grown; null for none.</summary>
    public static T? Over<T>(IEnumerable<T> items, Func<T, Rect> frame, Point pointer) where T : class
        => items.FirstOrDefault(i => Grown(frame(i), Slop).Contains(pointer));

    static Rect Grown(Rect r, double by) => new(r.X - by, r.Y - by, r.Width + by * 2, r.Height + by * 2);

    /// <summary>The pointer is near an edge of one of the displays, where the menu bar and the Dock are.</summary>
    public static bool NearAnEdge(IEnumerable<Rect> displays, Point pointer)
        => displays.Any(d => d.Contains(pointer) && (pointer.Y - d.Top < EdgeBand || d.Bottom - pointer.Y < EdgeBand || pointer.X - d.Left < EdgeBand || d.Right - pointer.X < EdgeBand));

    /// <summary>The Dock's edge: the side of its display its icons are nearest.</summary>
    public static DockEdge EdgeOf(Rect icon, Rect display)
    {
        var bottom = display.Bottom - icon.Bottom;
        var left = icon.Left - display.Left;
        var right = display.Right - icon.Right;
        if (left < bottom && left <= right)
            return DockEdge.Left;
        if (right < bottom && right < left)
            return DockEdge.Right;
        return DockEdge.Bottom;
    }

    /// <summary>The display holding most of a frame, or the first when none does.</summary>
    public static Rect DisplayOf(IReadOnlyList<Rect> displays, Rect frame)
    {
        var centre = new Point(frame.Center.X, frame.Center.Y);
        return displays.FirstOrDefault(d => d.Contains(centre), displays.Count > 0 ? displays[0] : frame);
    }

    /// <summary>A window of <paramref name="size"/> under a menu bar icon, centred on it, kept on its display.</summary>
    public static Rect UnderMenuBar(Rect icon, Size size, Rect display)
        => Inside(new Rect(icon.Center.X - size.Width / 2, icon.Bottom + Gap, size.Width, size.Height), display);

    /// <summary>A window of <paramref name="size"/> beside a Dock icon, away from the Dock's edge, centred on it, kept on its display.</summary>
    public static Rect BesideDock(Rect icon, Size size, Rect display)
    {
        var frame = EdgeOf(icon, display) switch
        {
            DockEdge.Left => new Rect(icon.Right + Gap, icon.Center.Y - size.Height / 2, size.Width, size.Height),
            DockEdge.Right => new Rect(icon.Left - Gap - size.Width, icon.Center.Y - size.Height / 2, size.Width, size.Height),
            _ => new Rect(icon.Center.X - size.Width / 2, icon.Top - Gap - size.Height, size.Width, size.Height)
        };
        return Inside(frame, display);
    }

    /// <summary>A frame moved (never shrunk, unless it's bigger) to lie inside a display.</summary>
    public static Rect Inside(Rect frame, Rect display)
    {
        var width = Math.Min(frame.Width, display.Width);
        var height = Math.Min(frame.Height, display.Height);
        var x = Math.Clamp(frame.X, display.Left, display.Right - width);
        var y = Math.Clamp(frame.Y, display.Top, display.Bottom - height);
        return new Rect(x, y, width, height);
    }

    /// <summary>
    /// The pointer keeps the window up: over the icon, over the window, or crossing the gap between them (the two frames'
    /// span, so moving from one to the other never folds it).
    /// </summary>
    public static bool Keeps(Rect icon, Rect window, Point pointer)
        => Grown(icon, Slop).Contains(pointer) || window.Contains(pointer) || Grown(icon, Slop).Union(window).Contains(pointer) && Between(icon, window, pointer);

    /// <summary>Between the icon and the window: inside the narrower of the two's span across the gap.</summary>
    static bool Between(Rect icon, Rect window, Point pointer)
    {
        var across = window.Top >= icon.Bottom || window.Bottom <= icon.Top;
        return across
            ? pointer.X >= Math.Max(icon.Left, window.Left) && pointer.X <= Math.Min(icon.Right, window.Right)
            : pointer.Y >= Math.Max(icon.Top, window.Top) && pointer.Y <= Math.Min(icon.Bottom, window.Bottom);
    }

    /// <summary>A Mac's status item's kind by its identifier (<c>com.apple.menuextra.wifi</c>); null for one that isn't read.</summary>
    public static MenuBarIconKind? MenuBarKind(string? identifier)
    {
        var id = identifier?.ToLowerInvariant() ?? "";
        if (!id.StartsWith("com.apple.menuextra.", StringComparison.Ordinal))
            return null;
        if (id.Contains("battery"))
            return MenuBarIconKind.Battery;
        if (id.Contains("sound") || id.Contains("volume"))
            return MenuBarIconKind.Sound;
        if (id.Contains("clock"))
            return MenuBarIconKind.Clock;
        if (id.Contains("wifi") || id.Contains("airport"))
            return MenuBarIconKind.WiFi;
        if (id.Contains("nowplaying") || id.Contains("now-playing"))
            return MenuBarIconKind.NowPlaying;
        return null;
    }

    /// <summary>A track's place in it as "1:23" ("1:02:03" past an hour).</summary>
    public static string Clock(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    }
}
