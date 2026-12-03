using System.Runtime.InteropServices;
using Shiny;
using Shiny.ScreenRecorder;
using SkiaSharp;
using Notcho.Platform;
using CaptureTarget = Notcho.Platform.CaptureTarget;

namespace Notcho.Windows;

/// <summary>
/// Screenshots with GDI (a display copied off the screen, a window drawn by PrintWindow) and recordings with
/// Shiny.ScreenRecorder (Windows.Graphics.Capture). Notcho's own windows are marked to be left out of captures
/// (<c>WDA_EXCLUDEFROMCAPTURE</c>) while one is taken, so the closed notch isn't in the shot.
/// </summary>
/// <remarks>
/// Windows are picked from a list in the tab: there's no overlay here for pointing at one, or for dragging out an
/// area, so an area isn't offered. Windows.Graphics.Capture has no sound, so neither is a recording's.
/// </remarks>
[Singleton]
sealed class WindowsScreenCapture(IScreenRecorder recorder) : IScreenCapture
{
    // Thrown from the static capture helpers and the recording as well: no instance to take it from there.
    static readonly WindowsScreenCaptureLocalized L = new(Strings.For<WindowsScreenCapture>());

    bool Records => recorder.Capabilities.HasFlag(ScreenRecorderCapabilities.Recording);

    public bool Supports(CaptureMode mode, CaptureScope scope)
        => scope != CaptureScope.Area && (mode == CaptureMode.Screenshot || this.Records);

    public CaptureExtras Extras(CaptureMode mode)
        => mode == CaptureMode.Screenshot || recorder.Capabilities.HasFlag(ScreenRecorderCapabilities.CursorToggle) ? CaptureExtras.Cursor : CaptureExtras.None;

    public string? Note => L.Note;

    public bool ChoosesWindowsOnScreen => false;

    /// <summary>Windows' own windows, as Shiny.ScreenRecorder lists them, without Notcho's.</summary>
    public async Task<IReadOnlyList<CaptureWindow>> WindowsAsync()
    {
        var mine = Environment.ProcessId;
        var targets = await recorder.GetTargets();
        return targets
            .Where(t => t.Kind == CaptureTargetKind.Window && !String.IsNullOrWhiteSpace(t.Name))
            .Where(t => Handle(t.Id) is not { } window || Owner(window) != mine)
            .Select(t => new CaptureWindow(t.Id, t.Name, t.ApplicationName))
            .ToList();
    }

    /// <summary>Nothing to grant: any app may capture the screen on Windows.</summary>
    public CapturePermission Permission => CapturePermission.Granted;

    public Task<bool> RequestPermissionAsync() => Task.FromResult(true);

    public string? PermissionSettingsName => null;

    public bool OpenPermissionSettings() => false;

    /// <summary>The displays, by Shiny.ScreenRecorder's id for them ("Display:" and the monitor's handle), the primary first.</summary>
    public IReadOnlyList<CaptureDisplay> Displays => Monitors()
        .OrderByDescending(m => m.Primary)
        .Select((m, i) => new CaptureDisplay($"Display:{m.Handle.ToInt64()}", L.DisplayFormat(i + 1), m.Primary))
        .ToList();

    /// <summary>Where ⊞ PrtScn saves: Pictures\Screenshots, once Windows has made it.</summary>
    public string? SystemFolder
    {
        get
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
            return Directory.Exists(folder) ? folder : null;
        }
    }

    public string MovieExtension => ".mp4";

    /// <summary>A screen needs no picking; a window comes from the tab's list, and an area isn't offered.</summary>
    public Task<CaptureTarget?> ChooseAsync(CaptureScope scope, string? displayId, CancellationToken cancellationToken)
        => Task.FromResult(scope == CaptureScope.Screen ? new CaptureTarget(CaptureScope.Screen, displayId ?? this.Displays.FirstOrDefault()?.Id) : null);

    public Task ScreenshotAsync(CaptureTarget target, CaptureSettings settings, string path, CancellationToken cancellationToken) => Task.Run(() =>
    {
        using var hidden = new HiddenFromCapture();
        var png = target.Scope == CaptureScope.Window
            ? Window(Handle(target.WindowId) ?? throw new InvalidOperationException(L.WindowClosed), settings.ShowCursor)
            : Screen(MonitorBounds(Handle(target.DisplayId)), settings.ShowCursor);
        File.WriteAllBytes(path, png);
    }, cancellationToken);

    public async Task<ICaptureRecording> RecordAsync(CaptureTarget target, CaptureSettings settings, string path, CancellationToken cancellationToken)
    {
        var id = target.Scope == CaptureScope.Window ? target.WindowId : target.DisplayId;
        var targets = await recorder.GetTargets(cancellationToken);
        var hidden = new HiddenFromCapture();
        try
        {
            var session = await recorder.Start(new ScreenRecordingRequest
            {
                OutputPath = path,
                Target = targets.FirstOrDefault(t => t.Id == id),
                ShowCursor = settings.ShowCursor,
                FrameRate = 30
            }, cancellationToken);
            return new ShinyCaptureRecording(session, hidden);
        }
        catch
        {
            hidden.Dispose();
            throw;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // GDI
    // ---------------------------------------------------------------------------------------------

    /// <summary>A part of the screen, in physical pixels, as a PNG.</summary>
    static byte[] Screen(Rect bounds, bool cursor)
    {
        var width = bounds.Right - bounds.Left;
        var height = bounds.Bottom - bounds.Top;
        var screen = GetDC(IntPtr.Zero);
        var memory = CreateCompatibleDC(screen);
        var bitmap = CreateCompatibleBitmap(screen, width, height);
        var old = SelectObject(memory, bitmap);
        try
        {
            BitBlt(memory, 0, 0, width, height, screen, bounds.Left, bounds.Top, SourceCopy | CaptureBlt);
            if (cursor)
                DrawCursor(memory, bounds.Left, bounds.Top);
            return Png(memory, bitmap, width, height);
        }
        finally
        {
            SelectObject(memory, old);
            DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>A window as it draws itself, even where others cover it, cut to its visible frame (without the invisible resize borders).</summary>
    static byte[] Window(IntPtr window, bool cursor)
    {
        GetWindowRect(window, out var outer);
        var frame = DwmGetWindowAttribute(window, ExtendedFrameBounds, out var visible, Marshal.SizeOf<Rect>()) == 0 ? visible : outer;
        var width = outer.Right - outer.Left;
        var height = outer.Bottom - outer.Top;
        if (width <= 0 || height <= 0)
            throw new InvalidOperationException(L.NothingToCapture);

        var screen = GetDC(IntPtr.Zero);
        var memory = CreateCompatibleDC(screen);
        var bitmap = CreateCompatibleBitmap(screen, width, height);
        var old = SelectObject(memory, bitmap);
        try
        {
            if (!PrintWindow(window, memory, RenderFullContent))
                BitBlt(memory, 0, 0, width, height, screen, outer.Left, outer.Top, SourceCopy | CaptureBlt);
            if (cursor)
                DrawCursor(memory, outer.Left, outer.Top);
            var png = Png(memory, bitmap, width, height);
            return Crop(png, frame.Left - outer.Left, frame.Top - outer.Top, frame.Right - frame.Left, frame.Bottom - frame.Top);
        }
        finally
        {
            SelectObject(memory, old);
            DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>The pointer drawn where it is, for a capture whose top-left is at <paramref name="left"/>, <paramref name="top"/> on screen.</summary>
    static void DrawCursor(IntPtr dc, int left, int top)
    {
        var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        if (!GetCursorInfo(ref info) || (info.Flags & CursorShowing) == 0 || !GetIconInfo(info.Cursor, out var icon))
            return;
        DrawIconEx(dc, info.Position.X - left - icon.HotspotX, info.Position.Y - top - icon.HotspotY, info.Cursor, 0, 0, 0, IntPtr.Zero, DrawNormal);
        DeleteObject(icon.Mask);
        DeleteObject(icon.Color);
    }

    static byte[] Png(IntPtr dc, IntPtr bitmap, int width, int height)
    {
        var header = new BitmapInfoHeader
        {
            Size = Marshal.SizeOf<BitmapInfoHeader>(),
            Width = width,
            // Negative: rows top to bottom, as Skia has them.
            Height = -height,
            Planes = 1,
            BitCount = 32
        };
        var pixels = new byte[width * height * 4];
        if (GetDIBits(dc, bitmap, 0, (uint)height, pixels, ref header, 0) == 0)
            throw new IOException(L.ScreenNotRead);

        using var image = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        Marshal.Copy(pixels, 0, image.GetPixels(), pixels.Length);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    static byte[] Crop(byte[] png, int x, int y, int width, int height)
    {
        using var image = SKBitmap.Decode(png);
        var whole = new SKRectI(0, 0, image.Width, image.Height);
        var area = SKRectI.Intersect(new SKRectI(x, y, x + width, y + height), whole);
        if (area.IsEmpty || area == whole)
            return png;
        using var cropped = new SKBitmap(area.Width, area.Height);
        if (!image.ExtractSubset(cropped, area))
            return png;
        using var data = cropped.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    // ---------------------------------------------------------------------------------------------
    // Monitors and windows
    // ---------------------------------------------------------------------------------------------

    /// <summary>The handle in Shiny.ScreenRecorder's "Kind:handle" ids.</summary>
    static IntPtr? Handle(string? id)
        => id?.Split(':', 2) is [_, var number] && long.TryParse(number, out var handle) ? new IntPtr(handle) : null;

    static int Owner(IntPtr window)
    {
        GetWindowThreadProcessId(window, out var process);
        return (int)process;
    }

    static List<(IntPtr Handle, Rect Bounds, bool Primary)> Monitors()
    {
        var monitors = new List<(IntPtr, Rect, bool)>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info))
                monitors.Add((monitor, info.Monitor, (info.Flags & MonitorPrimary) != 0));
            return true;
        }, IntPtr.Zero);
        return monitors;
    }

    static Rect MonitorBounds(IntPtr? monitor)
    {
        var all = Monitors();
        var match = all.FirstOrDefault(m => m.Handle == monitor);
        if (match.Handle != IntPtr.Zero)
            return match.Bounds;
        return all.FirstOrDefault(m => m.Primary).Bounds;
    }

    /// <summary>
    /// Notcho's own windows, left out of screen captures while this lives: shown as normal to the eye, black or absent
    /// in what's captured (Windows 10 2004 and later).
    /// </summary>
    sealed class HiddenFromCapture : IDisposable
    {
        readonly List<IntPtr> windows = [];

        public HiddenFromCapture()
        {
            var me = (uint)Environment.ProcessId;
            EnumWindows((window, _) =>
            {
                GetWindowThreadProcessId(window, out var process);
                if (process == me && IsWindowVisible(window) && SetWindowDisplayAffinity(window, ExcludeFromCapture))
                    this.windows.Add(window);
                return true;
            }, IntPtr.Zero);
        }

        public void Dispose()
        {
            foreach (var window in this.windows)
                SetWindowDisplayAffinity(window, AffinityNone);
            this.windows.Clear();
        }
    }

    /// <summary>A Shiny.ScreenRecorder recording, as the Capture tab sees one, that lets Notcho back into captures when it ends.</summary>
    sealed class ShinyCaptureRecording : ICaptureRecording
    {
        readonly IScreenRecording session;
        readonly HiddenFromCapture hidden;
        Task? stopping;

        public ShinyCaptureRecording(IScreenRecording session, HiddenFromCapture hidden)
        {
            this.session = session;
            this.hidden = hidden;
            session.Faulted += (_, e) => this.Ended?.Invoke(this, e.Reason switch
            {
                ScreenRecordingFaultReason.RevokedByUser => null,
                ScreenRecordingFaultReason.TargetLost => L.TargetLost,
                _ => e.Exception?.Message ?? L.RecordingStopped
            });
        }

        public TimeSpan Elapsed => this.session.Elapsed;

        public event EventHandler<string?>? Ended;

        public Task StopAsync() => this.stopping ??= this.StopOnceAsync();

        async Task StopOnceAsync()
        {
            try
            {
                await this.session.Stop(CancellationToken.None);
            }
            finally
            {
                this.hidden.Dispose();
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Win32
    // ---------------------------------------------------------------------------------------------

    const uint SourceCopy = 0x00CC0020;
    const uint CaptureBlt = 0x40000000;
    const uint RenderFullContent = 2;
    const int ExtendedFrameBounds = 9;
    const uint ExcludeFromCapture = 0x11;
    const uint AffinityNone = 0;
    const uint MonitorPrimary = 1;
    const int CursorShowing = 1;
    const uint DrawNormal = 3;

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
    struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct CursorInfo
    {
        public int Size;
        public int Flags;
        public IntPtr Cursor;
        public Point Position;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct IconInfo
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool IsIcon;
        public int HotspotX;
        public int HotspotY;
        public IntPtr Mask;
        public IntPtr Color;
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

    delegate bool MonitorEnumProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);

    delegate bool WindowEnumProc(IntPtr window, IntPtr data);

    [DllImport("user32.dll")]
    static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    static extern bool EnumWindows(WindowEnumProc callback, IntPtr data);

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr window, out Rect rect);

    [DllImport("user32.dll")]
    static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);

    [DllImport("user32.dll")]
    static extern bool GetCursorInfo(ref CursorInfo info);

    [DllImport("user32.dll")]
    static extern bool GetIconInfo(IntPtr icon, out IconInfo info);

    [DllImport("user32.dll")]
    static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int width, int height, uint step, IntPtr brush, uint flags);

    [DllImport("user32.dll")]
    static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    static extern int ReleaseDC(IntPtr window, IntPtr dc);

    [DllImport("gdi32.dll")]
    static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);

    [DllImport("gdi32.dll")]
    static extern IntPtr SelectObject(IntPtr dc, IntPtr gdiObject);

    [DllImport("gdi32.dll")]
    static extern bool BitBlt(IntPtr destination, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, uint operation);

    [DllImport("gdi32.dll")]
    static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, [Out] byte[] bits, ref BitmapInfoHeader info, uint usage);

    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr gdiObject);

    [DllImport("gdi32.dll")]
    static extern bool DeleteDC(IntPtr dc);

    [DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Rect value, int size);
}
