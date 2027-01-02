using System.Runtime.InteropServices;
using Notcho.Platform;
using SkiaSharp;
using MauiWindow = Microsoft.Maui.Controls.Window;
using WinUIWindow = Microsoft.UI.Xaml.Window;

namespace Notcho.Windows;

/// <summary>
/// The side notches' windows on Windows. Each lip is a plain Win32 layered window (<c>WS_EX_LAYERED</c>) that every click
/// goes through (<c>WS_EX_TRANSPARENT</c>), never activates (<c>WS_EX_NOACTIVATE</c>, <c>MA_NOACTIVATE</c>) and stays
/// topmost, its pill drawn with SkiaSharp into a DIB handed to <c>UpdateLayeredWindow</c> only when it changes. They're made
/// on the app's own thread, whose message loop serves them. The shelf's MAUI window is made borderless, out of the taskbar
/// and Alt+Tab, acrylic behind it, topmost and never activated by a click, as the plate's is. Points are a display's
/// pixels over its scale, from the primary display's top left, as the plate's and the desktop widgets' are.
/// </summary>
/// <remarks>Untried on a PC: type-checked only, as the Windows head can't be built on a Mac.</remarks>
[Singleton]
sealed class WindowsSideWindows : ISideWindows
{
    readonly Dictionary<string, Lip> lips = [];
    static readonly WindowProc Procedure = LipMessage;
    static readonly Lazy<string> LipClass = new(RegisterLipClass);
    static readonly SubclassProc ShelfMessages = OnShelfMessage;

    /// <summary>A display: its handle, its whole area and its work area in pixels, its device name, and whether it's primary.</summary>
    sealed record Monitor(IntPtr Handle, Rect32 Bounds, Rect32 Work, string Device, bool IsPrimary)
    {
        public double Scale => GetDpiForMonitor(this.Handle, MdtEffectiveDpi, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96d : 1;

        public Rect Points(Rect32 r) => new(r.Left / this.Scale, r.Top / this.Scale, (r.Right - r.Left) / this.Scale, (r.Bottom - r.Top) / this.Scale);
    }

    static List<Monitor> Monitors()
    {
        var found = new List<Monitor>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (handle, _, _, _) =>
        {
            var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
            if (GetMonitorInfo(handle, ref info))
                found.Add(new Monitor(handle, info.Monitor, info.Work, info.Device, (info.Flags & MonitorInfoPrimary) != 0));
            return true;
        }, IntPtr.Zero);
        // The primary first, as the side expects.
        return found.OrderBy(m => m.IsPrimary ? 0 : 1).ToList();
    }

    /// <summary>The monitor a point (in points) is on, by each monitor's own scale.</summary>
    static Monitor? MonitorAt(List<Monitor> monitors, double x, double y)
        => monitors.FirstOrDefault(m => x * m.Scale >= m.Bounds.Left && x * m.Scale < m.Bounds.Right && y * m.Scale >= m.Bounds.Top && y * m.Scale < m.Bounds.Bottom);

    public IReadOnlyList<SideDisplay> Displays()
    {
        var monitors = Monitors();
        var (taskbarSide, taskbarAt, hides) = Taskbar();
        return monitors
            .Select(m =>
            {
                // A taskbar on a side (Windows 10 allows it) has that edge of the display it's on; hidden, of every display.
                var here = taskbarSide != null && (hides || Overlaps(m.Bounds, taskbarAt));
                return new SideDisplay(m.Device, FriendlyName(m.Device), m.Points(m.Bounds), m.Points(m.Work), m.IsPrimary, here ? taskbarSide : null);
            })
            .ToList();
    }

    static bool Overlaps(Rect32 a, Rect32 b) => a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

    /// <summary>The monitor's own name ("DELL U2720Q"), else its device name.</summary>
    static string FriendlyName(string device)
    {
        var info = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
        return EnumDisplayDevices(device, 0, ref info, 0) && !String.IsNullOrWhiteSpace(info.DeviceString) ? info.DeviceString : device.TrimStart('\\', '.');
    }

    /// <summary>The taskbar's edge when it's the left or right, where it is, and whether it hides itself.</summary>
    static (NotchSide? Side, Rect32 At, bool Hides) Taskbar()
    {
        var data = new AppBarData { Size = Marshal.SizeOf<AppBarData>() };
        var state = (int)SHAppBarMessage(AbmGetState, ref data);
        var at = new AppBarData { Size = Marshal.SizeOf<AppBarData>() };
        SHAppBarMessage(AbmGetTaskbarPos, ref at);
        NotchSide? side = at.Edge switch
        {
            AbeLeft => NotchSide.Left,
            AbeRight => NotchSide.Right,
            _ => null
        };
        return (side, at.Rect, (state & AbsAutoHide) != 0);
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

    public bool IsButtonDown => (GetAsyncKeyState(VkLButton) & 0x8000) != 0 || (GetAsyncKeyState(VkRButton) & 0x8000) != 0;

    /// <summary>A game or presentation the shell knows of, or the window in front covering the whole display.</summary>
    public bool IsFullScreen(SideDisplay display)
    {
        // QUNS_BUSY, QUNS_RUNNING_D3D_FULL_SCREEN, QUNS_PRESENTATION_MODE
        if (SHQueryUserNotificationState(out var state) == 0 && state is 2 or 3 or 4)
            return true;
        var front = GetForegroundWindow();
        if (front == IntPtr.Zero || front == GetShellWindow() || !GetWindowRect(front, out var rect))
            return false;
        var monitor = Monitors().FirstOrDefault(m => m.Device == display.Id);
        return monitor != null
            && rect.Left <= monitor.Bounds.Left && rect.Top <= monitor.Bounds.Top
            && rect.Right >= monitor.Bounds.Right && rect.Bottom >= monitor.Bounds.Bottom
            && !IsDesktop(front);
    }

    /// <summary>The desktop behind the icons is a window as wide as the display too: it isn't a full-screen app.</summary>
    static bool IsDesktop(IntPtr window)
    {
        var name = new char[64];
        var length = GetClassName(window, name, name.Length);
        var cls = new string(name, 0, Math.Max(0, length));
        return cls is "Progman" or "WorkerW";
    }

    public void ShowLips(IReadOnlyList<SideLip> wanted)
    {
        foreach (var gone in this.lips.Keys.Where(k => wanted.All(w => w.Key != k)).ToList())
        {
            this.lips[gone].Dispose();
            this.lips.Remove(gone);
        }
        var monitors = Monitors();
        foreach (var lip in wanted)
        {
            var monitor = MonitorAt(monitors, lip.Area.Center.X, lip.Area.Center.Y);
            var scale = monitor?.Scale ?? 1;
            if (this.lips.TryGetValue(lip.Key, out Lip? made) && !made.Fits(lip.Area, scale))
            {
                made.Dispose();
                this.lips.Remove(lip.Key);
                made = null;
            }
            if (made == null)
            {
                made = new Lip(lip.Area, scale);
                this.lips[lip.Key] = made;
            }
            made.Draw(lip);
        }
    }

    /// <summary>A lip's layered window, the size of its area in pixels, and the bitmap its pill is drawn in.</summary>
    sealed class Lip : IDisposable
    {
        readonly Rect area;
        readonly double scale;
        readonly int width;
        readonly int height;
        readonly int left;
        readonly int top;
        readonly IntPtr memory;
        readonly IntPtr bitmap;
        readonly IntPtr old;
        readonly SKSurface surface;
        readonly IntPtr window;
        bool shown;

        public Lip(Rect area, double scale)
        {
            this.area = area;
            this.scale = scale;
            this.left = (int)Math.Round(area.X * scale);
            this.top = (int)Math.Round(area.Y * scale);
            this.width = Math.Max(1, (int)Math.Ceiling(area.Width * scale));
            this.height = Math.Max(1, (int)Math.Ceiling(area.Height * scale));
            var header = new BitmapInfoHeader
            {
                Size = Marshal.SizeOf<BitmapInfoHeader>(),
                Width = this.width,
                // Negative: rows top to bottom, as Skia draws them.
                Height = -this.height,
                Planes = 1,
                BitCount = 32
            };
            var screen = GetDC(IntPtr.Zero);
            this.memory = CreateCompatibleDC(screen);
            this.bitmap = CreateDIBSection(screen, ref header, 0, out var bits, IntPtr.Zero, 0);
            ReleaseDC(IntPtr.Zero, screen);
            this.old = SelectObject(this.memory, this.bitmap);
            this.surface = SKSurface.Create(new SKImageInfo(this.width, this.height, SKColorType.Bgra8888, SKAlphaType.Premul), bits, this.width * 4)
                ?? throw new InvalidOperationException("No surface for a side's lip");
            this.window = CreateWindowEx(ExLayered | ExTransparent | ExTopmost | ExToolWindow | ExNoActivate, LipClass.Value, "Notcho side", Popup,
                this.left, this.top, this.width, this.height, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
        }

        /// <summary>Made for this area at this scale: a lip moved or a display rescaled needs a window of its own.</summary>
        public bool Fits(Rect area, double scale) => area == this.area && Math.Abs(scale - this.scale) < 0.001;

        /// <summary>The pill, a rounded bar in the lip's colour with a faint light rim, drawn and handed to the window.</summary>
        public void Draw(SideLip lip)
        {
            var canvas = this.surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            var pill = new SKRect(
                (float)((lip.Pill.X - lip.Area.X) * this.scale),
                (float)((lip.Pill.Y - lip.Area.Y) * this.scale),
                (float)((lip.Pill.Right - lip.Area.X) * this.scale),
                (float)((lip.Pill.Bottom - lip.Area.Y) * this.scale));
            var radius = pill.Width / 2;
            using (var fill = new SKPaint { IsAntialias = true, Color = new SKColor((byte)(lip.Red * 255), (byte)(lip.Green * 255), (byte)(lip.Blue * 255), (byte)(lip.Opacity * 255)) })
                canvas.DrawRoundRect(pill, radius, radius, fill);
            using (var rim = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1, Color = new SKColor(255, 255, 255, (byte)(0.35 * lip.Opacity * 255)) })
                canvas.DrawRoundRect(pill, radius, radius, rim);
            canvas.Flush();

            var screen = GetDC(IntPtr.Zero);
            var position = new Point32 { X = this.left, Y = this.top };
            var size = new Size32 { Width = this.width, Height = this.height };
            var origin = new Point32();
            var blend = new BlendFunction { Operation = AcSrcOver, Alpha = 255, Format = AcSrcAlpha };
            UpdateLayeredWindow(this.window, screen, ref position, ref size, this.memory, ref origin, 0, ref blend, UlwAlpha);
            ReleaseDC(IntPtr.Zero, screen);
            if (!this.shown)
                ShowWindow(this.window, SwShowNoActivate);
            this.shown = true;
        }

        public void Dispose()
        {
            DestroyWindow(this.window);
            this.surface.Dispose();
            SelectObject(this.memory, this.old);
            DeleteObject(this.bitmap);
            DeleteDC(this.memory);
        }
    }

    static IntPtr LipMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
        => message == WmMouseActivate ? new IntPtr(MaNoActivate) : DefWindowProc(window, message, wParam, lParam);

    static string RegisterLipClass()
    {
        const string name = "NotchoSideLip";
        var info = new WindowClass
        {
            Size = Marshal.SizeOf<WindowClass>(),
            Procedure = Marshal.GetFunctionPointerForDelegate(Procedure),
            Instance = GetModuleHandle(null),
            ClassName = name
        };
        RegisterClassEx(ref info);
        return name;
    }

    static IntPtr Hwnd(WinUIWindow native) => WinRT.Interop.WindowNative.GetWindowHandle(native);

    public void Configure(MauiWindow window)
    {
        if (window.Handler?.PlatformView is not WinUIWindow native)
            return;
        BorderlessWindow.Apply(native);
        native.AppWindow.IsShownInSwitchers = false;
        native.SystemBackdrop = new Microsoft.UI.Xaml.Media.DesktopAcrylicBackdrop();
        var hwnd = Hwnd(native);
        var style = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64() | WsExToolWindow | WsExNoActivate;
        SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(style));
        var round = DwmwcpRound;
        _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref round, sizeof(int));
        SetWindowSubclass(hwnd, ShelfMessages, UIntPtr.Zero, UIntPtr.Zero);
        SetWindowPos(hwnd, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    /// <summary>A click on the shelf never takes the keyboard from the app in front.</summary>
    static IntPtr OnShelfMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data)
        => message == WmMouseActivate ? new IntPtr(MaNoActivate) : DefSubclassProc(hwnd, message, wParam, lParam);

    public void SetFrame(MauiWindow window, Rect frame)
    {
        if (window.Handler?.PlatformView is not WinUIWindow native)
            return;
        // The scale of the display the frame is on, not the one the window is on now.
        var monitor = MonitorAt(Monitors(), frame.Center.X, frame.Center.Y);
        var scale = monitor?.Scale ?? GetDpiForSystem() / 96d;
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
        if (window.Handler?.PlatformView is not WinUIWindow native)
            return;
        var hwnd = Hwnd(native);
        ShowWindow(hwnd, visible ? SwShowNoActivate : SwHide);
        if (visible)
            SetWindowPos(hwnd, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    // ---------------------------------------------------------------------------------------------
    // Win32
    // ---------------------------------------------------------------------------------------------

    const uint WmMouseActivate = 0x0021;
    const int MaNoActivate = 3;
    const uint Popup = 0x80000000;
    const uint ExLayered = 0x00080000;
    const uint ExTransparent = 0x00000020;
    const uint ExTopmost = 0x00000008;
    const uint ExToolWindow = 0x00000080;
    const uint ExNoActivate = 0x08000000;
    const long WsExToolWindow = 0x00000080;
    const long WsExNoActivate = 0x08000000;
    const int GwlExStyle = -20;
    const int SwShowNoActivate = 4;
    const int SwHide = 0;
    const uint SwpNoSize = 0x0001;
    const uint SwpNoMove = 0x0002;
    const uint SwpNoActivate = 0x0010;
    static readonly IntPtr HwndTopmost = new(-1);
    const int DwmwaWindowCornerPreference = 33;
    const int DwmwcpRound = 2;
    const uint MonitorInfoPrimary = 1;
    const int MdtEffectiveDpi = 0;
    const byte AcSrcOver = 0;
    const byte AcSrcAlpha = 1;
    const uint UlwAlpha = 2;
    const uint AbmGetState = 4;
    const uint AbmGetTaskbarPos = 5;
    const uint AbeLeft = 0;
    const uint AbeRight = 2;
    const int AbsAutoHide = 1;
    const int VkLButton = 0x01;
    const int VkRButton = 0x02;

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

    [StructLayout(LayoutKind.Sequential)]
    struct Size32
    {
        public int Width;
        public int Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BlendFunction
    {
        public byte Operation;
        public byte Flags;
        public byte Alpha;
        public byte Format;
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
        public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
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
    struct BitmapInfoHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ClrUsed;
        public int ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WindowClass
    {
        public int Size;
        public uint Style;
        public IntPtr Procedure;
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

    delegate IntPtr WindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    delegate IntPtr SubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data);

    [DllImport("user32.dll")]
    static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

    [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode)]
    static extern bool EnumDisplayDevices(string device, uint index, ref DisplayDevice info, uint flags);

    [DllImport("shcore.dll")]
    static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll")]
    static extern uint GetDpiForSystem();

    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out Point32 point);

    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr window, out Rect32 rect);

    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr window, [Out] char[] name, int max);

    [DllImport("shell32.dll")]
    static extern UIntPtr SHAppBarMessage(uint message, ref AppBarData data);

    [DllImport("shell32.dll")]
    static extern int SHQueryUserNotificationState(out int state);

    [DllImport("user32.dll", EntryPoint = "RegisterClassExW", CharSet = CharSet.Unicode)]
    static extern ushort RegisterClassEx(ref WindowClass info);

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)]
    static extern IntPtr CreateWindowEx(uint exStyle, string className, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    static extern IntPtr DefWindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern bool DestroyWindow(IntPtr window);

    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("user32.dll")]
    static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, ref Point32 position, ref Size32 size, IntPtr source, ref Point32 sourcePosition, uint key, ref BlendFunction blend, uint flags);

    [DllImport("user32.dll")]
    static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    static extern int ReleaseDC(IntPtr window, IntPtr dc);

    [DllImport("gdi32.dll")]
    static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfoHeader info, uint usage, out IntPtr bits, IntPtr section, uint offset);

    [DllImport("gdi32.dll")]
    static extern IntPtr SelectObject(IntPtr dc, IntPtr gdiObject);

    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr gdiObject);

    [DllImport("gdi32.dll")]
    static extern bool DeleteDC(IntPtr dc);

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string? name);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc proc, UIntPtr id, UIntPtr data);

    [DllImport("comctl32.dll")]
    static extern IntPtr DefSubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
}
