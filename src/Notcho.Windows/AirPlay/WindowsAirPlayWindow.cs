using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Notcho.AirPlay;
using Notcho.Platform;
using SkiaSharp;

namespace Notcho.Windows;

/// <summary>
/// A mirrored device in a plain Win32 window of its own, as the Mac's is: shown once the first picture is decoded, sized
/// to the picture, following it when it turns, the picture scaled into it with bars around. The pictures are
/// <see cref="WindowsAirPlayVideo"/>'s; the device's sound isn't played on Windows (AAC-ELD, which no decoder that comes
/// with Windows reads), so its packets are let go of.
/// </summary>
/// <remarks>
/// The window has a thread of its own with its message loop, per-monitor DPI aware, as the head's other Win32 windows
/// do; a decoded picture asks it to repaint, and a paint converts the latest picture only (GDI's
/// <c>StretchDIBits</c>), so a slow paint shows the newest rather than queuing.
/// </remarks>
sealed class WindowsAirPlayWindow : IAirPlayWindow
{
    readonly IDispatcher dispatcher;
    const uint WmDestroy = 0x0002;
    const uint WmSize = 0x0005;
    const uint WmPaint = 0x000F;
    const uint WmClose = 0x0010;
    const uint WmEraseBackground = 0x0014;
    const uint WmApp = 0x8000;
    const uint OverlappedWindow = 0x00CF0000;
    const uint MonitorDefaultToNearest = 2;
    const uint NoSize = 0x1, NoMove = 0x2, NoZOrder = 0x4, NoActivate = 0x10;
    const int HalfTone = 4;
    const uint SourceCopy = 0x00CC0020;
    const int BlackBrush = 4;
    /// <summary>The most of the display's work area the window takes.</summary>
    const double FitShare = 0.9;
    static readonly IntPtr TopMost = new(-1);
    static readonly IntPtr NotTopMost = new(-2);
    static readonly IntPtr PerMonitorAwareV2 = new(-4);
    static readonly ConcurrentDictionary<IntPtr, WindowsAirPlayWindow> Owners = new();
    static readonly Lazy<IntPtr> Class = new(Register);

    readonly ILogger logger;
    readonly WindowsAirPlayVideo video;
    readonly ConcurrentQueue<Action> work = new();
    readonly Thread thread;
    string title;
    IntPtr window;
    IntPtr waker;
    (int Width, int Height)? fitted;
    AirPlayWindowSize chosen = AirPlayWindowSize.Fit;
    int pending;
    bool keepOnTop;
    bool shown;
    volatile bool closing;

    public WindowsAirPlayWindow(string title, IDispatcher dispatcher, ILogger logger)
    {
        this.dispatcher = dispatcher;
        this.title = title;
        this.logger = logger;
        this.video = new WindowsAirPlayVideo(logger);
        this.video.Decoded += this.OnDecoded;
        using var ready = new ManualResetEventSlim();
        this.thread = new Thread(() => this.Loop(ready)) { IsBackground = true, Name = "AirPlay window" };
        this.thread.SetApartmentState(ApartmentState.STA);
        this.thread.Start();
        ready.Wait(TimeSpan.FromSeconds(5));
    }

    public string Title
    {
        get => this.title;
        set
        {
            this.title = value;
            this.Post(() => SetWindowText(this.window, value));
        }
    }

    public bool KeepOnTop
    {
        get => this.keepOnTop;
        set
        {
            if (this.keepOnTop == value)
                return;
            this.keepOnTop = value;
            this.Post(() => SetWindowPos(this.window, value ? TopMost : NotTopMost, 0, 0, 0, 0, NoMove | NoSize | NoActivate));
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public (int Width, int Height)? PictureSize => this.video.Size;

    /// <summary>Not on Windows yet: the tab and the deck don't offer it (<see cref="WindowsAirPlayDisplay.CanRecord"/>).</summary>
    public bool IsRecording => false;

    public TimeSpan RecordingElapsed => TimeSpan.Zero;

    public event EventHandler? Closed;

    public event EventHandler? Changed;

    // ---------------------------------------------------------------------------------------------
    // The stream (any thread)
    // ---------------------------------------------------------------------------------------------

    public void Identified(string name, string model)
    {
    }

    public void VideoFormatChanged(VideoFormat format)
    {
        try
        {
            this.video.SetFormat(format);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "AirPlay: Media Foundation couldn't decode {Codec}", format.Codec);
        }
    }

    public void VideoFrameReceived(VideoFrame frame) => this.video.Push(frame);

    /// <summary>The sound isn't played on Windows: see the class's summary.</summary>
    public void AudioFormatChanged(AudioFormat format)
    {
    }

    public void AudioPacketReceived(AudioPacket packet)
    {
    }

    public void VolumeChanged(double decibels)
    {
    }

    public void VideoStopped()
    {
    }

    public void AudioStopped()
    {
    }

    void OnDecoded()
    {
        if (Interlocked.Exchange(ref this.pending, 1) == 0)
            this.Post(this.Show);
    }

    // ---------------------------------------------------------------------------------------------
    // The window, on its own thread
    // ---------------------------------------------------------------------------------------------

    void Loop(ManualResetEventSlim ready)
    {
        SetThreadDpiAwarenessContext(PerMonitorAwareV2);
        var instance = GetModuleHandleW(null);
        this.waker = CreateWindowExW(0, Class.Value, null, 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, instance, IntPtr.Zero);
        Owners[this.waker] = this;
        this.window = CreateWindowExW(0, Class.Value, this.title, OverlappedWindow, 0, 0, 480, 800, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
        Owners[this.window] = this;
        if (this.keepOnTop)
            SetWindowPos(this.window, TopMost, 0, 0, 0, 0, NoMove | NoSize | NoActivate);
        ready.Set();
        while (GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(in message);
            DispatchMessageW(in message);
        }
        Owners.TryRemove(this.window, out _);
        Owners.TryRemove(this.waker, out _);
    }

    void Post(Action action)
    {
        if (this.waker == IntPtr.Zero)
            return;
        this.work.Enqueue(action);
        PostMessageW(this.waker, WmApp, IntPtr.Zero, IntPtr.Zero);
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
                // Thrown on this thread it would take the app down: the window just stays as it was.
                this.logger.LogWarning(ex, "AirPlay: the window couldn't update");
            }
        }
    }

    /// <summary>A new picture: repainted, and the window fitted to it (shown, the first time) when its size changed.</summary>
    void Show()
    {
        Volatile.Write(ref this.pending, 0);
        if (this.closing || this.video.Size is not { } size)
            return;
        if (this.fitted != size)
        {
            this.fitted = size;
            this.Fit();
            if (!this.shown)
            {
                this.shown = true;
                ShowWindow(this.window, 5);
            }
            this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));
        }
        InvalidateRect(this.window, IntPtr.Zero, false);
    }

    public void Resize(AirPlayWindowSize size)
    {
        this.chosen = size;
        this.Post(this.Fit);
    }

    /// <summary>The picture's pixels, half of them, or as big as fits, never more than fits; centred on its display.</summary>
    unsafe void Fit()
    {
        if (this.fitted is not { } picture)
            return;
        var info = new MonitorInfo { Size = sizeof(MonitorInfo) };
        if (!GetMonitorInfoW(MonitorFromWindow(this.window, MonitorDefaultToNearest), ref info))
            return;
        var area = info.Work;
        var areaWidth = area.Right - area.Left;
        var areaHeight = area.Bottom - area.Top;
        var fit = Math.Min(areaWidth * FitShare / picture.Width, areaHeight * FitShare / picture.Height);
        var scale = Math.Min(fit, this.chosen switch
        {
            AirPlayWindowSize.Actual => 1.0,
            AirPlayWindowSize.Half => 0.5,
            _ => fit
        });
        var client = new Rect { Right = (int)(picture.Width * scale), Bottom = (int)(picture.Height * scale) };
        AdjustWindowRectEx(ref client, OverlappedWindow, false, 0);
        var width = client.Right - client.Left;
        var height = client.Bottom - client.Top;
        SetWindowPos(this.window, IntPtr.Zero,
            area.Left + Math.Max(0, (areaWidth - width) / 2), area.Top + Math.Max(0, (areaHeight - height) / 2),
            width, height, NoZOrder | NoActivate);
    }

    unsafe void Paint()
    {
        var paint = default(PaintStruct);
        var dc = BeginPaint(this.window, ref paint);
        try
        {
            GetClientRect(this.window, out var client);
            var black = GetStockObject(BlackBrush);
            if (this.video.Bgra() is not { } frame)
            {
                FillRect(dc, in client, black);
                return;
            }
            var scale = Math.Min((double)client.Right / frame.Width, (double)client.Bottom / frame.Height);
            var width = (int)(frame.Width * scale);
            var height = (int)(frame.Height * scale);
            var x = (client.Right - width) / 2;
            var y = (client.Bottom - height) / 2;
            // The bars either side of the picture, never under it, so it doesn't flicker.
            Rect[] bars =
            [
                new() { Left = 0, Top = 0, Right = client.Right, Bottom = y },
                new() { Left = 0, Top = y + height, Right = client.Right, Bottom = client.Bottom },
                new() { Left = 0, Top = y, Right = x, Bottom = y + height },
                new() { Left = x + width, Top = y, Right = client.Right, Bottom = y + height }
            ];
            foreach (var bar in bars.Where(b => b.Right > b.Left && b.Bottom > b.Top))
                FillRect(dc, in bar, black);
            var header = new BitmapInfoHeader
            {
                Size = (uint)sizeof(BitmapInfoHeader),
                Width = frame.Width,
                // Negative: the rows are top-down.
                Height = -frame.Height,
                Planes = 1,
                BitCount = 32
            };
            SetStretchBltMode(dc, HalfTone);
            SetBrushOrgEx(dc, 0, 0, IntPtr.Zero);
            fixed (byte* bits = frame.Pixels)
                StretchDIBits(dc, x, y, width, height, 0, 0, frame.Width, frame.Height, (IntPtr)bits, &header, 0, SourceCopy);
        }
        finally
        {
            EndPaint(this.window, ref paint);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static IntPtr Dispatch(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (Owners.TryGetValue(window, out var owner))
        {
            switch (message)
            {
                case WmApp:
                    owner.RunQueued();
                    return IntPtr.Zero;
                case WmPaint when window == owner.window:
                    owner.Paint();
                    return IntPtr.Zero;
                case WmEraseBackground:
                    return new IntPtr(1);
                case WmSize:
                    InvalidateRect(window, IntPtr.Zero, false);
                    return IntPtr.Zero;
                case WmClose:
                    // The service disconnects the device when it hears, and disposes of this.
                    if (!owner.closing)
                        owner.dispatcher.Dispatch(() => owner.Closed?.Invoke(owner, EventArgs.Empty));
                    return IntPtr.Zero;
                case WmDestroy:
                    return IntPtr.Zero;
            }
        }
        return DefWindowProcW(window, message, wParam, lParam);
    }

    static unsafe IntPtr Register()
    {
        var name = Marshal.StringToHGlobalUni("NotchoAirPlay");
        var info = new WindowClass
        {
            Size = sizeof(WindowClass),
            Procedure = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, IntPtr>)&Dispatch,
            Instance = GetModuleHandleW(null),
            Cursor = LoadCursorW(IntPtr.Zero, new IntPtr(32512)),
            ClassName = name
        };
        RegisterClassExW(in info);
        return name;
    }

    /// <summary>The latest picture at its full size, as a PNG.</summary>
    public Task<bool> SaveScreenshotAsync(string path) => Task.Run(() =>
    {
        try
        {
            if (this.video.Bgra() is not { } frame)
                return false;
            using var bitmap = new SKBitmap(new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
            Marshal.Copy(frame.Pixels, 0, bitmap.GetPixels(), frame.Width * frame.Height * 4);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            using var file = File.Create(path);
            data.SaveTo(file);
            return true;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "AirPlay: the screenshot couldn't be saved");
            return false;
        }
    });

    public void StartRecording(string path, AirPlayRecordingOptions options)
    {
    }

    public Task<IReadOnlyList<string>> StopRecordingAsync() => Task.FromResult<IReadOnlyList<string>>([]);

    public async ValueTask DisposeAsync()
    {
        if (this.closing)
            return;
        this.closing = true;
        this.video.Decoded -= this.OnDecoded;
        this.Post(() =>
        {
            DestroyWindow(this.window);
            DestroyWindow(this.waker);
            PostQuitMessage(0);
        });
        await Task.Run(() => this.thread.Join(TimeSpan.FromSeconds(2)));
        this.video.Dispose();
    }

    // ---------------------------------------------------------------------------------------------
    // Win32
    // ---------------------------------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    struct Rect
    {
        public int Left, Top, Right, Bottom;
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
    unsafe struct PaintStruct
    {
        public IntPtr Dc;
        public int Erase;
        public Rect Paint;
        public int Restore;
        public int IncUpdate;
        public fixed byte Reserved[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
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
        public uint Value;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int X;
        public int Y;
        public uint Private;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandleW(string? name);

    [DllImport("user32.dll")]
    static extern ushort RegisterClassExW(in WindowClass info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr CreateWindowExW(uint exStyle, IntPtr className, string? title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool SetWindowText(IntPtr window, string text);

    [DllImport("user32.dll")]
    static extern IntPtr DefWindowProcW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern bool DestroyWindow(IntPtr window);

    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    static extern bool AdjustWindowRectEx(ref Rect rect, uint style, bool menu, uint exStyle);

    [DllImport("user32.dll")]
    static extern bool GetClientRect(IntPtr window, out Rect rect);

    [DllImport("user32.dll")]
    static extern bool InvalidateRect(IntPtr window, IntPtr rect, bool erase);

    [DllImport("user32.dll")]
    static extern IntPtr BeginPaint(IntPtr window, ref PaintStruct paint);

    [DllImport("user32.dll")]
    static extern bool EndPaint(IntPtr window, ref PaintStruct paint);

    [DllImport("user32.dll")]
    static extern int FillRect(IntPtr dc, in Rect rect, IntPtr brush);

    [DllImport("user32.dll")]
    static extern IntPtr LoadCursorW(IntPtr instance, IntPtr name);

    [DllImport("user32.dll")]
    static extern int GetMessageW(out Message message, IntPtr window, uint min, uint max);

    [DllImport("user32.dll")]
    static extern bool TranslateMessage(in Message message);

    [DllImport("user32.dll")]
    static extern IntPtr DispatchMessageW(in Message message);

    [DllImport("user32.dll")]
    static extern bool PostMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern void PostQuitMessage(int code);

    [DllImport("user32.dll")]
    static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll")]
    static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);

    [DllImport("gdi32.dll")]
    static extern IntPtr GetStockObject(int index);

    [DllImport("gdi32.dll")]
    static extern int SetStretchBltMode(IntPtr dc, int mode);

    [DllImport("gdi32.dll")]
    static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr point);

    [DllImport("gdi32.dll")]
    static extern unsafe int StretchDIBits(IntPtr dc, int x, int y, int width, int height, int sourceX, int sourceY, int sourceWidth, int sourceHeight, IntPtr bits, BitmapInfoHeader* info, uint usage, uint operation);
}

/// <summary>
/// Windows shows mirrored devices, a <see cref="WindowsAirPlayWindow"/> each, through Media Foundation's H.264 decoder,
/// which every edition but N (without its Media Feature Pack) has; H.265 is offered only with the HEVC Video Extensions.
/// Without a decoder the receiver isn't advertised and the tab says why.
/// </summary>
[Singleton]
sealed class WindowsAirPlayDisplay(IDispatcher dispatcher, Notcho.Windows.WindowsAirPlayDisplayLocalized l) : IAirPlayDisplay
{
    readonly Lazy<bool> h264 = new(() => MediaFoundation.HasDecoder(MediaFoundation.H264));
    readonly Lazy<bool> h265 = new(() => MediaFoundation.HasDecoder(MediaFoundation.Hevc));

    public IAirPlayWindow Open(string title, ILogger logger) => new WindowsAirPlayWindow(title, dispatcher, logger);

    /// <summary>Recording isn't built on Windows yet.</summary>
    public bool CanRecord => false;

    public string? Missing => this.h264.Value ? null : l.NoDecoder;

    public bool CanShowH265 => this.h265.Value;
}
