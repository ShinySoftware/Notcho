using System.Runtime.InteropServices;

namespace Notcho.Linux;

/// <summary>
/// The X11 calls behind the windows this head asks the window manager things about: desktop widgets kept below
/// everything and placed, and the edge light kept above it. Each first checks the window really is on X11 (under
/// Wayland, GDK's X11 calls abort the app).
/// </summary>
static class X11
{
    const string GtkLibrary = "libgtk-4.so.1";
    const string GObject = "libgobject-2.0.so.0";
    const string Xlib = "libX11.so.6";
    const int ClientMessage = 33;
    const long SubstructureRedirectMask = 1L << 20;
    const long SubstructureNotifyMask = 1L << 19;
    const long NetWmStateRemove = 0;
    const long NetWmStateAdd = 1;
    // _NET_RESTACK_WINDOW's source (2, a pager or other tool) and X's stack mode Below.
    const long RestackFromTool = 2;
    const long RestackBelow = 1;

    /// <summary>
    /// A Wayland session, from its environment. Good before GTK has started (when the services are registered); once
    /// it has, <see cref="Handles"/> checks the window itself.
    /// </summary>
    public static bool IsWaylandSession
        => !String.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")) ||
           String.Equals(Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"), "wayland", StringComparison.OrdinalIgnoreCase);

    [DllImport(GObject)]
    static extern IntPtr g_type_from_name(string name);

    [DllImport(GObject)]
    static extern bool g_type_check_instance_is_a(IntPtr instance, IntPtr type);

    [DllImport(GtkLibrary)]
    static extern ulong gdk_x11_surface_get_xid(IntPtr surface);

    [DllImport(GtkLibrary)]
    static extern void gdk_x11_surface_set_user_time(IntPtr surface, uint timestamp);

    [DllImport(GtkLibrary)]
    static extern IntPtr gdk_x11_display_get_xdisplay(IntPtr display);

    [DllImport(GtkLibrary)]
    static extern IntPtr gdk_x11_display_get_primary_monitor(IntPtr display);

    [DllImport(GtkLibrary)]
    static extern void gdk_x11_monitor_get_workarea(IntPtr monitor, out GdkRectangle workarea);

    [StructLayout(LayoutKind.Sequential)]
    struct GdkRectangle
    {
        public int X;
        public int Y;
        public int Width;
        public int Height;
    }

    [DllImport(Xlib)]
    static extern IntPtr XInternAtom(IntPtr display, string name, bool onlyIfExists);

    [DllImport(Xlib)]
    static extern int XSendEvent(IntPtr display, ulong window, bool propagate, long mask, ref XClientMessageEvent e);

    [DllImport(Xlib)]
    static extern ulong XDefaultRootWindow(IntPtr display);

    [DllImport(Xlib)]
    static extern int XMoveWindow(IntPtr display, ulong window, int x, int y);

    [DllImport(Xlib)]
    static extern bool XTranslateCoordinates(IntPtr display, ulong src, ulong dest, int x, int y, out int destX, out int destY, out ulong child);

    [DllImport(Xlib)]
    static extern bool XQueryPointer(IntPtr display, ulong window, out ulong root, out ulong child, out int rootX, out int rootY, out int x, out int y, out uint mask);

    [DllImport(Xlib)]
    static extern int XFlush(IntPtr display);

    [StructLayout(LayoutKind.Sequential)]
    struct XClientMessageEvent
    {
        public int Type;
        public ulong Serial;
        public int SendEvent;
        public IntPtr Display;
        public ulong Window;
        public IntPtr MessageType;
        public int Format;
        public long L0;
        public long L1;
        public long L2;
        public long L3;
        public long L4;
        // XSendEvent copies a whole XEvent (24 longs): without these it reads past the end of the struct.
        public long Pad0, Pad1, Pad2, Pad3, Pad4, Pad5, Pad6, Pad7, Pad8, Pad9, Pad10;
    }

    /// <summary>The GObject is of that GDK type, such as GdkX11Surface: false when GDK runs on another backend.</summary>
    static bool Is(IntPtr instance, string typeName)
    {
        var type = g_type_from_name(typeName);
        return instance != IntPtr.Zero && type != IntPtr.Zero && g_type_check_instance_is_a(instance, type);
    }

    /// <summary>The X display and window behind a GTK window, or null off X11 or before it's realized.</summary>
    internal static (IntPtr Display, ulong Window, int Scale)? Handles(Gtk.Window native)
    {
        if (native.GetSurface() is not { } surface || Gdk.Display.GetDefault() is not { } display)
            return null;
        var surfaceHandle = surface.Handle.DangerousGetHandle();
        if (!Is(surfaceHandle, "GdkX11Surface"))
            return null;
        var xid = gdk_x11_surface_get_xid(surfaceHandle);
        var xdisplay = gdk_x11_display_get_xdisplay(display.Handle.DangerousGetHandle());
        return xid == 0 || xdisplay == IntPtr.Zero ? null : (xdisplay, xid, Math.Max(1, surface.GetScaleFactor()));
    }

    /// <summary>The monitor with the main desktop (xrandr's primary), or null off X11.</summary>
    public static IntPtr PrimaryMonitor(Gdk.Display display)
    {
        var handle = display.Handle.DangerousGetHandle();
        return Is(handle, "GdkX11Display") ? gdk_x11_display_get_primary_monitor(handle) : IntPtr.Zero;
    }

    /// <summary>
    /// The part of a monitor clear of panels and docks (EWMH's work area), in the same points as <see cref="Position"/>;
    /// null off X11, where the caller falls back to the monitor's whole geometry.
    /// </summary>
    public static Rect? WorkArea(Gdk.Monitor monitor)
    {
        var handle = monitor.Handle.DangerousGetHandle();
        if (!Is(handle, "GdkX11Monitor"))
            return null;
        try
        {
            gdk_x11_monitor_get_workarea(handle, out var area);
            return area.Width > 0 && area.Height > 0 ? new Rect(area.X, area.Y, area.Width, area.Height) : null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Over app windows or behind them, on every workspace and out of the taskbar and pager, taking away the other
    /// layer first: a desktop widget pinned on top, or put back behind.
    /// </summary>
    public static void Layer(Gtk.Window native, bool above)
    {
        if (Handles(native) is not { } h)
            return;
        var other = above ? "_NET_WM_STATE_BELOW" : "_NET_WM_STATE_ABOVE";
        Send(h.Display, h.Window, "_NET_WM_STATE", NetWmStateRemove, (long)XInternAtom(h.Display, other, false), 0, 1);
        Pin(native, above ? "_NET_WM_STATE_ABOVE" : "_NET_WM_STATE_BELOW");
    }

    /// <summary>
    /// Over other windows or not, and nothing else about it changed: an ordinary window that floats when asked (a virtual
    /// display's), staying in the taskbar so it can be picked to share. Asked again each time it's mapped, as the window
    /// manager drops it on an unmap.
    /// </summary>
    public static void Above(Gtk.Window native, bool above)
    {
        if (Handles(native) is not { } h)
            return;
        Send(h.Display, h.Window, "_NET_WM_STATE", above ? NetWmStateAdd : NetWmStateRemove, (long)XInternAtom(h.Display, "_NET_WM_STATE_ABOVE", false), 0, 1);
        XFlush(h.Display);
    }

    /// <summary>
    /// Just under <paramref name="sibling"/> in the stack, through EWMH's restack request (from a tool, which the window
    /// manager honours where it wouldn't an app's own raise): for something kept above app windows that still mustn't
    /// cover the notch, which is in the same layer. Asked each time the window is mapped, as a newly mapped window goes on
    /// top of its layer.
    /// </summary>
    public static void StackUnder(Gtk.Window native, Gtk.Window sibling)
    {
        if (Handles(native) is not { } h || Handles(sibling) is not { } s)
            return;
        Send(h.Display, h.Window, "_NET_RESTACK_WINDOW", RestackFromTool, (long)s.Window, RestackBelow);
        XFlush(h.Display);
    }

    /// <summary>Below other windows, on every workspace, and out of the taskbar and pager (EWMH).</summary>
    public static void KeepBelow(Gtk.Window native) => Pin(native, "_NET_WM_STATE_BELOW");

    /// <summary>Above other windows (full screen ones too, where the window manager allows), on every workspace, and out of the taskbar and pager.</summary>
    public static void KeepAbove(Gtk.Window native) => Pin(native, "_NET_WM_STATE_ABOVE");

    /// <summary>
    /// Not given the focus when it's mapped: a user time of 0 is EWMH's way of saying so. Between realizing the window
    /// and mapping it, since that's when the window manager reads it.
    /// </summary>
    public static void NoFocusOnMap(Gtk.Window native)
    {
        var surface = native.GetSurface()?.Handle.DangerousGetHandle() ?? IntPtr.Zero;
        if (Is(surface, "GdkX11Surface"))
            gdk_x11_surface_set_user_time(surface, 0);
    }

    /// <summary>
    /// The window manager drops these when the window is unmapped, and ignores a request for a window it hasn't mapped
    /// yet: so it's asked each time the window is mapped.
    /// </summary>
    static void Pin(Gtk.Window native, string layer)
    {
        if (Handles(native) is not { } h)
            return;
        AddState(h.Display, h.Window, layer, "_NET_WM_STATE_STICKY");
        AddState(h.Display, h.Window, "_NET_WM_STATE_SKIP_TASKBAR", "_NET_WM_STATE_SKIP_PAGER");
        Send(h.Display, h.Window, "_NET_WM_DESKTOP", unchecked((long)0xFFFFFFFF), 1);
        XFlush(h.Display);
    }

    static void AddState(IntPtr display, ulong window, string first, string second)
        => Send(display, window, "_NET_WM_STATE", NetWmStateAdd, (long)XInternAtom(display, first, false), (long)XInternAtom(display, second, false), 1);

    static void Send(IntPtr display, ulong window, string type, long l0, long l1 = 0, long l2 = 0, long l3 = 0)
    {
        var e = new XClientMessageEvent
        {
            Type = ClientMessage,
            SendEvent = 1,
            Display = display,
            Window = window,
            MessageType = XInternAtom(display, type, false),
            Format = 32,
            L0 = l0,
            L1 = l1,
            L2 = l2,
            L3 = l3
        };
        XSendEvent(display, XDefaultRootWindow(display), false, SubstructureRedirectMask | SubstructureNotifyMask, ref e);
    }

    public static Point? Position(Gtk.Window native)
    {
        if (Handles(native) is not { } h)
            return null;
        XTranslateCoordinates(h.Display, h.Window, XDefaultRootWindow(h.Display), 0, 0, out var x, out var y, out _);
        return new Point((double)x / h.Scale, (double)y / h.Scale);
    }

    /// <summary>
    /// Where X last saw the pointer, on the whole desktop and in its own pixels; null off X11. Under XWayland it stays
    /// where it was while the pointer is over a Wayland window.
    /// </summary>
    public static (int X, int Y)? Pointer(Gtk.Window native)
    {
        if (Handles(native) is not { } h)
            return null;
        XQueryPointer(h.Display, XDefaultRootWindow(h.Display), out _, out _, out var x, out var y, out _, out _, out _);
        return (x, y);
    }

    public static void Move(Gtk.Window native, Point topLeft)
    {
        if (Handles(native) is not { } h)
            return;
        XMoveWindow(h.Display, h.Window, (int)Math.Round(topLeft.X * h.Scale), (int)Math.Round(topLeft.Y * h.Scale));
        XFlush(h.Display);
    }
}
