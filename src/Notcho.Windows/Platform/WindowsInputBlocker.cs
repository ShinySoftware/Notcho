using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Notcho.Platform;
using SkiaSharp;

namespace Notcho.Windows;

/// <summary>
/// Blocking input on Windows, for Clean: a low-level keyboard hook (and in Everything mode a low-level mouse hook) that
/// swallows every key and mouse event by returning 1 rather than passing it on. Needs nothing allowed. Windows never lets
/// an app block Ctrl+Alt+Del (the secure attention sequence), the power button, or keys meant for an app run as
/// administrator while Notcho isn't, so those still work.
/// </summary>
/// <remarks>
/// <para>
/// Plain Win32, as the edge light is: the hooks, the overlay's layered windows (drawn with SkiaSharp into a DIB and
/// handed to <c>UpdateLayeredWindow</c>) and a timer all live on one thread of its own with its own message loop, per-
/// monitor DPI aware, so a busy UI thread never holds up the keyboard. Every quarter of a second the timer looks at the
/// clean's own limit: once it has passed, the hooks go and the thread ends, even if Notcho's UI thread has stopped
/// answering. A hook put in after this one (another app's) would see keys first; Windows also quietly takes away a hook
/// that's too slow, which lets input through rather than leaving it stuck.
/// </para>
/// <para>
/// The overlay: a black window over every monitor, topmost and never activated, catching the clicks on it, with the time
/// left and how to finish faint in the middle; in Keyboard mode only a small indicator at the top of the primary monitor
/// with its Finish button. Left in captures, as there's nothing in it to hide. A monitor plugged in or taken away
/// (<c>WM_DISPLAYCHANGE</c>) lays the windows out again.
/// </para>
/// </remarks>
[Singleton]
sealed class WindowsInputBlocker : IInputBlocker
{
    /// <summary>The indicator's size in points, before the monitor's scale.</summary>
    const int IndicatorWidth = 420;
    const int IndicatorHeight = 64;
    const int ButtonWidth = 84;
    const int ButtonHeight = 28;

    readonly ConcurrentQueue<Action> work = new();
    readonly List<Surface> surfaces = [];
    /// <summary>Keys down now, on the hook's thread, so Windows' repeats of a key held aren't another key each time.</summary>
    readonly HashSet<uint> pressed = [];
    readonly HookProc keyboardProc;
    readonly HookProc mouseProc;
    Thread? thread;
    uint threadId;
    IntPtr waker;
    IntPtr keyboardHook;
    IntPtr mouseHook;
    /// <summary>When the hooks go by themselves, on <see cref="Environment.TickCount64"/>'s clock, which no wall clock change moves.</summary>
    long deadline;
    CleanMode mode;
    CleanFace? face;
    bool escapeDown;
    // Only touched on the blocker's thread: a display change is heard by every window, and laid out again once.
    bool relayoutQueued;
    static readonly WindowProc Procedure = Dispatch;
    static readonly ConcurrentDictionary<IntPtr, WindowsInputBlocker> Owners = new();
    static readonly Lazy<string> ClassName = new(Register);
    static readonly Lazy<SKTypeface> Typeface = new(() => SKTypeface.FromFamilyName("Segoe UI", SKFontStyleWeight.Normal, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright));
    static readonly Lazy<SKTypeface> BoldTypeface = new(() => SKTypeface.FromFamilyName("Segoe UI", SKFontStyleWeight.SemiBold, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright));

    public WindowsInputBlocker()
    {
        this.keyboardProc = this.OnKeyboard;
        this.mouseProc = this.OnMouse;
    }

    public event EventHandler<CleanKey>? Key;

    public event EventHandler? FinishPressed;

    public event EventHandler? Ended;

    public bool IsTrusted => true;

    public void RequestTrust()
    {
    }

    public bool Start(CleanMode mode, CleanFace face, TimeSpan limit)
    {
        this.Stop();
        this.mode = mode;
        this.face = face;
        this.escapeDown = false;
        Interlocked.Exchange(ref this.deadline, Environment.TickCount64 + (long)limit.TotalMilliseconds);

        var started = false;
        using var ready = new ManualResetEventSlim();
        var worker = new Thread(() => this.Loop(ready, ok => started = ok)) { IsBackground = true, Name = "Notcho clean" };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        ready.Wait(TimeSpan.FromSeconds(5));
        this.thread = worker;
        if (!started)
            this.Stop();
        return started;
    }

    public void Show(CleanFace face) => this.Post(() =>
    {
        this.face = face;
        foreach (var surface in this.surfaces)
            surface.Render(face);
    });

    public void Stop()
    {
        if (this.thread is not { } worker)
            return;
        this.thread = null;
        // WM_QUIT ends the loop; the thread takes its hooks and windows down itself.
        PostThreadMessage(this.threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
        worker.Join(TimeSpan.FromSeconds(2));
    }

    /// <summary>Runs on the blocker's thread.</summary>
    void Post(Action action)
    {
        if (this.thread == null)
            return;
        this.work.Enqueue(action);
        PostMessage(this.waker, WmApp, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>The blocker's thread: puts the hooks in and the windows up, runs until stopped or past its limit, then takes them all down.</summary>
    void Loop(ManualResetEventSlim ready, Action<bool> started)
    {
        SetThreadDpiAwarenessContext(PerMonitorAwareV2);
        this.threadId = GetCurrentThreadId();
        var ok = false;
        try
        {
            this.waker = CreateWindowEx(0, ClassName.Value, "Notcho clean", 0, 0, 0, 0, 0, MessageOnly, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
            Owners[this.waker] = this;
            this.keyboardHook = SetWindowsHookEx(WhKeyboardLl, this.keyboardProc, GetModuleHandle(null), 0);
            if (this.mode.BlocksPointer())
                this.mouseHook = SetWindowsHookEx(WhMouseLl, this.mouseProc, GetModuleHandle(null), 0);
            ok = this.keyboardHook != IntPtr.Zero && (this.mouseHook != IntPtr.Zero || !this.mode.BlocksPointer());
            if (ok)
                this.Layout();
        }
        catch (Exception ex)
        {
            // No overlay, no clean: the keyboard is never left blocked behind nothing.
            System.Diagnostics.Debug.WriteLine($"Clean: {ex}");
            ok = false;
        }
        started(ok);
        ready.Set();

        var expired = false;
        if (ok)
        {
            var timer = SetTimer(IntPtr.Zero, IntPtr.Zero, 250, IntPtr.Zero);
            while (!expired && GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
            {
                expired = message.Id == WmTimer && message.Window == IntPtr.Zero && this.PastLimit;
                TranslateMessage(ref message);
                DispatchMessage(ref message);
            }
            KillTimer(IntPtr.Zero, timer);
        }

        this.TearDown();
        if (expired)
            this.Ended?.Invoke(this, EventArgs.Empty);
    }

    bool PastLimit => Environment.TickCount64 >= Interlocked.Read(ref this.deadline);

    /// <summary>On the blocker's thread: the hooks out first, so input comes back before anything else is let go.</summary>
    void TearDown()
    {
        if (this.keyboardHook != IntPtr.Zero)
            UnhookWindowsHookEx(this.keyboardHook);
        if (this.mouseHook != IntPtr.Zero)
            UnhookWindowsHookEx(this.mouseHook);
        this.keyboardHook = IntPtr.Zero;
        this.mouseHook = IntPtr.Zero;
        this.Clear();
        if (this.waker != IntPtr.Zero)
        {
            Owners.TryRemove(this.waker, out _);
            DestroyWindow(this.waker);
        }
        this.waker = IntPtr.Zero;
        this.pressed.Clear();
        this.work.Clear();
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
                // Thrown on this thread it would take the app down: the overlay just doesn't change.
                System.Diagnostics.Debug.WriteLine($"Clean: {ex}");
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // The hooks
    // ---------------------------------------------------------------------------------------------

    /// <summary>Every key swallowed; Esc's own downs and ups told apart, and any other key's first down as another key.</summary>
    IntPtr OnKeyboard(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code < 0 || this.PastLimit)
            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);

        var info = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
        var message = (int)wParam;
        var down = message is WmKeyDown or WmSysKeyDown;
        if (info.VkCode == VkEscape)
            this.OnEscape(down);
        else if (down && this.pressed.Add(info.VkCode))
            this.Key?.Invoke(this, CleanKey.Other);
        else if (!down)
            this.pressed.Remove(info.VkCode);
        return 1;
    }

    void OnEscape(bool down)
    {
        if (down && !this.escapeDown)
            this.Key?.Invoke(this, CleanKey.EscapeDown);
        else if (!down)
            this.Key?.Invoke(this, CleanKey.EscapeUp);
        this.escapeDown = down;
    }

    /// <summary>Every move, click, wheel and tilt swallowed, in Everything mode.</summary>
    IntPtr OnMouse(int code, IntPtr wParam, IntPtr lParam)
        => code < 0 || this.PastLimit ? CallNextHookEx(IntPtr.Zero, code, wParam, lParam) : 1;

    // ---------------------------------------------------------------------------------------------
    // The overlay
    // ---------------------------------------------------------------------------------------------

    /// <summary>A black window on every monitor, or in Keyboard mode the indicator on the primary one; made again from scratch.</summary>
    void Layout()
    {
        this.Clear();
        if (this.face is not { } face)
            return;
        var monitors = Monitors();
        var on = this.mode.BlacksOut() ? monitors : monitors.Where(m => m.Primary).Take(1).ToList();
        foreach (var (monitor, bounds, work, _) in on)
        {
            var scale = GetDpiForMonitor(monitor, EffectiveDpi, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1;
            var surface = this.mode.BlacksOut() ? new Surface(bounds, scale, indicator: false) : new Surface(IndicatorBounds(work, scale), scale, indicator: true);
            Owners[surface.Window] = this;
            this.surfaces.Add(surface);
            surface.Render(face);
        }
    }

    /// <summary>Centred at the top of the monitor's work area, a little below its edge.</summary>
    static Rect IndicatorBounds(Rect work, double scale)
    {
        var width = (int)(IndicatorWidth * scale);
        var height = (int)(IndicatorHeight * scale);
        var left = (work.Left + work.Right - width) / 2;
        var top = work.Top + (int)(10 * scale);
        return new Rect { Left = left, Top = top, Right = left + width, Bottom = top + height };
    }

    void Clear()
    {
        foreach (var surface in this.surfaces)
            surface.Dispose();
        this.surfaces.Clear();
    }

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
                    return new IntPtr(MaNoActivate);
                case WmLButtonUp:
                    owner.Clicked(window, lParam);
                    return IntPtr.Zero;
                case WmDpiChanged:
                    // Stays the size it was made, in pixels, whatever Windows suggests.
                    return IntPtr.Zero;
            }
        }
        return DefWindowProc(window, message, wParam, lParam);
    }

    /// <summary>A click let go on the indicator: Finish, when it's on the button.</summary>
    void Clicked(IntPtr window, IntPtr lParam)
    {
        var surface = this.surfaces.FirstOrDefault(s => s.Window == window);
        var x = (short)(lParam.ToInt64() & 0xFFFF);
        var y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
        if (surface != null && surface.IsOnButton(x, y))
            this.FinishPressed?.Invoke(this, EventArgs.Empty);
    }

    static string Register()
    {
        const string name = "NotchoClean";
        var info = new WindowClass
        {
            Size = Marshal.SizeOf<WindowClass>(),
            Procedure = Marshal.GetFunctionPointerForDelegate(Procedure),
            Instance = GetModuleHandle(null),
            Cursor = LoadCursor(IntPtr.Zero, IdcArrow),
            ClassName = name
        };
        RegisterClassEx(ref info);
        return name;
    }

    static List<(IntPtr Monitor, Rect Bounds, Rect Work, bool Primary)> Monitors()
    {
        var monitors = new List<(IntPtr, Rect, Rect, bool)>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info))
                monitors.Add((monitor, info.Monitor, info.Work, (info.Flags & MonitorInfoPrimary) != 0));
            return true;
        }, IntPtr.Zero);
        return monitors;
    }

    /// <summary>A layered window, black over a monitor or the indicator's pill, and the bitmap it's drawn in.</summary>
    sealed class Surface : IDisposable
    {
        readonly int width;
        readonly int height;
        readonly double scale;
        readonly bool indicator;
        readonly Rect bounds;
        readonly IntPtr memory;
        readonly IntPtr bitmap;
        readonly IntPtr old;
        readonly SKSurface surface;

        public Surface(Rect bounds, double scale, bool indicator)
        {
            this.bounds = bounds;
            this.scale = scale;
            this.indicator = indicator;
            this.width = Math.Max(1, bounds.Right - bounds.Left);
            this.height = Math.Max(1, bounds.Bottom - bounds.Top);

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
                    ?? throw new InvalidOperationException("No surface for the clean's overlay");
            }
            catch
            {
                SelectObject(this.memory, this.old);
                DeleteObject(this.bitmap);
                DeleteDC(this.memory);
                throw;
            }

            // Not WS_EX_TRANSPARENT: clicks on black do nothing below, and the indicator's Finish is clicked.
            this.Window = CreateWindowEx(ExLayered | ExTopmost | ExToolWindow | ExNoActivate, ClassName.Value, "Notcho clean", Popup,
                bounds.Left, bounds.Top, this.width, this.height, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
            if (this.Window == IntPtr.Zero)
                throw new InvalidOperationException("No window for the clean's overlay");
            ShowWindow(this.Window, ShowNoActivate);
        }

        public IntPtr Window { get; }

        /// <summary>The indicator's Finish button, in the window's pixels.</summary>
        SKRect Button
        {
            get
            {
                var w = (float)(ButtonWidth * this.scale);
                var h = (float)(ButtonHeight * this.scale);
                var right = this.width - (float)(18 * this.scale);
                var top = (this.height - h) / 2;
                return new SKRect(right - w, top, right, top + h);
            }
        }

        public bool IsOnButton(int x, int y) => this.indicator && this.Button.Contains(x, y);

        public void Render(CleanFace face)
        {
            var canvas = this.surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            if (this.indicator)
                this.DrawIndicator(canvas, face);
            else
                this.DrawBlackout(canvas, face);
            canvas.Flush();

            var screen = GetDC(IntPtr.Zero);
            var position = new Point { X = this.bounds.Left, Y = this.bounds.Top };
            var size = new Size { Width = this.width, Height = this.height };
            var origin = new Point();
            var blend = new BlendFunction { Operation = AcSrcOver, Alpha = 255, Format = AcSrcAlpha };
            UpdateLayeredWindow(this.Window, screen, ref position, ref size, this.memory, ref origin, 0, ref blend, UlwAlpha);
            ReleaseDC(IntPtr.Zero, screen);
        }

        /// <summary>Black, and in the middle, dim enough not to matter: the title, the time left, how to finish, and the hold filling.</summary>
        void DrawBlackout(SKCanvas canvas, CleanFace face)
        {
            canvas.Clear(SKColors.Black);
            var s = (float)this.scale;
            var x = this.width / 2f;
            var middle = this.height / 2f;
            this.Text(canvas, face.Title, 15, bold: true, 0.2, x, middle - 48 * s, SKTextAlign.Center);
            this.Text(canvas, face.Time, 54, bold: false, 0.24, x, middle + 18 * s, SKTextAlign.Center);
            this.Text(canvas, face.Hint, 14, bold: false, 0.2, x, middle + 46 * s, SKTextAlign.Center);
            Bar(canvas, new SKRect(x - 110 * s, middle + 60 * s, x + 110 * s, middle + 64 * s), face.Hold, 0.08, 0.5);
        }

        /// <summary>The notch-style pill: what's off and how long for, how to finish, the hold filling, and Finish.</summary>
        void DrawIndicator(SKCanvas canvas, CleanFace face)
        {
            var s = (float)this.scale;
            using (var pill = new SKPaint { Color = new SKColor(0, 0, 0, 230), IsAntialias = true })
                canvas.DrawRoundRect(new SKRect(0, 0, this.width, this.height), 18 * s, 18 * s, pill);
            this.Text(canvas, $"{face.Title} · {face.Time}", 13, bold: true, 1, 20 * s, 28 * s, SKTextAlign.Left);
            this.Text(canvas, face.Hint, 11, bold: false, 0.6, 20 * s, 46 * s, SKTextAlign.Left);
            var button = this.Button;
            if (face.Hold > 0)
                Bar(canvas, new SKRect(20 * s, this.height - 9 * s, button.Left - 20 * s, this.height - 6 * s), face.Hold, 0.15, 0.9);
            using (var fill = new SKPaint { Color = new SKColor(0x0A, 0x84, 0xFF), IsAntialias = true })
                canvas.DrawRoundRect(button, button.Height / 2, button.Height / 2, fill);
            this.Text(canvas, face.Finish, 12, bold: true, 1, button.MidX, button.MidY + 4.5f * s, SKTextAlign.Center);
        }

        /// <summary>White text at an alpha, its baseline at the point; sizes in points, scaled to the monitor.</summary>
        void Text(SKCanvas canvas, string text, double size, bool bold, double alpha, float x, float y, SKTextAlign align)
        {
            using var font = new SKFont(bold ? BoldTypeface.Value : Typeface.Value, (float)(size * this.scale));
            using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)(alpha * 255)), IsAntialias = true };
            canvas.DrawText(text, x, y, align, font, paint);
        }

        /// <summary>A thin rounded track, and as much of it filled as the hold has got.</summary>
        static void Bar(SKCanvas canvas, SKRect track, double fill, double trackAlpha, double fillAlpha)
        {
            var radius = track.Height / 2;
            using (var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)(trackAlpha * 255)), IsAntialias = true })
                canvas.DrawRoundRect(track, radius, radius, paint);
            if (fill <= 0)
                return;
            var filled = new SKRect(track.Left, track.Top, track.Left + track.Width * (float)Math.Clamp(fill, 0, 1), track.Bottom);
            using var done = new SKPaint { Color = SKColors.White.WithAlpha((byte)(fillAlpha * 255)), IsAntialias = true };
            canvas.DrawRoundRect(filled, radius, radius, done);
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

    const int WhKeyboardLl = 13;
    const int WhMouseLl = 14;
    const int WmKeyDown = 0x0100;
    const int WmSysKeyDown = 0x0104;
    const uint VkEscape = 0x1B;
    const uint WmQuit = 0x0012;
    const uint WmTimer = 0x0113;
    const uint WmApp = 0x8000;
    const uint WmDisplayChange = 0x007E;
    const uint WmMouseActivate = 0x0021;
    const uint WmLButtonUp = 0x0202;
    const uint WmDpiChanged = 0x02E0;
    const int MaNoActivate = 3;
    const uint Popup = 0x80000000;
    const uint ExLayered = 0x00080000;
    const uint ExTopmost = 0x00000008;
    const uint ExToolWindow = 0x00000080;
    const uint ExNoActivate = 0x08000000;
    const int ShowNoActivate = 4;
    const uint MonitorInfoPrimary = 1;
    const byte AcSrcOver = 0;
    const byte AcSrcAlpha = 1;
    const uint UlwAlpha = 2;
    const int EffectiveDpi = 0;
    static readonly IntPtr IdcArrow = 32512;
    static readonly IntPtr PerMonitorAwareV2 = -4;
    static readonly IntPtr MessageOnly = -3;

    [StructLayout(LayoutKind.Sequential)]
    struct KbdLlHookStruct
    {
        public uint VkCode;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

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

    delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    delegate IntPtr WindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    delegate bool MonitorEnumProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int idHook, HookProc proc, IntPtr hMod, uint threadId);

    [DllImport("user32.dll")]
    static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern IntPtr SetTimer(IntPtr window, IntPtr id, uint elapse, IntPtr timerProc);

    [DllImport("user32.dll")]
    static extern bool KillTimer(IntPtr window, IntPtr id);

    [DllImport("user32.dll")]
    static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", EntryPoint = "RegisterClassExW", CharSet = CharSet.Unicode)]
    static extern ushort RegisterClassEx(ref WindowClass info);

    [DllImport("user32.dll", EntryPoint = "LoadCursorW")]
    static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);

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
