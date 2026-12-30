using System.Runtime.InteropServices;
using AppKit;
using AVFoundation;
using CoreGraphics;
using CoreMedia;
using Foundation;
using ImageIO;
using ScreenCaptureKit;
using Vision;
using Shiny;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.MacOS;

/// <summary>
/// Screenshots and recordings with ScreenCaptureKit. Notcho's own windows (the notch, Settings) are left out of every
/// capture by its content filter, so nothing of the notch is ever in the shot, and an area is cropped by the stream
/// itself (its source rectangle) rather than afterwards.
/// </summary>
/// <remarks>
/// <para>
/// Not Shiny.ScreenRecorder, which records a whole display or window but can't crop to an area or leave the app's own
/// windows out; both are a line each of ScreenCaptureKit, which it's built on anyway. Screenshots are
/// <see cref="SCScreenshotManager"/> (macOS 14), recordings an <see cref="SCStream"/> written by AVAssetWriter
/// (<see cref="MacCaptureRecording"/>), which works from macOS 14 where SCRecordingOutput needs 15.
/// </para>
/// <para>
/// The Screen Recording permission covers system audio too. macOS only applies a new grant once the app is opened
/// again, which the tab says.
/// </para>
/// </remarks>
[Singleton]
sealed class MacScreenCapture : IScreenCapture
{
    const string CoreGraphicsLibrary = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    /// <summary>Set once the system's prompt has been shown, so a refusal reads as one rather than "not asked yet".</summary>
    const string AskedKey = "CapturePermissionAsked";

    [DllImport(CoreGraphicsLibrary)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool CGPreflightScreenCaptureAccess();

    [DllImport(CoreGraphicsLibrary)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool CGRequestScreenCaptureAccess();

    readonly MacScreenCaptureLocalized l;
    readonly RecordingControlsLocalized controlsL;
    /// <summary>The screen held still for the area being picked, from <see cref="FreezeAsync"/> until it's let go.</summary>
    MacFrozenScreen? frozen;

    public MacScreenCapture(Notcho.MacOS.MacScreenCaptureLocalized l, Notcho.MacOS.RecordingControlsLocalized controlsL)
    {
        this.l = l;
        this.controlsL = controlsL;
    }

    public bool Supports(CaptureMode mode, CaptureScope scope) => true;

    public CaptureExtras Extras(CaptureMode mode) => mode == CaptureMode.Screenshot
        ? CaptureExtras.Cursor
        // ScreenCaptureKit records the microphone itself from macOS 15; before that it would take a capture session of its own.
        : CaptureExtras.Cursor | CaptureExtras.SystemAudio | (OperatingSystem.IsMacOSVersionAtLeast(15) ? CaptureExtras.Microphone : CaptureExtras.None);

    public string? Note => null;

    /// <summary>
    /// On screen, as macOS's own ⇧⌘4 then Space does: the window under the pointer lights up and a click takes it. What
    /// you see is what you get, untitled windows and all, where a list would need every window's title and icon.
    /// </summary>
    public bool ChoosesWindowsOnScreen => true;

    /// <summary>The window server's front-most window of another app (Notcho's own panel being in front doesn't count).</summary>
    public Task<CaptureWindow?> FrontWindowAsync()
        => Task.FromResult(CaptureOverlay.FrontWindow() is { } front ? new CaptureWindow(front.Id.ToString(), front.Name, null) : null);

    public CapturePermission Permission => CGPreflightScreenCaptureAccess()
        ? CapturePermission.Granted
        : NSUserDefaults.StandardUserDefaults.BoolForKey(AskedKey) ? CapturePermission.Denied : CapturePermission.NotDetermined;

    public Task<bool> RequestPermissionAsync()
    {
        if (CGPreflightScreenCaptureAccess())
            return Task.FromResult(true);
        NSUserDefaults.StandardUserDefaults.SetBool(true, AskedKey);
        // Shows the system's prompt the first time, and nothing after; either way it answers at once, with the grant as it stands.
        return Task.FromResult(CGRequestScreenCaptureAccess());
    }

    public string? PermissionSettingsName => OperatingSystem.IsMacOSVersionAtLeast(15)
        ? this.l.ScreenAndAudioSettings
        : this.l.ScreenRecordingSettings;

    public bool OpenPermissionSettings()
        => NSWorkspace.SharedWorkspace.OpenUrl(new NSUrl("x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture"));

    public IReadOnlyList<CaptureDisplay> Displays
    {
        get
        {
            IReadOnlyList<CaptureDisplay> displays = [];
            OnMain(() => displays = NSScreen.Screens
                .Select((screen, i) => new CaptureDisplay(DisplayId(screen).ToString(), screen.LocalizedName, i == 0))
                .ToList());
            return displays;
        }
    }

    /// <summary>The folder ⇧⌘3 saves to: <c>defaults read com.apple.screencapture location</c>, when it's been changed.</summary>
    public string? SystemFolder
    {
        get
        {
            using var domain = NSUserDefaults.StandardUserDefaults.PersistentDomainForName("com.apple.screencapture");
            return domain?["location"]?.ToString();
        }
    }

    /// <summary>QuickTime's own: H.264 in a QuickTime movie, as macOS's screen recordings are.</summary>
    public string MovieExtension => ".mov";

    /// <summary>On the main thread, wherever it was asked from: the overlays and the screens are AppKit's.</summary>
    public Task<CaptureTarget?> ChooseAsync(CaptureScope scope, string? displayId, CancellationToken cancellationToken)
    {
        if (NSThread.IsMain)
            return this.Choose(scope, displayId, cancellationToken);

        var chosen = new TaskCompletionSource<CaptureTarget?>(TaskCreationOptions.RunContinuationsAsynchronously);
        NSApplication.SharedApplication.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                chosen.TrySetResult(await this.Choose(scope, displayId, cancellationToken));
            }
            catch (Exception ex)
            {
                chosen.TrySetException(ex);
            }
        });
        return chosen.Task;
    }

    /// <summary>The pick held on screen, lit, until it's clicked (on the main thread, as the overlays are AppKit's).</summary>
    public Task<CaptureConfirm> ConfirmAsync(CaptureTarget target, CancellationToken cancellationToken)
    {
        var answer = new TaskCompletionSource<CaptureConfirm>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Run() => _ = this.ConfirmOnMain(target, answer, cancellationToken);
        if (NSThread.IsMain)
            Run();
        else
            NSApplication.SharedApplication.BeginInvokeOnMainThread(Run);
        return answer.Task;
    }

    async Task ConfirmOnMain(CaptureTarget target, TaskCompletionSource<CaptureConfirm> answer, CancellationToken cancellationToken)
    {
        try
        {
            // A window that has gone since it was picked can't be held: it's picked again.
            var frame = CaptureOverlay.GlobalFrame(target);
            answer.TrySetResult(frame is { } held ? await CaptureOverlay.ConfirmAsync(held, this.frozen, cancellationToken) : CaptureConfirm.Again);
        }
        catch (Exception ex)
        {
            answer.TrySetException(ex);
        }
    }

    public IRecordingControls? ShowRecordingControls(CaptureTarget target)
    {
        RecordingControls? controls = null;
        OnMain(() => controls = new RecordingControls(CaptureOverlay.GlobalFrame(target), this.controlsL));
        return controls;
    }

    async Task<CaptureTarget?> Choose(CaptureScope scope, string? displayId, CancellationToken cancellationToken)
    {
        switch (scope)
        {
            case CaptureScope.Area:
                var area = await CaptureOverlay.PickAreaAsync(this.frozen, cancellationToken);
                return area is { } a ? new CaptureTarget(CaptureScope.Area, DisplayId(a.Screen).ToString(), a.Rect, Name: CaptureGeometry.SizeLabel(a.Rect)) : null;

            case CaptureScope.Window:
                var window = await CaptureOverlay.PickWindowAsync(cancellationToken);
                return window is { } w ? new CaptureTarget(CaptureScope.Window, WindowId: w.Id.ToString(), Name: w.Name) : null;

            default:
                var screen = NSScreen.Screens.FirstOrDefault(s => DisplayId(s).ToString() == displayId) ?? NSScreen.Screens.FirstOrDefault();
                return new CaptureTarget(CaptureScope.Screen, screen != null ? DisplayId(screen).ToString() : displayId, Name: screen?.LocalizedName);
        }
    }

    public async Task ScreenshotAsync(CaptureTarget target, CaptureSettings settings, string path, CancellationToken cancellationToken)
    {
        using var image = await this.PictureAsync(target, settings.ShowCursor, cancellationToken);
        this.SavePng(image, path);
    }

    /// <summary>
    /// A picture of the target in memory, at its pixels, without Notcho's own windows: an area cut from the screen held
    /// still while it was picked, where it was; else taken now.
    /// </summary>
    async Task<CGImage> PictureAsync(CaptureTarget target, bool cursor, CancellationToken cancellationToken)
    {
        if (this.frozen?.Crop(target) is { } cut)
            return cut;
        var (filter, source, pixels) = await this.FilterAsync(target, video: false);
        using (filter)
        using (var config = new SCStreamConfiguration
        {
            ShowsCursor = cursor,
            Width = (nuint)pixels.Width,
            Height = (nuint)pixels.Height,
            CaptureResolution = SCCaptureResolutionType.Best
        })
        {
            if (source is { } rect)
                config.SourceRect = rect;
            cancellationToken.ThrowIfCancellationRequested();
            return await SCScreenshotManager.CaptureImageAsync(filter, config);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Text and colours
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Vision's text recognition on a picture of the target taken in memory (never saved, without the pointer): the
    /// accurate recogniser, with its language correction, finding the language itself. Its runs come back in no
    /// promised order, so they're put into lines by <see cref="RecognisedText"/>.
    /// </summary>
    public async Task<string> RecogniseTextAsync(CaptureTarget target, CancellationToken cancellationToken)
    {
        using var image = await this.PictureAsync(target, cursor: false, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        // Vision does its work on the calling thread, for as long as it takes: not the main thread's.
        return await Task.Run(() => Recognise(image), cancellationToken);
    }

    public bool ReadsFileText => true;

    /// <summary>
    /// The same recogniser on a picture file (a page photographed on a phone), read with ImageIO and turned the way its
    /// orientation says, so a photo taken sideways reads as it was held.
    /// </summary>
    public Task<string> RecogniseFileTextAsync(string path, CancellationToken cancellationToken) => Task.Run(() =>
    {
        using var url = NSUrl.FromFilename(path);
        using var source = CGImageSource.FromUrl(url) ?? throw new IOException(path);
        using var image = source.CreateImage(0, new CGImageOptions()) ?? throw new IOException(path);
        cancellationToken.ThrowIfCancellationRequested();
        return Recognise(image, OrientationOf(source));
    }, cancellationToken);

    /// <summary>The picture's EXIF orientation, up when it has none.</summary>
    static CGImagePropertyOrientation OrientationOf(CGImageSource source)
    {
        using var properties = source.CopyProperties((NSDictionary?)null, 0);
        var value = properties?[ImageIO.CGImageProperties.Orientation] as NSNumber;
        var orientation = value?.Int32Value ?? 1;
        return orientation is >= 1 and <= 8 ? (CGImagePropertyOrientation)orientation : CGImagePropertyOrientation.Up;
    }

    static string Recognise(CGImage image, CGImagePropertyOrientation orientation = CGImagePropertyOrientation.Up)
    {
        using var request = new VNRecognizeTextRequest((VNRequestCompletionHandler?)null)
        {
            RecognitionLevel = VNRequestTextRecognitionLevel.Accurate,
            UsesLanguageCorrection = true,
            AutomaticallyDetectsLanguage = true
        };
        using var handler = new VNImageRequestHandler(image, orientation, new NSDictionary());
        if (!handler.Perform([request], out var error))
            throw new InvalidOperationException(error?.LocalizedDescription);

        // Vision's boxes are of the picture turned upright: a quarter turn (orientations 5 to 8) swaps its sides.
        var turned = orientation >= CGImagePropertyOrientation.LeftMirrored;
        var width = (double)(turned ? image.Height : image.Width);
        var height = (double)(turned ? image.Width : image.Height);
        // Vision's boxes are 0 to 1 from the bottom-left: in pixels from the top-left, as the runs are.
        var runs = (request.Results ?? [])
            .Select(o => (Box: o.BoundingBox, Text: o.TopCandidates(1).FirstOrDefault()?.String))
            .Where(o => !String.IsNullOrWhiteSpace(o.Text))
            .Select(o => new TextRun(o.Text!, o.Box.X * width, (1 - o.Box.Bottom) * height, o.Box.Width * width, o.Box.Height * height));
        return RecognisedText.Join(runs);
    }

    // ---------------------------------------------------------------------------------------------
    // Freezing
    // ---------------------------------------------------------------------------------------------

    public bool CanFreeze => true;

    /// <summary>
    /// Every display's picture now (<see cref="DisplayPicturesAsync"/>), before any overlay is on screen, held until the
    /// handle is let go. Screen Recording is asked for first, as for any capture, by the Capture service.
    /// </summary>
    public async Task<IFrozenScreen?> FreezeAsync(CaptureSettings settings, CancellationToken cancellationToken)
    {
        var pictures = await DisplayPicturesAsync(settings.ShowCursor, cancellationToken);
        MacFrozenScreen? held = null;
        held = new MacFrozenScreen(pictures, () => Interlocked.CompareExchange(ref this.frozen, null, held));
        this.frozen?.Dispose();
        this.frozen = held;
        return held;
    }

    public bool CanPickColour => true;

    /// <summary>
    /// A picture of every display first, at its own pixels and without Notcho's windows, then the picker over them all
    /// (<see cref="ColourPicker"/>), on the main thread.
    /// </summary>
    public async Task<ScreenColour?> PickColourAsync(CancellationToken cancellationToken)
    {
        var displays = (await DisplayPicturesAsync(cursor: false, cancellationToken))
            .Select(d => new ColourPicker.Display(d.Id, d.Image))
            .ToList();
        try
        {
            var picked = new TaskCompletionSource<ScreenColour?>(TaskCreationOptions.RunContinuationsAsynchronously);
            void Run() => _ = PickOnMain(displays, picked, cancellationToken);
            if (NSThread.IsMain)
                Run();
            else
                NSApplication.SharedApplication.BeginInvokeOnMainThread(Run);
            return await picked.Task;
        }
        finally
        {
            foreach (var display in displays)
                display.Image.Dispose();
        }
    }

    static async Task PickOnMain(IReadOnlyList<ColourPicker.Display> displays, TaskCompletionSource<ScreenColour?> picked, CancellationToken cancellationToken)
    {
        try
        {
            picked.TrySetResult(await ColourPicker.PickAsync(displays, cancellationToken));
        }
        catch (OperationCanceledException)
        {
            picked.TrySetCanceled(cancellationToken);
        }
        catch (Exception ex)
        {
            picked.TrySetException(ex);
        }
    }

    /// <summary>
    /// Every display's picture, at its pixels (2 a point on a Retina display), without Notcho's windows, and the pointer
    /// only when <paramref name="cursor"/> asks for it.
    /// </summary>
    static async Task<IReadOnlyList<DisplayPicture>> DisplayPicturesAsync(bool cursor, CancellationToken cancellationToken)
    {
        using var content = await SCShareableContent.GetShareableContentAsync(false, true);
        var mine = content.Applications.Where(a => a.ProcessId == Environment.ProcessId).ToArray();
        var pictures = new List<DisplayPicture>();
        foreach (var display in content.Displays)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var filter = new SCContentFilter(display, mine, [], SCContentFilterOption.Exclude);
            using var shown = SCShareableContent.GetInfo(filter);
            var pixels = CaptureGeometry.Pixels(new CaptureRect(0, 0, display.Frame.Width, display.Frame.Height), shown.PointPixelScale);
            using var config = new SCStreamConfiguration
            {
                ShowsCursor = cursor,
                Width = (nuint)pixels.Width,
                Height = (nuint)pixels.Height,
                CaptureResolution = SCCaptureResolutionType.Best
            };
            var image = await SCScreenshotManager.CaptureImageAsync(filter, config);
            pictures.Add(new DisplayPicture(display.DisplayId, image, display.Frame.Size));
        }
        return pictures;
    }

    public async Task<ICaptureRecording> RecordAsync(CaptureTarget target, CaptureSettings settings, string path, CancellationToken cancellationToken)
    {
        var (filter, source, pixels) = await this.FilterAsync(target, video: true);
        // The stream keeps its own reference to the filter.
        using (filter)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await MacCaptureRecording.StartAsync(filter, source, pixels, settings, path);
        }
    }

    /// <summary>
    /// What ScreenCaptureKit captures for the target, the part of it an area is cropped to (in the display's points), and
    /// the size in pixels. A display is captured without Notcho's own windows; a window alone, as it is.
    /// </summary>
    async Task<(SCContentFilter Filter, CGRect? Source, (int Width, int Height) Pixels)> FilterAsync(CaptureTarget target, bool video)
    {
        using var content = await SCShareableContent.GetShareableContentAsync(false, true);
        if (target.Scope == CaptureScope.Window)
        {
            var window = content.Windows.FirstOrDefault(w => w.WindowId.ToString() == target.WindowId)
                ?? throw new InvalidOperationException(this.l.WindowClosed);
            var single = new SCContentFilter(window);
            using var info = SCShareableContent.GetInfo(single);
            var size = new CaptureRect(0, 0, info.ContentRect.Width, info.ContentRect.Height);
            return (single, null, CaptureGeometry.Pixels(size, info.PointPixelScale, even: video));
        }

        var display = content.Displays.FirstOrDefault(d => d.DisplayId.ToString() == target.DisplayId) ?? content.Displays.FirstOrDefault()
            ?? throw new InvalidOperationException(this.l.NoDisplay);
        var mine = content.Applications.Where(a => a.ProcessId == Environment.ProcessId).ToArray();
        var filter = new SCContentFilter(display, mine, [], SCContentFilterOption.Exclude);
        using var shown = SCShareableContent.GetInfo(filter);
        var scale = shown.PointPixelScale;

        var whole = new CaptureRect(0, 0, display.Frame.Width, display.Frame.Height);
        if (target.Area is not { } area)
            return (filter, null, CaptureGeometry.Pixels(whole, scale, even: video));

        var crop = CaptureGeometry.Snap(CaptureGeometry.Clamp(area, whole), scale);
        if (!CaptureGeometry.IsArea(crop))
            throw new InvalidOperationException(this.l.AreaOffDisplay);
        return (filter, new CGRect(crop.X, crop.Y, crop.Width, crop.Height), CaptureGeometry.Pixels(crop, scale, even: video));
    }

    /// <summary>Runs on the main thread, now: AppKit's screens can't be read from any other.</summary>
    static void OnMain(Action action)
    {
        if (NSThread.IsMain)
            action();
        else
            NSApplication.SharedApplication.InvokeOnMainThread(action);
    }

    void SavePng(CGImage image, string path)
    {
        using var destination = CGImageDestination.Create(NSUrl.FromFilename(path), "public.png", 1)
            ?? throw new IOException(this.l.ScreenshotNotWritten);
        destination.AddImage(image, (NSDictionary?)null);
        if (!destination.Close())
            throw new IOException(this.l.ScreenshotNotWritten);
    }

    public static uint DisplayId(NSScreen screen)
        => screen.DeviceDescription["NSScreenNumber"] is NSNumber number ? number.UInt32Value : 0;

    // ---------------------------------------------------------------------------------------------
    // Thumbnails
    // ---------------------------------------------------------------------------------------------

    const int ThumbnailPixels = 220;

    public async Task<byte[]?> ThumbnailAsync(string path)
    {
        try
        {
            using var image = CaptureFiles.KindOf(path) == CaptureKind.Movie
                ? await MovieFrameAsync(path)
                : PictureThumbnail(path);
            if (image == null)
                return null;
            // ImageIO rather than NSBitmapImageRep, which AppKit only allows on the main thread.
            using var data = new NSMutableData();
            using (var destination = CGImageDestination.Create(data, "public.png", 1))
            {
                if (destination == null)
                    return null;
                destination.AddImage(image, (NSDictionary?)null);
                if (!destination.Close())
                    return null;
            }
            return data.ToArray();
        }
        catch (Exception)
        {
            return null;
        }
    }

    static CGImage? PictureThumbnail(string path)
    {
        using var source = CGImageSource.FromUrl(NSUrl.FromFilename(path));
        return source?.CreateThumbnail(0, new CGImageThumbnailOptions
        {
            MaxPixelSize = ThumbnailPixels,
            CreateThumbnailFromImageAlways = true,
            CreateThumbnailWithTransform = true
        });
    }

    static Task<CGImage?> MovieFrameAsync(string path)
    {
        var asset = AVUrlAsset.Create(NSUrl.FromFilename(path));
        var generator = new AVAssetImageGenerator(asset)
        {
            AppliesPreferredTrackTransform = true,
            MaximumSize = new CGSize(ThumbnailPixels, ThumbnailPixels)
        };
        var done = new TaskCompletionSource<CGImage?>(TaskCreationOptions.RunContinuationsAsynchronously);
        generator.GenerateCGImageAsynchronously(CMTime.Zero, (image, _, _) =>
        {
            // Only good for the handler: a retained copy outlives it.
            done.TrySetResult(image?.Clone());
            generator.Dispose();
            asset.Dispose();
        });
        return done.Task;
    }
}
