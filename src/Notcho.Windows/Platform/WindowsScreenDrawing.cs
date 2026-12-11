using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Notcho.Platform;
using SkiaSharp;

namespace Notcho.Windows;

/// <summary>
/// Drawing on the screen on Windows: a borderless, topmost window over each monitor that never activates, so the app in
/// front (a slide show) keeps the keyboard. While drawing it takes the mouse and a drag draws the tool's shape on the
/// monitor it started on; otherwise every click goes through it (<c>WS_EX_TRANSPARENT</c>) and what's drawn stays on top.
/// Unlike the edge light it's left in captures and shares, so the people watching see what's drawn.
/// </summary>
/// <remarks>
/// Plain Win32, as the edge light and the capture overlay are: layered windows drawn with SkiaSharp into a DIB and handed to
/// <c>UpdateLayeredWindow</c>, on a thread of their own with its own message loop, per-monitor DPI aware so each covers
/// its monitor in pixels (shapes are kept in points and drawn at the monitor's scale). A layered window lets clicks on fully
/// clear pixels through, so while drawing it's washed with a colour too faint to see. The windows are made the first time
/// drawing starts and let go once nothing's drawn and drawing has stopped. A monitor plugged in or taken away
/// (<c>WM_DISPLAYCHANGE</c>) lays them out again, and what was drawn goes.
/// </remarks>
[Singleton]
sealed class WindowsScreenDrawing : IScreenDrawing
{
    readonly ConcurrentQueue<Action> work = new();
    readonly List<Sheet> sheets = [];
    readonly Lock gate = new();
    Thread? thread;
    IntPtr waker;
    // Only touched on the drawing's thread.
    DrawTool? tool;
    DrawStyle style = DrawStyle.Default;
    bool relayoutQueued;
    /// <summary>Esc was down at the last look, so holding it asks to stop once.</summary>
    bool escapeDown;
    static readonly WindowProc Procedure = Dispatch;
    static readonly ConcurrentDictionary<IntPtr, WindowsScreenDrawing> Owners = new();
    static readonly ConcurrentDictionary<IntPtr, Sheet> Live = new();
    static readonly Lazy<string> ClassName = new(Register);

    public event EventHandler? Drawn;

    public event EventHandler? StopRequested;

    public void Start(DrawTool tool, DrawStyle style) => this.Post(() =>
    {
        var starting = this.tool == null;
        this.tool = tool;
        this.style = style.Clamped();
        if (this.sheets.Count == 0)
            this.Layout();
        foreach (var sheet in this.sheets)
        {
            // What's drawn from here on is this drawing's, to go when it stops if the tool says.
            if (starting)
                sheet.Mark();
            sheet.Take(true);
        }
        // The windows never take the keyboard to hear Esc: it's read off the keyboard while drawing instead.
        SetTimer(this.waker, EscapeTimer, 40, IntPtr.Zero);
    });

    public void Stop(bool discard) => this.Post(() =>
    {
        this.tool = null;
        KillTimer(this.waker, EscapeTimer);
        this.escapeDown = false;
        foreach (var sheet in this.sheets)
        {
            if (discard)
                sheet.Discard();
            sheet.Take(false);
        }
        if (this.sheets.All(s => s.IsEmpty))
            this.Drop();
    });

    public void Clear() => this.Post(() =>
    {
        foreach (var sheet in this.sheets)
            sheet.Clear();
        if (this.tool == null)
            this.Drop();
    });

    /// <summary>Runs on the drawing's thread, starting it the first time.</summary>
    void Post(Action action)
    {
        this.work.Enqueue(action);
        lock (this.gate)
        {
            if (this.thread == null)
            {
                using var ready = new ManualResetEventSlim();
                this.thread = new Thread(() => this.Loop(ready)) { IsBackground = true, Name = "Screen drawing" };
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
        this.waker = CreateWindowEx(0, ClassName.Value, "Notcho drawing", 0, 0, 0, 0, 0, MessageOnly, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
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
                // Thrown on this thread it would take the app down: the drawing just doesn't change.
                System.Diagnostics.Debug.WriteLine($"Screen drawing: {ex}");
            }
        }
    }

    /// <summary>A window over each monitor, drawing or not as now.</summary>
    void Layout()
    {
        this.Drop();
        foreach (var (monitor, bounds) in Monitors())
        {
            var sheet = new Sheet(this, monitor, bounds);
            Owners[sheet.Window] = this;
            this.sheets.Add(sheet);
        }
    }

    void Drop()
    {
        foreach (var sheet in this.sheets)
        {
            Owners.TryRemove(sheet.Window, out _);
            sheet.Dispose();
        }
        this.sheets.Clear();
    }

    static IntPtr Dispatch(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (Live.TryGetValue(window, out var sheet) && sheet.Handle(message, wParam, lParam) is { } handled)
            return handled;
        if (Owners.TryGetValue(window, out var owner))
        {
            switch (message)
            {
                case WmApp:
                    owner.RunQueued();
                    return IntPtr.Zero;
                case WmTimer when wParam == EscapeTimer:
                    var down = (GetAsyncKeyState(VkEscape) & 0x8000) != 0;
                    if (down && !owner.escapeDown && owner.tool != null)
                        owner.StopRequested?.Invoke(owner, EventArgs.Empty);
                    owner.escapeDown = down;
                    return IntPtr.Zero;
                case WmDisplayChange:
                    // Every window hears it: laid out again once, on the next turn of the loop, however many heard it.
                    if (!owner.relayoutQueued && owner.sheets.Count > 0)
                    {
                        owner.relayoutQueued = true;
                        owner.work.Enqueue(() =>
                        {
                            owner.relayoutQueued = false;
                            owner.Layout();
                            foreach (var s in owner.sheets)
                                s.Take(owner.tool != null);
                        });
                        PostMessage(owner.waker, WmApp, IntPtr.Zero, IntPtr.Zero);
                    }
                    return IntPtr.Zero;
            }
        }
        return DefWindowProc(window, message, wParam, lParam);
    }

    static string Register()
    {
        const string name = "NotchoScreenDrawing";
        var info = new WindowClass
        {
            Size = Marshal.SizeOf<WindowClass>(),
            Procedure = Marshal.GetFunctionPointerForDelegate(Procedure),
            Instance = GetModuleHandle(null),
            Cursor = LoadCursor(IntPtr.Zero, CrossCursor),
            ClassName = name
        };
        RegisterClassEx(ref info);
        return name;
    }

    static List<(IntPtr Monitor, Rect Bounds)> Monitors()
    {
        var monitors = new List<(IntPtr, Rect)>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info))
                monitors.Add((monitor, info.Monitor));
            return true;
        }, IntPtr.Zero);
        return monitors;
    }

    /// <summary>A layered window covering one monitor, its bitmap, what's drawn on it and the drag in progress.</summary>
    sealed class Sheet : IDisposable
    {
        readonly WindowsScreenDrawing owner;
        readonly Rect bounds;
        readonly int width;
        readonly int height;
        readonly float scale;
        readonly IntPtr memory;
        readonly IntPtr bitmap;
        readonly IntPtr old;
        readonly SKSurface surface;
        readonly List<DrawShape> shapes = [];
        (DrawTool Tool, DrawStyle Style, List<DrawPoint> Points)? dragging;
        bool drawing;
        bool shown;
        /// <summary>A redraw is waiting on its timer: pointer moves come far faster than the screen shows them.</summary>
        bool renderPending;

        public Sheet(WindowsScreenDrawing owner, IntPtr monitor, Rect bounds)
        {
            this.owner = owner;
            this.bounds = bounds;
            this.width = Math.Max(1, bounds.Right - bounds.Left);
            this.height = Math.Max(1, bounds.Bottom - bounds.Top);
            this.scale = GetDpiForMonitor(monitor, EffectiveDpi, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96f : 1f;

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
                    ?? throw new InvalidOperationException("No surface for the screen drawing");
            }
            catch
            {
                SelectObject(this.memory, this.old);
                DeleteObject(this.bitmap);
                DeleteDC(this.memory);
                throw;
            }

            this.Window = CreateWindowEx(ExLayered | ExTransparent | ExTopmost | ExToolWindow | ExNoActivate, ClassName.Value, "Notcho drawing", Popup,
                bounds.Left, bounds.Top, this.width, this.height, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
            Live[this.Window] = this;
        }

        public IntPtr Window { get; }

        public bool IsEmpty => this.shapes.Count == 0;

        /// <summary>Takes the mouse to draw, or lets every click through; on top of everything either way, a slide show too.</summary>
        public void Take(bool drawing)
        {
            this.drawing = drawing;
            if (!drawing)
                this.dragging = null;
            var style = GetWindowLongPtr(this.Window, GwlExStyle).ToInt64();
            style = drawing ? style & ~(long)ExTransparent : style | ExTransparent;
            SetWindowLongPtr(this.Window, GwlExStyle, new IntPtr(style));
            this.Render();
            if (!this.shown)
                ShowWindow(this.Window, ShowNoActivate);
            this.shown = true;
            SetWindowPos(this.Window, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpFrameChanged);
        }

        /// <summary>Where this drawing's shapes start: those before it were kept by earlier tools.</summary>
        int mark;

        public void Mark() => this.mark = this.shapes.Count;

        /// <summary>Takes away what was drawn since <see cref="Mark"/>; drawn again as the window lets go of the mouse.</summary>
        public void Discard()
        {
            if (this.mark < this.shapes.Count)
                this.shapes.RemoveRange(this.mark, this.shapes.Count - this.mark);
            this.dragging = null;
        }

        public void Clear()
        {
            this.mark = 0;
            this.shapes.Clear();
            this.dragging = null;
            this.Render();
        }

        DrawPoint Point(IntPtr lParam)
        {
            var x = (short)(lParam.ToInt64() & 0xFFFF);
            var y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
            return new DrawPoint(x / this.scale, y / this.scale);
        }

        public IntPtr? Handle(uint message, IntPtr wParam, IntPtr lParam)
        {
            switch (message)
            {
                case WmTimer when wParam == RenderTimer:
                    KillTimer(this.Window, RenderTimer);
                    this.renderPending = false;
                    this.Render();
                    return IntPtr.Zero;

                case WmMouseActivate:
                    return new IntPtr(MaNoActivate);

                case WmRButtonDown:
                    this.dragging = null;
                    this.owner.StopRequested?.Invoke(this.owner, EventArgs.Empty);
                    return IntPtr.Zero;

                case WmLButtonDown when this.drawing && this.owner.tool is { } tool:
                    SetCapture(this.Window);
                    var at = this.Point(lParam);
                    this.dragging = (tool, this.owner.style, [at, at]);
                    this.RenderSoon();
                    return IntPtr.Zero;

                case WmMouseMove when this.dragging is { } drag:
                    var to = this.Point(lParam);
                    if (drag.Tool == DrawTool.Pen)
                    {
                        if (DrawGeometry.Keeps(drag.Points[^1], to))
                            drag.Points.Add(to);
                    }
                    else
                    {
                        drag.Points[1] = DrawGeometry.End(drag.Tool, drag.Points[0], to, (wParam.ToInt64() & MkShift) != 0);
                    }
                    this.RenderSoon();
                    return IntPtr.Zero;

                case WmLButtonUp when this.dragging is { } done:
                    ReleaseCapture();
                    this.dragging = null;
                    // A click with anything but the pen draws nothing.
                    if (DrawGeometry.IsShape(done.Tool, done.Points[0], done.Points[^1]))
                    {
                        this.shapes.Add(new DrawShape(done.Tool, done.Style, done.Points));
                        this.owner.Drawn?.Invoke(this.owner, EventArgs.Empty);
                    }
                    this.Render();
                    return IntPtr.Zero;

                case WmDpiChanged:
                    // Stays the size of its monitor, in pixels, whatever Windows suggests.
                    return IntPtr.Zero;
            }
            return null;
        }

        /// <summary>Redraws within a frame, once however many moves come in the meantime.</summary>
        void RenderSoon()
        {
            if (this.renderPending)
                return;
            this.renderPending = true;
            SetTimer(this.Window, RenderTimer, 16, IntPtr.Zero);
        }

        void Render()
        {
            var canvas = this.surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            if (this.drawing)
                canvas.Clear(new SKColor(0, 0, 0, 1));
            canvas.Save();
            canvas.Scale(this.scale);
            foreach (var shape in this.shapes)
                Draw(canvas, shape);
            if (this.dragging is { } drag)
                Draw(canvas, new DrawShape(drag.Tool, drag.Style, drag.Points));
            canvas.Restore();
            canvas.Flush();

            var screen = GetDC(IntPtr.Zero);
            var position = new Point { X = this.bounds.Left, Y = this.bounds.Top };
            var size = new Size { Width = this.width, Height = this.height };
            var origin = new Point();
            var blend = new BlendFunction { Operation = AcSrcOver, Alpha = 255, Format = AcSrcAlpha };
            UpdateLayeredWindow(this.Window, screen, ref position, ref size, this.memory, ref origin, 0, ref blend, UlwAlpha);
            ReleaseDC(IntPtr.Zero, screen);
        }

        /// <summary>One shape, in points, with a soft shadow under it so it reads on a light slide and a dark one.</summary>
        static void Draw(SKCanvas canvas, DrawShape shape)
        {
            var points = shape.Points;
            if (points.Count == 0)
                return;
            var c = shape.Style.Colour;
            var width = (float)shape.Style.Width;
            using var shadow = SKImageFilter.CreateDropShadow(0, 1, 2, 2, new SKColor(0, 0, 0, 90));
            using var paint = new SKPaint
            {
                Color = new SKColor((byte)(c.Red * 255), (byte)(c.Green * 255), (byte)(c.Blue * 255), (byte)(c.Alpha * 255)),
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = width,
                StrokeCap = SKStrokeCap.Round,
                StrokeJoin = SKStrokeJoin.Round,
                ImageFilter = shadow
            };

            var from = points[0];
            var to = points[^1];
            switch (shape.Tool)
            {
                case DrawTool.Pen when points.All(p => p == from):
                    // A click: a dot the line's width across.
                    paint.Style = SKPaintStyle.Fill;
                    canvas.DrawCircle((float)from.X, (float)from.Y, width / 2, paint);
                    break;
                case DrawTool.Pen:
                    using (var builder = new SKPathBuilder())
                    {
                        builder.MoveTo((float)from.X, (float)from.Y);
                        foreach (var p in points.Skip(1))
                            builder.LineTo((float)p.X, (float)p.Y);
                        using var path = builder.Detach();
                        canvas.DrawPath(path, paint);
                    }
                    break;
                case DrawTool.Arrow:
                    if (DrawGeometry.Distance(from, to) < 1)
                        break;
                    var (left, right, end) = DrawGeometry.ArrowHead(from, to, shape.Style.Width);
                    canvas.DrawLine((float)from.X, (float)from.Y, (float)end.X, (float)end.Y, paint);
                    using (var builder = new SKPathBuilder())
                    {
                        builder.MoveTo((float)to.X, (float)to.Y);
                        builder.LineTo((float)left.X, (float)left.Y);
                        builder.LineTo((float)right.X, (float)right.Y);
                        builder.Close();
                        using var head = builder.Detach();
                        paint.Style = SKPaintStyle.StrokeAndFill;
                        canvas.DrawPath(head, paint);
                    }
                    break;
                case DrawTool.Circle:
                    var oval = DrawGeometry.Box(from, to);
                    canvas.DrawOval(SKRect.Create((float)oval.X, (float)oval.Y, (float)oval.Width, (float)oval.Height), paint);
                    break;
                case DrawTool.Rectangle:
                    var box = DrawGeometry.Box(from, to);
                    canvas.DrawRect(SKRect.Create((float)box.X, (float)box.Y, (float)box.Width, (float)box.Height), paint);
                    break;
            }
        }

        public void Dispose()
        {
            Live.TryRemove(this.Window, out _);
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
    const uint WmTimer = 0x0113;
    const uint WmMouseMove = 0x0200;
    const uint WmLButtonDown = 0x0201;
    const uint WmLButtonUp = 0x0202;
    const uint WmRButtonDown = 0x0204;
    const int MaNoActivate = 3;
    const long MkShift = 0x0004;
    const uint Popup = 0x80000000;
    const uint ExLayered = 0x00080000;
    const uint ExTransparent = 0x00000020;
    const uint ExTopmost = 0x00000008;
    const uint ExToolWindow = 0x00000080;
    const uint ExNoActivate = 0x08000000;
    const int GwlExStyle = -20;
    const int ShowNoActivate = 4;
    const int CrossCursor = 32515;
    const uint SwpNoSize = 0x0001;
    const uint SwpNoMove = 0x0002;
    const uint SwpNoActivate = 0x0010;
    const uint SwpFrameChanged = 0x0020;
    const byte AcSrcOver = 0;
    const byte AcSrcAlpha = 1;
    const uint UlwAlpha = 2;
    const int EffectiveDpi = 0;
    static readonly IntPtr RenderTimer = 1;
    static readonly IntPtr EscapeTimer = 2;
    static readonly IntPtr VkEscape = 0x1B;
    static readonly IntPtr HwndTopmost = -1;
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

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);

    [DllImport("user32.dll", EntryPoint = "GetMessageW")]
    static extern int GetMessage(out Message message, IntPtr window, uint min, uint max);

    [DllImport("user32.dll")]
    static extern bool TranslateMessage(ref Message message);

    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    static extern IntPtr DispatchMessage(ref Message message);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern IntPtr SetCapture(IntPtr window);

    [DllImport("user32.dll")]
    static extern bool ReleaseCapture();

    [DllImport("user32.dll", EntryPoint = "LoadCursorW")]
    static extern IntPtr LoadCursor(IntPtr instance, int name);

    [DllImport("user32.dll")]
    static extern IntPtr SetTimer(IntPtr window, IntPtr id, uint milliseconds, IntPtr callback);

    [DllImport("user32.dll")]
    static extern bool KillTimer(IntPtr window, IntPtr id);

    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(IntPtr key);

    [DllImport("user32.dll")]
    static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, ref Point position, ref Size size, IntPtr source, ref Point sourcePosition, uint key, ref BlendFunction blend, uint flags);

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
