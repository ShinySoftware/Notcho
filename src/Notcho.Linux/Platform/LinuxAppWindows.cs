using System.Diagnostics;
using System.Runtime.InteropServices;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// Other apps' windows with GTK on X11, for window sets: listed from the window manager's stack (EWMH's
/// <c>_NET_CLIENT_LIST_STACKING</c>), each with its frame (<c>_NET_FRAME_EXTENTS</c>) and its program (<c>_NET_WM_PID</c>'s
/// <c>/proc/&lt;pid&gt;/exe</c>), and moved as a pager moves them (<c>_NET_MOVERESIZE_WINDOW</c>, a maximised one let go of first).
/// A program is started again by its path. Nothing to allow: X11 lets any client ask.
/// </summary>
/// <remarks>Registered only on X11 (see MauiProgram): Wayland lets no app see or move another's windows.</remarks>
sealed partial class LinuxAppWindows : IAppWindows
{
    /// <summary>_NET_MOVERESIZE_WINDOW's flags: north-west gravity, x, y, width and height given, from a pager.</summary>
    const long MoveResizeFlags = 1 | (1 << 8) | (1 << 9) | (1 << 10) | (1 << 11) | (2 << 12);
    const long StateRemove = 0;
    const long FromPager = 2;

    /// <summary>A window and its frame's edges, in the X server's pixels, as it was listed.</summary>
    sealed record Framed(ulong Id, long Left, long Right, long Top, long Bottom);

    public bool IsTrusted => X11Desktop.Connection() != IntPtr.Zero;

    public void RequestTrust()
    {
    }

    public IReadOnlyList<SnapWindow> Windows()
    {
        var x = X11Desktop.Connection();
        if (x == IntPtr.Zero)
            return [];
        var root = Xlib.XDefaultRootWindow(x);
        var stacking = X11Desktop.Longs(x, root, "_NET_CLIENT_LIST_STACKING") ?? X11Desktop.Longs(x, root, "_NET_CLIENT_LIST") ?? [];
        var desktop = X11Desktop.Longs(x, root, "_NET_CURRENT_DESKTOP") is [var d, ..] ? d : -1;
        var me = Environment.ProcessId;
        var scale = X11Desktop.Scale();
        var normal = (long)X11Desktop.Atom(x, "_NET_WM_WINDOW_TYPE_NORMAL");
        var hidden = (long)X11Desktop.Atom(x, "_NET_WM_STATE_HIDDEN");
        var skip = (long)X11Desktop.Atom(x, "_NET_WM_STATE_SKIP_TASKBAR");
        // The stack is bottom to top: front first, as the other heads list them.
        return stacking.Reverse()
            .Select(w => (ulong)w)
            .Select(w => (Window: w, Pid: X11Desktop.Longs(x, w, "_NET_WM_PID") is [var pid, ..] ? (int)pid : 0))
            .Where(w => w.Pid != me)
            .Where(w => X11Desktop.Longs(x, w.Window, "_NET_WM_WINDOW_TYPE") is not { Length: > 0 } types || types.Contains(normal))
            .Where(w => X11Desktop.Longs(x, w.Window, "_NET_WM_STATE") is not { } states || (!states.Contains(hidden) && !states.Contains(skip)))
            .Where(w => desktop < 0 || X11Desktop.Longs(x, w.Window, "_NET_WM_DESKTOP") is not [var on, ..] || on == desktop || on == 0xFFFFFFFF)
            .Select(w => Describe(x, w.Window, w.Pid, scale))
            .OfType<SnapWindow>()
            .ToList();
    }

    /// <summary>A window with its frame, in points, and its program; null for one too small to be a window people work in.</summary>
    static SnapWindow? Describe(IntPtr x, ulong window, int pid, int scale)
    {
        if (X11Desktop.Geometry(x, window) is not { } g || g.Width < 24 || g.Height < 24)
            return null;
        var extents = X11Desktop.Longs(x, window, "_NET_FRAME_EXTENTS") is [var left, var right, var top, var bottom, ..] ? (left, right, top, bottom) : (0L, 0L, 0L, 0L);
        var frame = new Rect(
            (double)(g.X - extents.Item1) / scale, (double)(g.Y - extents.Item3) / scale,
            (double)(g.Width + extents.Item1 + extents.Item2) / scale, (double)(g.Height + extents.Item3 + extents.Item4) / scale);
        var app = X11Desktop.Texts(x, window, "WM_CLASS") is [_, var name, ..] ? name : X11Desktop.Texts(x, window, "WM_CLASS").FirstOrDefault() ?? "";
        return new SnapWindow(window.ToString("X"), app, frame) { Handle = new Framed(window, extents.Item1, extents.Item2, extents.Item3, extents.Item4), AppPath = ProgramOf(pid) };
    }

    /// <summary>The program a process runs; null for one that's gone or not the person's.</summary>
    static string? ProgramOf(int pid)
    {
        if (pid <= 0)
            return null;
        try
        {
            var link = new FileInfo($"/proc/{pid}/exe").LinkTarget;
            return String.IsNullOrEmpty(link) ? null : link;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public Rect? Move(SnapWindow window, Rect frame)
    {
        var x = X11Desktop.Connection();
        if (x == IntPtr.Zero || window.Handle is not Framed(var id, var left, var right, var top, var bottom))
            return null;
        var scale = X11Desktop.Scale();
        // A maximised window keeps its size whatever it's asked: let go of that first.
        X11Desktop.Ask(x, id, "_NET_WM_STATE", StateRemove, (long)X11Desktop.Atom(x, "_NET_WM_STATE_MAXIMIZED_VERT"), (long)X11Desktop.Atom(x, "_NET_WM_STATE_MAXIMIZED_HORZ"), FromPager);
        // North-west gravity puts the frame's corner at x and y; the size is the window's own, inside the frame.
        var width = Math.Max(1, (long)Math.Round(frame.Width * scale) - left - right);
        var height = Math.Max(1, (long)Math.Round(frame.Height * scale) - top - bottom);
        X11Desktop.Ask(x, id, "_NET_MOVERESIZE_WINDOW", MoveResizeFlags, (long)Math.Round(frame.X * scale), (long)Math.Round(frame.Y * scale), width, height);
        return frame;
    }

    public bool IsMinimized(SnapWindow window)
    {
        var x = X11Desktop.Connection();
        if (x == IntPtr.Zero || window.Handle is not Framed framed)
            return false;
        var hidden = (long)X11Desktop.Atom(x, "_NET_WM_STATE_HIDDEN");
        return X11Desktop.Longs(x, framed.Id, "_NET_WM_STATE") is { } states && states.Contains(hidden);
    }

    /// <summary>Iconified as ICCCM has it (the window manager's minimise), or made the active window again to bring it back.</summary>
    public bool SetMinimized(SnapWindow window, bool minimized)
    {
        var x = X11Desktop.Connection();
        if (x == IntPtr.Zero || window.Handle is not Framed framed)
            return false;
        if (minimized)
        {
            var done = XIconifyWindow(x, framed.Id, 0) != 0;
            Xlib.XFlush(x);
            return done;
        }
        X11Desktop.Ask(x, framed.Id, "_NET_ACTIVE_WINDOW", FromPager);
        return true;
    }

    public Point Pointer => X11Desktop.Pointer();

    public bool IsButtonDown => X11Desktop.IsButtonDown();

    public Task<string?> LaunchAsync(string appPath, CancellationToken cancellationToken)
    {
        if (!File.Exists(appPath))
            return Task.FromResult<string?>("That program isn't there any more.");
        try
        {
            using var process = Process.Start(new ProcessStartInfo(appPath) { UseShellExecute = false });
            return Task.FromResult<string?>(process == null ? "It didn't start." : null);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return Task.FromResult<string?>(ex.Message);
        }
    }

    [LibraryImport("libX11.so.6")]
    private static partial int XIconifyWindow(IntPtr display, ulong window, int screen);
}
