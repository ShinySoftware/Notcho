using Microsoft.Maui.Dispatching;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// The app in front before this one, in an X11 session: EWMH's <c>_NET_ACTIVE_WINDOW</c> looked at twice a second on the
/// main thread (Notcho's own windows, by <c>_NET_WM_PID</c>, never counted), and brought forward again as a pager asks
/// (<c>_NET_ACTIVE_WINDOW</c> with source 2), never a posted key. Under Wayland, XWayland's included, the window manager
/// says nothing of the other apps' windows (a Reason), so it isn't supported there.
/// </summary>
[Singleton]
sealed class LinuxAppSwitcher : IAppSwitcher, IDisposable
{
    const long FromPager = 2;
    static readonly TimeSpan Every = TimeSpan.FromMilliseconds(500);

    readonly IDispatcherTimer? timer;
    ulong current, previous;

    public LinuxAppSwitcher(IDispatcher dispatcher)
    {
        if (!this.IsSupported)
            return;
        this.timer = dispatcher.CreateTimer();
        this.timer.Interval = Every;
        this.timer.Tick += (_, _) => this.Look();
        this.timer.Start();
    }

    public bool IsSupported => !X11.IsWaylandSession && X11Desktop.Connection() != IntPtr.Zero;

    public bool SwitchBack()
    {
        var x = X11Desktop.Connection();
        if (x == IntPtr.Zero || this.previous == 0)
            return false;
        var root = Xlib.XDefaultRootWindow(x);
        var listed = X11Desktop.Longs(x, root, "_NET_CLIENT_LIST") ?? [];
        if (!listed.Contains((long)this.previous))
            return false;
        X11Desktop.Ask(x, this.previous, "_NET_ACTIVE_WINDOW", FromPager);
        return true;
    }

    void Look()
    {
        var x = X11Desktop.Connection();
        if (x == IntPtr.Zero)
            return;
        var root = Xlib.XDefaultRootWindow(x);
        var active = X11Desktop.Longs(x, root, "_NET_ACTIVE_WINDOW") is [var a, ..] ? (ulong)a : 0;
        var counts = active != 0 && active != this.current && !this.IsOurs(x, active);
        if (!counts)
            return;
        this.previous = this.current;
        this.current = active;
    }

    bool IsOurs(IntPtr x, ulong window)
        => X11Desktop.Longs(x, window, "_NET_WM_PID") is [var pid, ..] && pid == Environment.ProcessId;

    public void Dispose() => this.timer?.Stop();
}
