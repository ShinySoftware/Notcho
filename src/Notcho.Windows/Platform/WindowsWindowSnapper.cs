using System.Diagnostics;
using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// Snap on Windows: other apps' top-level windows found by the foreground window (or the next one down the stack when
/// that's Notcho's), or under the pointer, and moved with <c>SetWindowPos</c> in physical pixels, Notcho being per-monitor
/// DPI aware. Windows draws invisible resize borders round most windows, so a window is placed by what's drawn of it (DWM's
/// extended frame) and its rectangle grown by those borders, and the gaps are real. A maximised window is restored first.
/// </summary>
/// <remarks>
/// Drags with the key held are followed by a low-level mouse hook on a thread of its own with a message loop, put in
/// only while dragging is on: the press is kept from the app and the window follows the pointer. Dragging by the title bar
/// is left to Windows' own Snap, which already does it. The preview is a plain layered window per display on the same
/// thread, a see-through wash that clicks go through and that never activates, placed afresh each time it's shown, so a
/// display added or taken away needs nothing laid out again. Keys stay with <see cref="IGlobalKey"/>'s one hook.
/// </remarks>
[Singleton]
sealed class WindowsWindowSnapper : IWindowSnapper
{
    const int WH_MOUSE_LL = 14;
    const int WM_MOUSEMOVE = 0x0200;
    const int WM_LBUTTONDOWN = 0x0201;
    const int WM_LBUTTONUP = 0x0202;
    const uint WM_QUIT = 0x0012;
    const uint WM_TIMER = 0x0113;
    /// <summary>Sent to the hook's thread when the preview should move, show or hide.</summary>
    const uint WM_APP_PREVIEW = 0x8002;
    const uint LLMHF_INJECTED = 0x01;

    const int GWL_STYLE = -16;
    const int GWL_EXSTYLE = -20;
    const long WS_CAPTION = 0x00C00000;
    const long WS_THICKFRAME = 0x00040000;
    const long WS_POPUP = 0x80000000;
    const long WS_EX_TOOLWINDOW = 0x00000080;
    const long WS_EX_APPWINDOW = 0x00040000;
    const long WS_EX_TOPMOST = 0x00000008;
    const long WS_EX_TRANSPARENT = 0x00000020;
    const long WS_EX_LAYERED = 0x00080000;
    const long WS_EX_NOACTIVATE = 0x08000000;
    const uint GA_ROOT = 2;
    const uint GW_HWNDNEXT = 2;
    const uint GW_OWNER = 4;
    const int SW_RESTORE = 9;
    const uint SWP_NOSIZE = 0x0001;
    const uint SWP_NOZORDER = 0x0004;
    const uint SWP_NOACTIVATE = 0x0010;
    const uint SWP_SHOWWINDOW = 0x0040;
    const uint SWP_HIDEWINDOW = 0x0080;
    const uint SWP_NOOWNERZORDER = 0x0200;
    const uint SWP_ASYNCWINDOWPOS = 0x4000;
    const uint LWA_ALPHA = 0x2;
    const int DWMWA_CLOAKED = 14;
    const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    const int DWMWCP_ROUND = 2;
    const int MDT_EFFECTIVE_DPI = 0;
    const uint MONITORINFOF_PRIMARY = 1;
    const uint MONITOR_DEFAULTTONEAREST = 2;
    static readonly IntPtr HWND_TOPMOST = new(-1);

    /// <summary>How see-through the preview is, out of 255.</summary>
    const byte PreviewAlpha = 80;
    /// <summary>How often the preview takes a step towards where it's going, and how much of the way each step goes.</summary>
    const uint PreviewTick = 15;
    const double PreviewEase = 0.4;
    /// <summary>Windows' own accent blue, the preview's colour (as COLORREF, blue in the high byte).</summary>
    const uint PreviewColour = 0x00D77800;

    /// <summary>The desktop and the taskbar: top-level windows that are never snapped.</summary>
    static readonly HashSet<string> Shell = new(StringComparer.OrdinalIgnoreCase) { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd" };

    [StructLayout(LayoutKind.Sequential)]
    struct Rect32
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Point32
    {
        public int X;
        public int Y;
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

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Text;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Key;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MsLlHookStruct
    {
        public Point32 Point;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Msg
    {
        public IntPtr Hwnd;
        public uint Message;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WindowPlacement
    {
        public int Length;
        public uint Flags;
        public uint ShowCmd;
        public Point32 MinPosition;
        public Point32 MaxPosition;
        public Rect32 NormalPosition;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WndClassEx
    {
        public int Size;
        public uint Style;
        public IntPtr WndProc;
        public int ClassExtra;
        public int WindowExtra;
        public IntPtr Instance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr Background;
        public string? MenuName;
        public string ClassName;
        public IntPtr SmallIcon;
    }

    delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
    delegate IntPtr WndProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern IntPtr GetTopWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern IntPtr GetWindow(IntPtr hwnd, uint command);

    [DllImport("user32.dll")]
    static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    static extern IntPtr WindowFromPoint(Point32 point);

    [DllImport("user32.dll")]
    static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern bool IsZoomed(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    static extern bool ShowWindowAsync(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    static extern bool GetWindowPlacement(IntPtr hwnd, ref WindowPlacement placement);

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr hwnd, char[] name, int max);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int InternalGetWindowText(IntPtr hwnd, char[] text, int max);

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr hwnd, out Rect32 rect);

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromRect(ref Rect32 rect, uint flags);

    [DllImport("user32.dll")]
    static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool EnumDisplayDevices(string? device, uint index, ref DisplayDevice info, uint flags);

    [DllImport("shcore.dll")]
    static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    [DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Rect32 value, int size);

    [DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int vk);

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int idHook, HookProc proc, IntPtr hMod, uint threadId);

    [DllImport("user32.dll")]
    static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern int GetMessage(out Msg msg, IntPtr hwnd, uint min, uint max);

    [DllImport("user32.dll")]
    static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern UIntPtr SetTimer(IntPtr hwnd, UIntPtr id, uint elapse, IntPtr callback);

    [DllImport("user32.dll")]
    static extern bool KillTimer(IntPtr hwnd, UIntPtr id);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern ushort RegisterClassEx(ref WndClassEx wc);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr CreateWindowEx(long exStyle, string className, string name, long style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern IntPtr DefWindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);

    [DllImport("gdi32.dll")]
    static extern IntPtr CreateSolidBrush(uint colour);

    [DllImport("kernel32.dll")]
    static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string? name);

    readonly IDispatcher dispatcher;
    readonly HookProc hookProc;
    readonly WndProc previewProc;
    /// <summary>Guards the drag and the preview's target, set on the UI thread and read on the hook's, or the other way.</summary>
    readonly object gate = new();
    Thread? thread;
    uint threadId;
    /// <summary>The modifiers held to drag a window from anywhere in it; none while dragging is off.</summary>
    volatile int dragModifiers;

    /// <summary>The window being dragged, its visible frame and window rectangle when it started, and where the pointer was.</summary>
    sealed record Drag(IntPtr Hwnd, Rect Visible, Rect32 Outer, Point32 From);
    Drag? drag;
    /// <summary>Where the pointer is now in a drag; the UI thread catches up with it.</summary>
    Point32 pointer;
    bool catchingUp;

    /// <summary>Where the preview is going (null to hide), and where each display's preview is now, on the hook's thread.</summary>
    Rect? previewTarget;
    readonly Dictionary<string, (IntPtr Hwnd, Rect At)> previews = [];
    string? previewOn;
    bool previewClassMade;

    public WindowsWindowSnapper(IDispatcher dispatcher)
    {
        this.dispatcher = dispatcher;
        this.hookProc = this.OnMouse;
        this.previewProc = (hwnd, message, wParam, lParam) => DefWindowProc(hwnd, message, wParam, lParam);
    }

    public event EventHandler<SnapDrag>? Dragging;

    public event EventHandler<SnapDrag>? Dropped;

    public bool IsTrusted => true;

    public void RequestTrust()
    {
    }

    public bool CanFollowTitleBars => false;

    // ---------------------------------------------------------------------------------------------
    // Displays and windows
    // ---------------------------------------------------------------------------------------------

    public IReadOnlyList<SnapDisplay> Displays()
    {
        var found = new List<(SnapDisplay Display, bool Primary)>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (handle, _, _, _) =>
        {
            var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
            if (GetMonitorInfo(handle, ref info))
            {
                var scale = GetDpiForMonitor(handle, MDT_EFFECTIVE_DPI, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96d : 1;
                found.Add((new SnapDisplay(info.Device, NameOf(info.Device), ToRect(info.Monitor), ToRect(info.Work), scale), (info.Flags & MONITORINFOF_PRIMARY) != 0));
            }
            return true;
        }, IntPtr.Zero);
        return found.OrderByDescending(d => d.Primary).Select(d => d.Display).ToList();
    }

    /// <summary>What a display's monitor calls itself, or its device name without the <c>\\.\</c> when it says nothing.</summary>
    static string NameOf(string device)
    {
        var monitor = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
        var named = EnumDisplayDevices(device, 0, ref monitor, 0) && !String.IsNullOrWhiteSpace(monitor.Text);
        return named ? monitor.Text : device.TrimStart('\\', '.');
    }

    public SnapWindow? FrontWindow()
    {
        var front = GetForegroundWindow();
        if (IsSnappable(front))
            return ToSnap(front, VisibleFrame(front));
        // Notcho's own window is in front (the notch was clicked): the next window down the stack is the one meant.
        var window = GetTopWindow(IntPtr.Zero);
        while (window != IntPtr.Zero && !IsSnappable(window))
            window = GetWindow(window, GW_HWNDNEXT);
        return window == IntPtr.Zero ? null : ToSnap(window, VisibleFrame(window));
    }

    static SnapWindow ToSnap(IntPtr hwnd, Rect frame) => new(hwnd.ToString("X"), AppOf(hwnd), frame) { Handle = hwnd };

    /// <summary>Every snappable window, top to bottom of the stack, with the program it belongs to.</summary>
    public IReadOnlyList<SnapWindow> Windows()
    {
        var found = new List<SnapWindow>();
        var window = GetTopWindow(IntPtr.Zero);
        while (window != IntPtr.Zero)
        {
            if (IsSnappable(window))
                found.Add(ToSnap(window, VisibleFrame(window)) with { AppPath = ProgramOf(window) });
            window = GetWindow(window, GW_HWNDNEXT);
        }
        return found;
    }

    const uint ProcessQueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll")]
    static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(IntPtr process, uint flags, [Out] char[] name, ref uint size);

    /// <summary>The .exe a window's process runs, or null where the system won't say (an elevated program).</summary>
    static string? ProgramOf(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        var process = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (process == IntPtr.Zero)
            return null;
        var name = new char[1024];
        var size = (uint)name.Length;
        var path = QueryFullProcessImageName(process, 0, name, ref size) ? new string(name, 0, (int)size) : null;
        CloseHandle(process);
        return path;
    }

    /// <summary>
    /// Another app's ordinary top-level window that's showing: not Notcho's, not minimised or hidden on another virtual
    /// desktop, not a tool window, not the desktop or the taskbar, and one with a frame (a caption or a resize border).
    /// </summary>
    static bool IsSnappable(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd) || IsIconic(hwnd) || GetAncestor(hwnd, GA_ROOT) != hwnd)
            return false;
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == Environment.ProcessId)
            return false;
        var style = GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
        var exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        var owned = GetWindow(hwnd, GW_OWNER) != IntPtr.Zero && (exStyle & WS_EX_APPWINDOW) == 0;
        if ((exStyle & WS_EX_TOOLWINDOW) != 0 || owned || (style & (WS_CAPTION | WS_THICKFRAME)) == 0)
            return false;
        var cloaked = DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int how, sizeof(int)) == 0 && how != 0;
        return !cloaked && !Shell.Contains(ClassOf(hwnd));
    }

    static string ClassOf(IntPtr hwnd)
    {
        var name = new char[64];
        var length = GetClassName(hwnd, name, name.Length);
        return new string(name, 0, Math.Max(0, length));
    }

    /// <summary>
    /// The window's title, or its process's name when it has none: read without sending the window a message, so a hung
    /// app can't hold up Notcho.
    /// </summary>
    static string AppOf(IntPtr hwnd)
    {
        var text = new char[256];
        var length = InternalGetWindowText(hwnd, text, text.Length);
        if (length > 0)
            return new string(text, 0, length);
        GetWindowThreadProcessId(hwnd, out var pid);
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName;
        }
        catch (ArgumentException)
        {
            return "";
        }
    }

    /// <summary>What's drawn of a window, without the invisible resize borders round it: DWM's extended frame, or its rectangle.</summary>
    static Rect VisibleFrame(IntPtr hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out Rect32 visible, Marshal.SizeOf<Rect32>()) == 0)
            return ToRect(visible);
        return GetWindowRect(hwnd, out var outer) ? ToRect(outer) : Rect.Zero;
    }

    public Rect? Move(SnapWindow window, Rect frame)
    {
        if (window.Handle is not IntPtr hwnd || !IsWindow(hwnd))
            return null;
        // A maximised (or minimised) window would keep its own state: it's restored first, then placed.
        if (IsZoomed(hwnd) || IsIconic(hwnd))
            ShowWindow(hwnd, SW_RESTORE);

        var target = this.Outer(hwnd, frame);
        // Moving to a display of another scale, Windows resizes the window for it on arrival: it's moved there first, and
        // then sized with the borders it has there.
        var now = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        var there = MonitorFromRect(ref target, MONITOR_DEFAULTTONEAREST);
        if (now != there)
        {
            SetWindowPos(hwnd, IntPtr.Zero, target.Left, target.Top, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
            target = this.Outer(hwnd, frame);
        }
        SetWindowPos(hwnd, IntPtr.Zero, target.Left, target.Top, target.Right - target.Left, target.Bottom - target.Top, SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        return VisibleFrame(hwnd);
    }

    /// <summary>The window rectangle that makes what's drawn of the window fill a frame, from the borders it has now.</summary>
    Rect32 Outer(IntPtr hwnd, Rect frame)
    {
        var outer = GetWindowRect(hwnd, out var rect) ? ToRect(rect) : frame;
        var asked = SnapGeometry.Outer(frame, SnapGeometry.Borders(outer, VisibleFrame(hwnd)));
        return new Rect32
        {
            Left = (int)Math.Round(asked.Left),
            Top = (int)Math.Round(asked.Top),
            Right = (int)Math.Round(asked.Right),
            Bottom = (int)Math.Round(asked.Bottom)
        };
    }

    static Rect ToRect(Rect32 r) => new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);

    // ---------------------------------------------------------------------------------------------
    // Drags
    // ---------------------------------------------------------------------------------------------

    public bool FollowDrags(SnapDragKey key, bool titleBars)
    {
        this.dragModifiers = (int)(key switch
        {
            SnapDragKey.Option => KeyStrokeModifiers.Option,
            SnapDragKey.ControlOption => KeyStrokeModifiers.Control | KeyStrokeModifiers.Option,
            _ => KeyStrokeModifiers.None
        });
        return this.EnsureThread();
    }

    public void StopDrags()
    {
        this.dragModifiers = 0;
        lock (this.gate)
        {
            this.drag = null;
            this.previewTarget = null;
        }
        if (this.thread == null)
            return;
        PostThreadMessage(this.threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        this.thread = null;
    }

    /// <summary>The hook's thread with its message loop, when there's none yet. False when Windows refuses the hook.</summary>
    bool EnsureThread()
    {
        if (this.thread != null)
            return true;
        using var ready = new ManualResetEventSlim();
        var hooked = false;
        this.thread = new Thread(() =>
        {
            this.threadId = GetCurrentThreadId();
            var hook = SetWindowsHookEx(WH_MOUSE_LL, this.hookProc, GetModuleHandle(null), 0);
            hooked = hook != IntPtr.Zero;
            ready.Set();
            if (!hooked)
                return;
            var timer = SetTimer(IntPtr.Zero, UIntPtr.Zero, PreviewTick, IntPtr.Zero);
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.Message == WM_APP_PREVIEW || (msg.Message == WM_TIMER && msg.Hwnd == IntPtr.Zero))
                    this.StepPreview();
            }
            KillTimer(IntPtr.Zero, timer);
            foreach (var (hwnd, _) in this.previews.Values)
                DestroyWindow(hwnd);
            this.previews.Clear();
            this.previewOn = null;
            UnhookWindowsHookEx(hook);
        })
        { IsBackground = true, Name = "Notcho snap drags" };
        this.thread.Start();
        ready.Wait();
        if (!hooked)
            this.thread = null;
        return hooked;
    }

    /// <summary>The modifiers held now. Read as the button goes down, so it's what was held with it.</summary>
    static KeyStrokeModifiers Held()
    {
        static bool IsDown(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
        var held = KeyStrokeModifiers.None;
        if (IsDown(0x11))
            held |= KeyStrokeModifiers.Control;
        if (IsDown(0x12))
            held |= KeyStrokeModifiers.Option;
        if (IsDown(0x10))
            held |= KeyStrokeModifiers.Shift;
        if (IsDown(0x5B) || IsDown(0x5C))
            held |= KeyStrokeModifiers.Command;
        return held;
    }

    /// <summary>
    /// The left button, on the hook's thread. A press with the drag key held on another app's window starts moving it, and
    /// that press and its release are kept from the app; the moves between are passed on, so the pointer moves as ever,
    /// and the window follows.
    /// </summary>
    IntPtr OnMouse(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code < 0)
            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        var info = Marshal.PtrToStructure<MsLlHookStruct>(lParam);
        var injected = (info.Flags & LLMHF_INJECTED) != 0;
        var kept = wParam.ToInt32() switch
        {
            WM_LBUTTONDOWN when !injected => this.Pressed(info.Point),
            WM_MOUSEMOVE => this.Moved(info.Point),
            WM_LBUTTONUP => this.Released(info.Point),
            _ => false
        };
        return kept ? new IntPtr(1) : CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    bool Pressed(Point32 at)
    {
        var wanted = (KeyStrokeModifiers)this.dragModifiers;
        if (wanted == KeyStrokeModifiers.None || Held() != wanted)
            return false;
        var hwnd = GetAncestor(WindowFromPoint(at), GA_ROOT);
        if (!IsSnappable(hwnd) || !GetWindowRect(hwnd, out var outer))
            return false;

        var visible = VisibleFrame(hwnd);
        // A maximised window comes back to its own size first, under the pointer where it was grabbed across it.
        if (IsZoomed(hwnd))
        {
            var placement = new WindowPlacement { Length = Marshal.SizeOf<WindowPlacement>() };
            GetWindowPlacement(hwnd, ref placement);
            var width = placement.NormalPosition.Right - placement.NormalPosition.Left;
            var height = placement.NormalPosition.Bottom - placement.NormalPosition.Top;
            var across = visible.Width > 0 ? (at.X - visible.Left) / visible.Width : 0.5;
            var left = (int)(at.X - width * across);
            outer = new Rect32 { Left = left, Top = outer.Top, Right = left + width, Bottom = outer.Top + height };
            visible = ToRect(outer);
            ShowWindowAsync(hwnd, SW_RESTORE);
        }
        lock (this.gate)
        {
            this.drag = new Drag(hwnd, visible, outer, at);
            this.pointer = at;
        }
        // Alt was used: letting go of it mustn't open the app's menu.
        WindowsGlobalKey.MaskMenuKey();
        return true;
    }

    bool Moved(Point32 at)
    {
        Drag? going;
        lock (this.gate)
        {
            going = this.drag;
            if (going == null)
                return false;
            this.pointer = at;
        }
        // Asynchronously, so an app slow to answer never holds up the pointer for everyone.
        SetWindowPos(going.Hwnd, IntPtr.Zero, going.Outer.Left + at.X - going.From.X, going.Outer.Top + at.Y - going.From.Y, 0, 0,
            SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_ASYNCWINDOWPOS);
        bool send;
        lock (this.gate)
        {
            send = !this.catchingUp;
            this.catchingUp = true;
        }
        if (send)
            this.dispatcher.Dispatch(this.CatchUp);
        return false;
    }

    bool Released(Point32 at)
    {
        Drag? ended;
        lock (this.gate)
        {
            ended = this.drag;
            this.drag = null;
        }
        if (ended == null)
            return false;
        this.dispatcher.Dispatch(() => this.Dropped?.Invoke(this, new SnapDrag(ToSnap(ended.Hwnd, ended.Visible), new Point(at.X, at.Y))));
        return true;
    }

    /// <summary>On the UI thread: Snap hears where the pointer is now in the drag.</summary>
    void CatchUp()
    {
        Drag? going;
        Point32 at;
        lock (this.gate)
        {
            this.catchingUp = false;
            going = this.drag;
            at = this.pointer;
        }
        if (going != null)
            this.Dragging?.Invoke(this, new SnapDrag(ToSnap(going.Hwnd, going.Visible), new Point(at.X, at.Y)));
    }

    // ---------------------------------------------------------------------------------------------
    // The preview
    // ---------------------------------------------------------------------------------------------

    public void Preview(Rect? frame)
    {
        lock (this.gate)
            this.previewTarget = frame;
        if (this.thread != null)
            PostThreadMessage(this.threadId, WM_APP_PREVIEW, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>
    /// On the hook's thread, when asked and on each tick: the preview hidden, shown on the display its frame is on (the
    /// others hidden), or taken a step towards its frame there, so it glides rather than jumps.
    /// </summary>
    void StepPreview()
    {
        Rect? target;
        lock (this.gate)
            target = this.previewTarget;
        if (target is not { } wanted)
        {
            this.HidePreviews(keep: null);
            return;
        }

        var bounds = new Rect32 { Left = (int)wanted.Left, Top = (int)wanted.Top, Right = (int)wanted.Right, Bottom = (int)wanted.Bottom };
        var monitor = MonitorFromRect(ref bounds, MONITOR_DEFAULTTONEAREST);
        var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
        var display = GetMonitorInfo(monitor, ref info) ? info.Device : "";
        this.HidePreviews(keep: display);

        var fresh = !this.previews.TryGetValue(display, out var preview) || this.previewOn != display;
        if (!this.previews.ContainsKey(display))
            preview = (this.MakePreview(), wanted);
        var at = fresh ? wanted : Ease(preview.At, wanted);
        this.previews[display] = (preview.Hwnd, at);
        this.previewOn = display;
        if (fresh || !SnapGeometry.Near(preview.At, wanted, 0.5))
        {
            SetWindowPos(preview.Hwnd, HWND_TOPMOST, (int)Math.Round(at.X), (int)Math.Round(at.Y), (int)Math.Round(at.Width), (int)Math.Round(at.Height),
                SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_NOOWNERZORDER);
        }
    }

    /// <summary>A step of the way from where the preview is to where it's going; the rest of the way once it's close.</summary>
    static Rect Ease(Rect from, Rect to)
    {
        if (SnapGeometry.Near(from, to, 2))
            return to;
        double Step(double a, double b) => a + (b - a) * PreviewEase;
        return new Rect(Step(from.X, to.X), Step(from.Y, to.Y), Step(from.Width, to.Width), Step(from.Height, to.Height));
    }

    /// <summary>The preview showing now hidden, unless it's the one kept; only one ever shows, so the others already are.</summary>
    void HidePreviews(string? keep)
    {
        if (this.previewOn is not { } shown || shown == keep)
            return;
        if (this.previews.TryGetValue(shown, out var preview))
            SetWindowPos(preview.Hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_HIDEWINDOW);
        this.previewOn = null;
    }

    /// <summary>
    /// A preview window, on the hook's thread: a popup filled with the accent blue and made see-through as a whole, that
    /// clicks go through (<c>WS_EX_TRANSPARENT</c>), that never activates, and that's out of the taskbar and Alt+Tab.
    /// </summary>
    IntPtr MakePreview()
    {
        const string ClassName = "NotchoSnapPreview";
        var instance = GetModuleHandle(null);
        if (!this.previewClassMade)
        {
            var wc = new WndClassEx
            {
                Size = Marshal.SizeOf<WndClassEx>(),
                WndProc = Marshal.GetFunctionPointerForDelegate(this.previewProc),
                Instance = instance,
                Background = CreateSolidBrush(PreviewColour),
                ClassName = ClassName
            };
            RegisterClassEx(ref wc);
            this.previewClassMade = true;
        }
        var hwnd = CreateWindowEx(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST, ClassName, "", WS_POPUP,
            0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
        SetLayeredWindowAttributes(hwnd, 0, PreviewAlpha, LWA_ALPHA);
        var round = DWMWCP_ROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        return hwnd;
    }
}
