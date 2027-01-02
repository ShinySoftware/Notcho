using System.Runtime.InteropServices;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Linux;

/// <summary>
/// The plate's window with GTK on X11 (XWayland included): frameless and clear round the plate, on every workspace and out
/// of the taskbar and pager, kept from the keyboard as the notch's window is, placed with the X server's own move, above app
/// windows or just above the desktop (EWMH's states, as the desktop widgets are). Keep clear makes it a dock with struts
/// (<c>_NET_WM_STRUT_PARTIAL</c>), so window managers lay other windows out short of its band, as a panel's.
/// </summary>
/// <remarks>
/// Registered only on X11 (see MauiProgram): Wayland lets no app place a window, keep one above the others or keep a band
/// clear. A strut is measured from the edge of the whole desktop, so a band on an edge where two displays meet reserves
/// nothing there, as EWMH has it.
/// </remarks>
sealed class LinuxPlateWindows : IPlateWindows
{
    const string CssClass = "notcho-plate";
    const string Css = "window.notcho-plate, window.notcho-plate > * { background: transparent; box-shadow: none; }";
    const int IdlePriority = 200;
    /// <summary>How long after a map the window manager may still have moved it, when it's put back.</summary>
    const uint ReplaceAfterMs = 120;

    bool cssAdded;
    Gtk.Window? native;
    Rect? frame;
    PlateWindowMode mode = PlateWindowMode.OnTop;
    long[]? struts;
    /// <summary>The plate's own band: the display's connector, the edge and its depth, given back in <see cref="GetScreen"/>.</summary>
    (string Id, PlateEdge Edge, double Depth)? band;

    public void Configure(Window window)
    {
        if (window.Handler?.PlatformView is not Gtk.Window gtk)
            return;
        this.native = gtk;
        gtk.SetDecorated(false);
        gtk.SetResizable(false);
        gtk.AddCssClass(CssClass);
        if (!this.cssAdded && Gdk.Display.GetDefault() is { } display)
        {
            this.cssAdded = true;
            var provider = Gtk.CssProvider.New();
            provider.LoadFromString(Css);
            Gtk.StyleContext.AddProviderForDisplay(display, provider, 800);
        }
        PanelKeyboard.KeepFromKeyboard(gtk);
        gtk.OnRealize += (_, _) => X11.NoFocusOnMap(gtk);
        gtk.OnMap += (_, _) => this.Settle(gtk);
        if (gtk.GetRealized())
            X11.NoFocusOnMap(gtk);
        if (gtk.GetMapped())
            this.Settle(gtk);
    }

    /// <summary>Its layer, its struts and its place, asked again each time it's mapped, as the window manager drops them on an unmap.</summary>
    void Settle(Gtk.Window gtk)
    {
        X11.Layer(gtk, this.mode != PlateWindowMode.Behind);
        X11Desktop.SetStruts(gtk, this.struts);
        if (this.frame is not { } at)
            return;
        X11Desktop.MoveResize(gtk, at);
        GLib.Functions.TimeoutAdd(IdlePriority, ReplaceAfterMs, () =>
        {
            if (gtk.GetMapped() && this.frame is { } still)
                X11Desktop.MoveResize(gtk, still);
            return false;
        });
    }

    public void SetMode(Window window, PlateWindowMode mode)
    {
        this.mode = mode;
        if (window.Handler?.PlatformView is Gtk.Window gtk && gtk.GetMapped())
            X11.Layer(gtk, mode != PlateWindowMode.Behind);
    }

    public PlateScreen GetScreen(string? displayId)
    {
        var monitors = X11Desktop.Monitors();
        var found = (String.IsNullOrEmpty(displayId) ? null : monitors.FirstOrDefault(m => X11Desktop.IdOf(m.Monitor) == displayId).Monitor)
            ?? monitors.FirstOrDefault().Monitor;
        if (found == null)
            return new PlateScreen(null, new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1032), false);
        var (frame, work) = X11Desktop.Areas(found);
        var id = X11Desktop.IdOf(found);
        // The plate's own band is out of the work area: the plate goes where it would be without it.
        if (this.band is { } own && own.Id == id)
            work = WithoutBand(work, frame, own.Edge, own.Depth);
        var primary = monitors.FirstOrDefault(m => m.Primary).Monitor == found;
        return new PlateScreen(primary ? null : id, frame, work, false, DockEdge(frame, work));
    }

    /// <summary>The edge the work area leaves the most of: where the desktop's panel or dock is.</summary>
    static PlateEdge DockEdge(Rect frame, Rect work)
    {
        var insets = new (PlateEdge Edge, double Depth)[]
        {
            (PlateEdge.Bottom, frame.Bottom - work.Bottom),
            (PlateEdge.Left, work.Left - frame.Left),
            (PlateEdge.Right, frame.Right - work.Right),
            (PlateEdge.Top, work.Top - frame.Top)
        };
        var most = insets.MaxBy(i => i.Depth);
        return most.Depth > 1 ? most.Edge : PlateEdge.Bottom;
    }

    static Rect WithoutBand(Rect work, Rect frame, PlateEdge edge, double depth) => edge switch
    {
        PlateEdge.Top => new Rect(work.X, Math.Max(frame.Top, work.Top - depth), work.Width, work.Height + Math.Min(depth, work.Top - frame.Top)),
        PlateEdge.Left => new Rect(Math.Max(frame.Left, work.Left - depth), work.Y, work.Width + Math.Min(depth, work.Left - frame.Left), work.Height),
        PlateEdge.Right => new Rect(work.X, work.Y, Math.Min(frame.Right, work.Right + depth) - work.X, work.Height),
        _ => new Rect(work.X, work.Y, work.Width, Math.Min(frame.Bottom, work.Bottom + depth) - work.Y)
    };

    public Rect? GetFrame(Window window)
    {
        if (window.Handler?.PlatformView is Gtk.Window gtk && gtk.GetMapped() && X11.Position(gtk) is { } at && this.frame is { } size)
            return new Rect(at.X, at.Y, size.Width, size.Height);
        return this.frame;
    }

    public void SetFrame(Window window, Rect frame)
    {
        this.frame = frame;
        if (window.Handler?.PlatformView is not Gtk.Window gtk)
            return;
        gtk.SetDefaultSize((int)Math.Ceiling(frame.Width), (int)Math.Ceiling(frame.Height));
        if (gtk.GetMapped())
            X11Desktop.MoveResize(gtk, frame);
    }

    public void SetVisible(Window window, bool visible)
    {
        if (window.Handler?.PlatformView is not Gtk.Window gtk || gtk.GetVisible() == visible)
            return;
        // Shown rather than presented: presenting asks for the focus.
        gtk.SetVisible(visible);
    }

    public void AttachDrag(Window window, View handle)
    {
        void Attach()
        {
            if (window.Handler?.PlatformView is not Gtk.Window gtk || handle.Handler?.PlatformView is not Gtk.Widget widget || widget.GetData("notcho-drag") != IntPtr.Zero)
                return;
            widget.SetData("notcho-drag", new IntPtr(1));
            var click = Gtk.GestureClick.New();
            click.SetButton(1);
            click.OnPressed += (gesture, args) =>
            {
                if (gtk.GetSurface() is not { } surface || gesture.GetCurrentEventDevice() is not { } device)
                    return;
                widget.TranslateCoordinates(gtk, args.X, args.Y, out var x, out var y);
                gdk_toplevel_begin_move(surface.Handle.DangerousGetHandle(), device.Handle.DangerousGetHandle(), 1, x, y, gesture.GetCurrentEventTime());
            };
            widget.AddController(click);
        }
        Attach();
        handle.HandlerChanged += (_, _) => Attach();
    }

    /// <summary>Struts need nothing asked for on X11.</summary>
    public bool CanReserve => true;

    public void AskToReserve()
    {
    }

    public event EventHandler? CanReserveChanged
    {
        add { }
        remove { }
    }

    public void Reserve(Window window, PlateScreen screen, Rect band, PlateEdge edge)
    {
        if (window.Handler?.PlatformView is not Gtk.Window gtk)
            return;
        var monitors = X11Desktop.Monitors();
        var monitor = (screen.Id == null ? monitors.FirstOrDefault(m => m.Primary) : monitors.FirstOrDefault(m => X11Desktop.IdOf(m.Monitor) == screen.Id)).Monitor;
        if (monitor == null)
            return;
        var desktop = monitors.Select(m => X11Desktop.Areas(m.Monitor).Frame).Aggregate((a, b) => a.Union(b));
        var struts = PlateStruts.For(desktop, band, edge, X11Desktop.Scale());
        var depth = edge is PlateEdge.Left or PlateEdge.Right ? band.Width : band.Height;
        this.band = (X11Desktop.IdOf(monitor), edge, depth);
        if (this.struts is { } had && had.SequenceEqual(struts))
            return;
        var first = this.struts == null;
        this.struts = struts;
        if (first)
            this.Remap(gtk, dock: true);
        else
            X11Desktop.SetStruts(gtk, struts);
    }

    public void Release(Window window)
    {
        if (this.struts == null)
            return;
        this.struts = null;
        this.band = null;
        if (window.Handler?.PlatformView is Gtk.Window gtk)
            this.Remap(gtk, dock: false);
    }

    /// <summary>A window's kind is read as it's mapped, so it's hidden, changed and shown again (its struts set on the map).</summary>
    void Remap(Gtk.Window gtk, bool dock)
    {
        var shown = gtk.GetVisible();
        if (shown)
            gtk.SetVisible(false);
        X11Desktop.SetDock(gtk, dock);
        if (shown)
            gtk.SetVisible(true);
        else
            X11Desktop.SetStruts(gtk, this.struts);
    }

    public Point PointerPosition => X11Desktop.Pointer();

    public bool IsFullScreen(PlateScreen screen) => X11Desktop.IsFullScreen(screen.Frame);

    [DllImport("libgtk-4.so.1")]
    static extern void gdk_toplevel_begin_move(IntPtr toplevel, IntPtr device, int button, double x, double y, uint timestamp);
}
