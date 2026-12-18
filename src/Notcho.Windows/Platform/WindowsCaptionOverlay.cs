using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Notcho.Platform;
using SkiaSharp;

namespace Notcho.Windows;

/// <summary>
/// Live captions on Windows: a borderless, topmost layered window over the captions' region on one monitor
/// (<see cref="CaptionLayout.Region"/>), that every click goes through (<c>WS_EX_TRANSPARENT</c>), never activates
/// (<c>WS_EX_NOACTIVATE</c>, <c>MA_NOACTIVATE</c>), and shows in shares and recordings (never
/// <c>WDA_EXCLUDEFROMCAPTURE</c>: captions are meant to be seen). The words and the rounded box behind them are drawn
/// with SkiaSharp at the style's font, wrapped and trimmed by <see cref="CaptionLayout"/>.
/// </summary>
/// <remarks>
/// Plain Win32, as the edge light and the decorations are: drawn into a DIB and handed to <c>UpdateLayeredWindow</c>, on
/// a thread of its own with its own message loop, per-monitor DPI aware, so the region is the display's points times its
/// scale (its DPI over 96). Calls from other threads are queued and the thread woken with a message to a message-only
/// window; a monitor plugged in or taken away (<c>WM_DISPLAYCHANGE</c>) lays it out again. On the monitor Settings picks by
/// device name (<c>\\.\DISPLAY2</c>), the main one when that's not connected. Every call into Windows is a
/// <c>LibraryImport</c> with blittable arguments and function pointers, so NativeAOT needs no marshalling stubs.
/// </remarks>
[Singleton]
sealed unsafe partial class WindowsCaptionOverlay : ICaptionOverlay
{
    readonly ConcurrentQueue<Action> work = new();
    readonly Lock gate = new();
    Thread? thread;
    IntPtr waker;
    // Only touched on the overlay's thread.
    Caption? window;
    CaptionStyle? style;
    string? displayId;
    IReadOnlyList<string> phrases = [];
    string partial = "";
    bool relayoutQueued;
    static readonly ConcurrentDictionary<IntPtr, WindowsCaptionOverlay> Owners = new();
    static readonly Lazy<IntPtr> ClassName = new(Register);

    public bool IsSupported => true;

    /// <summary>Every monitor, the main one first, by device name as the notch gives them, named as they name themselves.</summary>
    public IReadOnlyList<CaptionDisplay> Displays
        => Monitors().OrderByDescending(m => m.Primary).Select(m => new CaptionDisplay(m.Device, NameOf(m.Device), m.Primary)).ToList();

    public void Show(CaptionStyle style, string? displayId) => this.Post(() =>
    {
        this.style = style;
        this.displayId = displayId;
        this.Layout();
    });

    public void Update(IReadOnlyList<string> phrases, string partial) => this.Post(() =>
    {
        this.phrases = phrases;
        this.partial = partial;
        if (this.style is { } style)
            this.window?.Draw(style, phrases, partial);
    });

    public void Hide() => this.Post(() =>
    {
        this.style = null;
        this.phrases = [];
        this.partial = "";
        this.Close();
    });

    /// <summary>Runs on the overlay's thread, starting it the first time.</summary>
    void Post(Action action)
    {
        this.work.Enqueue(action);
        lock (this.gate)
        {
            if (this.thread == null)
            {
                using var ready = new ManualResetEventSlim();
                this.thread = new Thread(() => this.Loop(ready)) { IsBackground = true, Name = "Live captions" };
                this.thread.SetApartmentState(ApartmentState.STA);
                this.thread.Start();
                ready.Wait(TimeSpan.FromSeconds(5));
            }
        }
        PostMessage(this.waker, WmApp, IntPtr.Zero, IntPtr.Zero);
    }

    void Loop(ManualResetEventSlim ready)
    {
        SetThreadDpiAwarenessContext(PerMonitorAwareV2);
        this.waker = CreateWindowEx(0, ClassName.Value, "Notcho live captions", 0, 0, 0, 0, 0, MessageOnly, IntPtr.Zero, GetModuleHandle(IntPtr.Zero), IntPtr.Zero);
        Owners[this.waker] = this;
        ready.Set();
        while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(in message);
            DispatchMessage(in message);
        }
    }

    void RunQueued()
    {
        while (this.work.TryDequeue(out var action))
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                // Thrown on this thread it would take the app down: the captions just don't change.
                System.Diagnostics.Debug.WriteLine($"Live captions: {ex}");
            }
        }
    }

    /// <summary>
    /// The window made again over the region on the chosen monitor: for a new style or display, or the monitors changing.
    /// Not for new words, which are only drawn again.
    /// </summary>
    void Layout()
    {
        this.Close();
        if (this.style is not { } style)
            return;
        var monitors = Monitors();
        if (monitors.Count == 0)
            return;
        var monitor = monitors.FirstOrDefault(m => m.Device == this.displayId) ?? monitors.FirstOrDefault(m => m.Primary) ?? monitors[0];
        var scale = GetDpiForMonitor(monitor.Handle, EffectiveDpi, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1;
        var widthPoints = (monitor.Bounds.Right - monitor.Bounds.Left) / scale;
        var heightPoints = (monitor.Bounds.Bottom - monitor.Bounds.Top) / scale;
        using var font = Caption.FontFor(style, 1);
        var region = CaptionLayout.Region(style, new CaptionBox(0, 0, widthPoints, heightPoints), Caption.LineHeight(font));
        var caption = new Caption(
            monitor.Bounds.Left + (int)Math.Round(region.X * scale),
            monitor.Bounds.Top + (int)Math.Round(region.Y * scale),
            Math.Max(1, (int)Math.Round(region.Width * scale)),
            Math.Max(1, (int)Math.Round(region.Height * scale)),
            scale);
        Owners[caption.Window] = this;
        this.window = caption;
        caption.Draw(style, this.phrases, this.partial);
    }

    void Close()
    {
        if (this.window == null)
            return;
        Owners.TryRemove(this.window.Window, out _);
        this.window.Dispose();
        this.window = null;
    }

    [UnmanagedCallersOnly]
    static IntPtr Dispatch(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (Owners.TryGetValue(window, out var owner))
            {
                switch (message)
                {
                    case WmApp:
                        owner.RunQueued();
                        return IntPtr.Zero;
                    case WmDisplayChange:
                        // Heard by the waker and the caption alike: laid out again once, on the next turn of the loop.
                        if (!owner.relayoutQueued)
                        {
                            owner.relayoutQueued = true;
                            owner.work.Enqueue(() =>
                            {
                                owner.relayoutQueued = false;
                                owner.Layout();
                            });
                            PostMessage(owner.waker, WmApp, IntPtr.Zero, IntPtr.Zero);
                        }
                        return IntPtr.Zero;
                    case WmMouseActivate:
                        return MaNoActivate;
                    case WmDpiChanged:
                        // Stays the size it was made, in pixels, whatever Windows suggests.
                        return IntPtr.Zero;
                }
            }
        }
        catch (Exception ex)
        {
            // An exception can't cross back into Windows: it's dropped here.
            System.Diagnostics.Debug.WriteLine($"Live captions: {ex}");
        }
        return DefWindowProc(window, message, wParam, lParam);
    }

    static IntPtr Register()
    {
        // Kept for the life of the app: Windows reads the class name through this pointer.
        var name = Marshal.StringToHGlobalUni("NotchoLiveCaptions");
        var info = new WindowClass
        {
            Size = sizeof(WindowClass),
            Procedure = (IntPtr)(delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr>)&Dispatch,
            Instance = GetModuleHandle(IntPtr.Zero),
            ClassName = name
        };
        RegisterClassEx(in info);
        return name;
    }

    /// <summary>A monitor: its handle, its bounds in pixels, whether it's the main one, and its device name.</summary>
    sealed record Monitor(IntPtr Handle, Rect Bounds, bool Primary, string Device);

    static List<Monitor> Monitors()
    {
        var monitors = new List<Monitor>();
        var handle = GCHandle.Alloc(monitors);
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, &OnMonitor, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }
        return monitors;
    }

    [UnmanagedCallersOnly]
    static int OnMonitor(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data)
    {
        try
        {
            var monitors = (List<Monitor>)GCHandle.FromIntPtr(data).Target!;
            var info = new MonitorInfoEx { Size = sizeof(MonitorInfoEx) };
            if (GetMonitorInfo(monitor, ref info))
                monitors.Add(new Monitor(monitor, info.Monitor, (info.Flags & MonitorInfoPrimary) != 0, new string((char*)info.Device)));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Live captions: {ex}");
        }
        return 1;
    }

    /// <summary>What a monitor calls itself, or its device name without the <c>\\.\</c> when it says nothing.</summary>
    static string NameOf(string device)
    {
        var monitor = new DisplayDevice { Size = sizeof(DisplayDevice) };
        if (!EnumDisplayDevices(device, 0, ref monitor, 0))
            return device.TrimStart('\\', '.');
        var text = new string((char*)monitor.Text);
        return String.IsNullOrWhiteSpace(text) ? device.TrimStart('\\', '.') : text;
    }

    /// <summary>The layered window over the captions' region, and the bitmap the words are drawn in.</summary>
    sealed class Caption : IDisposable
    {
        readonly int x;
        readonly int y;
        readonly int width;
        readonly int height;
        readonly double scale;
        readonly IntPtr memory;
        readonly IntPtr bitmap;
        readonly IntPtr old;
        readonly SKSurface surface;
        bool shown;

        public Caption(int x, int y, int width, int height, double scale)
        {
            this.x = x;
            this.y = y;
            this.width = width;
            this.height = height;
            this.scale = scale;
            var header = new BitmapInfoHeader
            {
                Size = sizeof(BitmapInfoHeader),
                Width = width,
                // Negative: rows top to bottom, as Skia draws them.
                Height = -height,
                Planes = 1,
                BitCount = 32
            };
            var screen = GetDC(IntPtr.Zero);
            this.memory = CreateCompatibleDC(screen);
            this.bitmap = CreateDIBSection(screen, in header, 0, out var bits, IntPtr.Zero, 0);
            ReleaseDC(IntPtr.Zero, screen);
            this.old = SelectObject(this.memory, this.bitmap);
            try
            {
                this.surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul), bits, width * 4)
                    ?? throw new InvalidOperationException("No surface for live captions");
            }
            catch
            {
                SelectObject(this.memory, this.old);
                DeleteObject(this.bitmap);
                DeleteDC(this.memory);
                throw;
            }
            this.Window = CreateWindowEx(ExLayered | ExTransparent | ExTopmost | ExToolWindow | ExNoActivate, ClassName.Value, "Notcho live captions", Popup,
                x, y, width, height, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(IntPtr.Zero), IntPtr.Zero);
        }

        public IntPtr Window { get; }

        /// <summary>The style's font at a scale: Segoe UI for the system's own, else the family named, bold when asked.</summary>
        public static SKFont FontFor(CaptionStyle style, double scale)
        {
            var weight = style.Bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Medium;
            var typeface = SKTypeface.FromFamilyName(style.FamilyName ?? "Segoe UI", weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)
                ?? SKTypeface.Default;
            return new SKFont(typeface, (float)(style.Size * scale)) { Subpixel = true, Edging = SKFontEdging.Antialias };
        }

        /// <summary>A line's height at a font, with a little room between lines, as the Mac's is reckoned.</summary>
        public static double LineHeight(SKFont font) => Math.Ceiling(TextHeight(font) * 1.12);

        static double TextHeight(SKFont font)
        {
            var metrics = font.Metrics;
            return Math.Ceiling(metrics.Descent - metrics.Ascent + metrics.Leading);
        }

        /// <summary>The words and the box behind them, laid out in points and drawn in pixels; shown once there are words.</summary>
        public void Draw(CaptionStyle style, IReadOnlyList<string> phrases, string partial)
        {
            using var points = FontFor(style, 1);
            using var font = FontFor(style, this.scale);
            var lineHeight = LineHeight(points);
            var textHeight = TextHeight(points);
            double Measure(string text) => Math.Ceiling(points.MeasureText(text));

            var region = new CaptionBox(0, 0, this.width / this.scale, this.height / this.scale);
            var lines = CaptionLayout.Lines(phrases, partial, CaptionLayout.TextWidth(style, region), style.MaxLines, Measure);
            var canvas = this.surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            if (lines.Count > 0)
            {
                var widths = lines.Select(Measure).ToList();
                var box = CaptionLayout.Box(style, region, widths, lineHeight);
                var s = (float)this.scale;
                if (style.HasBackground)
                {
                    using var fill = new SKPaint { Color = new SKColor(style.Background), IsAntialias = true };
                    var radius = (float)style.CornerRadius * s;
                    canvas.DrawRoundRect(new SKRect((float)box.X * s, (float)box.Y * s, (float)box.Right * s, (float)box.Bottom * s), radius, radius, fill);
                }
                using var ink = new SKPaint { Color = new SKColor(style.Text), IsAntialias = true };
                if (!style.HasBackground)
                    ink.ImageFilter = SKImageFilter.CreateDropShadow(0, 1.5f * s, 2 * s, 2 * s, new SKColor(0, 0, 0, 230));
                var lift = (lineHeight - textHeight) / 2 - points.Metrics.Ascent;
                for (var i = 0; i < lines.Count; i++)
                {
                    var left = CaptionLayout.LineX(style, box, widths[i]);
                    var baseline = CaptionLayout.LineY(style, box, i, lineHeight) + lift;
                    canvas.DrawText(lines[i], (float)left * s, (float)baseline * s, SKTextAlign.Left, font, ink);
                }
            }
            canvas.Flush();

            var screen = GetDC(IntPtr.Zero);
            var position = new Point { X = this.x, Y = this.y };
            var size = new Size { Width = this.width, Height = this.height };
            var origin = new Point();
            var blend = new BlendFunction { Operation = AcSrcOver, Alpha = 255, Format = AcSrcAlpha };
            UpdateLayeredWindow(this.Window, screen, in position, in size, this.memory, in origin, 0, in blend, UlwAlpha);
            ReleaseDC(IntPtr.Zero, screen);
            if (!this.shown)
                ShowWindow(this.Window, ShowNoActivate);
            this.shown = true;
        }

        public void Dispose()
        {
            DestroyWindow(this.Window);
            this.surface.Dispose();
            SelectObject(this.memory, this.old);
            DeleteObject(this.bitmap);
            DeleteDC(this.memory);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Win32
    // ---------------------------------------------------------------------------------------------

    const uint WmApp = 0x8000;
    const uint WmDisplayChange = 0x007E;
    const uint WmMouseActivate = 0x0021;
    const uint WmDpiChanged = 0x02E0;
    const int MaNoActivate = 3;
    const uint Popup = 0x80000000;
    const uint ExLayered = 0x00080000;
    const uint ExTransparent = 0x00000020;
    const uint ExTopmost = 0x00000008;
    const uint ExToolWindow = 0x00000080;
    const uint ExNoActivate = 0x08000000;
    const int ShowNoActivate = 4;
    const uint MonitorInfoPrimary = 1;
    const byte AcSrcOver = 0;
    const byte AcSrcAlpha = 1;
    const uint UlwAlpha = 2;
    const int EffectiveDpi = 0;
    static readonly IntPtr PerMonitorAwareV2 = -4;
    static readonly IntPtr MessageOnly = -3;

    [StructLayout(LayoutKind.Sequential)]
    struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Size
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

    /// <summary>UTF-16 kept as numbers, so the struct is blittable and needs no marshalling.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfoEx
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
        public fixed ushort Device[32];
    }

    /// <summary>UTF-16 kept as numbers, so the struct is blittable and needs no marshalling.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct DisplayDevice
    {
        public int Size;
        public fixed ushort Name[32];
        public fixed ushort Text[128];
        public uint StateFlags;
        public fixed ushort Id[128];
        public fixed ushort Key[128];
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

    [StructLayout(LayoutKind.Sequential)]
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
        public IntPtr MenuName;
        public IntPtr ClassName;
        public IntPtr SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Message
    {
        public IntPtr Window;
        public uint Id;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public Point Point;
        public uint Private;
    }

    [LibraryImport("user32.dll", EntryPoint = "RegisterClassExW")]
    private static partial ushort RegisterClassEx(in WindowClass info);

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr CreateWindowEx(uint exStyle, IntPtr className, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [LibraryImport("user32.dll", EntryPoint = "DefWindowProcW")]
    private static partial IntPtr DefWindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(IntPtr window, int command);

    [LibraryImport("user32.dll", EntryPoint = "GetMessageW")]
    private static partial int GetMessage(out Message message, IntPtr window, uint min, uint max);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TranslateMessage(in Message message);

    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static partial IntPtr DispatchMessage(in Message message);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UpdateLayeredWindow(IntPtr window, IntPtr screen, in Point position, in Size size, IntPtr source, in Point sourcePosition, uint key, in BlendFunction blend, uint flags);

    [LibraryImport("user32.dll")]
    private static partial IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, delegate* unmanaged<IntPtr, IntPtr, IntPtr, IntPtr, int> callback, IntPtr data);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

    [LibraryImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayDevices(string device, uint index, ref DisplayDevice info, uint flags);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetDC(IntPtr window);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(IntPtr window, IntPtr dc);

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr CreateCompatibleDC(IntPtr dc);

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr CreateDIBSection(IntPtr dc, in BitmapInfoHeader info, uint usage, out IntPtr bits, IntPtr section, uint offset);

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr SelectObject(IntPtr dc, IntPtr gdiObject);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(IntPtr gdiObject);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(IntPtr dc);

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW")]
    private static partial IntPtr GetModuleHandle(IntPtr name);

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
}
