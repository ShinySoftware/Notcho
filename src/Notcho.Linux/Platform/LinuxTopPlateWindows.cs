using System.Runtime.InteropServices;
using Notcho.Platform;
using Notcho.Services;
using Shiny;
using MauiWindow = Microsoft.Maui.Controls.Window;

namespace Notcho.Linux;

/// <summary>
/// The wide top plate's window on Linux: frameless and see-through, kept above other windows and on every workspace, out
/// of the taskbar, on X11 (in a Wayland session through XWayland, as the notch is). It starts where the window manager's
/// work area does, so under GNOME's top bar, which nothing may cover, and across KDE's or Xfce's full width. Only its
/// pieces take clicks (its input region). At the whole width it keeps the band it covers from other windows with a strut,
/// so maximized windows start below it, and the notch is placed up over the band (see <see cref="TopInset"/>).
/// </summary>
/// <remarks>Points are GDK's application pixels; X is told in the display's own, times the monitor's scale.</remarks>
[Singleton]
sealed class LinuxTopPlateWindows : ITopPlateWindows
{
    const string CssClass = "notcho-top-plate";
    const string Css = "window.notcho-top-plate, window.notcho-top-plate > * { background: transparent; box-shadow: none; }";
    static bool cssAdded;

    /// <summary>A plate's window: its display, and the band it keeps, in points, once it keeps one.</summary>
    sealed class Placed
    {
        public string? DisplayId;
        public double? Band;
        public Gtk.Window? Native;
        /// <summary>The notch's window, made a dock with it while it keeps a band, so it can sit over the band too.</summary>
        public Gtk.Window? Notch;
    }

    readonly Dictionary<MauiWindow, Placed> placed = [];
    /// <summary>
    /// How far down from each display's top the work area started before any plate kept a band there (GNOME's top bar, a
    /// panel): where a plate's window goes, and what's left of the work area's top once it's taken off.
    /// </summary>
    readonly Dictionary<string, double> clearOf = [];

    static Gtk.Window? Native(MauiWindow window) => window.Handler?.PlatformView as Gtk.Window;

    public bool HasCornerIndicator => false;

    public bool IsAsideKeyDown => this.AnyNative() is { } native && X11.Held(native).Alt;

    public bool IsButtonDown => this.AnyNative() is { } native && X11.Held(native).Button;

    Gtk.Window? AnyNative() => this.placed.Values.Select(p => p.Native).FirstOrDefault(n => n != null && n.GetMapped());

    public void Configure(MauiWindow window)
    {
        if (Native(window) is not { } native)
            return;
        native.SetDecorated(false);
        native.SetResizable(true);
        native.AddCssClass(CssClass);
        AddCss();
        // Never the keyboard: there's nothing in it to type in.
        native.SetFocusVisible(false);
        native.OnRealize += (_, _) =>
        {
            X11.NoFocusOnMap(native);
            // A dock from the start: GNOME keeps any other window inside the work area, below its own band.
            X11.WindowType(native, "DOCK");
        };
        native.OnMap += (_, _) =>
        {
            // The window manager drops a window's states as it unmaps it, and may place it as it maps it: both again.
            X11.KeepAbove(native);
            if (this.placed.TryGetValue(window, out var at) && at.Band is { } band)
                this.Keep(window, at, band);
        };
    }

    static void AddCss()
    {
        if (cssAdded || Gdk.Display.GetDefault() is not { } display)
            return;
        cssAdded = true;
        var provider = Gtk.CssProvider.New();
        provider.LoadFromString(Css);
        Gtk.StyleContext.AddProviderForDisplay(display, provider, 800);
    }

    /// <summary>The monitor on this connector, or the main one for null or one that's gone, with its key for <see cref="clearOf"/>.</summary>
    static (Gdk.Monitor Monitor, string Key)? MonitorOf(string? displayId)
    {
        if (Gdk.Display.GetDefault() is not { } display)
            return null;
        var monitors = display.GetMonitors();
        var all = new List<Gdk.Monitor>();
        for (uint i = 0; i < monitors.GetNItems(); i++)
        {
            if (monitors.GetObject(i) is Gdk.Monitor monitor)
                all.Add(monitor);
        }
        var primary = X11.PrimaryMonitor(display);
        var chosen = all.FirstOrDefault(m => displayId != null && m.GetConnector() == displayId)
            ?? all.FirstOrDefault(m => primary != IntPtr.Zero && m.Handle.DangerousGetHandle() == primary)
            ?? all.FirstOrDefault();
        return chosen == null ? null : (chosen, chosen.GetConnector() ?? "");
    }

    static Rect Bounds(Gdk.Monitor monitor)
    {
        monitor.GetGeometry(out var g);
        return new Rect(g.X, g.Y, g.Width, g.Height);
    }

    /// <summary>How far below the display's top the work area starts now.</summary>
    static double WorkTop(Gdk.Monitor monitor) => X11.WorkArea(monitor) is { } work ? Math.Max(0, work.Y - Bounds(monitor).Y) : 0;

    public void Place(MauiWindow window, string? displayId, Rect frame, MauiWindow? notch, bool covers, bool fullWidth)
    {
        if (Native(window) is not { } native || MonitorOf(displayId) is not { } found)
            return;
        if (!this.placed.TryGetValue(window, out var at))
        {
            at = new Placed();
            this.placed[window] = at;
        }
        at.DisplayId = displayId;
        at.Native = native;
        var bounds = Bounds(found.Monitor);
        // Measured while no plate keeps a band on the display, so the plate's own isn't counted.
        if (!this.placed.Values.Any(p => p.Band != null && p.DisplayId == displayId) || !this.clearOf.ContainsKey(found.Key))
            this.clearOf[found.Key] = WorkTop(found.Monitor);
        var where = new Rect(bounds.X + frame.X, bounds.Y + frame.Y, frame.Width, frame.Height);
        native.SetDefaultSize((int)Math.Ceiling(frame.Width), (int)Math.Ceiling(frame.Height));
        window.Width = frame.Width;
        window.Height = frame.Height;
        X11.MoveResize(native, where);
        at.Notch = notch == null ? null : Native(notch);
        if (at.Notch is { } over)
            X11.StackUnder(native, over);

        if (fullWidth)
        {
            var band = frame.Bottom - TopPlateLayout.Dip;
            if (at.Band != band)
            {
                at.Band = band;
                this.Keep(window, at, band);
            }
        }
        else if (at.Band != null)
        {
            Letgo(at);
        }
    }

    /// <summary>The strut for a band, in the root's points: from the root's top, across the display.</summary>
    void Keep(MauiWindow window, Placed at, double band)
    {
        if (at.Native is not { } native || MonitorOf(at.DisplayId) is not { } found)
            return;
        var bounds = Bounds(found.Monitor);
        // The notch goes up over the band with the plate, as the work area it's placed from starts below it.
        if (at.Notch is { } notch)
            X11.WindowType(notch, "DOCK");
        X11.Strut(native, (bounds.Y + band, bounds.X, bounds.Right));
    }

    public void Release(MauiWindow window)
    {
        if (this.placed.Remove(window, out var at) && at.Band != null)
            Letgo(at);
    }

    /// <summary>Gives the band back, and the notch's window goes back to being an ordinary one, kept above.</summary>
    static void Letgo(Placed at)
    {
        at.Band = null;
        if (at.Native is { } native)
            X11.Strut(native, null);
        if (at.Notch is { } notch)
            X11.WindowType(notch, "NORMAL");
    }

    public double ClearTop(string? displayId)
    {
        if (MonitorOf(displayId) is not { } found)
            return 0;
        if (!this.clearOf.ContainsKey(found.Key))
            this.clearOf[found.Key] = WorkTop(found.Monitor);
        return this.clearOf[found.Key];
    }

    public double TopInset(string? displayId)
    {
        if (MonitorOf(displayId) is not { } found || !this.clearOf.TryGetValue(found.Key, out var clear))
            return 0;
        if (!this.placed.Values.Any(p => p.Band != null && p.DisplayId == displayId))
            return 0;
        // Only what the window manager has actually taken out of the work area so far.
        return Math.Max(0, WorkTop(found.Monitor) - clear);
    }

    public void Shape(MauiWindow window, IReadOnlyList<(Rect Frame, CornerRadius Corners)> pieces)
    {
        var surface = Native(window)?.GetSurface()?.Handle.DangerousGetHandle() ?? IntPtr.Zero;
        if (surface == IntPtr.Zero)
            return;
        var region = Cairo.cairo_region_create();
        if (region == IntPtr.Zero)
            return;
        foreach (var (frame, _) in pieces)
        {
            var box = new Cairo.Rectangle
            {
                X = (int)Math.Floor(frame.X),
                Y = (int)Math.Floor(frame.Y),
                Width = (int)Math.Ceiling(frame.Width),
                Height = (int)Math.Ceiling(frame.Height)
            };
            Cairo.cairo_region_union_rectangle(region, ref box);
        }
        Cairo.gdk_surface_set_input_region(surface, region);
        Cairo.cairo_region_destroy(region);
    }

    public void SetVisible(MauiWindow window, bool visible)
    {
        if (Native(window) is not { } native)
            return;
        native.SetVisible(visible);
        // Hidden, its band is the window manager's to give back; kept, it's sent again as the window maps.
        if (!visible && this.placed.TryGetValue(window, out var at) && at.Band != null)
            Letgo(at);
    }

    public bool IsFullScreen(string? displayId) => this.AnyNative() is { } native && X11.ActiveIsFullScreen(native);

    public Point PointerOn(string? displayId)
    {
        if (this.AnyNative() is not { } native || X11.Pointer(native) is not { } at || MonitorOf(displayId) is not { } found)
            return new Point(-1, -1);
        var scale = Math.Max(1, found.Monitor.GetScaleFactor());
        var bounds = Bounds(found.Monitor);
        return new Point(at.X / (double)scale - bounds.X, at.Y / (double)scale - bounds.Y);
    }

    static class Cairo
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct Rectangle
        {
            public int X;
            public int Y;
            public int Width;
            public int Height;
        }

        [DllImport("libgtk-4.so.1")]
        public static extern void gdk_surface_set_input_region(IntPtr surface, IntPtr region);

        [DllImport("libcairo.so.2")]
        public static extern IntPtr cairo_region_create();

        [DllImport("libcairo.so.2")]
        public static extern int cairo_region_union_rectangle(IntPtr region, ref Rectangle rectangle);

        [DllImport("libcairo.so.2")]
        public static extern void cairo_region_destroy(IntPtr region);
    }
}
