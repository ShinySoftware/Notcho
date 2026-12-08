using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Notcho.Platform;
using SkiaSharp;

namespace Notcho.Windows;

/// <summary>
/// The edge light on Windows, the way Scott Hanselman's WindowsEdgeLight draws it: a borderless, topmost window over each
/// monitor it's on that every click goes through (<c>WS_EX_TRANSPARENT</c>), never activates, and is left out of
/// captures and shares (<c>WDA_EXCLUDEFROMCAPTURE</c>). In it, a band round the edges in the light's colour, blurred so
/// it falls off softly towards the middle.
/// </summary>
/// <remarks>
/// Plain Win32, as the capture overlay is: layered windows drawn with SkiaSharp into a DIB and handed to
/// <c>UpdateLayeredWindow</c>, on a thread of their own with its own message loop, per-monitor DPI aware so each covers
/// its monitor in physical pixels. Calls from other threads are queued and the thread woken with a message to a
/// message-only window. A monitor plugged in or taken away (<c>WM_DISPLAYCHANGE</c>) lays the windows out again.
/// </remarks>
[Singleton]
sealed class WindowsEdgeLight : IEdgeLight
{
    readonly ConcurrentQueue<Action> work = new();
    readonly List<Glow> glows = [];
    readonly Lock gate = new();
    Thread? thread;
    IntPtr waker;
    EdgeLightLook? look;
    // Only touched on the light's thread: a display change is heard by every glow, and laid out again once.
    bool relayoutQueued;
    static readonly WindowProc Procedure = Dispatch;
    static readonly ConcurrentDictionary<IntPtr, WindowsEdgeLight> Owners = new();
    static readonly Lazy<string> ClassName = new(Register);

    public void Show(EdgeLightLook look) => this.Post(() =>
    {
        this.look = look.Clamped();
        this.Layout(false);
    });

    public void Hide() => this.Post(() =>
    {
        this.look = null;
        this.Layout(false);
    });

    /// <summary>Runs on the light's thread, starting it the first time.</summary>
    void Post(Action action)
    {
        this.work.Enqueue(action);
        lock (this.gate)
        {
            if (this.thread == null)
            {
                using var ready = new ManualResetEventSlim();
                this.thread = new Thread(() => this.Loop(ready)) { IsBackground = true, Name = "Edge light" };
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
        this.waker = CreateWindowEx(0, ClassName.Value, "Notcho edge light", 0, 0, 0, 0, 0, MessageOnly, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
        Owners[this.waker] = this;
        ready.Set();
        while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref message);
            DispatchMessage(ref message);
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
                // Thrown on this thread it would take the app down: the light just doesn't change.
                System.Diagnostics.Debug.WriteLine($"Edge light: {ex}");
            }
        }
    }

    /// <summary>
    /// A window for each monitor the light is on, drawn to the look; hidden while it's off. The windows (and their
    /// monitor-sized bitmaps) are kept while the monitors stay the same, so turning the light off and on, or changing
    /// its look, makes nothing new: they're only shown, hidden, or drawn again.
    /// </summary>
    void Layout(bool monitorsChanged)
    {
        if (this.look is not { } look)
        {
            // A display change while off lets them go, as their monitors may have moved or gone.
            if (monitorsChanged)
                this.Clear();
            else
                this.glows.ForEach(g => g.Hide());
            return;
        }

        var monitors = Monitors();
        var on = look.AllDisplays ? monitors : monitors.Where(m => m.Primary).Take(1).ToList();
        var same = !monitorsChanged
            && on.Count == this.glows.Count
            && on.Zip(this.glows).All(p => p.First.Monitor == p.Second.Monitor && Same(p.First.Bounds, p.Second.Bounds));
        if (!same)
        {
            this.Clear();
            foreach (var (monitor, bounds, _) in on)
            {
                var glow = new Glow(monitor, bounds);
                Owners[glow.Window] = this;
                this.glows.Add(glow);
            }
        }
        foreach (var glow in this.glows)
            glow.Show(look);
    }

    void Clear()
    {
        foreach (var glow in this.glows)
            glow.Dispose();
        this.glows.Clear();
    }

    static bool Same(Rect a, Rect b) => a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;

    static IntPtr Dispatch(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (Owners.TryGetValue(window, out var owner))
        {
            switch (message)
            {
                case WmApp:
                    owner.RunQueued();
                    return IntPtr.Zero;
                case WmDisplayChange:
                    // Every glow hears it: laid out again once, on the next turn of the loop, however many heard it.
                    if (!owner.relayoutQueued)
                    {
                        owner.relayoutQueued = true;
                        owner.work.Enqueue(() =>
                        {
                            owner.relayoutQueued = false;
                            owner.Layout(true);
                        });
                        PostMessage(owner.waker, WmApp, IntPtr.Zero, IntPtr.Zero);
                    }
                    return IntPtr.Zero;
                case WmMouseActivate:
                    return new IntPtr(MaNoActivate);
                case WmDpiChanged:
                    // Stays the size of its monitor, in pixels, whatever Windows suggests.
                    return IntPtr.Zero;
            }
        }
        return DefWindowProc(window, message, wParam, lParam);
    }

    static string Register()
    {
        const string name = "NotchoEdgeLight";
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

    static List<(IntPtr Monitor, Rect Bounds, bool Primary)> Monitors()
    {
        var monitors = new List<(IntPtr, Rect, bool)>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info))
                monitors.Add((monitor, info.Monitor, (info.Flags & MonitorInfoPrimary) != 0));
            return true;
        }, IntPtr.Zero);
        return monitors;
    }

    /// <summary>A layered window covering one monitor, and the bitmap its glow is drawn in.</summary>
    sealed class Glow : IDisposable
    {
        readonly int width;
        readonly int height;
        readonly double scale;
        readonly Rect bounds;
        readonly IntPtr memory;
        readonly IntPtr bitmap;
        readonly IntPtr old;
        readonly SKSurface surface;
        EdgeLightLook? drawn;
        bool shown;

        public Glow(IntPtr monitor, Rect bounds)
        {
            this.Monitor = monitor;
            this.bounds = bounds;
            this.width = Math.Max(1, bounds.Right - bounds.Left);
            this.height = Math.Max(1, bounds.Bottom - bounds.Top);
            this.scale = GetDpiForMonitor(monitor, EffectiveDpi, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1;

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
            try
            {
                this.surface = SKSurface.Create(new SKImageInfo(this.width, this.height, SKColorType.Bgra8888, SKAlphaType.Premul), bits, this.width * 4)
                    ?? throw new InvalidOperationException("No surface for the edge light");
            }
            catch
            {
                // No surface, no glow: the DC and its monitor-sized bitmap are let go of rather than leaked.
                SelectObject(this.memory, this.old);
                DeleteObject(this.bitmap);
                DeleteDC(this.memory);
                throw;
            }

            this.Window = CreateWindowEx(ExLayered | ExTransparent | ExTopmost | ExToolWindow | ExNoActivate, ClassName.Value, "Notcho edge light", Popup,
                bounds.Left, bounds.Top, this.width, this.height, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
            SetWindowDisplayAffinity(this.Window, ExcludeFromCapture);
        }

        public IntPtr Window { get; }

        /// <summary>The monitor it covers, and where it was when the glow was made, to tell whether a layout still fits it.</summary>
        public IntPtr Monitor { get; }

        public Rect Bounds => this.bounds;

        /// <summary>Drawn to the look when it's changed since last time, and shown.</summary>
        public void Show(EdgeLightLook look)
        {
            if (look != this.drawn)
                this.Render(look);
            this.drawn = look;
            if (!this.shown)
                ShowWindow(this.Window, ShowNoActivate);
            this.shown = true;
        }

        public void Hide()
        {
            if (this.shown)
                ShowWindow(this.Window, HideWindow);
            this.shown = false;
        }

        /// <summary>
        /// The band round the edges, blurred: a solid band a little under half the width, its outer edge past the monitor's
        /// so only the inner edge goes soft, and its inner corners rounded as a ring light's are.
        /// </summary>
        void Render(EdgeLightLook look)
        {
            var canvas = this.surface.Canvas;
            canvas.Clear(SKColors.Transparent);

            var reach = (float)(look.Width * this.scale);
            var solid = reach * 0.45f;
            var inner = new SKRect(solid, solid, this.width - solid, this.height - solid);
            var radius = Math.Min(reach, Math.Min(inner.Width, inner.Height) / 2);
            using var builder = new SKPathBuilder { FillType = SKPathFillType.EvenOdd };
            builder.AddRect(new SKRect(-reach * 2, -reach * 2, this.width + reach * 2, this.height + reach * 2));
            builder.AddRoundRect(new SKRoundRect(inner, radius, radius));
            using var path = builder.Detach();

            var (red, green, blue) = look.Colour;
            using var paint = new SKPaint
            {
                Color = new SKColor((byte)(red * 255), (byte)(green * 255), (byte)(blue * 255), (byte)(look.Brightness * 255)),
                IsAntialias = true,
                MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, reach * 0.3f)
            };
            canvas.DrawPath(path, paint);
            canvas.Flush();

            var screen = GetDC(IntPtr.Zero);
            var position = new Point { X = this.bounds.Left, Y = this.bounds.Top };
            var size = new Size { Width = this.width, Height = this.height };
            var origin = new Point();
            var blend = new BlendFunction { Operation = AcSrcOver, Alpha = 255, Format = AcSrcAlpha };
            UpdateLayeredWindow(this.Window, screen, ref position, ref size, this.memory, ref origin, 0, ref blend, UlwAlpha);
            ReleaseDC(IntPtr.Zero, screen);
        }

        public void Dispose()
        {
            Owners.TryRemove(this.Window, out _);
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
    const int HideWindow = 0;
    const uint ExcludeFromCapture = 0x11;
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

    delegate IntPtr WindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    delegate bool MonitorEnumProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);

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

    [DllImport("user32.dll", EntryPoint = "GetMessageW")]
    static extern int GetMessage(out Message message, IntPtr window, uint min, uint max);

    [DllImport("user32.dll")]
    static extern bool TranslateMessage(ref Message message);

    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    static extern IntPtr DispatchMessage(ref Message message);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, ref Point position, ref Size size, IntPtr source, ref Point sourcePosition, uint key, ref BlendFunction blend, uint flags);

    [DllImport("user32.dll")]
    static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);

    [DllImport("user32.dll")]
    static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    [DllImport("user32.dll")]
    static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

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

    [DllImport("shcore.dll")]
    static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
}
