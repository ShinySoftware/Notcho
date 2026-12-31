using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Notcho.Platform;
using SkiaSharp;

namespace Notcho.Windows;

/// <summary>
/// Dictation's pill on Windows: a dark, rounded pill near the bottom of the work area of the monitor the pointer is on,
/// over everything, with a symbol for what it's doing, a meter that moves with your voice while listening, and the words,
/// cut from the front so the newest stay in view. It's a topmost layered window that every click goes through
/// (<c>WS_EX_TRANSPARENT</c>) and that never activates (<c>WS_EX_NOACTIVATE</c>, <c>MA_NOACTIVATE</c>), so typing and
/// clicking carry on in the app in front, where the words go.
/// </summary>
/// <remarks>
/// Plain Win32, as the live captions are: drawn with SkiaSharp into a DIB and handed to <c>UpdateLayeredWindow</c>, on a
/// thread of its own with its own message loop, per-monitor DPI aware. The window is as wide as the pill gets and the pill
/// is drawn centred in it, so the words growing never move or resize a window; what's around the pill is clear, and
/// clicks go through all of it anyway. A new dictation opens on the monitor the pointer is on then. Every call into
/// Windows is a <c>LibraryImport</c> with blittable arguments and function pointers, so NativeAOT needs no marshalling.
/// </remarks>
[Singleton]
sealed unsafe partial class WindowsDictationOverlay : IDictationOverlay
{
    const double Height = 44;
    const double SymbolSize = 18;
    const double MeterWidth = 34;
    const double Padding = 16;
    const double Spacing = 10;
    const double MinWidth = 180;
    const double MaxWidth = 620;
    /// <summary>Room round the pill for its shadow.</summary>
    const double Margin = 12;
    /// <summary>How far above the bottom of the work area (the taskbar's top) it sits, clear of the plate at its largest.</summary>
    const double Lift = 140;
    const int Bars = 7;

    readonly ConcurrentQueue<Action> work = new();
    readonly Lock gate = new();
    Thread? thread;
    IntPtr waker;
    // Only touched on the overlay's thread.
    Pill? pill;
    DictationOverlayMode mode;
    string text = "";
    bool handsFree;
    readonly double[] levels = new double[Bars];
    static readonly ConcurrentDictionary<IntPtr, WindowsDictationOverlay> Owners = new();
    static readonly Lazy<IntPtr> ClassName = new(Register);

    public void Show(DictationOverlayMode mode, string text, bool handsFree) => this.Post(() =>
    {
        if (this.mode != DictationOverlayMode.Listening && mode == DictationOverlayMode.Listening)
            Array.Clear(this.levels);
        this.mode = mode;
        this.text = text;
        this.handsFree = handsFree;
        // A new dictation opens on the monitor the pointer is on now; while it's showing it stays where it is.
        this.pill ??= Pill.AtPointer();
        if (this.pill != null)
            Owners[this.pill.Window] = this;
        this.Draw();
    });

    public void Level(double level) => this.Post(() =>
    {
        Array.Copy(this.levels, 1, this.levels, 0, Bars - 1);
        // Speech rarely gets near full scale: lifted so a normal voice fills most of the bar.
        this.levels[Bars - 1] = Math.Clamp(Math.Sqrt(Math.Max(level, 0)) * 1.3, 0, 1);
        if (this.mode == DictationOverlayMode.Listening)
            this.Draw();
    });

    public void Hide() => this.Post(() =>
    {
        if (this.pill == null)
            return;
        Owners.TryRemove(this.pill.Window, out _);
        this.pill.Dispose();
        this.pill = null;
        this.mode = DictationOverlayMode.Done;
    });

    void Draw() => this.pill?.Draw(this.mode, this.text, this.handsFree, this.levels);

    /// <summary>Runs on the overlay's thread, starting it the first time.</summary>
    void Post(Action action)
    {
        this.work.Enqueue(action);
        lock (this.gate)
        {
            if (this.thread == null)
            {
                using var ready = new ManualResetEventSlim();
                this.thread = new Thread(() => this.Loop(ready)) { IsBackground = true, Name = "Dictation overlay" };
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
        this.waker = CreateWindowEx(0, ClassName.Value, "Notcho dictation", 0, 0, 0, 0, 0, MessageOnly, IntPtr.Zero, GetModuleHandle(IntPtr.Zero), IntPtr.Zero);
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
                // Thrown on this thread it would take the app down: the pill just doesn't change.
                System.Diagnostics.Debug.WriteLine($"Dictation overlay: {ex}");
            }
        }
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
            System.Diagnostics.Debug.WriteLine($"Dictation overlay: {ex}");
        }
        return DefWindowProc(window, message, wParam, lParam);
    }

    static IntPtr Register()
    {
        // Kept for the life of the app: Windows reads the class name through this pointer.
        var name = Marshal.StringToHGlobalUni("NotchoDictationOverlay");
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

    static string Glyph(DictationOverlayMode mode, bool handsFree)
    {
        var name = mode switch
        {
            DictationOverlayMode.Listening => handsFree ? "mic.circle.fill" : "mic.fill",
            DictationOverlayMode.Working => "waveform",
            DictationOverlayMode.Done => "checkmark.circle.fill",
            _ => "exclamationmark.triangle.fill"
        };
        return SymbolGlyphs.Map.TryGetValue(name, out var glyph) && glyph.Length > 0 ? glyph : "\uE720";
    }

    static SKColor Tint(DictationOverlayMode mode) => mode switch
    {
        DictationOverlayMode.Listening => new SKColor(0xFF, 0x3B, 0x30),
        DictationOverlayMode.Working => new SKColor(0x30, 0xB0, 0xC7),
        DictationOverlayMode.Done => new SKColor(0x34, 0xC7, 0x59),
        _ => new SKColor(0xFF, 0x95, 0x00)
    };

    /// <summary>The words cut from the front, with an ellipsis, so the newest fit in a width.</summary>
    static string FromTheEnd(string text, double width, Func<string, double> measure)
    {
        if (measure(text) <= width)
            return text;
        // The longest end of the words that fits after the ellipsis, found by halves.
        var shortest = 0;
        var longest = text.Length;
        while (shortest < longest)
        {
            var middle = (shortest + longest + 1) / 2;
            if (measure("…" + text[^middle..]) <= width)
                shortest = middle;
            else
                longest = middle - 1;
        }
        return "…" + text[^shortest..];
    }

    /// <summary>The layered window the pill is drawn in, on one monitor, and the bitmap behind it.</summary>
    sealed class Pill : IDisposable
    {
        static readonly SKTypeface TextFace = SKTypeface.FromFamilyName("Segoe UI", SKFontStyleWeight.Medium, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright) ?? SKTypeface.Default;
        static readonly SKTypeface IconFace = IconTypeface();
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

        Pill(int x, int y, int width, int height, double scale)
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
                    ?? throw new InvalidOperationException("No surface for dictation's overlay");
            }
            catch
            {
                SelectObject(this.memory, this.old);
                DeleteObject(this.bitmap);
                DeleteDC(this.memory);
                throw;
            }
            this.Window = CreateWindowEx(ExLayered | ExTransparent | ExTopmost | ExToolWindow | ExNoActivate, ClassName.Value, "Notcho dictation", Popup,
                x, y, width, height, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(IntPtr.Zero), IntPtr.Zero);
        }

        public IntPtr Window { get; }

        /// <summary>A pill on the monitor the pointer is on, centred low in its work area.</summary>
        public static Pill? AtPointer()
        {
            if (!GetCursorPos(out var pointer))
                pointer = new Point();
            var monitor = MonitorFromPoint(pointer, MonitorDefaultToPrimary);
            var info = new MonitorInfo { Size = sizeof(MonitorInfo) };
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
                return null;
            var scale = GetDpiForMonitor(monitor, EffectiveDpi, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1;
            var width = (int)Math.Round((MaxWidth + Margin * 2) * scale);
            var height = (int)Math.Round((Height + Margin * 2) * scale);
            var work = info.Work;
            var x = work.Left + (work.Right - work.Left - width) / 2;
            var y = work.Bottom - (int)Math.Round((Lift + Height + Margin) * scale);
            return new Pill(x, Math.Max(work.Top, y), width, height, scale);
        }

        static SKTypeface IconTypeface()
        {
            // Windows 11's icons, else Windows 10's: the same code points for the glyphs used here.
            var fluent = SKTypeface.FromFamilyName("Segoe Fluent Icons");
            if (fluent != null && fluent.FamilyName == "Segoe Fluent Icons")
                return fluent;
            return SKTypeface.FromFamilyName("Segoe MDL2 Assets") ?? SKTypeface.Default;
        }

        /// <summary>The pill for what it's doing, laid out in points and drawn in pixels, centred in the window.</summary>
        public void Draw(DictationOverlayMode mode, string text, bool handsFree, double[] levels)
        {
            var s = (float)this.scale;
            using var points = new SKFont(TextFace, 14) { Subpixel = true, Edging = SKFontEdging.Antialias };
            using var font = new SKFont(TextFace, 14 * s) { Subpixel = true, Edging = SKFontEdging.Antialias };
            using var icons = new SKFont(IconFace, (float)(SymbolSize * s)) { Edging = SKFontEdging.Antialias };
            double Measure(string words) => Math.Ceiling(points.MeasureText(words));

            var listening = mode == DictationOverlayMode.Listening;
            var lead = Padding + SymbolSize + Spacing + (listening ? MeterWidth + Spacing : 0);
            var words = FromTheEnd(text, MaxWidth - lead - Padding, Measure);
            var pillWidth = Math.Clamp(lead + Measure(words) + 4 + Padding, MinWidth, MaxWidth);
            var left = Margin + (MaxWidth - pillWidth) / 2;
            var top = Margin;

            var canvas = this.surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            var box = new SKRect((float)left * s, (float)top * s, (float)(left + pillWidth) * s, (float)(top + Height) * s);
            var radius = (float)(Height / 2) * s;
            using (var fill = new SKPaint { Color = new SKColor(0x1E, 0x1E, 0x20, 0xEB), IsAntialias = true })
            {
                fill.ImageFilter = SKImageFilter.CreateDropShadow(0, 2 * s, 5 * s, 5 * s, new SKColor(0, 0, 0, 110));
                canvas.DrawRoundRect(box, radius, radius, fill);
            }
            using (var edge = new SKPaint { Color = new SKColor(0xFF, 0xFF, 0xFF, 0x24), IsAntialias = true, IsStroke = true, StrokeWidth = s })
                canvas.DrawRoundRect(box, radius, radius, edge);

            var middle = top + Height / 2;
            using (var ink = new SKPaint { Color = Tint(mode), IsAntialias = true })
            {
                var glyph = Glyph(mode, handsFree);
                icons.MeasureText(glyph, out var bounds);
                var gx = (float)(left + Padding) * s + ((float)SymbolSize * s - bounds.Width) / 2 - bounds.Left;
                var gy = (float)middle * s - bounds.MidY;
                canvas.DrawText(glyph, gx, gy, SKTextAlign.Left, icons, ink);

                if (listening)
                {
                    const double BarWidth = 3;
                    const double MeterHeight = 20;
                    var meterLeft = left + Padding + SymbolSize + Spacing;
                    var gap = (MeterWidth - Bars * BarWidth) / (Bars - 1);
                    for (var i = 0; i < Bars; i++)
                    {
                        var barHeight = BarWidth + levels[i] * (MeterHeight - BarWidth);
                        var bar = new SKRect((float)(meterLeft + i * (BarWidth + gap)) * s, (float)(middle - barHeight / 2) * s,
                            (float)(meterLeft + i * (BarWidth + gap) + BarWidth) * s, (float)(middle + barHeight / 2) * s);
                        canvas.DrawRoundRect(bar, (float)(BarWidth / 2) * s, (float)(BarWidth / 2) * s, ink);
                    }
                }
            }

            var colour = mode == DictationOverlayMode.Problem ? new SKColor(0xFF, 0x95, 0x00) : SKColors.White;
            using (var ink = new SKPaint { Color = colour, IsAntialias = true })
            {
                var baseline = middle - (points.Metrics.Ascent + points.Metrics.Descent) / 2;
                canvas.DrawText(words, (float)(left + lead) * s, (float)baseline * s, SKTextAlign.Left, font, ink);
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
    const uint MonitorDefaultToPrimary = 1;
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

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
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
    private static partial bool GetCursorPos(out Point point);

    [LibraryImport("user32.dll")]
    private static partial IntPtr MonitorFromPoint(Point point, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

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
