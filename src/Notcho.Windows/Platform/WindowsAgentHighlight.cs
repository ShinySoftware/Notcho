using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Notcho.Platform;
using SkiaSharp;

namespace Notcho.Windows;

/// <summary>
/// The Assistant's highlight on Windows: a borderless, topmost layered window round what it's working in, a line with a
/// soft glow inside it, that every click goes through (<c>WS_EX_TRANSPARENT</c>); and over its top a small pill saying
/// what it's doing, with Stop, which takes the click on Stop and nothing else, never activating (<c>WS_EX_NOACTIVATE</c>,
/// <c>MA_NOACTIVATE</c>), so the app being worked in keeps the keyboard. Both are left out of captures and shares
/// (<c>WDA_EXCLUDEFROMCAPTURE</c>), as the edge light is, so the Assistant's own pictures never show them either.
/// </summary>
/// <remarks>
/// Plain Win32, as the edge light and the captions are: drawn with SkiaSharp into a DIB and handed to
/// <c>UpdateLayeredWindow</c>, on a thread of its own with its own message loop, per-monitor DPI aware, so the desktop's
/// points (each monitor's pixels over its own scale) are made pixels with the scale of the monitor the target's on.
/// Calls from other threads are queued and the thread woken with a message to a message-only window. Every call into
/// Windows is a <c>LibraryImport</c> with blittable arguments and function pointers, so NativeAOT needs no marshalling stubs.
/// </remarks>
[Singleton]
sealed unsafe partial class WindowsAgentHighlight : IAgentHighlight
{
    /// <summary>Room round the target for the glow, in points.</summary>
    const double Margin = 10;
    const double PillHeight = 30;
    const double WindowCorner = 8;

    readonly ConcurrentQueue<Action> work = new();
    readonly Lock gate = new();
    Thread? thread;
    IntPtr waker;
    // Only touched on the highlight's thread.
    Layer? border;
    Layer? pill;
    SKRect stopButton;
    SKRect goButton;
    static readonly ConcurrentDictionary<IntPtr, WindowsAgentHighlight> Owners = new();
    static readonly Lazy<IntPtr> ClassName = new(Register);

    public event EventHandler? StopPressed;

    public event EventHandler? GoPressed;

    public void Show(HighlightTarget target, HighlightState state, Color colour, string caption, string stop, string? go = null) => this.Post(() =>
    {
        var monitors = Monitors();
        if (monitors.Count == 0)
            return;
        var middle = new DrawPoint(target.Frame.X + target.Frame.Width / 2, target.Frame.Y + target.Frame.Height / 2);
        var monitor = monitors.FirstOrDefault(m => m.HoldsDesktop(middle)) ?? monitors[0];
        var scale = monitor.Scale;
        this.DrawBorder(target, state, colour, scale);
        this.DrawPill(target, caption, stop, go, monitor, scale);
    });

    public void Hide() => this.Post(() =>
    {
        this.Close(ref this.border);
        this.Close(ref this.pill);
    });

    /// <summary>The border's window over the target and the margin round it, drawn for the state.</summary>
    void DrawBorder(HighlightTarget target, HighlightState state, Color colour, double scale)
    {
        var x = (int)Math.Round((target.Frame.X - Margin) * scale);
        var y = (int)Math.Round((target.Frame.Y - Margin) * scale);
        var width = Math.Max(1, (int)Math.Round((target.Frame.Width + Margin * 2) * scale));
        var height = Math.Max(1, (int)Math.Round((target.Frame.Height + Margin * 2) * scale));
        if (this.border is not { } border || !border.Is(x, y, width, height))
        {
            this.Close(ref this.border);
            border = this.border = this.Open(x, y, width, height, clickThrough: true);
        }

        var (line, glow, alpha) = state switch
        {
            HighlightState.Looking => (2.0, 6.0, (byte)180),
            HighlightState.Acting => (3.0, 10.0, (byte)255),
            _ => (3.0, 8.0, (byte)230)
        };
        var tint = state switch
        {
            HighlightState.Waiting => new SKColor(255, 184, 26, alpha),
            HighlightState.Paused => new SKColor(153, 153, 158, alpha),
            _ => new SKColor((byte)(colour.Red * 255), (byte)(colour.Green * 255), (byte)(colour.Blue * 255), alpha)
        };
        var s = (float)scale;
        var inset = (float)(Margin - line / 2) * s;
        var box = new SKRect(inset, inset, width - inset, height - inset);
        var corner = target.IsWindow ? (float)WindowCorner * s : 0;
        border.Draw(canvas =>
        {
            using var paint = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = (float)line * s,
                Color = tint,
                ImageFilter = SKImageFilter.CreateDropShadow(0, 0, (float)glow * s / 2, (float)glow * s / 2, tint)
            };
            canvas.DrawRoundRect(box, corner, corner, paint);
        });
    }

    /// <summary>The pill at the top middle of the target, inside it (under the taskbar's edge for a whole display).</summary>
    /// <remarks>With <paramref name="go"/>, a second button after Stop, in the confirmation's amber: the countdown's Now.</remarks>
    void DrawPill(HighlightTarget target, string caption, string stop, string? go, Monitor monitor, double scale)
    {
        var s = (float)scale;
        using var typeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyleWeight.SemiBold, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright) ?? SKTypeface.Default;
        using var font = new SKFont(typeface, 12 * s) { Edging = SKFontEdging.Antialias, Subpixel = true };
        var captionWidth = font.MeasureText(caption);
        var stopWidth = font.MeasureText(stop) + 20 * s;
        var goWidth = go == null ? 0 : font.MeasureText(go) + 20 * s;
        var height = (int)Math.Round(PillHeight * s);
        var width = (int)Math.Ceiling(14 * s + captionWidth + 10 * s + stopWidth + (go == null ? 0 : 4 * s + goWidth) + 6 * s);
        var top = target.IsWindow ? target.Frame.Y : Math.Max(target.Frame.Y, monitor.WorkTop);
        var x = (int)Math.Round((target.Frame.X + target.Frame.Width / 2) * scale - width / 2.0);
        var y = (int)Math.Round((top + 8) * scale);
        if (this.pill is not { } pill || !pill.Is(x, y, width, height))
        {
            this.Close(ref this.pill);
            pill = this.pill = this.Open(x, y, width, height, clickThrough: false);
        }

        this.goButton = go == null ? SKRect.Empty : new SKRect(width - 6 * s - goWidth, 4 * s, width - 6 * s, height - 4 * s);
        var stopRight = go == null ? width - 6 * s : this.goButton.Left - 4 * s;
        this.stopButton = new SKRect(stopRight - stopWidth, 4 * s, stopRight, height - 4 * s);
        var button = this.stopButton;
        var goButton = this.goButton;
        pill.Draw(canvas =>
        {
            using var fill = new SKPaint { IsAntialias = true, Color = new SKColor(26, 26, 31, 240) };
            canvas.DrawRoundRect(new SKRect(0, 0, width, height), height / 2f, height / 2f, fill);
            using var ink = new SKPaint { IsAntialias = true, Color = SKColors.White };
            var baseline = height / 2f - (font.Metrics.Ascent + font.Metrics.Descent) / 2;
            canvas.DrawText(caption, 14 * s, baseline, SKTextAlign.Left, font, ink);
            using var key = new SKPaint { IsAntialias = true, Color = new SKColor(255, 255, 255, 46) };
            canvas.DrawRoundRect(button, button.Height / 2, button.Height / 2, key);
            canvas.DrawText(stop, button.MidX, baseline, SKTextAlign.Center, font, ink);
            if (go == null)
                return;
            using var amber = new SKPaint { IsAntialias = true, Color = new SKColor(255, 159, 10) };
            canvas.DrawRoundRect(goButton, goButton.Height / 2, goButton.Height / 2, amber);
            using var dark = new SKPaint { IsAntialias = true, Color = new SKColor(26, 26, 31) };
            canvas.DrawText(go, goButton.MidX, baseline, SKTextAlign.Center, font, dark);
        });
    }

    Layer Open(int x, int y, int width, int height, bool clickThrough)
    {
        var layer = new Layer(x, y, width, height, clickThrough);
        Owners[layer.Window] = this;
        return layer;
    }

    void Close(ref Layer? layer)
    {
        if (layer == null)
            return;
        Owners.TryRemove(layer.Window, out _);
        layer.Dispose();
        layer = null;
    }

    /// <summary>Runs on the highlight's thread, starting it the first time.</summary>
    void Post(Action action)
    {
        this.work.Enqueue(action);
        lock (this.gate)
        {
            if (this.thread == null)
            {
                using var ready = new ManualResetEventSlim();
                this.thread = new Thread(() => this.Loop(ready)) { IsBackground = true, Name = "Assistant highlight" };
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
        this.waker = CreateWindowEx(0, ClassName.Value, "Notcho Assistant highlight", 0, 0, 0, 0, 0, MessageOnly, IntPtr.Zero, GetModuleHandle(IntPtr.Zero), IntPtr.Zero);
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
                // Thrown on this thread it would take the app down: the highlight just doesn't change.
                System.Diagnostics.Debug.WriteLine($"Assistant highlight: {ex}");
            }
        }
    }

    /// <summary>A click let go of on the pill: Stop, when it was on Stop.</summary>
    void Clicked(IntPtr window, IntPtr lParam)
    {
        if (this.pill?.Window != window)
            return;
        var x = (short)(lParam.ToInt64() & 0xFFFF);
        var y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
        if (this.stopButton.Contains(x, y))
            this.StopPressed?.Invoke(this, EventArgs.Empty);
        else if (this.goButton.Contains(x, y))
            this.GoPressed?.Invoke(this, EventArgs.Empty);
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
                    case WmLButtonUp:
                        owner.Clicked(window, lParam);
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
            System.Diagnostics.Debug.WriteLine($"Assistant highlight: {ex}");
        }
        return DefWindowProc(window, message, wParam, lParam);
    }

    static IntPtr Register()
    {
        // Kept for the life of the app: Windows reads the class name through this pointer.
        var name = Marshal.StringToHGlobalUni("NotchoAssistantHighlight");
        var info = new WindowClass
        {
            Size = sizeof(WindowClass),
            Procedure = (IntPtr)(delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr>)&Dispatch,
            Instance = GetModuleHandle(IntPtr.Zero),
            Cursor = LoadCursor(IntPtr.Zero, ArrowCursor),
            ClassName = name
        };
        RegisterClassEx(in info);
        return name;
    }

    /// <summary>A monitor: its bounds in pixels and its scale, and the top of its work area in the desktop's points.</summary>
    sealed record Monitor(Rect Bounds, double Scale, double WorkTop)
    {
        /// <summary>A point in the desktop's points is on this monitor (each monitor's pixels over its own scale).</summary>
        public bool HoldsDesktop(DrawPoint p)
            => p.X >= this.Bounds.Left / this.Scale && p.X < this.Bounds.Right / this.Scale && p.Y >= this.Bounds.Top / this.Scale && p.Y < this.Bounds.Bottom / this.Scale;
    }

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
            var info = new MonitorInfo { Size = sizeof(MonitorInfo) };
            if (GetMonitorInfo(monitor, ref info))
            {
                var scale = GetDpiForMonitor(monitor, EffectiveDpi, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1;
                monitors.Add(new Monitor(info.Monitor, scale, info.Work.Top / scale));
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Assistant highlight: {ex}");
        }
        return 1;
    }

    /// <summary>A layered window and the bitmap it's drawn in.</summary>
    sealed class Layer : IDisposable
    {
        readonly int x;
        readonly int y;
        readonly int width;
        readonly int height;
        readonly IntPtr memory;
        readonly IntPtr bitmap;
        readonly IntPtr old;
        readonly SKSurface surface;
        bool shown;

        public Layer(int x, int y, int width, int height, bool clickThrough)
        {
            this.x = x;
            this.y = y;
            this.width = width;
            this.height = height;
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
                    ?? throw new InvalidOperationException("No surface for the Assistant's highlight");
            }
            catch
            {
                SelectObject(this.memory, this.old);
                DeleteObject(this.bitmap);
                DeleteDC(this.memory);
                throw;
            }
            var style = ExLayered | ExTopmost | ExToolWindow | ExNoActivate | (clickThrough ? ExTransparent : 0);
            this.Window = CreateWindowEx(style, ClassName.Value, "Notcho Assistant highlight", Popup,
                x, y, width, height, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(IntPtr.Zero), IntPtr.Zero);
            // Not in a screen share, nor in the Assistant's own pictures of the screen.
            SetWindowDisplayAffinity(this.Window, ExcludeFromCapture);
        }

        public IntPtr Window { get; }

        /// <summary>Whether it's already where a target of this place and size wants it.</summary>
        public bool Is(int x, int y, int width, int height) => this.x == x && this.y == y && this.width == width && this.height == height;

        public void Draw(Action<SKCanvas> draw)
        {
            var canvas = this.surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            draw(canvas);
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
    const uint WmLButtonUp = 0x0202;
    const uint WmDpiChanged = 0x02E0;
    const int MaNoActivate = 3;
    const uint Popup = 0x80000000;
    const uint ExLayered = 0x00080000;
    const uint ExTransparent = 0x00000020;
    const uint ExTopmost = 0x00000008;
    const uint ExToolWindow = 0x00000080;
    const uint ExNoActivate = 0x08000000;
    const uint ExcludeFromCapture = 0x11;
    const int ShowNoActivate = 4;
    const byte AcSrcOver = 0;
    const byte AcSrcAlpha = 1;
    const uint UlwAlpha = 2;
    const int EffectiveDpi = 0;
    static readonly IntPtr ArrowCursor = 32512;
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

    [LibraryImport("user32.dll", EntryPoint = "LoadCursorW")]
    private static partial IntPtr LoadCursor(IntPtr instance, IntPtr name);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(IntPtr window, int command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowDisplayAffinity(IntPtr window, uint affinity);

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
