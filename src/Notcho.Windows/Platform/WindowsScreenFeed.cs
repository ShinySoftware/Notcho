using System.Diagnostics;
using System.Runtime.InteropServices;
using Notcho.Platform;
using SkiaSharp;

namespace Notcho.Windows;

/// <summary>
/// The screen as the Assistant sees it on Windows: the window in front (another app's: the foreground window, or the
/// first ordinary one down the z-order when Notcho's is in front), and its monitor copied off the screen with GDI, as
/// Capture's screenshots are, with Notcho's own windows left out (<see cref="WindowsScreenCapture.HiddenFromCapture"/>;
/// the highlight and the edge light leave themselves out), made at most <see cref="ScreenMap.LongSide"/> pixels on its
/// long side and written as a JPEG in memory. Nothing is saved.
/// </summary>
/// <remarks>
/// Read per-monitor DPI aware, so every rectangle is in physical pixels; the desktop's points are each monitor's pixels
/// over its own scale (its DPI over 96), as Draw's overlay measures a phone's points. Windows asks no permission to see
/// the screen. Every call into Windows is a <c>LibraryImport</c> with blittable arguments and function pointers, so
/// NativeAOT needs no marshalling stubs.
/// </remarks>
[Singleton]
sealed unsafe partial class WindowsScreenFeed : IScreenFeed
{
    /// <summary>How much a JPEG gives up for size (0 to 100): enough to read a window's text.</summary>
    const int Quality = 72;

    public CapturePermission Permission => CapturePermission.Granted;

    public Task<bool> RequestPermissionAsync() => Task.FromResult(true);

    public Task<ScreenFrame> LookAsync(IReadOnlyCollection<string> hiddenApps, CancellationToken cancellationToken)
        => Task.Run(() => Look(hiddenApps, cancellationToken), cancellationToken);

    static ScreenFrame Look(IReadOnlyCollection<string> hiddenApps, CancellationToken cancellationToken)
    {
        var previous = SetThreadDpiAwarenessContext(PerMonitorAwareV2);
        try
        {
            var monitors = Monitors();
            if (monitors.Count == 0)
                throw new InvalidOperationException("There's no display to look at.");
            var displays = monitors.Select(m => m.Display).ToList();
            var window = FrontWindow(monitors, hiddenApps);
            var display = (window != null ? ScreenMap.DisplayOf(displays, window.Frame) : null) ?? monitors.First(m => m.Primary).Display;
            var monitor = monitors.First(m => m.Display == display);
            var size = ScreenMap.PictureSize(display);
            cancellationToken.ThrowIfCancellationRequested();

            byte[] jpeg;
            using (var hidden = new WindowsScreenCapture.HiddenFromCapture())
            using (var whole = ScreenBitmap(monitor.Bounds))
            {
                Blank(whole, monitor.Bounds, hiddenApps);
                using var small = whole.Resize(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Opaque), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                using var data = (small ?? whole).Encode(SKEncodedImageFormat.Jpeg, Quality);
                jpeg = data.ToArray();
            }
            return new ScreenFrame(jpeg, size.Width, size.Height, display, window, Pointer(monitors));
        }
        finally
        {
            SetThreadDpiAwarenessContext(previous);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Monitors
    // ---------------------------------------------------------------------------------------------

    /// <summary>A monitor: its handle, its bounds in pixels, whether it's the main one, and as the screen tools see it.</summary>
    internal sealed record Monitor(IntPtr Handle, Rect Bounds, bool Primary, ScreenDisplay Display);

    internal static List<Monitor> Monitors()
    {
        var found = new List<Monitor>();
        var handle = GCHandle.Alloc(found);
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, &OnMonitor, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }
        return found.OrderByDescending(m => m.Primary).ToList();
    }

    [UnmanagedCallersOnly]
    static int OnMonitor(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data)
    {
        try
        {
            var monitors = (List<Monitor>)GCHandle.FromIntPtr(data).Target!;
            var info = new MonitorInfoEx { Size = sizeof(MonitorInfoEx) };
            if (GetMonitorInfo(monitor, ref info))
            {
                var scale = GetDpiForMonitor(monitor, EffectiveDpi, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1;
                var b = info.Monitor;
                var frame = new CaptureRect(b.Left / scale, b.Top / scale, (b.Right - b.Left) / scale, (b.Bottom - b.Top) / scale);
                var device = new string((char*)info.Device);
                monitors.Add(new Monitor(monitor, b, (info.Flags & MonitorInfoPrimary) != 0, new ScreenDisplay(device, frame, scale)));
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Screen feed: {ex}");
        }
        return 1;
    }

    /// <summary>A point in pixels, in the desktop's points: over the scale of the monitor it's on.</summary>
    internal static DrawPoint ToDesktop(List<Monitor> monitors, int x, int y)
    {
        var on = monitors.FirstOrDefault(m => x >= m.Bounds.Left && x < m.Bounds.Right && y >= m.Bounds.Top && y < m.Bounds.Bottom) ?? monitors[0];
        return new DrawPoint(x / on.Display.Scale, y / on.Display.Scale);
    }

    static DrawPoint? Pointer(List<Monitor> monitors)
        => GetCursorPos(out var point) ? ToDesktop(monitors, point.X, point.Y) : null;

    // ---------------------------------------------------------------------------------------------
    // The window in front
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The window the person is working in: the foreground window when it's another app's ordinary window, else the first
    /// such window down the z-order (Notcho's panel may be in front while they type to the Assistant); null when there's none.
    /// </summary>
    static ScreenWindow? FrontWindow(List<Monitor> monitors, IReadOnlyCollection<string> hiddenApps)
    {
        var foreground = GetForegroundWindow();
        var window = IsOrdinary(foreground) && !IsHidden(foreground, hiddenApps) ? foreground : IntPtr.Zero;
        var next = GetTopWindow(IntPtr.Zero);
        while (window == IntPtr.Zero && next != IntPtr.Zero)
        {
            if (IsOrdinary(next) && !IsHidden(next, hiddenApps))
                window = next;
            next = GetWindow(next, NextWindow);
        }
        if (window == IntPtr.Zero)
            return null;

        GetWindowRect(window, out var outer);
        var bounds = DwmGetWindowAttribute(window, ExtendedFrameBounds, out var visible, sizeof(Rect)) == 0 ? visible : outer;
        var from = ToDesktop(monitors, bounds.Left, bounds.Top);
        var to = ToDesktop(monitors, bounds.Right - 1, bounds.Bottom - 1);
        GetWindowThreadProcessId(window, out var process);
        return new ScreenWindow(AppName((int)process), (int)process, new CaptureRect(from.X, from.Y, to.X - from.X, to.Y - from.Y), Title(window));
    }

    /// <summary>Another app's window that a person works in: shown, not minimised, not cloaked, not a tool window, and of some size.</summary>
    /// <summary>Whether a window is one of an app the person keeps from the Assistant, by the app's name.</summary>
    static bool IsHidden(IntPtr window, IReadOnlyCollection<string> hiddenApps)
    {
        if (hiddenApps.Count == 0)
            return false;
        GetWindowThreadProcessId(window, out var process);
        return hiddenApps.Contains(AppName((int)process), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The picture with every window of the apps kept from the Assistant painted over, where they are on this monitor,
    /// covered parts too (more hidden rather than less).
    /// </summary>
    static void Blank(SKBitmap picture, Rect monitor, IReadOnlyCollection<string> hiddenApps)
    {
        if (hiddenApps.Count == 0)
            return;
        using var canvas = new SKCanvas(picture);
        using var paint = new SKPaint { Color = new SKColor(40, 40, 44) };
        var next = GetTopWindow(IntPtr.Zero);
        while (next != IntPtr.Zero)
        {
            if (IsOrdinary(next) && IsHidden(next, hiddenApps))
            {
                GetWindowRect(next, out var rect);
                canvas.DrawRect(new SKRect(rect.Left - monitor.Left, rect.Top - monitor.Top, rect.Right - monitor.Left, rect.Bottom - monitor.Top), paint);
            }
            next = GetWindow(next, NextWindow);
        }
        canvas.Flush();
    }

    internal static bool IsOrdinary(IntPtr window)
    {
        if (window == IntPtr.Zero || !IsWindowVisible(window) || IsIconic(window))
            return false;
        GetWindowThreadProcessId(window, out var process);
        if (process == (uint)Environment.ProcessId)
            return false;
        if ((GetWindowLongPtr(window, ExStyleIndex) & ExToolWindow) != 0)
            return false;
        if (DwmGetWindowFlag(window, Cloaked, out var cloaked, sizeof(int)) == 0 && cloaked != 0)
            return false;
        GetWindowRect(window, out var rect);
        return rect.Right - rect.Left >= 24 && rect.Bottom - rect.Top >= 24 && GetWindowTextLength(window) > 0;
    }

    static string? Title(IntPtr window)
    {
        var length = GetWindowTextLength(window);
        if (length <= 0)
            return null;
        var buffer = new char[length + 1];
        fixed (char* text = buffer)
        {
            var read = GetWindowText(window, text, buffer.Length);
            return read > 0 ? new string(text, 0, read) : null;
        }
    }

    /// <summary>What the app calls itself (its file's description), else its process's name.</summary>
    internal static string AppName(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            try
            {
                var described = process.MainModule?.FileVersionInfo.FileDescription;
                if (!String.IsNullOrWhiteSpace(described))
                    return described;
            }
            catch (Exception)
            {
                // An elevated process won't open its modules to us: its name does.
            }
            return process.ProcessName;
        }
        catch (Exception)
        {
            return "";
        }
    }

    // ---------------------------------------------------------------------------------------------
    // GDI
    // ---------------------------------------------------------------------------------------------

    /// <summary>A part of the screen, in physical pixels, as a bitmap of its own.</summary>
    static SKBitmap ScreenBitmap(Rect bounds)
    {
        var width = bounds.Right - bounds.Left;
        var height = bounds.Bottom - bounds.Top;
        var screen = GetDC(IntPtr.Zero);
        var memory = CreateCompatibleDC(screen);
        var header = new BitmapInfoHeader
        {
            Size = sizeof(BitmapInfoHeader),
            Width = width,
            // Negative: rows top to bottom, as Skia has them.
            Height = -height,
            Planes = 1,
            BitCount = 32
        };
        var bitmap = CreateDIBSection(screen, in header, 0, out var bits, IntPtr.Zero, 0);
        var old = SelectObject(memory, bitmap);
        try
        {
            if (!BitBlt(memory, 0, 0, width, height, screen, bounds.Left, bounds.Top, SourceCopy | CaptureBlt))
                throw new IOException("The screen couldn't be read.");
            var image = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
            Buffer.MemoryCopy((void*)bits, (void*)image.GetPixels(), (long)width * height * 4, (long)width * height * 4);
            return image;
        }
        finally
        {
            SelectObject(memory, old);
            DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Win32
    // ---------------------------------------------------------------------------------------------

    const uint MonitorInfoPrimary = 1;
    const int EffectiveDpi = 0;
    const uint SourceCopy = 0x00CC0020;
    const uint CaptureBlt = 0x40000000;
    internal const uint NextWindow = 2;
    const int ExStyleIndex = -20;
    const long ExToolWindow = 0x00000080;
    const int ExtendedFrameBounds = 9;
    const int Cloaked = 14;
    internal static readonly IntPtr PerMonitorAwareV2 = -4;

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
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

    [LibraryImport("user32.dll")]
    internal static partial IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, delegate* unmanaged<IntPtr, IntPtr, IntPtr, IntPtr, int> callback, IntPtr data);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out Point point);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetTopWindow(IntPtr parent);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetWindow(IntPtr window, uint command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(IntPtr window);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial long GetWindowLongPtr(IntPtr window, int index);

    [LibraryImport("user32.dll")]
    internal static partial uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr window, out Rect rect);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextLengthW")]
    private static partial int GetWindowTextLength(IntPtr window);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW")]
    private static partial int GetWindowText(IntPtr window, char* text, int most);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(IntPtr window, int attribute, out Rect value, int size);

    [LibraryImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static partial int DwmGetWindowFlag(IntPtr window, int attribute, out int value, int size);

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
    private static partial bool BitBlt(IntPtr destination, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, uint operation);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(IntPtr gdiObject);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(IntPtr dc);
}
