using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Notcho.Platform;
using SkiaSharp;

namespace Notcho.Windows;

/// <summary>
/// The screen's decorations on Windows, kept cheap without a compositor to animate them: each decorated edge of each
/// monitor is a layered window only as deep as its pieces (never the whole screen), drawn with SkiaSharp from pictures
/// made once, and drawn again only as often as its pieces change (a chase at each step, a twinkle eight times a second,
/// a steady string never). What falls is a tiny layered window per piece, its picture drawn once, that's only moved:
/// the Desktop Window Manager does the rest, and nothing the size of the screen is ever drawn.
/// </summary>
/// <remarks>
/// Plain Win32 on a thread of its own with a message loop, per-monitor DPI aware, as the edge light is. Click-through
/// (<c>WS_EX_TRANSPARENT</c>), never activated, left out of captures unless the scene says otherwise. Everything stops
/// while the session's locked or the displays are off, the edges and what falls hide while an app is in full screen
/// (or presenting), and what falls stops while a maximised window covers its monitor. Holds still for "Show animations
/// in Windows" being off and for Battery Saver. A monitor plugged in or taken away lays it all out again. Untried on a
/// PC: written and type-checked on a Mac.
/// </remarks>
[Singleton]
sealed class WindowsScreenDecor : IScreenDecor
{
    const nuint StripTimer = 1;
    const nuint FallTimer = 2;
    const nuint WatchTimer = 3;
    /// <summary>What falls is moved this often: smooth enough for snow, and only a few dozen small moves each time.</summary>
    const uint FallMilliseconds = 66;

    readonly ConcurrentQueue<Action> work = new();
    readonly Lock gate = new();
    readonly List<Strip> strips = [];
    readonly List<Flake> flakes = [];
    readonly List<(List<Flake> Pieces, DecorFall Fall, long Started, Monitor Monitor)> bursts = [];
    readonly Dictionary<DecorImage, SKImage> pictures = new(ReferenceEqualityComparer.Instance);
    readonly long started = Environment.TickCount64;
    Thread? thread;
    IntPtr waker;
    DecorScene? scene;
    DecorFall? fall;
    bool locked;
    bool displaysOff;
    bool fullScreen;
    bool relayoutQueued;
    static readonly WindowProc Procedure = Dispatch;
    static readonly ConcurrentDictionary<IntPtr, WindowsScreenDecor> Owners = new();
    static readonly ConcurrentDictionary<IntPtr, bool> AtBottom = new();
    static readonly Lazy<string> ClassName = new(Register);

    public bool CanFall => true;

    /// <summary>Every monitor, the main one first, by device name (<c>\\.\DISPLAY1</c>) as the notch gives them, named as they name themselves.</summary>
    public IReadOnlyList<DecorDisplay> Displays
        => Monitors().OrderByDescending(m => m.Primary).Select(m => new DecorDisplay(m.Device, NameOf(m.Device), m.Primary)).ToList();

    /// <summary>What a monitor calls itself, or its device name without the <c>\\.\</c> when it says nothing.</summary>
    static string NameOf(string device)
    {
        var monitor = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
        var named = EnumDisplayDevices(device, 0, ref monitor, 0) && !String.IsNullOrWhiteSpace(monitor.Text);
        return named ? monitor.Text : device.TrimStart('\\', '.');
    }

    public bool PrefersStill
    {
        get
        {
            var animations = true;
            SystemParametersInfo(SpiGetClientAreaAnimation, 0, ref animations, 0);
            return !animations || (GetSystemPowerStatus(out var power) && power.SystemStatusFlag == 1);
        }
    }

    public event EventHandler? PrefersStillChanged;

    public void Show(DecorScene scene) => this.Post(() =>
    {
        this.scene = scene;
        this.Layout();
    });

    public void Hide() => this.Post(() =>
    {
        this.scene = null;
        this.Layout();
    });

    public void Burst(DecorFall burst) => this.Post(() =>
    {
        var monitors = Monitors();
        var on = this.scene is { } shown ? shown.On(monitors, m => m.Device, m => m.Primary) : monitors.Where(m => m.Primary).Take(1).ToList();
        foreach (var monitor in on)
        {
            var (width, height) = monitor.Points(monitor.Bounds);
            var pieces = Enumerable.Range(0, burst.CountFor(width, height))
                .Select(i => this.MakeFlake(burst, i, monitor, topmost: true))
                .ToList();
            this.bursts.Add((pieces, burst, Environment.TickCount64, monitor));
        }
        this.Tick();
        this.Schedule();
    });

    /// <summary>Runs on the decorations' thread, starting it the first time.</summary>
    void Post(Action action)
    {
        this.work.Enqueue(action);
        lock (this.gate)
        {
            if (this.thread == null)
            {
                using var ready = new ManualResetEventSlim();
                this.thread = new Thread(() => this.Loop(ready)) { IsBackground = true, Name = "Decorations" };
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
        // A hidden top-level window rather than a message-only one: only top-level windows hear the broadcasts (a
        // setting changed, the power source) and the session's lock.
        this.waker = CreateWindowEx(ExToolWindow, ClassName.Value, "Notcho decorations", Popup, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
        Owners[this.waker] = this;
        WTSRegisterSessionNotification(this.waker, NotifyForThisSession);
        var display = ConsoleDisplayState;
        RegisterPowerSettingNotification(this.waker, ref display, DeviceNotifyWindowHandle);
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
                // Thrown on this thread it would take the app down: the decorations just don't change.
                System.Diagnostics.Debug.WriteLine($"Decorations: {ex}");
            }
        }
    }

    /// <summary>Made again from nothing for the scene: rare (a setting, the day, a monitor), and a few small windows.</summary>
    void Layout()
    {
        this.Clear();
        if (this.scene is not { } scene)
        {
            KillTimer(this.waker, WatchTimer);
            return;
        }

        var monitors = Monitors();
        var on = scene.On(monitors, m => m.Device, m => m.Primary);
        foreach (var monitor in on)
        {
            var (width, height) = monitor.Points(monitor.Work);
            foreach (var strip in DecorLayout.Strips(scene, width, height))
                this.strips.Add(new Strip(this, strip, monitor, scene));
            if (scene.Fall is { } fall)
            {
                var (fullWidth, fullHeight) = monitor.Points(monitor.Bounds);
                for (var i = 0; i < fall.CountFor(fullWidth, fullHeight); i++)
                    this.flakes.Add(this.MakeFlake(fall, i, monitor, topmost: false));
            }
        }
        this.fall = scene.Fall;
        // Pictures the scene no longer uses are let go of.
        var used = this.strips.SelectMany(s => s.Images).Concat(this.flakes.Select(f => f.Image)).ToHashSet(ReferenceEqualityComparer.Instance);
        foreach (var gone in this.pictures.Keys.Where(k => !used.Contains(k)).ToList())
        {
            this.pictures[gone].Dispose();
            this.pictures.Remove(gone);
        }

        this.Watch();
        foreach (var strip in this.strips)
            strip.Render(this.Seconds);
        this.Schedule();
        // Once a second: an app in full screen, a maximised window over what falls.
        SetTimer(this.waker, WatchTimer, 1000, IntPtr.Zero);
    }

    double Seconds => (Environment.TickCount64 - this.started) / 1000.0;

    /// <summary>Strips drawn again only as often as they change; what falls moved while it's falling and seen.</summary>
    void Schedule()
    {
        var running = this.scene != null && !this.locked && !this.displaysOff && !this.fullScreen;
        var interval = this.scene?.StripInterval(64);
        if (running && interval is { } every)
            SetTimer(this.waker, StripTimer, (uint)Math.Max(40, every.TotalMilliseconds), IntPtr.Zero);
        else
            KillTimer(this.waker, StripTimer);
        var falling = !this.locked && !this.displaysOff && ((this.flakes.Count > 0 && !this.fullScreen) || this.bursts.Count > 0);
        if (falling)
            SetTimer(this.waker, FallTimer, FallMilliseconds, IntPtr.Zero);
        else
            KillTimer(this.waker, FallTimer);
    }

    void OnStripTimer()
    {
        var now = this.Seconds;
        foreach (var strip in this.strips.Where(s => s.Moves))
            strip.Render(now);
    }

    /// <summary>Every falling piece where the clock puts it, in one deferred move; a burst that's fallen goes.</summary>
    void Tick()
    {
        var now = this.Seconds;
        if (this.fall is { } fall)
            Move(this.flakes.Where(f => f.Shown).ToList(), fall, now);
        foreach (var burst in this.bursts.ToList())
        {
            var seconds = (Environment.TickCount64 - burst.Started) / 1000.0;
            var (_, height) = burst.Monitor.Points(burst.Monitor.Bounds);
            if (seconds > burst.Fall.Lasts(height).TotalSeconds)
            {
                burst.Pieces.ForEach(p => p.Dispose());
                this.bursts.Remove(burst);
            }
            else
            {
                Move(burst.Pieces, burst.Fall, seconds);
            }
        }
        if (this.bursts.Count == 0 && (this.flakes.Count == 0 || this.fullScreen))
            this.Schedule();
    }

    static void Move(List<Flake> pieces, DecorFall fall, double seconds)
    {
        if (pieces.Count == 0)
            return;
        var batch = BeginDeferWindowPos(pieces.Count);
        foreach (var piece in pieces)
        {
            var (w, h) = piece.Monitor.Points(piece.Monitor.Bounds);
            var at = fall.At(piece.Index, seconds, w, h);
            var x = piece.Monitor.Bounds.Left + (int)Math.Round(at.X * piece.Monitor.Scale);
            var y = piece.Monitor.Bounds.Top + (int)Math.Round(at.Y * piece.Monitor.Scale);
            var flags = SwpNoSize | SwpNoActivate | (at.Opacity > 0 ? SwpShowWindow : SwpHideWindow) | (piece.Topmost ? SwpNoZOrder : 0);
            if (batch != IntPtr.Zero)
                batch = DeferWindowPos(batch, piece.Window, piece.Topmost ? IntPtr.Zero : HwndBottom, x, y, 0, 0, flags);
        }
        if (batch != IntPtr.Zero)
            EndDeferWindowPos(batch);
    }

    /// <summary>
    /// Once a second: whether an app is in full screen or presenting (the edges and what falls step aside), and whether a
    /// maximised window covers each monitor (what falls there stops moving and hides).
    /// </summary>
    void Watch()
    {
        var full = SHQueryUserNotificationState(out var state) == 0 && state is QunsBusy or QunsRunningD3DFullScreen or QunsPresentationMode;
        if (full != this.fullScreen)
        {
            this.fullScreen = full;
            foreach (var strip in this.strips.Where(s => s.OverWindows))
                strip.Shown = !full;
            this.Schedule();
        }
        var foreground = GetForegroundWindow();
        var covered = foreground != IntPtr.Zero && IsZoomed(foreground) ? MonitorFromWindow(foreground, MonitorDefaultToNull) : IntPtr.Zero;
        foreach (var flake in this.flakes)
            flake.Shown = !full && flake.Monitor.Handle != covered;
    }

    Flake MakeFlake(DecorFall fall, int index, Monitor monitor, bool topmost)
    {
        var image = fall.Flakes[index % fall.Flakes.Count].Image(monitor.Scale, DecorEdge.Top);
        var flake = new Flake(index, monitor, image, topmost, this.scene?.InShares ?? false);
        Owners[flake.Window] = this;
        if (!topmost)
            AtBottom[flake.Window] = true;
        flake.Draw(this.Picture(image));
        return flake;
    }

    SKImage Picture(DecorImage image)
    {
        if (this.pictures.TryGetValue(image, out var made))
            return made;
        var info = new SKImageInfo(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        made = SKImage.FromPixelCopy(info, MemoryMarshal.AsBytes(image.Pixels.AsSpan()));
        this.pictures[image] = made;
        return made;
    }

    void Clear()
    {
        foreach (var strip in this.strips)
            strip.Dispose();
        this.strips.Clear();
        foreach (var flake in this.flakes)
            flake.Dispose();
        this.flakes.Clear();
        this.fall = null;
        KillTimer(this.waker, StripTimer);
        if (this.bursts.Count == 0)
            KillTimer(this.waker, FallTimer);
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
                case WmTimer when window == owner.waker:
                    owner.OnTimer((nuint)wParam);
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
                case WmWtsSessionChange when window == owner.waker:
                    if ((int)wParam is WtsSessionLock or WtsSessionUnlock)
                    {
                        owner.locked = (int)wParam == WtsSessionLock;
                        owner.Schedule();
                    }
                    return IntPtr.Zero;
                case WmPowerBroadcast when window == owner.waker:
                    if ((int)wParam == PbtPowerSettingChange && lParam != IntPtr.Zero)
                    {
                        var setting = Marshal.PtrToStructure<PowerBroadcastSetting>(lParam);
                        owner.displaysOff = setting.Data == 0;
                        owner.Schedule();
                    }
                    else if ((int)wParam == PbtApmPowerStatusChange)
                    {
                        owner.PrefersStillChanged?.Invoke(owner, EventArgs.Empty);
                    }
                    return new IntPtr(1);
                case WmSettingChange when window == owner.waker:
                    owner.PrefersStillChanged?.Invoke(owner, EventArgs.Empty);
                    break;
                case WmWindowPosChanging when AtBottom.ContainsKey(window):
                    // Kept behind every app window, on the desktop, whatever asks to bring it forward.
                    var position = Marshal.PtrToStructure<WindowPos>(lParam);
                    position.InsertAfter = HwndBottom;
                    position.Flags &= ~SwpNoZOrder;
                    Marshal.StructureToPtr(position, lParam, false);
                    break;
                case WmMouseActivate:
                    return new IntPtr(MaNoActivate);
                case WmDpiChanged:
                    return IntPtr.Zero;
            }
        }
        return DefWindowProc(window, message, wParam, lParam);
    }

    void OnTimer(nuint id)
    {
        if (id == StripTimer)
            this.OnStripTimer();
        else if (id == FallTimer)
            this.Tick();
        else if (id == WatchTimer)
            this.Watch();
    }

    static string Register()
    {
        const string name = "NotchoDecorations";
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

    static List<Monitor> Monitors()
    {
        var monitors = new List<Monitor>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (handle, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(handle, ref info))
            {
                var scale = GetDpiForMonitor(handle, EffectiveDpi, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1;
                monitors.Add(new Monitor(handle, info.Device, info.Monitor, info.Work, (info.Flags & MonitorInfoPrimary) != 0, scale));
            }
            return true;
        }, IntPtr.Zero);
        return monitors;
    }

    /// <summary>
    /// A monitor: its device name (the id Settings picks it by), its whole area and its work area (clear of the taskbar)
    /// in pixels, and its pixels to a point.
    /// </summary>
    sealed record Monitor(IntPtr Handle, string Device, Rect Bounds, Rect Work, bool Primary, double Scale)
    {
        public (double Width, double Height) Points(Rect area) => ((area.Right - area.Left) / this.Scale, (area.Bottom - area.Top) / this.Scale);
    }

    /// <summary>A layered window and the bitmap it's drawn in, the size it's made.</summary>
    abstract class Layered : IDisposable
    {
        readonly IntPtr memory;
        readonly IntPtr bitmap;
        readonly IntPtr old;
        protected readonly SKSurface Surface;
        protected readonly int Width;
        protected readonly int Height;
        bool shown = true;

        protected Layered(int left, int top, int width, int height, bool topmost, bool inShares)
        {
            this.Width = Math.Max(1, width);
            this.Height = Math.Max(1, height);
            var header = new BitmapInfoHeader { Size = Marshal.SizeOf<BitmapInfoHeader>(), Width = this.Width, Height = -this.Height, Planes = 1, BitCount = 32 };
            var screen = GetDC(IntPtr.Zero);
            this.memory = CreateCompatibleDC(screen);
            this.bitmap = CreateDIBSection(screen, ref header, 0, out var bits, IntPtr.Zero, 0);
            ReleaseDC(IntPtr.Zero, screen);
            this.old = SelectObject(this.memory, this.bitmap);
            this.Surface = SKSurface.Create(new SKImageInfo(this.Width, this.Height, SKColorType.Bgra8888, SKAlphaType.Premul), bits, this.Width * 4)
                ?? throw new InvalidOperationException("No surface for the decorations");
            this.Left = left;
            this.Top = top;
            this.Window = CreateWindowEx(ExLayered | ExTransparent | ExToolWindow | ExNoActivate | (topmost ? ExTopmost : 0), ClassName.Value, "Notcho decorations", Popup,
                left, top, this.Width, this.Height, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
            if (!inShares)
                SetWindowDisplayAffinity(this.Window, ExcludeFromCapture);
        }

        public IntPtr Window { get; }
        protected int Left { get; }
        protected int Top { get; }

        public bool Shown
        {
            get => this.shown;
            set
            {
                if (value == this.shown)
                    return;
                this.shown = value;
                ShowWindow(this.Window, value ? ShowNoActivate : HideWindow);
            }
        }

        /// <summary>What's on the surface, handed to the window.</summary>
        protected void Present()
        {
            this.Surface.Canvas.Flush();
            var screen = GetDC(IntPtr.Zero);
            var position = new Point { X = this.Left, Y = this.Top };
            var size = new Size { Width = this.Width, Height = this.Height };
            var origin = new Point();
            var blend = new BlendFunction { Operation = AcSrcOver, Alpha = 255, Format = AcSrcAlpha };
            UpdateLayeredWindow(this.Window, screen, ref position, ref size, this.memory, ref origin, 0, ref blend, UlwAlpha);
            ReleaseDC(IntPtr.Zero, screen);
        }

        public virtual void Dispose()
        {
            Owners.TryRemove(this.Window, out _);
            AtBottom.TryRemove(this.Window, out _);
            DestroyWindow(this.Window);
            this.Surface.Dispose();
            SelectObject(this.memory, this.old);
            DeleteObject(this.bitmap);
            DeleteDC(this.memory);
        }
    }

    /// <summary>One edge of one monitor: its pieces, drawn whole each time any of them changes.</summary>
    sealed class Strip : Layered
    {
        readonly WindowsScreenDecor owner;
        readonly DecorStrip strip;
        readonly double scale;

        public Strip(WindowsScreenDecor owner, DecorStrip strip, Monitor monitor, DecorScene scene)
            : base(monitor.Work.Left + (int)Math.Round(strip.Frame.X * monitor.Scale), monitor.Work.Top + (int)Math.Round(strip.Frame.Y * monitor.Scale),
                (int)Math.Ceiling(strip.Frame.Width * monitor.Scale), (int)Math.Ceiling(strip.Frame.Height * monitor.Scale), scene.OverWindows, scene.InShares)
        {
            this.owner = owner;
            this.strip = strip;
            this.scale = monitor.Scale;
            this.OverWindows = scene.OverWindows;
            this.Images = strip.Pieces.Select(p => p.Image(monitor.Scale)).ToList();
            this.Moves = strip.Pieces.Any(p => p.Blink.Kind != DecorBlinkKind.Steady);
            Owners[this.Window] = owner;
            if (!scene.OverWindows)
            {
                AtBottom[this.Window] = true;
                SetWindowPos(this.Window, HwndBottom, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
            }
            ShowWindow(this.Window, ShowNoActivate);
        }

        public IReadOnlyList<DecorImage> Images { get; }

        /// <summary>Any of its pieces blink: it's drawn again on the timer.</summary>
        public bool Moves { get; }

        public bool OverWindows { get; }

        public void Render(double seconds)
        {
            var canvas = this.Surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint();
            for (var i = 0; i < this.strip.Pieces.Count; i++)
            {
                var piece = this.strip.Pieces[i];
                paint.Color = SKColors.White.WithAlpha((byte)Math.Round(piece.Blink.OpacityAt(seconds) * 255));
                canvas.DrawImage(this.owner.Picture(this.Images[i]), (float)Math.Round(piece.X * this.scale), (float)Math.Round(piece.Y * this.scale), paint);
            }
            this.Present();
        }
    }

    /// <summary>One falling piece: a window its picture's size, drawn once, and only moved after that.</summary>
    sealed class Flake : Layered
    {
        public Flake(int index, Monitor monitor, DecorImage image, bool topmost, bool inShares)
            : base(monitor.Bounds.Left, monitor.Bounds.Top - image.Height, image.Width, image.Height, topmost, inShares)
        {
            this.Index = index;
            this.Monitor = monitor;
            this.Image = image;
            this.Topmost = topmost;
        }

        public int Index { get; }
        public Monitor Monitor { get; }
        public DecorImage Image { get; }
        public bool Topmost { get; }

        public void Draw(SKImage picture)
        {
            var canvas = this.Surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            canvas.DrawImage(picture, 0, 0);
            this.Present();
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Win32
    // ---------------------------------------------------------------------------------------------

    const uint WmApp = 0x8000;
    const uint WmTimer = 0x0113;
    const uint WmDisplayChange = 0x007E;
    const uint WmMouseActivate = 0x0021;
    const uint WmDpiChanged = 0x02E0;
    const uint WmWtsSessionChange = 0x02B1;
    const uint WmPowerBroadcast = 0x0218;
    const uint WmSettingChange = 0x001A;
    const uint WmWindowPosChanging = 0x0046;
    const int WtsSessionLock = 7;
    const int WtsSessionUnlock = 8;
    const int PbtPowerSettingChange = 0x8013;
    const int PbtApmPowerStatusChange = 0x000A;
    const uint NotifyForThisSession = 0;
    const uint DeviceNotifyWindowHandle = 0;
    const int MaNoActivate = 3;
    const uint Popup = 0x80000000;
    const uint ExLayered = 0x00080000;
    const uint ExTransparent = 0x00000020;
    const uint ExTopmost = 0x00000008;
    const uint ExToolWindow = 0x00000080;
    const uint ExNoActivate = 0x08000000;
    const int ShowNoActivate = 4;
    const int HideWindow = 0;
    const uint SwpNoSize = 0x0001;
    const uint SwpNoMove = 0x0002;
    const uint SwpNoZOrder = 0x0004;
    const uint SwpNoActivate = 0x0010;
    const uint SwpShowWindow = 0x0040;
    const uint SwpHideWindow = 0x0080;
    const uint ExcludeFromCapture = 0x11;
    const uint MonitorInfoPrimary = 1;
    const uint MonitorDefaultToNull = 0;
    const byte AcSrcOver = 0;
    const byte AcSrcAlpha = 1;
    const uint UlwAlpha = 2;
    const int EffectiveDpi = 0;
    const uint SpiGetClientAreaAnimation = 0x1042;
    const int QunsBusy = 2;
    const int QunsRunningD3DFullScreen = 3;
    const int QunsPresentationMode = 4;
    static readonly IntPtr HwndBottom = new(1);
    static readonly IntPtr PerMonitorAwareV2 = -4;
    /// <summary>GUID_CONSOLE_DISPLAY_STATE: the displays going off, dimming and coming back.</summary>
    static readonly Guid ConsoleDisplayState = new("6FE69556-704A-47A0-8F24-C28D936FDA47");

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

    /// <summary>MONITORINFOEXW: the monitor's areas and its device name.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Device;
    }

    /// <summary>DISPLAY_DEVICEW: a monitor's name as it gives it.</summary>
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
    struct WindowPos
    {
        public IntPtr Window;
        public IntPtr InsertAfter;
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PowerBroadcastSetting
    {
        public Guid PowerSetting;
        public uint DataLength;
        public uint Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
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
    static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    static extern IntPtr BeginDeferWindowPos(int count);

    [DllImport("user32.dll")]
    static extern IntPtr DeferWindowPos(IntPtr batch, IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    static extern bool EndDeferWindowPos(IntPtr batch);

    [DllImport("user32.dll", EntryPoint = "GetMessageW")]
    static extern int GetMessage(out Message message, IntPtr window, uint min, uint max);

    [DllImport("user32.dll")]
    static extern bool TranslateMessage(ref Message message);

    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    static extern IntPtr DispatchMessage(ref Message message);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern nuint SetTimer(IntPtr window, nuint id, uint milliseconds, IntPtr callback);

    [DllImport("user32.dll")]
    static extern bool KillTimer(IntPtr window, nuint id);

    [DllImport("user32.dll")]
    static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, ref Point position, ref Size size, IntPtr source, ref Point sourcePosition, uint key, ref BlendFunction blend, uint flags);

    [DllImport("user32.dll")]
    static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);

    [DllImport("user32.dll")]
    static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    [DllImport("user32.dll")]
    static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode)]
    static extern bool EnumDisplayDevices(string? device, uint index, ref DisplayDevice info, uint flags);

    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern bool IsZoomed(IntPtr window);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    static extern bool SystemParametersInfo(uint action, uint param, ref bool value, uint winIni);

    [DllImport("user32.dll")]
    static extern IntPtr RegisterPowerSettingNotification(IntPtr recipient, ref Guid setting, uint flags);

    [DllImport("user32.dll")]
    static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    static extern int ReleaseDC(IntPtr window, IntPtr dc);

    [DllImport("wtsapi32.dll")]
    static extern bool WTSRegisterSessionNotification(IntPtr window, uint flags);

    [DllImport("shell32.dll")]
    static extern int SHQueryUserNotificationState(out int state);

    [DllImport("kernel32.dll")]
    static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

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
