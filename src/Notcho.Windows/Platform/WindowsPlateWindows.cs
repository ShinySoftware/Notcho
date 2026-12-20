using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Shiny;
using Notcho.Platform;
using Notcho.Services;
using MauiWindow = Microsoft.Maui.Controls.Window;
using MauiView = Microsoft.Maui.Controls.View;
using WinUIWindow = Microsoft.UI.Xaml.Window;

namespace Notcho.Windows;

/// <summary>
/// The plate's window on Windows: no frame or title bar, acrylic behind it and rounded by DWM, out of the taskbar and
/// Alt+Tab, never activated by a click (<c>WS_EX_NOACTIVATE</c>), topmost or held at the bottom of the stack as its mode
/// wants. Keeping windows clear registers it as an app bar on the plate's edge (the bottom, top, left or right): Windows
/// stacks it beside the taskbar and takes its band out of the work area, so maximized windows stop short of it.
/// </summary>
/// <remarks>
/// Points are the window's physical pixels over its display's scale, from the primary display's top left, as the
/// desktop widgets have them. The app bar is taken away when the plate is turned off, when Notcho quits, and on a
/// crash, or Explorer keeps its band reserved until it restarts.
/// </remarks>
[Singleton]
sealed partial class WindowsPlateWindows : IPlateWindows
{
    const int GWL_EXSTYLE = -20;
    const long WS_EX_TOOLWINDOW = 0x00000080;
    const long WS_EX_NOACTIVATE = 0x08000000;
    const uint WM_WINDOWPOSCHANGING = 0x0046;
    const uint WM_MOUSEACTIVATE = 0x0021;
    const uint WM_NCDESTROY = 0x0082;
    const int MA_NOACTIVATE = 3;
    const uint WM_APP = 0x8000;
    /// <summary>The message the app bar's notifications come in.</summary>
    const uint AppBarCallback = WM_APP + 0x4E4;
    const uint SWP_NOSIZE = 0x0001;
    const uint SWP_NOMOVE = 0x0002;
    const uint SWP_NOZORDER = 0x0004;
    const uint SWP_NOACTIVATE = 0x0010;
    const int SW_HIDE = 0;
    const int SW_SHOWNOACTIVATE = 4;
    const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    const int DWMWCP_ROUND = 2;
    static readonly IntPtr HWND_BOTTOM = new(1);
    static readonly IntPtr HWND_TOPMOST = new(-1);

    const uint ABM_NEW = 0;
    const uint ABM_REMOVE = 1;
    const uint ABM_QUERYPOS = 2;
    const uint ABM_SETPOS = 3;
    const uint ABM_GETSTATE = 4;
    const uint ABM_GETTASKBARPOS = 5;
    const uint ABE_LEFT = 0;
    const uint ABE_TOP = 1;
    const uint ABE_RIGHT = 2;
    const uint ABE_BOTTOM = 3;
    const int ABS_AUTOHIDE = 1;
    const int ABN_POSCHANGED = 1;
    const int ABN_FULLSCREENAPP = 2;
    const uint MONITORINFOF_PRIMARY = 1;
    const int MDT_EFFECTIVE_DPI = 0;

    [StructLayout(LayoutKind.Sequential)]
    struct Rect32
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct AppBarData
    {
        public int Size;
        public IntPtr Hwnd;
        public uint CallbackMessage;
        public uint Edge;
        public Rect32 Rect;
        public IntPtr Param;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MonitorInfoEx
    {
        public int Size;
        public Rect32 Monitor;
        public Rect32 Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Device;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WindowPos
    {
        public IntPtr Hwnd;
        public IntPtr HwndInsertAfter;
        public int X;
        public int Y;
        public int Cx;
        public int Cy;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Point32
    {
        public int X;
        public int Y;
    }

    delegate IntPtr SubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data);
    delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [DllImport("shell32.dll")]
    static extern UIntPtr SHAppBarMessage(uint message, ref AppBarData data);

    [DllImport("shell32.dll")]
    static extern int SHQueryUserNotificationState(out int state);

    [DllImport("user32.dll")]
    static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

    [DllImport("shcore.dll")]
    static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out Point32 point);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc proc, UIntPtr id, UIntPtr data);

    [DllImport("comctl32.dll")]
    static extern IntPtr DefSubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForSystem();

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>Kept for as long as the app runs: Windows calls it for the plate's window messages.</summary>
    static readonly SubclassProc Messages = OnMessage;
    /// <summary>The plate's mode by window, which its messages follow (held at the bottom, or not).</summary>
    static readonly Dictionary<IntPtr, PlateWindowMode> modes = new();
    /// <summary>The grip each window's caption follows, and the handler it follows it with, to take off when it's attached again.</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MauiWindow, Drag> drags = new();
    /// <summary>The app bar each plate's window holds: its display, edge and depth from that edge in pixels.</summary>
    static readonly Dictionary<IntPtr, (IntPtr Monitor, PlateEdge Edge, int Depth)> appBars = [];
    /// <summary>Windows says a full-screen app is on (an app bar is told so).</summary>
    static bool fullScreenApp;

    public WindowsPlateWindows()
    {
        // Never leave the band reserved behind: Explorer would keep it until it restarts.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => RemoveAppBars();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => RemoveAppBars();
    }

    public event EventHandler? CanReserveChanged
    {
        add { }
        remove { }
    }

    public bool CanReserve => true;

    public void AskToReserve()
    {
    }

    static IntPtr Hwnd(WinUIWindow native) => WinRT.Interop.WindowNative.GetWindowHandle(native);

    public void Configure(MauiWindow window)
    {
        if (window.Handler?.PlatformView is not WinUIWindow native)
            return;

        var app = native.AppWindow;
        BorderlessWindow.Apply(native);
        app.IsShownInSwitchers = false;
        native.SystemBackdrop = new Microsoft.UI.Xaml.Media.DesktopAcrylicBackdrop();

        var hwnd = Hwnd(native);
        var style = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64() | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(style));
        var round = DWMWCP_ROUND;
        _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        SetWindowSubclass(hwnd, Messages, UIntPtr.Zero, UIntPtr.Zero);
    }

    public void SetMode(MauiWindow window, PlateWindowMode mode)
    {
        if (window.Handler?.PlatformView is not WinUIWindow native)
            return;
        var hwnd = Hwnd(native);
        modes[hwnd] = mode;
        SetWindowPos(hwnd, mode == PlateWindowMode.Behind ? HWND_BOTTOM : HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    static IntPtr OnMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data)
    {
        // A click never takes the keyboard from the app in front.
        if (message == WM_MOUSEACTIVATE)
            return new IntPtr(MA_NOACTIVATE);

        // The window's gone: its mode goes with it, or a closed plate's handle stays in the map for good.
        if (message == WM_NCDESTROY)
            modes.Remove(hwnd);

        // Behind apps: whatever moves the window in the stack (a click on it, Show Desktop), it goes back to the bottom.
        if (message == WM_WINDOWPOSCHANGING && lParam != IntPtr.Zero && modes.TryGetValue(hwnd, out var mode) && mode == PlateWindowMode.Behind)
        {
            var pos = Marshal.PtrToStructure<WindowPos>(lParam);
            if ((pos.Flags & SWP_NOZORDER) == 0)
            {
                pos.HwndInsertAfter = HWND_BOTTOM;
                Marshal.StructureToPtr(pos, lParam, false);
            }
        }

        if (message == AppBarCallback)
        {
            var note = wParam.ToInt32();
            if (note == ABN_FULLSCREENAPP)
                fullScreenApp = lParam != IntPtr.Zero;
            // The taskbar moved or changed size: the band is asked for again, as deep as before.
            else if (note == ABN_POSCHANGED && appBars.TryGetValue(hwnd, out var bar))
                SetAppBarPosition(hwnd, bar.Monitor, bar.Edge, bar.Depth);
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    /// <summary>A display: its handle, its whole area and its work area in pixels, its device name, and whether it's primary.</summary>
    sealed record Monitor(IntPtr Handle, Rect32 Bounds, Rect32 Work, string Device, bool IsPrimary)
    {
        public double Scale => GetDpiForMonitor(this.Handle, MDT_EFFECTIVE_DPI, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96d : 1;
    }

    static List<Monitor> Monitors()
    {
        var found = new List<Monitor>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (handle, _, _, _) =>
        {
            var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
            if (GetMonitorInfo(handle, ref info))
                found.Add(new Monitor(handle, info.Monitor, info.Work, info.Device, (info.Flags & MONITORINFOF_PRIMARY) != 0));
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public PlateScreen GetScreen(string? displayId, MauiWindow? window = null)
    {
        var monitors = Monitors();
        var monitor = (String.IsNullOrEmpty(displayId) ? null : monitors.FirstOrDefault(m => String.Equals(m.Device, displayId, StringComparison.OrdinalIgnoreCase)))
            ?? monitors.FirstOrDefault(m => m.IsPrimary)
            ?? monitors.FirstOrDefault();
        if (monitor == null)
            return new PlateScreen(null, new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1032), false);

        var scale = monitor.Scale;
        var work = monitor.Work;
        // The asking plate's own app bar is out of the work area: it goes where it would be without it.
        var own = window?.Handler?.PlatformView is WinUIWindow asking ? Hwnd(asking) : IntPtr.Zero;
        if (appBars.TryGetValue(own, out var bar) && bar.Monitor == monitor.Handle)
            work = WithoutBand(work, monitor.Bounds, bar.Edge, bar.Depth);

        Rect Points(Rect32 r) => new(r.Left / scale, r.Top / scale, (r.Right - r.Left) / scale, (r.Bottom - r.Top) / scale);
        var (hides, edge) = Taskbar();
        return new PlateScreen(monitor.IsPrimary ? null : monitor.Device, Points(monitor.Bounds), Points(work), monitor.IsPrimary && hides, edge);
    }

    /// <summary>A work area with the plate's own band on an edge given back, kept within the display.</summary>
    static Rect32 WithoutBand(Rect32 work, Rect32 bounds, PlateEdge edge, int depth)
    {
        switch (edge)
        {
            case PlateEdge.Top:
                work.Top = Math.Max(bounds.Top, work.Top - depth);
                break;
            case PlateEdge.Left:
                work.Left = Math.Max(bounds.Left, work.Left - depth);
                break;
            case PlateEdge.Right:
                work.Right = Math.Min(bounds.Right, work.Right + depth);
                break;
            default:
                work.Bottom = Math.Min(bounds.Bottom, work.Bottom + depth);
                break;
        }
        return work;
    }

    /// <summary>Whether the taskbar hides itself, and the edge it's on.</summary>
    static (bool Hides, PlateEdge Edge) Taskbar()
    {
        var data = new AppBarData { Size = Marshal.SizeOf<AppBarData>() };
        var state = (int)SHAppBarMessage(ABM_GETSTATE, ref data);
        var at = new AppBarData { Size = Marshal.SizeOf<AppBarData>() };
        SHAppBarMessage(ABM_GETTASKBARPOS, ref at);
        var edge = at.Edge switch
        {
            ABE_LEFT => PlateEdge.Left,
            ABE_TOP => PlateEdge.Top,
            ABE_RIGHT => PlateEdge.Right,
            _ => PlateEdge.Bottom
        };
        return ((state & ABS_AUTOHIDE) != 0, edge);
    }

    static double Scale(WinUIWindow native)
    {
        var monitors = Monitors();
        var position = native.AppWindow.Position;
        var monitor = monitors.FirstOrDefault(m => position.X >= m.Bounds.Left && position.X < m.Bounds.Right && position.Y >= m.Bounds.Top && position.Y < m.Bounds.Bottom)
            ?? monitors.FirstOrDefault(m => m.IsPrimary);
        return monitor?.Scale ?? GetDpiForSystem() / 96d;
    }

    public Rect? GetFrame(MauiWindow window)
    {
        if (window.Handler?.PlatformView is not WinUIWindow native)
            return null;
        var scale = Scale(native);
        var at = native.AppWindow.Position;
        var size = native.AppWindow.Size;
        return new Rect(at.X / scale, at.Y / scale, size.Width / scale, size.Height / scale);
    }

    public void SetFrame(MauiWindow window, Rect frame)
    {
        if (window.Handler?.PlatformView is not WinUIWindow native)
            return;
        // The scale of the display the frame is on, not the one the window is on now.
        var monitors = Monitors();
        var monitor = monitors.FirstOrDefault(m => frame.Center.X * m.Scale >= m.Bounds.Left && frame.Center.X * m.Scale < m.Bounds.Right && frame.Center.Y * m.Scale >= m.Bounds.Top && frame.Center.Y * m.Scale < m.Bounds.Bottom);
        var scale = monitor?.Scale ?? Scale(native);
        window.Width = frame.Width;
        window.Height = frame.Height;
        native.AppWindow.MoveAndResize(new global::Windows.Graphics.RectInt32(
            (int)Math.Round(frame.X * scale),
            (int)Math.Round(frame.Y * scale),
            (int)Math.Ceiling(frame.Width * scale),
            (int)Math.Ceiling(frame.Height * scale)));
    }

    public void SetVisible(MauiWindow window, bool visible)
    {
        if (window.Handler?.PlatformView is WinUIWindow native)
            ShowWindow(Hwnd(native), visible ? SW_SHOWNOACTIVATE : SW_HIDE);
    }

    /// <remarks>
    /// Attached again every time the plate is rebuilt, with a new grip: the last one's handlers come off first, or the
    /// window's SizeChanged would keep every old plate view alive (and keep setting the caption to where they were).
    /// </remarks>
    public void AttachDrag(MauiWindow window, MauiView handle)
    {
        if (window.Handler?.PlatformView is not WinUIWindow native)
            return;
        if (drags.TryGetValue(window, out var last))
        {
            last.Handle.SizeChanged -= last.Update;
            window.SizeChanged -= last.Update;
        }
        EventHandler update = (_, _) => SetCaption(native, handle);
        handle.SizeChanged += update;
        window.SizeChanged += update;
        drags.AddOrUpdate(window, new Drag(handle, update));
        SetCaption(native, handle);
    }

    sealed record Drag(MauiView Handle, EventHandler Update);

    /// <summary>Makes the grip a caption region, in the window's physical pixels, so it drags the window.</summary>
    static void SetCaption(WinUIWindow native, MauiView handle)
    {
        if (handle.Handler?.PlatformView is not FrameworkElement element || element.XamlRoot == null || native.Content is not UIElement root)
            return;
        var scale = element.XamlRoot.RasterizationScale;
        var origin = element.TransformToVisual(root).TransformPoint(new global::Windows.Foundation.Point(0, 0));
        var rect = new global::Windows.Graphics.RectInt32(
            (int)Math.Round(origin.X * scale),
            (int)Math.Round(origin.Y * scale),
            (int)Math.Round(element.ActualWidth * scale),
            (int)Math.Round(element.ActualHeight * scale));
        InputNonClientPointerSource.GetForWindowId(native.AppWindow.Id).SetRegionRects(NonClientRegionKind.Caption, [rect]);
    }

    public void Reserve(MauiWindow window, PlateScreen screen, Rect band, PlateEdge edge)
    {
        if (window.Handler?.PlatformView is not WinUIWindow native)
            return;
        var hwnd = Hwnd(native);
        var monitors = Monitors();
        var monitor = monitors.FirstOrDefault(m => (screen.Id == null && m.IsPrimary) || String.Equals(m.Device, screen.Id, StringComparison.OrdinalIgnoreCase)) ?? monitors.FirstOrDefault(m => m.IsPrimary);
        if (monitor == null)
            return;
        var depth = (int)Math.Ceiling((PlateLayout.IsVertical(edge) ? band.Width : band.Height) * monitor.Scale);
        if (appBars.TryGetValue(hwnd, out var bar) && bar.Monitor == monitor.Handle && bar.Edge == edge && bar.Depth == depth)
            return;

        if (!appBars.ContainsKey(hwnd))
        {
            var data = new AppBarData { Size = Marshal.SizeOf<AppBarData>(), Hwnd = hwnd, CallbackMessage = AppBarCallback };
            // A new app bar hears of full-screen apps only as they come and go: it starts from what the shell says now.
            fullScreenApp = SHQueryUserNotificationState(out var state) == 0 && state is 2 or 3 or 4;
            SHAppBarMessage(ABM_NEW, ref data);
        }
        appBars[hwnd] = (monitor.Handle, edge, depth);
        SetAppBarPosition(hwnd, monitor.Handle, edge, depth);
    }

    /// <summary>
    /// Asks Windows for a band this deep along one edge of the display, beside the taskbar when it's on the same edge.
    /// </summary>
    static void SetAppBarPosition(IntPtr hwnd, IntPtr monitorHandle, PlateEdge edge, int depth)
    {
        if (Monitors().FirstOrDefault(m => m.Handle == monitorHandle) is not { } monitor)
            return;
        var side = edge switch
        {
            PlateEdge.Top => ABE_TOP,
            PlateEdge.Left => ABE_LEFT,
            PlateEdge.Right => ABE_RIGHT,
            _ => ABE_BOTTOM
        };
        var data = new AppBarData { Size = Marshal.SizeOf<AppBarData>(), Hwnd = hwnd, Edge = side, Rect = monitor.Bounds };
        data.Rect = Deep(data.Rect, edge, depth);
        SHAppBarMessage(ABM_QUERYPOS, ref data);
        // Windows moves the band in past the taskbar; it keeps the depth asked for.
        data.Rect = Deep(data.Rect, edge, depth);
        SHAppBarMessage(ABM_SETPOS, ref data);
    }

    /// <summary>A band this deep from one edge of a rectangle, the edge where Windows put it.</summary>
    static Rect32 Deep(Rect32 rect, PlateEdge edge, int depth)
    {
        switch (edge)
        {
            case PlateEdge.Top:
                rect.Bottom = rect.Top + depth;
                break;
            case PlateEdge.Left:
                rect.Right = rect.Left + depth;
                break;
            case PlateEdge.Right:
                rect.Left = rect.Right - depth;
                break;
            default:
                rect.Top = rect.Bottom - depth;
                break;
        }
        return rect;
    }

    public void Release(MauiWindow window)
    {
        if (window.Handler?.PlatformView is WinUIWindow native)
            RemoveAppBar(Hwnd(native));
    }

    static void RemoveAppBar(IntPtr hwnd)
    {
        if (!appBars.Remove(hwnd))
            return;
        if (appBars.Count == 0)
            fullScreenApp = false;
        var data = new AppBarData { Size = Marshal.SizeOf<AppBarData>(), Hwnd = hwnd };
        SHAppBarMessage(ABM_REMOVE, ref data);
    }

    /// <summary>Every app bar given back: as Notcho quits, or Explorer would keep the bands until it restarts.</summary>
    static void RemoveAppBars()
    {
        foreach (var hwnd in appBars.Keys.ToList())
            RemoveAppBar(hwnd);
    }

    public Point PointerPosition
    {
        get
        {
            if (!GetCursorPos(out var at))
                return Point.Zero;
            var monitor = Monitors().FirstOrDefault(m => at.X >= m.Bounds.Left && at.X < m.Bounds.Right && at.Y >= m.Bounds.Top && at.Y < m.Bounds.Bottom);
            var scale = monitor?.Scale ?? GetDpiForSystem() / 96d;
            return new Point(at.X / scale, at.Y / scale);
        }
    }

    /// <summary>A full-screen app or game, or a presentation: as an app bar is told, or as the shell says otherwise.</summary>
    public bool IsFullScreen(PlateScreen screen)
    {
        if (appBars.Count > 0)
            return fullScreenApp;
        // QUNS_BUSY, QUNS_RUNNING_D3D_FULL_SCREEN, QUNS_PRESENTATION_MODE
        return SHQueryUserNotificationState(out var state) == 0 && state is 2 or 3 or 4;
    }
}
