using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Shiny;
using Notcho.Platform;
using MauiWindow = Microsoft.Maui.Controls.Window;
using WinUIWindow = Microsoft.UI.Xaml.Window;

namespace Notcho.Windows;

/// <summary>
/// The wide top plate's window on Windows: no frame, topmost right behind the notch's window, out of the taskbar and Alt+Tab,
/// never taking the keyboard from the app in front (<c>WS_EX_NOACTIVATE</c>, <c>MA_NOACTIVATE</c>), and cut to its pieces
/// with a window region, as a WinUI window can't be see-through. At the whole width it's an app bar on the top edge, so
/// maximized windows start below it, as they do below the taskbar; the notch is then placed up over the band (see
/// <see cref="TopInset"/>).
/// </summary>
/// <remarks>
/// Points are the display's pixels over its scale, from its top left. The band is given back when the plate narrows or
/// closes, when Notcho quits, and on a crash, or Explorer keeps it until it restarts.
/// </remarks>
[Singleton]
sealed unsafe partial class WindowsTopPlateWindows : ITopPlateWindows
{
    const int GWL_EXSTYLE = -20;
    const long WS_EX_TOOLWINDOW = 0x00000080;
    const long WS_EX_NOACTIVATE = 0x08000000;
    const uint WM_MOUSEACTIVATE = 0x0021;
    const uint WM_NCDESTROY = 0x0082;
    const uint WM_WINDOWPOSCHANGING = 0x0046;
    const int MA_NOACTIVATE = 3;
    /// <summary>The message the app bar's news comes in, apart from the edge plate's.</summary>
    const uint AppBarCallback = 0x8000 + 0x4E5;
    const uint SWP_NOSIZE = 0x0001;
    const uint SWP_NOMOVE = 0x0002;
    const uint SWP_NOACTIVATE = 0x0010;
    const uint SWP_NOZORDER = 0x0004;
    const uint SWP_SHOWWINDOW = 0x0040;
    const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    const int DWMWCP_DONOTROUND = 1;
    const int SW_HIDE = 0;
    const int SW_SHOWNOACTIVATE = 4;
    const int VK_LBUTTON = 0x01;
    const int VK_RBUTTON = 0x02;
    const int VK_MENU = 0x12;
    const int SM_SWAPBUTTON = 23;
    const uint ABM_NEW = 0;
    const uint ABM_REMOVE = 1;
    const uint ABM_QUERYPOS = 2;
    const uint ABM_SETPOS = 3;
    const uint ABE_TOP = 1;
    const int ABN_POSCHANGED = 1;
    const int ABN_FULLSCREENAPP = 2;
    const uint MONITORINFOF_PRIMARY = 1;
    const int MDT_EFFECTIVE_DPI = 0;
    const int RGN_OR = 2;
    const int RGN_AND = 1;
    static readonly IntPtr HWND_TOPMOST = new(-1);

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

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfoEx
    {
        public int Size;
        public Rect32 Monitor;
        public Rect32 Work;
        public uint Flags;
        public fixed char Device[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WindowPos
    {
        public IntPtr Hwnd;
        public IntPtr InsertAfter;
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Point32
    {
        public int X;
        public int Y;
    }

    [LibraryImport("shell32.dll")]
    private static partial UIntPtr SHAppBarMessage(uint message, ref AppBarData data);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, delegate* unmanaged<IntPtr, IntPtr, Rect32*, IntPtr, int> callback, IntPtr data);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out Point32 point);

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(IntPtr hwnd);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static partial IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(IntPtr hwnd, int command);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowSubclass(IntPtr hwnd, delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, nuint, nuint, IntPtr> proc, nuint id, nuint data);

    [LibraryImport("comctl32.dll")]
    private static partial IntPtr DefSubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr CreateRectRgn(int left, int top, int right, int bottom);

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);

    [LibraryImport("gdi32.dll")]
    private static partial int CombineRgn(IntPtr destination, IntPtr first, IntPtr second, int mode);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(IntPtr handle);

    [LibraryImport("user32.dll")]
    private static partial int SetWindowRgn(IntPtr hwnd, IntPtr region, [MarshalAs(UnmanagedType.Bool)] bool redraw);

    /// <summary>A display: its handle, whole area and work area in pixels, device name (the notch's id for it), and whether it's the main one.</summary>
    readonly record struct Monitor(IntPtr Handle, Rect32 Bounds, Rect32 Work, string Device, bool IsPrimary)
    {
        public double Scale => GetDpiForMonitor(this.Handle, MDT_EFFECTIVE_DPI, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96d : 1;
    }

    /// <summary>An app bar held for a plate's window: its display and its depth in pixels.</summary>
    sealed record Band(IntPtr Monitor, int Depth);

    /// <summary>The bands held, by window. Static: Windows' messages come to a static callback.</summary>
    static readonly Dictionary<IntPtr, Band> Bands = [];
    /// <summary>The notch's window each plate's window is kept behind.</summary>
    static readonly Dictionary<IntPtr, IntPtr> Notches = [];
    /// <summary>The windows told a full-screen app is on their display.</summary>
    static readonly HashSet<IntPtr> UnderFullScreen = [];

    public WindowsTopPlateWindows()
    {
        // Never leave a band reserved behind: Explorer would keep it until it restarts.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => RemoveAll();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => RemoveAll();
    }

    static IntPtr Hwnd(MauiWindow window) => window.Handler?.PlatformView is WinUIWindow native ? WinRT.Interop.WindowNative.GetWindowHandle(native) : IntPtr.Zero;

    public bool HasCornerIndicator => false;

    public bool IsAsideKeyDown => (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;

    public bool IsButtonDown => (GetAsyncKeyState(GetSystemMetrics(SM_SWAPBUTTON) != 0 ? VK_RBUTTON : VK_LBUTTON) & 0x8000) != 0;

    public void Configure(MauiWindow window)
    {
        if (window.Handler?.PlatformView is not WinUIWindow native)
            return;
        BorderlessWindow.Apply(native);
        native.AppWindow.IsShownInSwitchers = false;
        if (native.AppWindow.Presenter is OverlappedPresenter presenter)
            presenter.IsAlwaysOnTop = true;
        // Black where nothing's drawn, cut away by the region: never MAUI's Mica.
        native.SystemBackdrop = null;
        var hwnd = Hwnd(window);
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64() | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
        var square = DWMWCP_DONOTROUND;
        _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref square, sizeof(int));
        SetWindowSubclass(hwnd, &OnMessage, 1, 0);
        RefuseFocus(native);
        native.Activated += (_, _) => RefuseFocus(native);
    }

    /// <summary>
    /// Nothing in the plate ever takes the keyboard: it has nothing to type in, and focus put in it as the window opens would
    /// draw a focus box around the first widget.
    /// </summary>
    static void RefuseFocus(WinUIWindow native)
    {
        if (native.Content is not Microsoft.UI.Xaml.UIElement root || Refusing.Contains(root))
            return;
        Refusing.Add(root);
        root.GettingFocus += (_, e) => e.TryCancel();
        // Whatever took it first, as the window opened, draws no box; nor would anything that still got it.
        root.GotFocus += (_, e) => NoBox(e.OriginalSource);
        if (root.XamlRoot is { } xaml)
            NoBox(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(xaml));
        if (root is Microsoft.UI.Xaml.FrameworkElement framed)
        {
            framed.Loaded += (_, _) =>
            {
                if (framed.XamlRoot is { } loaded)
                    NoBox(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(loaded));
            };
        }
    }

    static void NoBox(object? focused)
    {
        if (focused is Microsoft.UI.Xaml.UIElement element)
            element.UseSystemFocusVisuals = false;
    }

    /// <summary>The roots already refusing focus.</summary>
    static readonly HashSet<Microsoft.UI.Xaml.UIElement> Refusing = [];

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    static IntPtr OnMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, nuint id, nuint data)
    {
        // A click never takes the keyboard from the app in front.
        if (message == WM_MOUSEACTIVATE)
            return new IntPtr(MA_NOACTIVATE);
        // Never in front of the notch: brought forward (shown, activated, made topmost), it goes right behind it instead.
        if (message == WM_WINDOWPOSCHANGING && lParam != IntPtr.Zero && Notches.TryGetValue(hwnd, out var notch) && notch != IntPtr.Zero)
        {
            var pos = (WindowPos*)lParam;
            if ((pos->Flags & SWP_NOZORDER) == 0 && pos->InsertAfter != notch)
                pos->InsertAfter = notch;
        }
        if (message == WM_NCDESTROY)
        {
            RemoveBand(hwnd);
            UnderFullScreen.Remove(hwnd);
            Notches.Remove(hwnd);
        }
        if (message == AppBarCallback)
        {
            var note = wParam.ToInt32();
            if (note == ABN_FULLSCREENAPP && lParam != IntPtr.Zero)
                UnderFullScreen.Add(hwnd);
            else if (note == ABN_FULLSCREENAPP)
                UnderFullScreen.Remove(hwnd);
            // The taskbar moved or changed size: the band is asked for again, as deep as before.
            else if (note == ABN_POSCHANGED && Bands.TryGetValue(hwnd, out var band))
                SetBand(hwnd, band);
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    static List<Monitor> Monitors()
    {
        var found = new List<Monitor>();
        var handle = GCHandle.Alloc(found);
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, &OnMonitor, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }
        return found;
    }

    [UnmanagedCallersOnly]
    static int OnMonitor(IntPtr monitor, IntPtr hdc, Rect32* rect, IntPtr data)
    {
        try
        {
            var found = (List<Monitor>)GCHandle.FromIntPtr(data).Target!;
            var info = new MonitorInfoEx { Size = sizeof(MonitorInfoEx) };
            if (GetMonitorInfo(monitor, ref info))
                found.Add(new Monitor(monitor, info.Monitor, info.Work, new string(info.Device).TrimEnd('\0'), (info.Flags & MONITORINFOF_PRIMARY) != 0));
        }
        catch
        {
            // A managed exception must not cross back into user32.
        }
        return 1;
    }

    /// <summary>The display with this device name, or the main one for null or one that's gone.</summary>
    static Monitor? MonitorOf(string? displayId)
    {
        var monitors = Monitors();
        var named = monitors.Where(m => displayId != null && String.Equals(m.Device, displayId, StringComparison.OrdinalIgnoreCase)).Select(m => (Monitor?)m).FirstOrDefault();
        return named ?? monitors.Where(m => m.IsPrimary).Select(m => (Monitor?)m).FirstOrDefault() ?? monitors.Select(m => (Monitor?)m).FirstOrDefault();
    }

    public void Place(MauiWindow window, string? displayId, Rect frame, MauiWindow? notch, bool covers, bool fullWidth)
    {
        if (window.Handler?.PlatformView is not WinUIWindow native || MonitorOf(displayId) is not { } monitor)
            return;
        var hwnd = Hwnd(window);
        var scale = monitor.Scale;
        var x = monitor.Bounds.Left + (int)Math.Round(frame.X * scale);
        var y = monitor.Bounds.Top + (int)Math.Round(frame.Y * scale);
        var width = (int)Math.Ceiling(frame.Width * scale);
        var height = (int)Math.Ceiling(frame.Height * scale);
        window.Width = frame.Width;
        window.Height = frame.Height;
        var behind = notch == null ? IntPtr.Zero : Hwnd(notch);
        var above = behind != IntPtr.Zero ? behind : HWND_TOPMOST;
        // Inserted after the notch's window, which is topmost, keeps it topmost and right behind it; and the notch is lifted
        // over it again, as its presenter's always-on-top may have put the plate in front as it showed.
        SetWindowPos(hwnd, above, x, y, width, height, SWP_NOACTIVATE);
        Notches[hwnd] = behind;
        LiftNotch(hwnd);
        if (fullWidth)
            this.Keep(hwnd, monitor, (int)Math.Ceiling((frame.Height - Services.TopPlateLayout.Dip) * scale));
        else
            RemoveBand(hwnd);
    }

    /// <summary>The top of the display kept for the plate, below the notch's dip, so maximized windows start under it.</summary>
    void Keep(IntPtr hwnd, Monitor monitor, int depth)
    {
        var band = new Band(monitor.Handle, depth);
        if (Bands.TryGetValue(hwnd, out var held) && held == band)
            return;
        if (held == null)
        {
            var data = new AppBarData { Size = sizeof(AppBarData), Hwnd = hwnd, CallbackMessage = AppBarCallback };
            SHAppBarMessage(ABM_NEW, ref data);
        }
        Bands[hwnd] = band;
        SetBand(hwnd, band);
    }

    static void SetBand(IntPtr hwnd, Band band)
    {
        if (Monitors().Where(m => m.Handle == band.Monitor).Select(m => (Monitor?)m).FirstOrDefault() is not { } monitor)
            return;
        var rect = monitor.Bounds;
        rect.Bottom = rect.Top + band.Depth;
        var data = new AppBarData { Size = sizeof(AppBarData), Hwnd = hwnd, Edge = ABE_TOP, Rect = rect };
        SHAppBarMessage(ABM_QUERYPOS, ref data);
        // Below a taskbar at the top if there is one: Windows moves the band down past it, at the depth asked for.
        data.Rect.Bottom = data.Rect.Top + band.Depth;
        SHAppBarMessage(ABM_SETPOS, ref data);
    }

    /// <summary>Puts the notch's window back in front of the plate's.</summary>
    static void LiftNotch(IntPtr hwnd)
    {
        if (Notches.TryGetValue(hwnd, out var notch) && notch != IntPtr.Zero)
            SetWindowPos(notch, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    static void RemoveBand(IntPtr hwnd)
    {
        if (!Bands.Remove(hwnd))
            return;
        var data = new AppBarData { Size = sizeof(AppBarData), Hwnd = hwnd };
        SHAppBarMessage(ABM_REMOVE, ref data);
    }

    static void RemoveAll()
    {
        foreach (var hwnd in Bands.Keys.ToList())
            RemoveBand(hwnd);
    }

    public void Release(MauiWindow window) => RemoveBand(Hwnd(window));

    /// <summary>What of the work area's top is this plate's band, in the display's points.</summary>
    public double TopInset(string? displayId)
    {
        if (MonitorOf(displayId) is not { } monitor || !Bands.Any(b => b.Value.Monitor == monitor.Handle))
            return 0;
        var depth = Bands.Values.Where(b => b.Monitor == monitor.Handle).Max(b => b.Depth);
        // Only what Windows has actually taken out of the work area so far, and none of a taskbar's above it.
        var taken = Math.Min(depth, monitor.Work.Top - monitor.Bounds.Top);
        return Math.Max(0, taken) / monitor.Scale;
    }

    public void Shape(MauiWindow window, IReadOnlyList<(Rect Frame, CornerRadius Corners)> pieces)
    {
        var hwnd = Hwnd(window);
        if (hwnd == IntPtr.Zero)
            return;
        // The window's own DPI: its XAML root isn't there yet the first time it's cut.
        var dpi = GetDpiForWindow(hwnd);
        var scale = dpi > 0 ? dpi / 96d : 1;
        var region = CreateRectRgn(0, 0, 0, 0);
        foreach (var (frame, corners) in pieces)
        {
            var piece = Piece(frame, corners, scale);
            CombineRgn(region, region, piece, RGN_OR);
            DeleteObject(piece);
        }
        // The system owns the region once it's set; it's ours to free only if it was refused.
        if (SetWindowRgn(hwnd, region, true) == 0)
            DeleteObject(region);
    }

    /// <summary>
    /// One piece in pixels: square on top, each bottom corner its own. A round rectangle reaching past the square sides
    /// (above, and past a square bottom corner), cut back to the piece.
    /// </summary>
    static IntPtr Piece(Rect frame, CornerRadius corners, double scale)
    {
        var left = (int)Math.Round(frame.X * scale);
        var top = (int)Math.Round(frame.Y * scale);
        var right = (int)Math.Round(frame.Right * scale) + 1;
        var bottom = (int)Math.Round(frame.Bottom * scale) + 1;
        var round = (int)Math.Round(Math.Max(corners.BottomLeft, corners.BottomRight) * scale);
        if (round <= 0)
            return CreateRectRgn(left, top, right, bottom);
        var pill = corners.TopLeft > 0 && corners.TopRight > 0;
        var shape = CreateRoundRectRgn(
            corners.BottomLeft > 0 ? left : left - round,
            pill ? top : top - round,
            corners.BottomRight > 0 ? right : right + round,
            bottom,
            round * 2,
            round * 2);
        var box = CreateRectRgn(left, top, right, bottom);
        CombineRgn(shape, shape, box, RGN_AND);
        DeleteObject(box);
        return shape;
    }

    public void SetVisible(MauiWindow window, bool visible)
    {
        var hwnd = Hwnd(window);
        if (hwnd == IntPtr.Zero)
            return;
        if (visible)
        {
            // Shown where it is in the order, then the notch lifted over it: showing a window brings it to the front.
            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOZORDER | SWP_SHOWWINDOW);
            LiftNotch(hwnd);
        }
        else
            ShowWindow(hwnd, SW_HIDE);
        // Moved aside or put away for a full-screen app: the band goes with it, and comes back as it's placed again.
        if (!visible)
            RemoveBand(hwnd);
    }

    public bool IsFullScreen(string? displayId)
    {
        var monitor = MonitorOf(displayId);
        return Bands.Where(b => b.Value.Monitor == monitor?.Handle).Any(b => UnderFullScreen.Contains(b.Key))
            || (Bands.Count == 0 && WindowsShellState.IsFullScreen);
    }

    public Point PointerOn(string? displayId)
    {
        if (!GetCursorPos(out var at) || MonitorOf(displayId) is not { } monitor)
            return new Point(-1, -1);
        var scale = monitor.Scale;
        return new Point((at.X - monitor.Bounds.Left) / scale, (at.Y - monitor.Bounds.Top) / scale);
    }
}

/// <summary>What the shell says about the screen: a full-screen app, game or presentation in front.</summary>
static partial class WindowsShellState
{
    [LibraryImport("shell32.dll")]
    private static partial int SHQueryUserNotificationState(out int state);

    /// <summary>QUNS_BUSY, QUNS_RUNNING_D3D_FULL_SCREEN or QUNS_PRESENTATION_MODE.</summary>
    public static bool IsFullScreen => SHQueryUserNotificationState(out var state) == 0 && state is 2 or 3 or 4;
}
