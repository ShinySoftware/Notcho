using System.Runtime.InteropServices;
using AppKit;
using CoreGraphics;
using Foundation;
using ImageIO;
using ObjCRuntime;
using ScreenCaptureKit;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// The screen as the Assistant sees it on a Mac: the window in front (another app's, front to back as the window server
/// lists them, so Notcho's own panel being in front doesn't count) and a ScreenCaptureKit screenshot of its display,
/// made at most <see cref="ScreenMap.LongSide"/> pixels on its long side by the capture itself and written as a JPEG in
/// memory. Notcho's own windows (the notch, the panel, the highlight, the marks) are left out by the content filter, as
/// Capture leaves them out. Nothing is saved.
/// </summary>
/// <remarks>
/// Screen Recording is Capture's permission, asked by Capture's own ask (<see cref="IScreenCapture"/>), so allowing it
/// once does for both. Without it the window server gives windows without their titles, and ScreenCaptureKit nothing.
/// </remarks>
[Singleton]
sealed class MacScreenFeed(IEnumerable<IScreenCapture> captures) : IScreenFeed
{
    /// <summary>How much a JPEG gives up for size: enough to read a window's text.</summary>
    const float Quality = 0.72f;

    readonly IScreenCapture? capture = captures.FirstOrDefault();

    public CapturePermission Permission => this.capture?.Permission ?? CapturePermission.Denied;

    public Task<bool> RequestPermissionAsync() => this.capture?.RequestPermissionAsync() ?? Task.FromResult(false);

    public async Task<ScreenFrame> LookAsync(IReadOnlyCollection<string> hiddenApps, CancellationToken cancellationToken)
    {
        var (displays, pointer) = OnMain(Displays);
        if (displays.Count == 0)
            throw new InvalidOperationException("There's no display to look at.");
        var window = FrontWindow(hiddenApps);
        var display = (window != null ? ScreenMap.DisplayOf(displays, window.Frame) : null) ?? displays[0];
        var size = ScreenMap.PictureSize(display);

        using var content = await SCShareableContent.GetShareableContentAsync(false, true);
        cancellationToken.ThrowIfCancellationRequested();
        var shown = content.Displays.FirstOrDefault(d => d.DisplayId.ToString() == display.Id) ?? content.Displays.FirstOrDefault()
            ?? throw new InvalidOperationException("There's no display to look at.");
        // Notcho's own windows, and those of the apps the person keeps from the Assistant.
        var mine = content.Applications
            .Where(a => a.ProcessId == Environment.ProcessId || hiddenApps.Contains(a.ApplicationName ?? "", StringComparer.OrdinalIgnoreCase))
            .ToArray();
        using var filter = new SCContentFilter(shown, mine, [], SCContentFilterOption.Exclude);
        using var config = new SCStreamConfiguration
        {
            ShowsCursor = false,
            Width = (nuint)size.Width,
            Height = (nuint)size.Height,
            ScalesToFit = true,
            CaptureResolution = SCCaptureResolutionType.Automatic
        };
        using var image = await SCScreenshotManager.CaptureImageAsync(filter, config);
        cancellationToken.ThrowIfCancellationRequested();
        var jpeg = Jpeg(image);
        return new ScreenFrame(jpeg, (int)image.Width, (int)image.Height, display, window, pointer);
    }

    /// <summary>
    /// Every display at its place on the desktop, from the primary display's top-left, y down, the primary first; and the
    /// pointer, measured the same way. AppKit's screens are read on the main thread.
    /// </summary>
    static (IReadOnlyList<ScreenDisplay> Displays, DrawPoint? Pointer) Displays()
    {
        var screens = NSScreen.Screens;
        if (screens.Length == 0)
            return ([], null);
        var primaryHeight = screens[0].Frame.Height;
        var displays = screens
            .Select(s => new ScreenDisplay(
                MacScreenCapture.DisplayId(s).ToString(),
                new CaptureRect(s.Frame.X, primaryHeight - s.Frame.Bottom, s.Frame.Width, s.Frame.Height),
                s.BackingScaleFactor))
            .ToList();
        var mouse = NSEvent.CurrentMouseLocation;
        return (displays, new DrawPoint(mouse.X, primaryHeight - mouse.Y));
    }

    /// <summary>The picture as a JPEG, in memory.</summary>
    static byte[] Jpeg(CGImage image)
    {
        using var data = new NSMutableData();
        using (var destination = CGImageDestination.Create(data, "public.jpeg", 1) ?? throw new IOException("The picture of the screen couldn't be made."))
        {
            destination.AddImage(image, new CGImageDestinationOptions { LossyCompressionQuality = Quality });
            if (!destination.Close())
                throw new IOException("The picture of the screen couldn't be made.");
        }
        return data.ToArray();
    }

    // ---------------------------------------------------------------------------------------------
    // The window in front
    // ---------------------------------------------------------------------------------------------

    const uint OnScreenOnly = 1;
    const uint ExcludeDesktopElements = 16;
    static readonly NSString OwnerPidKey = new("kCGWindowOwnerPID");
    static readonly NSString OwnerNameKey = new("kCGWindowOwnerName");
    static readonly NSString NameKey = new("kCGWindowName");
    static readonly NSString LayerKey = new("kCGWindowLayer");
    static readonly NSString BoundsKey = new("kCGWindowBounds");
    static readonly NSString AlphaKey = new("kCGWindowAlpha");

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    static extern IntPtr CGWindowListCopyWindowInfo(uint option, uint relativeToWindow);

    /// <summary>
    /// The front-most ordinary window of another app (the window server lists them front to back), with its frame from the
    /// primary display's top-left; null when there's none.
    /// </summary>
    static ScreenWindow? FrontWindow(IReadOnlyCollection<string> hiddenApps)
    {
        var handle = CGWindowListCopyWindowInfo(OnScreenOnly | ExcludeDesktopElements, 0);
        if (handle == IntPtr.Zero)
            return null;
        using var list = Runtime.GetNSObject<NSArray>(handle, owns: true);
        if (list == null)
            return null;
        var me = Environment.ProcessId;
        return Enumerable.Range(0, (int)list.Count)
            .Select(i => list.GetItem<NSDictionary>((nuint)i))
            .OfType<NSDictionary>()
            .Select(Read)
            .OfType<(ScreenWindow Window, int Layer, double Alpha)>()
            .Where(w => w.Window.ProcessId != me && w.Layer == 0 && w.Alpha > 0 && w.Window.Frame.Width >= 24 && w.Window.Frame.Height >= 24)
            .Where(w => !hiddenApps.Contains(w.Window.App, StringComparer.OrdinalIgnoreCase))
            .Select(w => w.Window)
            .FirstOrDefault();
    }

    static (ScreenWindow Window, int Layer, double Alpha)? Read(NSDictionary entry)
    {
        if (entry[BoundsKey] is not NSDictionary boundsEntry || !CGRect.TryParse(boundsEntry, out var bounds))
            return null;
        var title = entry[NameKey]?.ToString();
        var window = new ScreenWindow(
            entry[OwnerNameKey]?.ToString() ?? "",
            (entry[OwnerPidKey] as NSNumber)?.Int32Value ?? 0,
            new CaptureRect(bounds.X, bounds.Y, bounds.Width, bounds.Height),
            String.IsNullOrWhiteSpace(title) ? null : title);
        return (window, (entry[LayerKey] as NSNumber)?.Int32Value ?? -1, (entry[AlphaKey] as NSNumber)?.DoubleValue ?? 1);
    }

    /// <summary>Runs on the main thread, now: AppKit's screens can't be read from any other.</summary>
    static T OnMain<T>(Func<T> read)
    {
        if (NSThread.IsMain)
            return read();
        var result = default(T)!;
        NSApplication.SharedApplication.InvokeOnMainThread(() => result = read());
        return result;
    }
}
