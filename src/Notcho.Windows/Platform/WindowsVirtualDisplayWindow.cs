using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Notcho.Platform;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;

namespace Notcho.Windows;

/// <summary>
/// A virtual display shown live in a window of its own, as the Mac's is: share this one window in a call and the others
/// see a clean desktop at the display's size. Windows.Graphics.Capture streams the monitor (pointer included); each
/// frame is copied to memory and drawn into a plain Win32 window, scaled to fit with bars around it, on a thread of its
/// own with its message loop. No permission is needed: any app may capture the screen on Windows.
/// </summary>
/// <remarks>
/// Frames are copied through the CPU (<c>SoftwareBitmap.CreateCopyFromSurfaceAsync</c>) and drawn with GDI's
/// <c>StretchDIBits</c>, at most <see cref="FramesPerSecond"/> a second: simpler than a swap chain, and plenty for a
/// window that's watched in a call. A window showing a display, put on that display, would draw itself forever: it's
/// moved back to the main display when it's dropped there.
/// </remarks>
sealed class WindowsVirtualDisplayWindow : IVirtualDisplayWindow
{
    readonly IDispatcher dispatcher;
    const int FramesPerSecond = 30;
    const string ClassName = "NotchoVirtualDisplay";
    const uint WmDestroy = 0x0002;
    const uint WmSize = 0x0005;
    const uint WmPaint = 0x000F;
    const uint WmClose = 0x0010;
    const uint WmEraseBackground = 0x0014;
    const uint WmExitSizeMove = 0x0232;
    const uint WmApp = 0x8000;
    const uint OverlappedWindow = 0x00CF0000;
    const uint Visible = 0x10000000;
    const uint MonitorDefaultToNearest = 2;
    const uint MonitorDefaultToPrimary = 1;
    const uint NoSize = 0x1, NoMove = 0x2, NoZOrder = 0x4, NoActivate = 0x10;
    const int HalfTone = 4;
    const uint SourceCopy = 0x00CC0020;
    const int BlackBrush = 4;
    /// <summary>How much of the screen's work area the window takes when it fits.</summary>
    const double FitShare = 0.7;
    static readonly IntPtr TopMost = new(-1);
    static readonly IntPtr NotTopMost = new(-2);
    static readonly IntPtr PerMonitorAwareV2 = new(-4);
    static readonly WindowProc Procedure = Dispatch;
    static readonly ConcurrentDictionary<IntPtr, WindowsVirtualDisplayWindow> Owners = new();
    static readonly Lazy<string> Class = new(Register);
    static readonly Guid DxgiDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    static readonly Guid CaptureItemInterop = new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
    static readonly Guid CaptureItem = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");

    readonly string device;
    readonly VirtualDisplaySpec spec;
    readonly WindowsVirtualDisplaysLocalized l;
    readonly ConcurrentQueue<Action> work = new();
    readonly object frameGate = new();
    readonly Thread thread;
    IntPtr window;
    IntPtr waker;
    IDirect3DDevice? direct3D;
    GraphicsCaptureItem? item;
    Direct3D11CaptureFramePool? pool;
    GraphicsCaptureSession? session;
    SizeInt32 poolSize;
    /// <summary>The last frame, top-down BGRA, drawn on every paint until the next one comes.</summary>
    byte[]? pixels;
    int frameWidth;
    int frameHeight;
    long lastFrame;
    int copying;
    bool keepOnTop;
    bool closed;
    AirPlayWindowSize chosen = AirPlayWindowSize.Fit;

    public WindowsVirtualDisplayWindow(string device, VirtualDisplaySpec spec, IDispatcher dispatcher, WindowsVirtualDisplaysLocalized l)
    {
        this.dispatcher = dispatcher;
        this.device = device;
        this.spec = spec;
        this.l = l;
        using var ready = new ManualResetEventSlim();
        this.thread = new Thread(() => this.Loop(ready)) { IsBackground = true, Name = "Virtual display window" };
        this.thread.SetApartmentState(ApartmentState.STA);
        this.thread.Start();
        ready.Wait(TimeSpan.FromSeconds(5));
        this.StartCapture();
    }

    public event EventHandler? Closed;

    public event EventHandler? Changed;

    public string? Problem { get; private set; }

    public bool KeepOnTop
    {
        get => this.keepOnTop;
        set
        {
            this.keepOnTop = value;
            this.Post(() => SetWindowPos(this.window, value ? TopMost : NotTopMost, 0, 0, 0, 0, NoMove | NoSize | NoActivate));
        }
    }

    public void Resize(AirPlayWindowSize size)
    {
        this.chosen = size;
        this.Post(this.Size);
    }

    public async ValueTask DisposeAsync()
    {
        if (this.closed)
            return;
        this.closed = true;
        this.session?.Dispose();
        this.pool?.Dispose();
        this.direct3D?.Dispose();
        this.Post(() =>
        {
            Owners.TryRemove(this.window, out _);
            Owners.TryRemove(this.waker, out _);
            DestroyWindow(this.window);
            DestroyWindow(this.waker);
            PostQuitMessage(0);
        });
        await Task.Run(() => this.thread.Join(TimeSpan.FromSeconds(2)));
    }

    // ---------------------------------------------------------------------------------------------
    // The window, on its own thread
    // ---------------------------------------------------------------------------------------------

    void Loop(ManualResetEventSlim ready)
    {
        SetThreadDpiAwarenessContext(PerMonitorAwareV2);
        var instance = GetModuleHandle(null);
        this.waker = CreateWindowEx(0, Class.Value, "", 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, instance, IntPtr.Zero);
        Owners[this.waker] = this;
        var title = this.l.WindowTitleFormat($"{this.spec.Width} × {this.spec.Height}");
        this.window = CreateWindowEx(0, Class.Value, title, OverlappedWindow, 0, 0, 640, 360, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
        Owners[this.window] = this;
        this.Size();
        ShowWindow(this.window, 5);
        ready.Set();
        while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref message);
            DispatchMessage(ref message);
        }
    }

    /// <summary>Runs on the window's thread.</summary>
    void Post(Action action)
    {
        if (this.waker == IntPtr.Zero)
            return;
        this.work.Enqueue(action);
        PostMessage(this.waker, WmApp, IntPtr.Zero, IntPtr.Zero);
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
                System.Diagnostics.Debug.WriteLine($"Virtual display window: {ex}");
            }
        }
    }

    /// <summary>
    /// The window's size for the one chosen: the display's pixels, half of them, or as big as fits on the main
    /// display (never the one it shows), centred there.
    /// </summary>
    void Size()
    {
        var screen = this.Screen();
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(screen, ref info))
            return;
        var area = info.Work;
        var areaWidth = area.Right - area.Left;
        var areaHeight = area.Bottom - area.Top;
        double width = this.spec.PixelWidth, height = this.spec.PixelHeight;
        var scale = this.chosen switch
        {
            AirPlayWindowSize.Actual => 1.0,
            AirPlayWindowSize.Half => 0.5,
            _ => Math.Min(areaWidth * FitShare / width, areaHeight * FitShare / height)
        };
        var client = new Rect { Right = (int)(width * scale), Bottom = (int)(height * scale) };
        AdjustWindowRectEx(ref client, OverlappedWindow, false, 0);
        var outerWidth = client.Right - client.Left;
        var outerHeight = client.Bottom - client.Top;
        SetWindowPos(this.window, IntPtr.Zero,
            area.Left + Math.Max(0, (areaWidth - outerWidth) / 2), area.Top + Math.Max(0, (areaHeight - outerHeight) / 2),
            outerWidth, outerHeight, NoZOrder | NoActivate);
    }

    /// <summary>The display the window goes on: where it is, unless that's the display it shows; then the main one.</summary>
    IntPtr Screen()
    {
        var shown = FindMonitor(this.device);
        var here = MonitorFromWindow(this.window, MonitorDefaultToNearest);
        return here != IntPtr.Zero && here != shown ? here : MonitorFromWindow(IntPtr.Zero, MonitorDefaultToPrimary);
    }

    /// <summary>Dropped on the display it shows, it goes back to the main display.</summary>
    void KeepOff()
    {
        var shown = FindMonitor(this.device);
        if (shown != IntPtr.Zero && MonitorFromWindow(this.window, MonitorDefaultToNearest) == shown)
            this.Size();
    }

    unsafe void Paint()
    {
        var paint = default(PaintStruct);
        var dc = BeginPaint(this.window, ref paint);
        try
        {
            GetClientRect(this.window, out var client);
            var black = GetStockObject(BlackBrush);
            lock (this.frameGate)
            {
                if (this.pixels is not { } frame || this.frameWidth == 0 || this.frameHeight == 0)
                {
                    FillRect(dc, ref client, black);
                    return;
                }

                var scale = Math.Min((double)client.Right / this.frameWidth, (double)client.Bottom / this.frameHeight);
                var width = (int)(this.frameWidth * scale);
                var height = (int)(this.frameHeight * scale);
                var x = (client.Right - width) / 2;
                var y = (client.Bottom - height) / 2;
                // The bars either side of the picture, never under it, so it doesn't flicker.
                var bars = new[]
                {
                    new Rect { Left = 0, Top = 0, Right = client.Right, Bottom = y },
                    new Rect { Left = 0, Top = y + height, Right = client.Right, Bottom = client.Bottom },
                    new Rect { Left = 0, Top = y, Right = x, Bottom = y + height },
                    new Rect { Left = x + width, Top = y, Right = client.Right, Bottom = y + height }
                };
                foreach (var bar in bars.Where(b => b.Right > b.Left && b.Bottom > b.Top))
                {
                    var r = bar;
                    FillRect(dc, ref r, black);
                }

                var header = new BitmapInfoHeader
                {
                    Size = (uint)sizeof(BitmapInfoHeader),
                    Width = this.frameWidth,
                    // Negative: the rows are top-down.
                    Height = -this.frameHeight,
                    Planes = 1,
                    BitCount = 32
                };
                SetStretchBltMode(dc, HalfTone);
                SetBrushOrgEx(dc, 0, 0, IntPtr.Zero);
                fixed (byte* bits = frame)
                    StretchDIBits(dc, x, y, width, height, 0, 0, this.frameWidth, this.frameHeight, (IntPtr)bits, ref header, 0, SourceCopy);
            }
        }
        finally
        {
            EndPaint(this.window, ref paint);
        }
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
                case WmPaint when window == owner.window:
                    owner.Paint();
                    return IntPtr.Zero;
                case WmEraseBackground:
                    return new IntPtr(1);
                case WmSize:
                    InvalidateRect(window, IntPtr.Zero, false);
                    return IntPtr.Zero;
                case WmExitSizeMove:
                    owner.KeepOff();
                    return IntPtr.Zero;
                case WmClose:
                    // The service closes it (and lets go of the capture) when it hears; the display stays.
                    owner.dispatcher.Dispatch(() => owner.Closed?.Invoke(owner, EventArgs.Empty));
                    return IntPtr.Zero;
                case WmDestroy:
                    return IntPtr.Zero;
            }
        }
        return DefWindowProc(window, message, wParam, lParam);
    }

    static string Register()
    {
        var info = new WindowClass
        {
            Size = Marshal.SizeOf<WindowClass>(),
            Procedure = Marshal.GetFunctionPointerForDelegate(Procedure),
            Instance = GetModuleHandle(null),
            Cursor = LoadCursor(IntPtr.Zero, new IntPtr(32512)),
            ClassName = ClassName
        };
        RegisterClassEx(ref info);
        return ClassName;
    }

    // ---------------------------------------------------------------------------------------------
    // The capture
    // ---------------------------------------------------------------------------------------------

    void StartCapture()
    {
        try
        {
            var monitor = FindMonitor(this.device);
            if (!GraphicsCaptureSession.IsSupported())
                this.Problem = this.l.CaptureUnsupported;
            else if (monitor == IntPtr.Zero)
                this.Problem = this.l.NotOnDesktop;
            else
            {
                this.direct3D = CreateDevice();
                this.item = ItemForMonitor(monitor);
                this.poolSize = this.item.Size;
                this.pool = Direct3D11CaptureFramePool.CreateFreeThreaded(this.direct3D, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, this.poolSize);
                this.pool.FrameArrived += this.OnFrame;
                this.session = this.pool.CreateCaptureSession(this.item);
                this.session.IsCursorCaptureEnabled = true;
                this.session.StartCapture();
            }
        }
        catch (Exception ex)
        {
            this.Problem = ex.Message;
        }
        this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));
    }

    /// <summary>
    /// A frame came: copied to memory and drawn, unless one is still being copied or it's sooner than the frame rate
    /// allows. A display that changed size gets a pool of its new size.
    /// </summary>
    void OnFrame(Direct3D11CaptureFramePool sender, object _)
    {
        var frame = sender.TryGetNextFrame();
        if (frame == null)
            return;
        var now = Environment.TickCount64;
        var size = frame.ContentSize;
        if (size.Width != this.poolSize.Width || size.Height != this.poolSize.Height)
        {
            this.poolSize = size;
            sender.Recreate(this.direct3D!, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
        }
        if (this.closed || now - this.lastFrame < 1000 / FramesPerSecond || Interlocked.Exchange(ref this.copying, 1) == 1)
        {
            frame.Dispose();
            return;
        }
        this.lastFrame = now;
        _ = this.CopyAsync(frame);
    }

    async Task CopyAsync(Direct3D11CaptureFrame frame)
    {
        try
        {
            using var bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface, BitmapAlphaMode.Ignore);
            frame.Dispose();
            int stride;
            using (var buffer = bitmap.LockBuffer(BitmapBufferAccessMode.Read))
                stride = buffer.GetPlaneDescription(0).Stride;
            var bytes = new byte[stride * bitmap.PixelHeight];
            bitmap.CopyToBuffer(bytes.AsBuffer());
            lock (this.frameGate)
            {
                this.pixels = bytes;
                this.frameWidth = stride / 4;
                this.frameHeight = bitmap.PixelHeight;
            }
            if (!this.closed)
                InvalidateRect(this.window, IntPtr.Zero, false);
        }
        catch (Exception ex)
        {
            frame.Dispose();
            System.Diagnostics.Debug.WriteLine($"Virtual display frame: {ex}");
        }
        finally
        {
            Volatile.Write(ref this.copying, 0);
        }
    }

    /// <summary>A Direct3D device for the capture, as Windows.Graphics.Capture wants it (a WinRT IDirect3DDevice).</summary>
    static IDirect3DDevice CreateDevice()
    {
        const int Hardware = 1;
        const uint BgraSupport = 0x20;
        const uint SdkVersion = 7;
        Marshal.ThrowExceptionForHR(D3D11CreateDevice(IntPtr.Zero, Hardware, IntPtr.Zero, BgraSupport, IntPtr.Zero, 0, SdkVersion, out var device, out _, out var context));
        try
        {
            var id = DxgiDevice;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(device, in id, out var dxgi));
            try
            {
                Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out var inspectable));
                try
                {
                    return WinRT.MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
                }
                finally
                {
                    Marshal.Release(inspectable);
                }
            }
            finally
            {
                Marshal.Release(dxgi);
            }
        }
        finally
        {
            Marshal.Release(context);
            Marshal.Release(device);
        }
    }

    /// <summary>A capture item for a whole monitor, through <c>IGraphicsCaptureItemInterop::CreateForMonitor</c>.</summary>
    static unsafe GraphicsCaptureItem ItemForMonitor(IntPtr monitor)
    {
        var factory = WinRT.ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem", CaptureItemInterop);
        var self = factory.ThisPtr;
        // IUnknown's three, then CreateForWindow, then CreateForMonitor.
        var create = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, Guid*, IntPtr*, int>)(*(IntPtr**)self)[4];
        var id = CaptureItem;
        IntPtr result;
        Marshal.ThrowExceptionForHR(create(self, monitor, &id, &result));
        try
        {
            return GraphicsCaptureItem.FromAbi(result);
        }
        finally
        {
            Marshal.Release(result);
        }
    }

    /// <summary>The monitor handle of an adapter output, <c>\\.\DISPLAYn</c>; zero when it isn't on the desktop.</summary>
    static IntPtr FindMonitor(string device)
    {
        var found = IntPtr.Zero;
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
            if (GetMonitorInfoEx(monitor, ref info) && String.Equals(info.Device, device, StringComparison.OrdinalIgnoreCase))
                found = monitor;
            return true;
        }, IntPtr.Zero);
        return found;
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
    struct Point
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MonitorInfoEx
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Device;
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

    [DllImport("d3d11.dll")]
    static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr featureLevels, uint featureLevelCount, uint sdkVersion, out IntPtr device, out int featureLevel, out IntPtr context);

    [DllImport("d3d11.dll")]
    static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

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
    static extern int FillRect(IntPtr dc, ref Rect rect, IntPtr brush);

    [DllImport("user32.dll", EntryPoint = "LoadCursorW")]
    static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);

    [DllImport("user32.dll", EntryPoint = "GetMessageW")]
    static extern int GetMessage(out Message message, IntPtr window, uint min, uint max);

    [DllImport("user32.dll")]
    static extern bool TranslateMessage(ref Message message);

    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    static extern IntPtr DispatchMessage(ref Message message);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern void PostQuitMessage(int code);

    [DllImport("user32.dll")]
    static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll")]
    static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)]
    static extern bool GetMonitorInfoEx(IntPtr monitor, ref MonitorInfoEx info);

    [DllImport("gdi32.dll")]
    static extern IntPtr GetStockObject(int index);

    [DllImport("gdi32.dll")]
    static extern int SetStretchBltMode(IntPtr dc, int mode);

    [DllImport("gdi32.dll")]
    static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr previous);

    [DllImport("gdi32.dll")]
    static extern int StretchDIBits(IntPtr dc, int x, int y, int width, int height, int sourceX, int sourceY, int sourceWidth, int sourceHeight, IntPtr bits, ref BitmapInfoHeader info, uint usage, uint operation);

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string? name);
}
