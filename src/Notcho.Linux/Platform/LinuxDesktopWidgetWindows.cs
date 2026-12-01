using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// Desktop widgets on GTK: an undecorated window, clear around the card, dragged by its header (the
/// compositor moves it, which works on Wayland too). On X11 the window manager is also asked to keep it below
/// other windows, on every workspace and out of the taskbar and pager, and it can be placed and found again.
/// Wayland lets an app do none of that: there it's an ordinary window wherever the compositor puts it.
/// </summary>
[Singleton]
sealed class LinuxDesktopWidgetWindows : IDesktopWidgetWindows
{
    const string CssClass = "notcho-widget";
    const string Css = "window.notcho-widget, window.notcho-widget > * { background: transparent; box-shadow: none; }";
    static bool cssAdded;

    public void Configure(Window window, View dragHandle)
    {
        if (window.Handler?.PlatformView is not Gtk.Window native)
            return;

        native.SetDecorated(false);
        native.SetResizable(false);
        native.AddCssClass(CssClass);
        AddCss();

        native.OnMap += (_, _) => X11.KeepBelow(native);
        if (native.GetMapped())
            X11.KeepBelow(native);

        AttachDrag(native, dragHandle);
        dragHandle.HandlerChanged += (_, _) => AttachDrag(native, dragHandle);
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

    /// <summary>A press on the header hands the window to the compositor to move, as a title bar would.</summary>
    static void AttachDrag(Gtk.Window native, View handle)
    {
        if (handle.Handler?.PlatformView is not Gtk.Widget widget || widget.GetData("notcho-drag") != IntPtr.Zero)
            return;
        widget.SetData("notcho-drag", new IntPtr(1));

        var click = Gtk.GestureClick.New();
        click.SetButton(1);
        click.OnPressed += (gesture, args) =>
        {
            if (native.GetSurface() is not { } surface || gesture.GetCurrentEventDevice() is not { } device)
                return;
            widget.TranslateCoordinates(native, args.X, args.Y, out var x, out var y);
            Native.gdk_toplevel_begin_move(surface.Handle.DangerousGetHandle(), device.Handle.DangerousGetHandle(), 1, x, y, gesture.GetCurrentEventTime());
        };
        widget.AddController(click);
    }

    public Point? GetPosition(Window window) => window.Handler?.PlatformView is Gtk.Window native ? X11.Position(native) : null;

    public void SetPosition(Window window, Point topLeft)
    {
        if (window.Handler?.PlatformView is Gtk.Window native)
            X11.Move(native, topLeft);
    }

    public void SetSize(Window window, Size size)
    {
        if (window.Handler?.PlatformView is Gtk.Window native)
            native.SetDefaultSize((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height));
    }

    public Rect WorkArea
    {
        get
        {
            var monitors = Gdk.Display.GetDefault()?.GetMonitors();
            if (monitors?.GetObject(0) is Gdk.Monitor monitor)
            {
                monitor.GetGeometry(out var g);
                return new Rect(g.X, g.Y, g.Width, g.Height);
            }
            return new Rect(0, 0, 1920, 1080);
        }
    }

    static class Native
    {
        [DllImport("libgtk-4.so.1")]
        public static extern void gdk_toplevel_begin_move(IntPtr toplevel, IntPtr device, int button, double x, double y, uint timestamp);
    }

    /// <summary>
    /// The X11 calls behind keeping a widget below and placing it. Each first checks the window really is on
    /// X11 (under Wayland, GDK's X11 calls abort the app).
    /// </summary>
    static class X11
    {
        const string Gtk = "libgtk-4.so.1";
        const string GObject = "libgobject-2.0.so.0";
        const string Xlib = "libX11.so.6";
        const int ClientMessage = 33;
        const long SubstructureRedirectMask = 1L << 20;
        const long SubstructureNotifyMask = 1L << 19;
        const long NetWmStateAdd = 1;

        [DllImport(GObject)]
        static extern IntPtr g_type_from_name(string name);

        [DllImport(GObject)]
        static extern bool g_type_check_instance_is_a(IntPtr instance, IntPtr type);

        [DllImport(Gtk)]
        static extern ulong gdk_x11_surface_get_xid(IntPtr surface);

        [DllImport(Gtk)]
        static extern IntPtr gdk_x11_display_get_xdisplay(IntPtr display);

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
        }

        /// <summary>The X display and window behind a GTK window, or null off X11 or before it's realized.</summary>
        static (IntPtr Display, ulong Window, int Scale)? Handles(global::Gtk.Window native)
        {
            if (native.GetSurface() is not { } surface || Gdk.Display.GetDefault() is not { } display)
                return null;
            var x11Surface = g_type_from_name("GdkX11Surface");
            var surfaceHandle = surface.Handle.DangerousGetHandle();
            if (x11Surface == IntPtr.Zero || !g_type_check_instance_is_a(surfaceHandle, x11Surface))
                return null;
            var xid = gdk_x11_surface_get_xid(surfaceHandle);
            var xdisplay = gdk_x11_display_get_xdisplay(display.Handle.DangerousGetHandle());
            return xid == 0 || xdisplay == IntPtr.Zero ? null : (xdisplay, xid, Math.Max(1, surface.GetScaleFactor()));
        }

        /// <summary>Below other windows, on every workspace, and out of the taskbar and pager (EWMH).</summary>
        public static void KeepBelow(global::Gtk.Window native)
        {
            if (Handles(native) is not { } h)
                return;
            AddState(h.Display, h.Window, "_NET_WM_STATE_BELOW", "_NET_WM_STATE_STICKY");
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

        public static Point? Position(global::Gtk.Window native)
        {
            if (Handles(native) is not { } h)
                return null;
            XTranslateCoordinates(h.Display, h.Window, XDefaultRootWindow(h.Display), 0, 0, out var x, out var y, out _);
            return new Point((double)x / h.Scale, (double)y / h.Scale);
        }

        public static void Move(global::Gtk.Window native, Point topLeft)
        {
            if (Handles(native) is not { } h)
                return;
            XMoveWindow(h.Display, h.Window, (int)Math.Round(topLeft.X * h.Scale), (int)Math.Round(topLeft.Y * h.Scale));
            XFlush(h.Display);
        }
    }
}
