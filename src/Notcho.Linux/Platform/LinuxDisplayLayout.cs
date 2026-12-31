using Shiny;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// Where the displays are, from GTK's monitors, for the Keyboard and Mouse feature's edges (Linux has no window snapper to
/// say it): in GTK's units, the desktop's logical pixels, the primary display first.
/// </summary>
[Singleton]
sealed class LinuxDisplayLayout : IDisplayLayout
{
    public IReadOnlyList<SnapDisplay> Displays()
    {
        if (Gdk.Display.GetDefault() is not { } display)
            return [];
        var list = display.GetMonitors();
        var monitors = Enumerable.Range(0, (int)list.GetNItems())
            .Select(i => list.GetObject((uint)i))
            .OfType<Gdk.Monitor>()
            .ToList();
        var primary = X11.PrimaryMonitor(display);
        return monitors
            .OrderByDescending(m => primary != IntPtr.Zero && m.Handle.DangerousGetHandle() == primary)
            .Select(Describe)
            .ToList();
    }

    static SnapDisplay Describe(Gdk.Monitor monitor)
    {
        monitor.GetGeometry(out var bounds);
        var frame = new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        var name = monitor.GetModel() ?? monitor.GetConnector() ?? "";
        return new SnapDisplay(monitor.GetConnector() ?? name, name, frame, frame, 1);
    }
}
