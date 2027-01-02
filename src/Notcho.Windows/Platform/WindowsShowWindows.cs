using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.Win32;
using Shiny;
using Notcho.Platform;
using MauiWindow = Microsoft.Maui.Controls.Window;
using WinUIWindow = Microsoft.UI.Xaml.Window;

namespace Notcho.Windows;

/// <summary>
/// The slide show's windows on Windows. Full screen is the window moved onto the chosen monitor, then given WinUI's
/// full-screen presenter (no frame, above the taskbar) and kept topmost, so the notch's plate stays under the slides; in a
/// window it's an ordinary framed window centred on the monitor. Keys go to the show through a keyboard hook on the UI
/// thread while it runs, whichever element has focus, and a power request keeps the display on.
/// </summary>
/// <remarks>
/// Displays are spelt by their device name (<c>\\.\DISPLAY2</c>), as the plate spells them; their names come from the
/// display configuration (the monitor's own name, and whether it's the laptop's panel). Points are a monitor's pixels
/// over its scale, as the plate has them. The audience window is left capturable: it's the window people share in a call.
/// </remarks>
[Singleton]
sealed unsafe partial class WindowsShowWindows : IShowWindows, IDisposable
{
    const int WH_KEYBOARD = 2;
    const int HC_ACTION = 0;
    const uint MONITORINFOF_PRIMARY = 1;
    const uint MONITOR_DEFAULTTONEAREST = 2;
    const int MDT_EFFECTIVE_DPI = 0;
    const uint SWP_NOSIZE = 0x0001;
    const uint SWP_NOMOVE = 0x0002;
    const uint SWP_NOACTIVATE = 0x0010;
    static readonly IntPtr HWND_TOPMOST = new(-1);
    static readonly IntPtr HWND_NOTOPMOST = new(-2);
    static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);

    const uint QDC_ONLY_ACTIVE_PATHS = 2;
    const uint DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME = 1;
    const uint DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME = 2;
    const uint OutputInternal = 0x80000000;
    const uint OutputDisplayPortEmbedded = 11;
    const uint OutputUdiEmbedded = 13;

    const uint POWER_REQUEST_CONTEXT_VERSION = 0;
    const uint POWER_REQUEST_CONTEXT_SIMPLE_STRING = 1;
    const int PowerRequestDisplayRequired = 0;
    const int PowerRequestSystemRequired = 1;

    const uint MAPVK_VK_TO_CHAR = 2;
    const int VK_CONTROL = 0x11;
    const int VK_SHIFT = 0x10;
    const int VK_LWIN = 0x5B;
    const int VK_RWIN = 0x5C;

    [StructLayout(LayoutKind.Sequential)]
    struct Rect32
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfoEx
    {
        public uint Size;
        public Rect32 Monitor;
        public Rect32 Work;
        public uint Flags;
        public fixed char Device[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Luid
    {
        public uint Low;
        public int High;
    }

    /// <summary>DISPLAYCONFIG_PATH_SOURCE_INFO.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct PathSource
    {
        public Luid AdapterId;
        public uint Id;
        public uint ModeInfoIdx;
        public uint StatusFlags;
    }

    /// <summary>DISPLAYCONFIG_PATH_TARGET_INFO.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct PathTarget
    {
        public Luid AdapterId;
        public uint Id;
        public uint ModeInfoIdx;
        public uint OutputTechnology;
        public uint Rotation;
        public uint Scaling;
        public uint RefreshNumerator;
        public uint RefreshDenominator;
        public uint ScanLineOrdering;
        public int TargetAvailable;
        public uint StatusFlags;
    }

    /// <summary>DISPLAYCONFIG_PATH_INFO (72 bytes).</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct PathInfo
    {
        public PathSource Source;
        public PathTarget Target;
        public uint Flags;
    }

    /// <summary>DISPLAYCONFIG_MODE_INFO, only ever handed back: its size is what matters (64 bytes).</summary>
    [StructLayout(LayoutKind.Sequential, Size = 64)]
    struct ModeInfo
    {
        public uint InfoType;
    }

    /// <summary>DISPLAYCONFIG_DEVICE_INFO_HEADER.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct DeviceInfoHeader
    {
        public uint Type;
        public uint Size;
        public Luid AdapterId;
        public uint Id;
    }

    /// <summary>DISPLAYCONFIG_SOURCE_DEVICE_NAME: the GDI name (<c>\\.\DISPLAY2</c>) a path's source has.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct SourceDeviceName
    {
        public DeviceInfoHeader Header;
        public fixed char ViewGdiDeviceName[32];
    }

    /// <summary>DISPLAYCONFIG_TARGET_DEVICE_NAME: the monitor's own name.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct TargetDeviceName
    {
        public DeviceInfoHeader Header;
        public uint Flags;
        public uint OutputTechnology;
        public ushort EdidManufactureId;
        public ushort EdidProductCodeId;
        public uint ConnectorInstance;
        public fixed char MonitorFriendlyDeviceName[64];
        public fixed char MonitorDevicePath[128];
    }

    /// <summary>REASON_CONTEXT with a simple string; the union is three pointers wide.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct ReasonContext
    {
        public uint Version;
        public uint Flags;
        public IntPtr SimpleReasonString;
        public IntPtr Unused1;
        public IntPtr Unused2;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, delegate* unmanaged<IntPtr, IntPtr, IntPtr, IntPtr, int> callback, IntPtr data);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

    [LibraryImport("user32.dll")]
    private static partial IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    [LibraryImport("user32.dll")]
    private static partial int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [LibraryImport("user32.dll")]
    private static partial int QueryDisplayConfig(uint flags, ref uint pathCount, PathInfo* paths, ref uint modeCount, ModeInfo* modes, IntPtr topologyId);

    [LibraryImport("user32.dll")]
    private static partial int DisplayConfigGetDeviceInfo(SourceDeviceName* request);

    [LibraryImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")]
    private static partial int DisplayConfigGetTargetInfo(TargetDeviceName* request);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll", EntryPoint = "SetWindowsHookExW")]
    private static partial IntPtr SetWindowsHookEx(int idHook, delegate* unmanaged<int, IntPtr, IntPtr, IntPtr> proc, IntPtr module, uint threadId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnhookWindowsHookEx(IntPtr hook);

    [LibraryImport("user32.dll")]
    private static partial IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    private static partial short GetKeyState(int key);

    [LibraryImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static partial uint MapVirtualKey(uint code, uint mapType);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr PowerCreateRequest(ref ReasonContext context);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PowerSetRequest(IntPtr request, int type);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PowerClearRequest(IntPtr request, int type);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);

    /// <summary>The show's windows, by handle: keys pressed while one of them is in front go to the show.</summary>
    static readonly HashSet<IntPtr> ShowWindows = [];
    /// <summary>The running show's key handler, and the hook that feeds it; the hook's callback is static, so these are too.</summary>
    static Func<string, bool>? showKey;
    /// <summary>The audience view's invite windows, by handle, and their key handler: their keys are the invite's, not the show's.</summary>
    static readonly HashSet<IntPtr> InviteWindows = [];
    static Func<string, bool>? inviteKey;
    /// <summary>The teleprompter screen's windows, by handle, and their key handler, which hears modifiers too (Ctrl+← is a page back).</summary>
    static readonly HashSet<IntPtr> PrompterWindows = [];
    static Func<string, bool>? prompterKey;
    static IntPtr hook;
    /// <summary>The UI thread's dispatcher, the one singleton's, for the static hook to hand its keys to.</summary>
    static IDispatcher? keyDispatcher;

    /// <summary>Windows placed in a window once already: moved or resized by hand since, they stay where they were put.</summary>
    readonly HashSet<IntPtr> placed = [];
    readonly WindowsShowWindowsLocalized l;
    readonly EventHandler displaysChanged;

    public WindowsShowWindows(IDispatcher dispatcher, Notcho.Windows.WindowsShowWindowsLocalized l)
    {
        this.l = l;
        keyDispatcher = dispatcher;
        // Raised on SystemEvents' own thread: back to the UI thread before the show moves its windows.
        this.displaysChanged = (_, _) => dispatcher.Dispatch(() => this.DisplaysChanged?.Invoke(this, EventArgs.Empty));
        SystemEvents.DisplaySettingsChanged += this.displaysChanged;
    }

    public event EventHandler? DisplaysChanged;

    public IReadOnlyList<ShowDisplay> Displays
    {
        get
        {
            var names = DisplayNames();
            return Monitors()
                .OrderByDescending(m => m.IsPrimary)
                .Select(m => new ShowDisplay(m.Device, this.Name(m.Device, names), names.TryGetValue(m.Device, out var n) && n.BuiltIn, Points(m.Bounds, m.Scale)))
                .ToList();
        }
    }

    static IntPtr Hwnd(WinUIWindow native) => WinRT.Interop.WindowNative.GetWindowHandle(native);

    public void Configure(MauiWindow window, ShowWindowRole role)
    {
        if (window.Handler?.PlatformView is not WinUIWindow native)
            return;
        var set = role switch
        {
            ShowWindowRole.Invite => InviteWindows,
            ShowWindowRole.Prompter => PrompterWindows,
            _ => ShowWindows
        };
        set.Add(Hwnd(native));
    }

    public void FullScreen(MauiWindow window, string displayId)
    {
        if (window.Handler?.PlatformView is not WinUIWindow native)
            return;
        var monitor = Monitor(displayId);
        if (monitor == null)
            return;
        var app = native.AppWindow;
        var hwnd = Hwnd(native);
        this.placed.Remove(hwnd);
        // Already full screen there (placed again after a display change elsewhere): only kept on top, without a flicker.
        var there = app.Presenter.Kind == AppWindowPresenterKind.FullScreen && MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST) == monitor.Handle;
        if (!there)
        {
            // The full-screen presenter fills the monitor the window is on: it's moved there first, as an ordinary window.
            if (app.Presenter.Kind != AppWindowPresenterKind.Overlapped)
                app.SetPresenter(AppWindowPresenterKind.Overlapped);
            var b = monitor.Bounds;
            app.MoveAndResize(new global::Windows.Graphics.RectInt32(b.Left, b.Top, b.Right - b.Left, b.Bottom - b.Top));
            app.SetPresenter(AppWindowPresenterKind.FullScreen);
        }
        // Above the notch's plate (itself topmost) and every app window, as the Mac's sits at the screen saver's level.
        SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        // An invite stays over the slides it covers: raised again after any show window, as the Mac keeps it a level higher.
        if (!InviteWindows.Contains(hwnd))
        {
            foreach (var invite in InviteWindows)
                SetWindowPos(invite, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
    }

    public void Windowed(MauiWindow window, string? displayId, Size size)
    {
        if (window.Handler?.PlatformView is not WinUIWindow native)
            return;
        var monitor = Monitor(displayId);
        if (monitor == null)
            return;
        var app = native.AppWindow;
        var hwnd = Hwnd(native);
        if (app.Presenter.Kind != AppWindowPresenterKind.Overlapped)
            app.SetPresenter(AppWindowPresenterKind.Overlapped);
        if (app.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(true, true);
            presenter.IsResizable = true;
            presenter.IsMaximizable = true;
            presenter.IsMinimizable = true;
        }
        SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

        // Kept where it is when it's already on that display (moved or resized by hand); otherwise centred on it.
        if (this.placed.Contains(hwnd) && MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST) == monitor.Handle)
            return;
        this.placed.Add(hwnd);
        var scale = monitor.Scale;
        var work = monitor.Work;
        var workWidth = work.Right - work.Left;
        var workHeight = work.Bottom - work.Top;
        var width = Math.Min((int)Math.Ceiling(size.Width * scale), workWidth);
        var height = Math.Min((int)Math.Ceiling(size.Height * scale), workHeight);
        // MAUI's own size is set too, as the plate does, so its next layout doesn't put the window back.
        window.Width = width / scale;
        window.Height = height / scale;
        app.MoveAndResize(new global::Windows.Graphics.RectInt32(work.Left + (workWidth - width) / 2, work.Top + (workHeight - height) / 2, width, height));
    }

    public void Present(MauiWindow window)
    {
        if (window.Handler?.PlatformView is not WinUIWindow native)
            return;
        native.Activate();
        // Activate alone doesn't take the foreground from another app (the slide show starts from the notch).
        SetForegroundWindow(Hwnd(native));
    }

    public IDisposable BeginShow(Func<string, bool> key)
    {
        showKey = key;
        if (hook == IntPtr.Zero)
            hook = SetWindowsHookEx(WH_KEYBOARD, &OnKey, IntPtr.Zero, GetCurrentThreadId());
        var awake = KeepDisplayOn();
        return new Session(() =>
        {
            showKey = null;
            Unhook();
            LetDisplaySleep(awake);
            // The windows close with the show: a handle may be another window's later.
            ShowWindows.Clear();
            this.placed.Clear();
        });
    }

    public IDisposable BeginInvite(Func<string, bool> key)
    {
        inviteKey = key;
        if (hook == IntPtr.Zero)
            hook = SetWindowsHookEx(WH_KEYBOARD, &OnKey, IntPtr.Zero, GetCurrentThreadId());
        return new Session(() =>
        {
            inviteKey = null;
            Unhook();
            // Its windows close with it: a handle may be another window's later.
            InviteWindows.Clear();
        });
    }

    public IDisposable BeginPrompter(Func<string, bool> key)
    {
        prompterKey = key;
        if (hook == IntPtr.Zero)
            hook = SetWindowsHookEx(WH_KEYBOARD, &OnKey, IntPtr.Zero, GetCurrentThreadId());
        var awake = KeepDisplayOn();
        return new Session(() =>
        {
            prompterKey = null;
            Unhook();
            LetDisplaySleep(awake);
            // Its windows close with it: a handle may be another window's later.
            PrompterWindows.Clear();
        });
    }

    /// <summary>The hook goes once neither the show, an invite nor the teleprompter screen needs it.</summary>
    static void Unhook()
    {
        if (showKey != null || inviteKey != null || prompterKey != null || hook == IntPtr.Zero)
            return;
        UnhookWindowsHookEx(hook);
        hook = IntPtr.Zero;
    }

    /// <summary>
    /// A key in one of the show's windows goes to the show (one in an invite window, to the invite); Ctrl, Alt and Windows-key shortcuts (Alt+F4, Ctrl+C), the
    /// modifiers themselves, media keys and keys in Notcho's other windows go on as usual. Every other key in a show
    /// window is kept, used or not, down and up: a focused button on the presenter window never sees Space or Return.
    /// </summary>
    /// <remarks>The show hears of the key on the next turn of the UI thread: ending it closes windows, which isn't for inside a hook.</remarks>
    [UnmanagedCallersOnly]
    static IntPtr OnKey(int code, IntPtr wParam, IntPtr lParam)
    {
        var front = GetForegroundWindow();
        if (code == HC_ACTION && prompterKey != null && PrompterWindows.Contains(front))
            return OnPrompterKey(code, wParam, lParam);
        var handler = InviteWindows.Contains(front) ? inviteKey : ShowWindows.Contains(front) ? showKey : null;
        if (code != HC_ACTION || handler == null)
            return CallNextHookEx(hook, code, wParam, lParam);

        var vk = (int)wParam.ToInt64();
        var flags = lParam.ToInt64();
        var altDown = (flags & (1L << 29)) != 0;
        var shortcut = altDown || GetKeyState(VK_CONTROL) < 0 || GetKeyState(VK_LWIN) < 0 || GetKeyState(VK_RWIN) < 0;
        if (shortcut || IsPassedThrough(vk))
            return CallNextHookEx(hook, code, wParam, lParam);

        // Bit 31 is set for a key coming up: only a key going down (or repeating) is the show's.
        var down = (flags & (1L << 31)) == 0;
        var name = down ? KeyName(vk) : null;
        if (name != null)
            keyDispatcher?.Dispatch(() => handler(name));
        return new IntPtr(1);
    }

    /// <summary>
    /// A key in the teleprompter screen, named with Shift and Ctrl ("Primary", as ⌘ on a Mac) before it: kept when the
    /// teleprompter used it; Alt and Windows-key shortcuts, and every key it doesn't use, go on.
    /// The handler only queues the move, so it's asked here, inside the hook.
    /// </summary>
    static IntPtr OnPrompterKey(int code, IntPtr wParam, IntPtr lParam)
    {
        var vk = (int)wParam.ToInt64();
        var flags = lParam.ToInt64();
        var altDown = (flags & (1L << 29)) != 0;
        if (altDown || GetKeyState(VK_LWIN) < 0 || GetKeyState(VK_RWIN) < 0 || IsPassedThrough(vk) || KeyName(vk) is not { } key)
            return CallNextHookEx(hook, code, wParam, lParam);
        var name = (GetKeyState(VK_CONTROL) < 0 ? "Primary+" : "") + (GetKeyState(VK_SHIFT) < 0 ? "Shift+" : "") + key;
        // Only a key going down (or repeating) is the teleprompter's: the screen has nothing a key coming up could press.
        var down = (flags & (1L << 31)) == 0;
        return down && prompterKey!(name) ? new IntPtr(1) : CallNextHookEx(hook, code, wParam, lParam);
    }

    /// <summary>Modifiers alone, Caps Lock, and the browser, volume, media and launch keys.</summary>
    internal static bool IsPassedThrough(int vk) => vk is 0x10 or 0x11 or 0x12 or 0x14 or VK_LWIN or VK_RWIN or (>= 0xA0 and <= 0xB7);

    /// <summary>The key's name as <see cref="IShowWindows.BeginShow"/> promises it: by virtual key for the keys that move, else the character it types.</summary>
    internal static string? KeyName(int vk) => vk switch
    {
        0x25 => "Left",
        0x26 => "Up",
        0x27 => "Right",
        0x28 => "Down",
        0x20 => "Space",
        0x0D => "Return",
        0x1B => "Escape",
        0x08 => "Backspace",
        0x21 => "PageUp",
        0x22 => "PageDown",
        0x24 => "Home",
        0x23 => "End",
        // The number pad's digits, for a slide number.
        >= 0x60 and <= 0x69 => ((char)('0' + vk - 0x60)).ToString(),
        _ => Typed(vk)
    };

    /// <summary>The character the key types on the current layout, lower case; none for a dead key or one that types nothing.</summary>
    static string? Typed(int vk)
    {
        var mapped = MapVirtualKey((uint)vk, MAPVK_VK_TO_CHAR);
        // The top bit marks a dead key (an accent waiting for its letter).
        if (mapped == 0 || (mapped & 0x80000000) != 0)
            return null;
        return Char.ToLowerInvariant((char)(mapped & 0xFFFF)).ToString();
    }

    /// <summary>
    /// Holds the display (and the machine) awake for the length of the show with a power request of its own, so Keep
    /// Awake's hold (the UI thread's execution state) is never touched. <c>powercfg /requests</c> lists it.
    /// </summary>
    static (IntPtr Request, IntPtr Reason) KeepDisplayOn()
    {
        var reason = Marshal.StringToHGlobalUni("Slide show");
        var context = new ReasonContext { Version = POWER_REQUEST_CONTEXT_VERSION, Flags = POWER_REQUEST_CONTEXT_SIMPLE_STRING, SimpleReasonString = reason };
        var request = PowerCreateRequest(ref context);
        // INVALID_HANDLE_VALUE on failure: the show goes on, and the display may sleep as it always would.
        if (request == IntPtr.Zero || request == INVALID_HANDLE_VALUE)
            return (IntPtr.Zero, reason);
        PowerSetRequest(request, PowerRequestDisplayRequired);
        PowerSetRequest(request, PowerRequestSystemRequired);
        return (request, reason);
    }

    static void LetDisplaySleep((IntPtr Request, IntPtr Reason) awake)
    {
        if (awake.Request != IntPtr.Zero)
        {
            PowerClearRequest(awake.Request, PowerRequestDisplayRequired);
            PowerClearRequest(awake.Request, PowerRequestSystemRequired);
            CloseHandle(awake.Request);
        }
        Marshal.FreeHGlobal(awake.Reason);
    }

    // ---------------------------------------------------------------------------------------------
    // Monitors
    // ---------------------------------------------------------------------------------------------

    /// <summary>A monitor: its handle, its whole area and work area in pixels, its device name, and whether it's primary.</summary>
    sealed record MonitorEntry(IntPtr Handle, Rect32 Bounds, Rect32 Work, string Device, bool IsPrimary)
    {
        public double Scale => GetDpiForMonitor(this.Handle, MDT_EFFECTIVE_DPI, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96d : 1;
    }

    static List<MonitorEntry> Monitors()
    {
        var handles = new List<IntPtr>();
        var pin = GCHandle.Alloc(handles);
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, &OnMonitor, GCHandle.ToIntPtr(pin));
        }
        finally
        {
            pin.Free();
        }

        var found = new List<MonitorEntry>();
        foreach (var handle in handles)
        {
            var info = new MonitorInfoEx { Size = (uint)sizeof(MonitorInfoEx) };
            if (GetMonitorInfo(handle, ref info))
                found.Add(new MonitorEntry(handle, info.Monitor, info.Work, new string(info.Device), (info.Flags & MONITORINFOF_PRIMARY) != 0));
        }
        return found;
    }

    [UnmanagedCallersOnly]
    static int OnMonitor(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data)
    {
        if (GCHandle.FromIntPtr(data).Target is List<IntPtr> handles)
            handles.Add(monitor);
        return 1;
    }

    /// <summary>The monitor with that device name, or the primary one.</summary>
    static MonitorEntry? Monitor(string? displayId)
    {
        var monitors = Monitors();
        var chosen = String.IsNullOrEmpty(displayId) ? null : monitors.FirstOrDefault(m => String.Equals(m.Device, displayId, StringComparison.OrdinalIgnoreCase));
        return chosen ?? monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors.FirstOrDefault();
    }

    static Rect Points(Rect32 r, double scale) => new(r.Left / scale, r.Top / scale, (r.Right - r.Left) / scale, (r.Bottom - r.Top) / scale);

    /// <summary>What to call a display: its own name, "Built-in display" for a laptop's panel without one, else "Display 2".</summary>
    string Name(string device, Dictionary<string, (string Name, bool BuiltIn)> names)
    {
        if (names.TryGetValue(device, out var known) && !String.IsNullOrWhiteSpace(known.Name))
            return known.Name;
        if (known.BuiltIn)
            return this.l.BuiltInDisplay;
        var digits = new string(device.Reverse().TakeWhile(Char.IsAsciiDigit).Reverse().ToArray());
        return this.l.DisplayFormat(digits.Length > 0 ? digits : device);
    }

    /// <summary>
    /// Each active display's own name and whether it's built in, by GDI device name, from the display configuration;
    /// empty when Windows won't say (the names fall back to numbers).
    /// </summary>
    static Dictionary<string, (string Name, bool BuiltIn)> DisplayNames()
    {
        var names = new Dictionary<string, (string Name, bool BuiltIn)>(StringComparer.OrdinalIgnoreCase);
        if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out var pathCount, out var modeCount) != 0 || pathCount == 0)
            return names;
        var paths = new PathInfo[pathCount];
        var modes = new ModeInfo[Math.Max(modeCount, 1)];
        fixed (PathInfo* pathsAt = paths)
        fixed (ModeInfo* modesAt = modes)
        {
            if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, pathsAt, ref modeCount, modesAt, IntPtr.Zero) != 0)
                return names;
        }

        // A mirrored display has a path per monitor on one source: the first speaks for it.
        foreach (var path in paths.Take((int)pathCount))
        {
            var device = SourceName(path.Source);
            if (device != null && !names.ContainsKey(device))
                names[device] = TargetName(path.Target);
        }
        return names;
    }

    static string? SourceName(PathSource source)
    {
        var request = new SourceDeviceName();
        request.Header.Type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
        request.Header.Size = (uint)sizeof(SourceDeviceName);
        request.Header.AdapterId = source.AdapterId;
        request.Header.Id = source.Id;
        if (DisplayConfigGetDeviceInfo(&request) != 0)
            return null;
        var name = new string(request.ViewGdiDeviceName);
        return name.Length > 0 ? name : null;
    }

    static (string Name, bool BuiltIn) TargetName(PathTarget target)
    {
        var builtIn = target.OutputTechnology is OutputInternal or OutputDisplayPortEmbedded or OutputUdiEmbedded;
        var request = new TargetDeviceName();
        request.Header.Type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
        request.Header.Size = (uint)sizeof(TargetDeviceName);
        request.Header.AdapterId = target.AdapterId;
        request.Header.Id = target.Id;
        if (DisplayConfigGetTargetInfo(&request) != 0)
            return ("", builtIn);
        return (new string(request.MonitorFriendlyDeviceName), builtIn);
    }

    public void Dispose() => SystemEvents.DisplaySettingsChanged -= this.displaysChanged;

    sealed class Session(Action stop) : IDisposable
    {
        bool stopped;

        public void Dispose()
        {
            if (this.stopped)
                return;
            this.stopped = true;
            stop();
        }
    }
}
