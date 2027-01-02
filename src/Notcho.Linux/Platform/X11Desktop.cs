using System.Runtime.InteropServices;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// What the sides and the plate ask of the X server beside GTK: the pointer and its buttons, whether the window in front is
/// full screen on a display, a window moved and sized at once, and a property written. On a connection of its own for the
/// questions, opened once; on GTK's main thread. Points are GTK's, the desktop's logical pixels; the X server's are those
/// times GDK's one scale (whole numbers on X11).
/// </summary>
static partial class X11Desktop
{
    const string Xlib = "libX11.so.6";
    /// <summary>Buttons 1 to 3 in XQueryPointer's mask.</summary>
    const uint ButtonsMask = (1u << 8) | (1u << 9) | (1u << 10);
    const int PropModeReplace = 0;
    const ulong XaCardinal = 6;
    const ulong XaAtom = 4;

    static IntPtr connection;

    /// <summary>GDK's scale on X11, one for every monitor.</summary>
    public static int Scale()
    {
        if (Gdk.Display.GetDefault() is not { } display || display.GetMonitors().GetObject(0) is not Gdk.Monitor monitor)
            return 1;
        return Math.Max(1, monitor.GetScaleFactor());
    }

    /// <summary>Every monitor, the primary one (xrandr's, else the first) first.</summary>
    public static List<(Gdk.Monitor Monitor, bool Primary)> Monitors()
    {
        if (Gdk.Display.GetDefault() is not { } display)
            return [];
        var list = display.GetMonitors();
        var primary = X11.PrimaryMonitor(display);
        var monitors = Enumerable.Range(0, (int)list.GetNItems())
            .Select(i => list.GetObject((uint)i))
            .OfType<Gdk.Monitor>()
            .ToList();
        var main = monitors.FirstOrDefault(m => primary != IntPtr.Zero && m.Handle.DangerousGetHandle() == primary) ?? monitors.FirstOrDefault();
        return monitors.OrderByDescending(m => m == main).Select(m => (m, m == main)).ToList();
    }

    /// <summary>A monitor's id, as the plate and the sides keep it: its connector.</summary>
    public static string IdOf(Gdk.Monitor monitor)
    {
        monitor.GetGeometry(out var bounds);
        return monitor.GetConnector() ?? monitor.GetModel() ?? $"{bounds.X},{bounds.Y}";
    }

    /// <summary>A monitor's whole frame, and its work area (EWMH's, clear of the panels and docks) kept within it.</summary>
    public static (Rect Frame, Rect Work) Areas(Gdk.Monitor monitor)
    {
        monitor.GetGeometry(out var bounds);
        var frame = new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        return (frame, X11.WorkArea(monitor) is { } area ? Intersect(area, frame) : frame);
    }

    /// <summary>The work area on this monitor: X11's is the whole desktop's on some window managers.</summary>
    static Rect Intersect(Rect area, Rect frame)
    {
        var left = Math.Max(area.Left, frame.Left);
        var top = Math.Max(area.Top, frame.Top);
        var right = Math.Min(area.Right, frame.Right);
        var bottom = Math.Min(area.Bottom, frame.Bottom);
        return right > left && bottom > top ? new Rect(left, top, right - left, bottom - top) : frame;
    }

    /// <summary>Notcho's own connection to the X server, for questions about other windows; zero without one.</summary>
    public static IntPtr Connection()
    {
        if (connection == IntPtr.Zero)
            connection = global::Notcho.Linux.Xlib.XOpenDisplay(null);
        return connection;
    }

    static (int X, int Y, uint Mask)? QueryPointer()
    {
        var display = Connection();
        if (display == IntPtr.Zero)
            return null;
        var root = global::Notcho.Linux.Xlib.XDefaultRootWindow(display);
        return XQueryPointer(display, root, out _, out _, out var x, out var y, out _, out _, out var mask) != 0 ? (x, y, mask) : null;
    }

    /// <summary>Where the pointer is, in points; off every display when the X server won't say.</summary>
    public static Point Pointer()
    {
        if (QueryPointer() is not { } at)
            return new Point(-1, -1);
        var scale = Scale();
        return new Point((double)at.X / scale, (double)at.Y / scale);
    }

    /// <summary>A mouse button is held.</summary>
    public static bool IsButtonDown() => QueryPointer() is { } at && (at.Mask & ButtonsMask) != 0;

    /// <summary>
    /// The window in front (EWMH's <c>_NET_ACTIVE_WINDOW</c>) says it's full screen (<c>_NET_WM_STATE_FULLSCREEN</c>), and its
    /// top-left corner is on this display.
    /// </summary>
    public static bool IsFullScreen(Rect display)
    {
        var x = Connection();
        if (x == IntPtr.Zero)
            return false;
        var root = global::Notcho.Linux.Xlib.XDefaultRootWindow(x);
        if (Longs(x, root, "_NET_ACTIVE_WINDOW") is not [var active, ..] || active == 0)
            return false;
        var window = (ulong)active;
        var fullScreen = XInternAtom(x, "_NET_WM_STATE_FULLSCREEN", false);
        if (Longs(x, window, "_NET_WM_STATE") is not { } states || !states.Contains((long)fullScreen))
            return false;
        XTranslateCoordinates(x, window, root, 0, 0, out var left, out var top, out _);
        var scale = Scale();
        return display.Contains(new Point((double)left / scale + 1, (double)top / scale + 1));
    }

    /// <summary>A property of 32-bit items (an atom list, a window), read as the C longs Xlib hands them in; null without it.</summary>
    public static long[]? Longs(IntPtr display, ulong window, string property)
    {
        var atom = XInternAtom(display, property, false);
        var status = XGetWindowProperty(display, window, atom, 0, 64, false, 0, out _, out var format, out var count, out _, out var data);
        if (status != 0 || data == IntPtr.Zero)
            return null;
        try
        {
            if (format != 32)
                return null;
            var items = new long[(int)count];
            Marshal.Copy(data, items, 0, items.Length);
            return items;
        }
        finally
        {
            global::Notcho.Linux.Xlib.XFree(data);
        }
    }

    /// <summary>Moves and sizes a window in one request, in points.</summary>
    public static void MoveResize(Gtk.Window native, Rect frame)
    {
        if (X11.Handles(native) is not { } h)
            return;
        XMoveResizeWindow(h.Display, h.Window,
            (int)Math.Round(frame.X * h.Scale), (int)Math.Round(frame.Y * h.Scale),
            (uint)Math.Max(1, Math.Ceiling(frame.Width * h.Scale)), (uint)Math.Max(1, Math.Ceiling(frame.Height * h.Scale)));
        global::Notcho.Linux.Xlib.XFlush(h.Display);
    }

    /// <summary>
    /// The window's struts (EWMH's <c>_NET_WM_STRUT_PARTIAL</c>, and <c>_NET_WM_STRUT</c> for window managers that read only
    /// that): how far in from each edge of the whole desktop it keeps other windows out, and along which stretch. Null takes
    /// them away.
    /// </summary>
    public static void SetStruts(Gtk.Window native, long[]? partial)
    {
        if (X11.Handles(native) is not { } h)
            return;
        var strutPartial = XInternAtom(h.Display, "_NET_WM_STRUT_PARTIAL", false);
        var strut = XInternAtom(h.Display, "_NET_WM_STRUT", false);
        if (partial is not { Length: 12 })
        {
            XDeleteProperty(h.Display, h.Window, strutPartial);
            XDeleteProperty(h.Display, h.Window, strut);
        }
        else
        {
            XChangeProperty(h.Display, h.Window, strutPartial, XaCardinal, 32, PropModeReplace, partial, 12);
            XChangeProperty(h.Display, h.Window, strut, XaCardinal, 32, PropModeReplace, partial[..4], 4);
        }
        global::Notcho.Linux.Xlib.XFlush(h.Display);
    }

    /// <summary>
    /// The window's kind (EWMH's <c>_NET_WM_WINDOW_TYPE</c>): a dock, which window managers keep the struts of, above the
    /// others and out of the focus, or an ordinary window again. Read when it's mapped, so it's set before.
    /// </summary>
    public static void SetDock(Gtk.Window native, bool dock)
    {
        if (X11.Handles(native) is not { } h)
            return;
        var type = XInternAtom(h.Display, "_NET_WM_WINDOW_TYPE", false);
        var kind = XInternAtom(h.Display, dock ? "_NET_WM_WINDOW_TYPE_DOCK" : "_NET_WM_WINDOW_TYPE_NORMAL", false);
        XChangeProperty(h.Display, h.Window, type, XaAtom, 32, PropModeReplace, [(long)kind], 1);
        global::Notcho.Linux.Xlib.XFlush(h.Display);
    }

    /// <summary>An atom by its name.</summary>
    public static ulong Atom(IntPtr display, string name) => XInternAtom(display, name, false);

    /// <summary>A text property (<c>_NET_WM_NAME</c>'s UTF-8, <c>WM_CLASS</c>'s two strings), its parts split at the nulls.</summary>
    public static string[] Texts(IntPtr display, ulong window, string property)
    {
        var atom = XInternAtom(display, property, false);
        var status = XGetWindowProperty(display, window, atom, 0, 1024, false, 0, out _, out var format, out var count, out _, out var data);
        if (status != 0 || data == IntPtr.Zero)
            return [];
        try
        {
            if (format != 8 || count == 0)
                return [];
            var bytes = new byte[(int)count];
            Marshal.Copy(data, bytes, 0, bytes.Length);
            return System.Text.Encoding.UTF8.GetString(bytes).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        }
        finally
        {
            global::Notcho.Linux.Xlib.XFree(data);
        }
    }

    /// <summary>A window's place on the desktop and its size, in the X server's pixels, without its frame.</summary>
    public static (int X, int Y, int Width, int Height)? Geometry(IntPtr display, ulong window)
    {
        var root = global::Notcho.Linux.Xlib.XDefaultRootWindow(display);
        if (XGetGeometry(display, window, out _, out _, out _, out var width, out var height, out _, out _) == 0)
            return null;
        XTranslateCoordinates(display, window, root, 0, 0, out var x, out var y, out _);
        return (x, y, (int)width, (int)height);
    }

    /// <summary>An EWMH request to the window manager about a window, sent to the root as a pager or taskbar sends it.</summary>
    public static void Ask(IntPtr display, ulong window, string type, long l0, long l1 = 0, long l2 = 0, long l3 = 0, long l4 = 0)
    {
        var root = global::Notcho.Linux.Xlib.XDefaultRootWindow(display);
        var e = new ClientMessage
        {
            Type = 33,
            SendEvent = 1,
            Display = display,
            Window = window,
            MessageType = XInternAtom(display, type, false),
            Format = 32,
            L0 = l0,
            L1 = l1,
            L2 = l2,
            L3 = l3,
            L4 = l4
        };
        XSendEvent(display, root, 0, (1L << 20) | (1L << 19), ref e);
        global::Notcho.Linux.Xlib.XFlush(display);
    }

    /// <summary>XClientMessageEvent on LP64: five longs of data after the header, padded to an XEvent.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct ClientMessage
    {
        public int Type;
        public ulong Serial;
        public int SendEvent;
        public IntPtr Display;
        public ulong Window;
        public ulong MessageType;
        public int Format;
        public long L0;
        public long L1;
        public long L2;
        public long L3;
        public long L4;
        // XSendEvent copies a whole XEvent (24 longs): without these it reads past the end of the struct.
        public long Pad0, Pad1, Pad2, Pad3, Pad4, Pad5, Pad6, Pad7, Pad8, Pad9, Pad10;
    }

    [LibraryImport(Xlib)]
    private static partial int XSendEvent(IntPtr display, ulong window, int propagate, long mask, ref ClientMessage e);

    [LibraryImport(Xlib)]
    private static partial int XGetGeometry(IntPtr display, ulong drawable, out ulong root, out int x, out int y, out uint width, out uint height, out uint border, out uint depth);

    [LibraryImport(Xlib)]
    private static partial int XQueryPointer(IntPtr display, ulong window, out ulong root, out ulong child, out int rootX, out int rootY, out int winX, out int winY, out uint mask);

    [LibraryImport(Xlib, StringMarshalling = StringMarshalling.Utf8)]
    private static partial ulong XInternAtom(IntPtr display, string name, [MarshalAs(UnmanagedType.Bool)] bool onlyIfExists);

    [LibraryImport(Xlib)]
    private static partial int XGetWindowProperty(IntPtr display, ulong window, ulong property, long offset, long length, [MarshalAs(UnmanagedType.Bool)] bool delete, ulong requestedType,
        out ulong actualType, out int actualFormat, out ulong count, out ulong bytesAfter, out IntPtr data);

    [LibraryImport(Xlib)]
    private static partial int XChangeProperty(IntPtr display, ulong window, ulong property, ulong type, int format, int mode, long[] data, int count);

    [LibraryImport(Xlib)]
    private static partial int XDeleteProperty(IntPtr display, ulong window, ulong property);

    [LibraryImport(Xlib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool XTranslateCoordinates(IntPtr display, ulong from, ulong to, int x, int y, out int toX, out int toY, out ulong child);

    [LibraryImport(Xlib)]
    private static partial int XMoveResizeWindow(IntPtr display, ulong window, int x, int y, uint width, uint height);
}
