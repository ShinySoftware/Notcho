using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// Desktop widgets on GTK: an undecorated window, clear around the card, dragged by its header (the
/// compositor moves it, which works on Wayland too). On X11 (XWayland included) the window manager is also asked to
/// keep it below other windows, or over them when it's pinned, on every workspace and out of the taskbar and pager,
/// and it can be placed and found again. Wayland lets an app do none of that: there it's an ordinary window wherever
/// the compositor puts it.
/// </summary>
/// <remarks>
/// A window is asked for its place and layer before it has an X window, or before the window manager has mapped it, so
/// both are kept here and sent again each time it's mapped: the window manager drops its state on an unmap and places a
/// new window itself (mutter centres it), whatever was asked earlier.
/// </remarks>
[Singleton]
sealed class LinuxDesktopWidgetWindows : IDesktopWidgetWindows
{
    const string CssClass = "notcho-widget";
    const string Css = "window.notcho-widget, window.notcho-widget > * { background: transparent; box-shadow: none; }";
    const int IdlePriority = 200;
    /// <summary>The window manager places a window as it maps it: the place is sent again once that's done.</summary>
    const uint ReplaceAfterMs = 120;
    static bool cssAdded;

    /// <summary>Where each widget window is to be and whether it floats, kept for as long as the window is.</summary>
    readonly ConditionalWeakTable<Gtk.Window, WidgetState> states = new();

    /// <summary>A widget window's wanted place and layer, and what to tell when a presented one loses the keyboard.</summary>
    sealed class WidgetState
    {
        public Point? At;
        public bool Above;
        public Action? LostFocus;
        public bool WasActive;
    }

    WidgetState StateOf(Gtk.Window native) => this.states.GetValue(native, _ => new WidgetState());

    public void Configure(Window window, View dragHandle)
    {
        if (window.Handler?.PlatformView is not Gtk.Window native)
            return;

        native.SetDecorated(false);
        native.SetResizable(false);
        native.AddCssClass(CssClass);
        AddCss();

        var state = this.StateOf(native);
        native.OnMap += (_, _) => this.Settle(native, state);
        native.OnNotify += (_, args) =>
        {
            if (args.Pspec.GetName() == "is-active")
                ActiveChanged(native, state);
        };
        if (native.GetMapped())
            this.Settle(native, state);

        AttachDrag(native, dragHandle);
        dragHandle.HandlerChanged += (_, _) => AttachDrag(native, dragHandle);
    }

    /// <summary>Sends the window's layer and place to the window manager now, and the place again once it has placed it.</summary>
    void Settle(Gtk.Window native, WidgetState state)
    {
        X11.Layer(native, state.Above);
        if (state.At is not { } at)
            return;
        X11.Move(native, at);
        GLib.Functions.TimeoutAdd(IdlePriority, ReplaceAfterMs, () =>
        {
            if (native.GetMapped() && state.At is { } still)
                X11.Move(native, still);
            return false;
        });
    }

    /// <summary>A presented widget that had the keyboard and lost it is told once, so it can be put away.</summary>
    static void ActiveChanged(Gtk.Window native, WidgetState state)
    {
        if (native.GetIsActive())
        {
            state.WasActive = true;
            return;
        }
        if (!state.WasActive || state.LostFocus is not { } lost)
            return;
        state.LostFocus = null;
        state.WasActive = false;
        lost();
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

    /// <summary>
    /// Where the window is, once the window manager has put it somewhere; until then where it was asked to go, so a
    /// place isn't saved from before the window was placed (the middle of the screen).
    /// </summary>
    public Point? GetPosition(Window window)
    {
        if (window.Handler?.PlatformView is not Gtk.Window native)
            return null;
        if (native.GetMapped() && X11.Position(native) is { } at)
            return at;
        return this.StateOf(native).At;
    }

    public void SetPosition(Window window, Point topLeft)
    {
        if (window.Handler?.PlatformView is not Gtk.Window native)
            return;
        this.StateOf(native).At = topLeft;
        if (native.GetMapped())
            X11.Move(native, topLeft);
    }

    public void SetSize(Window window, Size size)
    {
        if (window.Handler?.PlatformView is Gtk.Window native)
            native.SetDefaultSize((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height));
    }

    /// <summary>Brought forward with the keyboard, over app windows, until it loses it or is rested.</summary>
    public void Present(Window window, Action? lostFocus)
    {
        if (window.Handler?.PlatformView is not Gtk.Window native)
            return;
        var state = this.StateOf(native);
        state.Above = true;
        state.LostFocus = lostFocus;
        state.WasActive = native.GetIsActive();
        X11.Layer(native, true);
        native.Present();
    }

    public void Rest(Window window)
    {
        if (window.Handler?.PlatformView is not Gtk.Window native)
            return;
        var state = this.StateOf(native);
        state.Above = false;
        state.LostFocus = null;
        X11.Layer(native, false);
    }

    public void Float(Window window)
    {
        if (window.Handler?.PlatformView is not Gtk.Window native)
            return;
        this.StateOf(native).Above = true;
        X11.Layer(native, true);
    }

    /// <summary>
    /// The main display's area clear of the top bar and any dock (on X11 the window manager's work area), so a strip
    /// along the bottom sits above a dock there and a new widget isn't put under a panel.
    /// </summary>
    public Rect WorkArea
    {
        get
        {
            if (Gdk.Display.GetDefault() is not { } display || MainMonitor(display) is not { } monitor)
                return new Rect(0, 0, 1920, 1080);
            if (X11.WorkArea(monitor) is { } area)
                return area;
            monitor.GetGeometry(out var g);
            return new Rect(g.X, g.Y, g.Width, g.Height);
        }
    }

    /// <summary>The display with the main desktop (X11's primary), else the first.</summary>
    static Gdk.Monitor? MainMonitor(Gdk.Display display)
    {
        var primary = X11.PrimaryMonitor(display);
        var monitors = display.GetMonitors();
        Gdk.Monitor? first = null;
        for (uint i = 0; i < monitors.GetNItems(); i++)
        {
            if (monitors.GetObject(i) is Gdk.Monitor monitor)
            {
                first ??= monitor;
                if (primary != IntPtr.Zero && monitor.Handle.DangerousGetHandle() == primary)
                    return monitor;
            }
        }
        return first;
    }

    static class Native
    {
        [DllImport("libgtk-4.so.1")]
        public static extern void gdk_toplevel_begin_move(IntPtr toplevel, IntPtr device, int button, double x, double y, uint timestamp);
    }
}
