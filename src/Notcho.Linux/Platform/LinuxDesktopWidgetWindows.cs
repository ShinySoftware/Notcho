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
}
