using System.Runtime.InteropServices;
using Shiny;
using Shiny.ScreenRecorder;
using SkiaSharp;
using Notcho.Platform;
using Notcho.Services;
using Windows.Media.Editing;
using Windows.Media.Effects;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using CaptureTarget = Notcho.Platform.CaptureTarget;

namespace Notcho.Windows;

/// <summary>
/// Screenshots with GDI (a display copied off the screen, a window drawn by PrintWindow) and recordings with
/// Shiny.ScreenRecorder (Windows.Graphics.Capture). Notcho's own windows are marked to be left out of captures
/// (<c>WDA_EXCLUDEFROMCAPTURE</c>) while one is taken, so the closed notch isn't in the shot.
/// </summary>
/// <remarks>
/// An area is dragged out on an overlay of Notcho's own (<see cref="WindowsCaptureOverlay"/>) and, for a screenshot,
/// held there until it's clicked; the same overlay is the colour picker. Windows are picked from a list in the tab:
/// there's no overlay for pointing at one.
/// Windows.Graphics.Capture can't record part of a display, so an area's recording is of its whole display, cropped
/// to the area when it stops. It has no sound, so neither is a recording's.
/// </remarks>
[Singleton]
sealed class WindowsScreenCapture(IScreenRecorder recorder) : IScreenCapture
{
    // Thrown from the static capture helpers and the recording as well: no instance to take it from there.
    static readonly WindowsScreenCaptureLocalized L = new(Strings.For<WindowsScreenCapture>());

    /// <summary>The screen held still for the area being picked, from <see cref="FreezeAsync"/> until it's let go.</summary>
    WindowsFrozenScreen? frozen;

    bool Records => recorder.Capabilities.HasFlag(ScreenRecorderCapabilities.Recording);

    /// <summary>
    /// A screenshot or the text in anything (the text is Windows' own OCR, which says when it has no language to read
    /// in); a recording where Shiny.ScreenRecorder can make one.
    /// </summary>
    public bool Supports(CaptureMode mode, CaptureScope scope)
        => mode != CaptureMode.Record || this.Records;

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
        .Select((m, i) => new CaptureDisplay(DisplayId(m.Handle), L.DisplayFormat(i + 1), m.Primary))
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

    /// <summary>An area is dragged out on any monitor; a screen needs no picking, and a window comes from the tab's list.</summary>
    public async Task<CaptureTarget?> ChooseAsync(CaptureScope scope, string? displayId, CancellationToken cancellationToken)
    {
        switch (scope)
        {
            case CaptureScope.Area:
                var pick = await WindowsCaptureOverlay.PickAreaAsync(this.frozen, cancellationToken);
                return pick is { } a ? new CaptureTarget(CaptureScope.Area, DisplayId(a.Monitor), a.Rect, Name: CaptureGeometry.SizeLabel(a.Rect)) : null;

            case CaptureScope.Screen:
                return new CaptureTarget(CaptureScope.Screen, displayId ?? this.Displays.FirstOrDefault()?.Id);

            default:
                return null;
        }
    }

    /// <summary>An area is held on screen, lit, until it's clicked; a screen or window is taken at once.</summary>
    public Task<CaptureConfirm> ConfirmAsync(CaptureTarget target, CancellationToken cancellationToken)
        => target is { Scope: CaptureScope.Area, Area: { } area } && Handle(target.DisplayId) is { } monitor
            ? WindowsCaptureOverlay.ConfirmAsync(monitor, area, this.frozen, cancellationToken)
            : Task.FromResult(CaptureConfirm.Take);

    public Task ScreenshotAsync(CaptureTarget target, CaptureSettings settings, string path, CancellationToken cancellationToken)
        => Task.Run(() => File.WriteAllBytes(path, this.PictureOf(target, settings.ShowCursor)), cancellationToken);

    /// <summary>The target as a PNG: an area cut from the screen held still while it was picked, where it was; else taken now.</summary>
    byte[] PictureOf(CaptureTarget target, bool cursor)
        => target is { Scope: CaptureScope.Area, Area: { } area } && Handle(target.DisplayId) is { } monitor && this.frozen?.Crop(monitor, area) is { } cut
            ? cut
            : Picture(target, cursor);

    // ---------------------------------------------------------------------------------------------
    // Freezing
    // ---------------------------------------------------------------------------------------------

    public bool CanFreeze => true;

    /// <summary>
    /// Every monitor's pixels now, before any overlay is on screen and with Notcho's windows left out, held until the
    /// handle is let go. Read per-monitor DPI aware, as the overlays are laid out, so each is its monitor's physical size.
    /// </summary>
    public async Task<IFrozenScreen?> FreezeAsync(CaptureSettings settings, CancellationToken cancellationToken)
    {
        var pictures = await Task.Run(() => FreezeMonitors(settings.ShowCursor), cancellationToken);
        WindowsFrozenScreen? held = null;
        held = new WindowsFrozenScreen(pictures, () => Interlocked.CompareExchange(ref this.frozen, null, held));
        this.frozen?.Dispose();
        this.frozen = held;
        return held;
    }

    static Dictionary<IntPtr, SKBitmap> FreezeMonitors(bool cursor)
    {
        var previous = SetThreadDpiAwarenessContext(PerMonitorAwareV2);
        var pictures = new Dictionary<IntPtr, SKBitmap>();
        try
        {
            using var hidden = new HiddenFromCapture();
            foreach (var (monitor, bounds, _) in Monitors())
                pictures[monitor] = ScreenBitmap(bounds, cursor);
            return pictures;
        }
        catch
        {
            foreach (var picture in pictures.Values)
                picture.Dispose();
            throw;
        }
        finally
        {
            SetThreadDpiAwarenessContext(previous);
        }
    }

    /// <summary>The target as a PNG in memory, with Notcho's own windows left out.</summary>
    static byte[] Picture(CaptureTarget target, bool cursor)
    {
        using var hidden = new HiddenFromCapture();
        return target.Scope switch
        {
            CaptureScope.Window => Window(Handle(target.WindowId) ?? throw new InvalidOperationException(L.WindowClosed), cursor),
            CaptureScope.Area => Screen(AreaBounds(target), cursor),
            _ => Screen(MonitorBounds(Handle(target.DisplayId)), cursor)
        };
    }

    // ---------------------------------------------------------------------------------------------
    // Text and colours
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Windows' own OCR (Windows.Media.Ocr) in the languages of the user's profile, on a picture of the target taken in
    /// memory without the pointer, never saved. It gives lines already in reading order.
    /// </summary>
    public async Task<string> RecogniseTextAsync(CaptureTarget target, CancellationToken cancellationToken)
    {
        var engine = global::Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages()
            ?? throw new InvalidOperationException(L.NoTextRecognition);
        var png = await Task.Run(() => this.PictureOf(target, cursor: false), cancellationToken);
        using var bitmap = OcrBitmap(png);
        cancellationToken.ThrowIfCancellationRequested();
        var result = await engine.RecognizeAsync(bitmap);
        return String.Join("\n", result.Lines.Select(l => l.Text).Where(t => !String.IsNullOrWhiteSpace(t)));
    }

    public bool ReadsFileText => true;

    /// <summary>
    /// The same OCR on a picture file (a page photographed on a phone, which the phone's Scan page sends upright), decoded
    /// with SkiaSharp and shrunk to what OCR takes.
    /// </summary>
    public async Task<string> RecogniseFileTextAsync(string path, CancellationToken cancellationToken)
    {
        var engine = global::Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages()
            ?? throw new InvalidOperationException(L.NoTextRecognition);
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken);
        using var bitmap = await Task.Run(() => OcrBitmap(bytes), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var result = await engine.RecognizeAsync(bitmap);
        return String.Join("\n", result.Lines.Select(l => l.Text).Where(t => !String.IsNullOrWhiteSpace(t)));
    }

    /// <summary>
    /// A picture as OCR takes it: BGRA, and no bigger than its largest side (a whole 8K display is shrunk to fit, which
    /// still reads ordinary text).
    /// </summary>
    static global::Windows.Graphics.Imaging.SoftwareBitmap OcrBitmap(byte[] png)
    {
        using var decoded = SKBitmap.Decode(png) ?? throw new IOException(L.ScreenNotRead);
        var max = (double)global::Windows.Media.Ocr.OcrEngine.MaxImageDimension;
        var shrink = Math.Min(1, max / Math.Max(decoded.Width, decoded.Height));
        var width = Math.Max(1, (int)(decoded.Width * shrink));
        var height = Math.Max(1, (int)(decoded.Height * shrink));
        using var bgra = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        if (!decoded.ScalePixels(bgra, new SKSamplingOptions(SKCubicResampler.Mitchell)))
            throw new IOException(L.ScreenNotRead);
        var buffer = global::Windows.Security.Cryptography.CryptographicBuffer.CreateFromByteArray(bgra.Bytes);
        return global::Windows.Graphics.Imaging.SoftwareBitmap.CreateCopyFromBuffer(
            buffer, global::Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, width, height, global::Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);
    }

    public bool CanPickColour => true;

    /// <summary>The picker over every monitor (<see cref="WindowsCaptureOverlay.PickColourAsync"/>), reading what was on screen as it opened.</summary>
    public Task<ScreenColour?> PickColourAsync(CancellationToken cancellationToken) => WindowsCaptureOverlay.PickColourAsync(cancellationToken);

    public async Task<ICaptureRecording> RecordAsync(CaptureTarget target, CaptureSettings settings, string path, CancellationToken cancellationToken)
    {
        var id = target.Scope == CaptureScope.Window ? target.WindowId : target.DisplayId;
        // An area: its whole display, recorded beside the file and cropped into it when it stops.
        var crop = target.Scope == CaptureScope.Area ? AreaBounds(target) : (Rect?)null;
        var display = MonitorBounds(Handle(target.DisplayId));
        var recording = crop == null ? path : Path.Combine(Path.GetTempPath(), $"notcho-area-{Guid.NewGuid():N}.mp4");
        var targets = await recorder.GetTargets(cancellationToken);
        var hidden = new HiddenFromCapture();
        try
        {
            var session = await recorder.Start(new ScreenRecordingRequest
            {
                OutputPath = recording,
                Target = targets.FirstOrDefault(t => t.Id == id),
                ShowCursor = settings.ShowCursor,
                FrameRate = 30
            }, cancellationToken);
            var shiny = new ShinyCaptureRecording(session, hidden);
            return crop is { } area ? new CroppedCaptureRecording(shiny, recording, path, display, area) : shiny;
        }
        catch
        {
            hidden.Dispose();
            throw;
        }
    }

    /// <summary>
    /// An area on screen, in physical pixels: its rectangle (points from its monitor's top-left) snapped outwards onto
    /// the monitor's pixel grid, times its scale, and kept on the monitor.
    /// </summary>
    static Rect AreaBounds(CaptureTarget target)
    {
        var monitor = Handle(target.DisplayId);
        var display = MonitorBounds(monitor);
        if (target.Area is not { } area)
            return display;
        var scale = monitor is { } m ? WindowsCaptureOverlay.Scale(m) : 1;
        var snapped = CaptureGeometry.Snap(area, scale);
        var pixels = CaptureGeometry.Clamp(
            new CaptureRect(snapped.X * scale, snapped.Y * scale, snapped.Width * scale, snapped.Height * scale),
            new CaptureRect(0, 0, display.Right - display.Left, display.Bottom - display.Top));
        if (!CaptureGeometry.IsArea(pixels))
            throw new InvalidOperationException(L.AreaOffDisplay);
        return new Rect
        {
            Left = display.Left + (int)Math.Round(pixels.X),
            Top = display.Top + (int)Math.Round(pixels.Y),
            Right = display.Left + (int)Math.Round(pixels.Right),
            Bottom = display.Top + (int)Math.Round(pixels.Bottom)
        };
    }

    static string DisplayId(IntPtr monitor) => $"Display:{monitor.ToInt64()}";

    // ---------------------------------------------------------------------------------------------
    // GDI
    // ---------------------------------------------------------------------------------------------

    /// <summary>A part of the screen, in physical pixels, as a PNG.</summary>
    static byte[] Screen(Rect bounds, bool cursor)
    {
        using var image = ScreenBitmap(bounds, cursor);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>A part of the screen, in physical pixels, as a bitmap of its own.</summary>
    static SKBitmap ScreenBitmap(Rect bounds, bool cursor)
    {
        var width = bounds.Right - bounds.Left;
        var height = bounds.Bottom - bounds.Top;
        var screen = GetDC(IntPtr.Zero);
        var memory = CreateCompatibleDC(screen);
        var bitmap = CreateCompatibleBitmap(screen, width, height);
        var old = SelectObject(memory, bitmap);
        var selected = true;
        try
        {
            BitBlt(memory, 0, 0, width, height, screen, bounds.Left, bounds.Top, SourceCopy | CaptureBlt);
            if (cursor)
                DrawCursor(memory, bounds.Left, bounds.Top);
            // GetDIBits wants the bitmap out of every DC.
            SelectObject(memory, old);
            selected = false;
            return Bitmap(memory, bitmap, width, height);
        }
        finally
        {
            if (selected)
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
        var selected = true;
        try
        {
            if (!PrintWindow(window, memory, RenderFullContent))
                BitBlt(memory, 0, 0, width, height, screen, outer.Left, outer.Top, SourceCopy | CaptureBlt);
            if (cursor)
                DrawCursor(memory, outer.Left, outer.Top);
            // GetDIBits wants the bitmap out of every DC.
            SelectObject(memory, old);
            selected = false;
            var png = Png(memory, bitmap, width, height);
            return Crop(png, frame.Left - outer.Left, frame.Top - outer.Top, frame.Right - frame.Left, frame.Bottom - frame.Top);
        }
        finally
        {
            if (selected)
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
        using var image = Bitmap(dc, bitmap, width, height);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>A GDI bitmap's pixels, copied into a Skia bitmap of their own.</summary>
    static SKBitmap Bitmap(IntPtr dc, IntPtr bitmap, int width, int height)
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

        var image = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        Marshal.Copy(pixels, 0, image.GetPixels(), pixels.Length);
        return image;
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
    /// <remarks>
    /// Several can be alive at once (a screenshot taken while recording), so each window is counted: it goes back to the
    /// affinity it had before only when the last one lets it go, and a screenshot's ending doesn't put Notcho back into
    /// the recording. Windows that leave themselves out already (the edge light, the capture overlay) are never touched.
    /// The Assistant's screen feed (<see cref="WindowsScreenFeed"/>) holds one while it looks, so it never sees Notcho.
    /// </remarks>
    internal sealed class HiddenFromCapture : IDisposable
    {
        static readonly Lock Gate = new();
        static readonly Dictionary<IntPtr, (uint Prior, int Holders)> Hidden = [];
        readonly List<IntPtr> windows = [];
        bool disposed;

        public HiddenFromCapture()
        {
            var me = (uint)Environment.ProcessId;
            var mine = new List<IntPtr>();
            EnumWindows((window, _) =>
            {
                GetWindowThreadProcessId(window, out var process);
                if (process == me && IsWindowVisible(window))
                    mine.Add(window);
                return true;
            }, IntPtr.Zero);

            lock (Gate)
                this.windows.AddRange(mine.Where(Hide));
        }

        /// <summary>Left out for this holder; false when it's one that's left out on its own, or can't be.</summary>
        static bool Hide(IntPtr window)
        {
            if (Hidden.TryGetValue(window, out var held))
            {
                Hidden[window] = (held.Prior, held.Holders + 1);
                return true;
            }
            var prior = GetWindowDisplayAffinity(window, out var affinity) ? affinity : AffinityNone;
            if (prior == ExcludeFromCapture || !SetWindowDisplayAffinity(window, ExcludeFromCapture))
                return false;
            Hidden[window] = (prior, 1);
            return true;
        }

        public void Dispose()
        {
            lock (Gate)
            {
                if (this.disposed)
                    return;
                this.disposed = true;
                foreach (var window in this.windows.Where(Hidden.ContainsKey))
                {
                    var (prior, holders) = Hidden[window];
                    if (holders > 1)
                    {
                        Hidden[window] = (prior, holders - 1);
                    }
                    else
                    {
                        Hidden.Remove(window);
                        SetWindowDisplayAffinity(window, prior);
                    }
                }
                this.windows.Clear();
            }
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

    /// <summary>
    /// A recording of an area: its whole display recorded to a file of its own, cropped to the area into the real one
    /// once it stops (Windows.Graphics.Capture records whole displays only). Should the crop fail, the whole display is
    /// kept rather than nothing.
    /// </summary>
    sealed class CroppedCaptureRecording : ICaptureRecording
    {
        readonly ShinyCaptureRecording inner;
        readonly string recording;
        readonly string path;
        readonly Rect display;
        readonly Rect area;
        readonly Lazy<Task> finishing;
        Task? stopping;

        public CroppedCaptureRecording(ShinyCaptureRecording inner, string recording, string path, Rect display, Rect area)
        {
            this.inner = inner;
            this.recording = recording;
            this.path = path;
            this.display = display;
            this.area = area;
            this.finishing = new(this.CropAsync);
            inner.Ended += async (_, why) =>
            {
                try
                {
                    // The recording is stopped (and its file finished) before it's cropped.
                    await this.inner.StopAsync();
                }
                catch (Exception)
                {
                    // Already gone wrong: whatever was saved is cropped, or kept whole.
                }
                try
                {
                    await this.finishing.Value;
                }
                catch (Exception)
                {
                    // Neither cropped nor kept: the recording ends all the same.
                }
                this.Ended?.Invoke(this, why);
            };
        }

        public TimeSpan Elapsed => this.inner.Elapsed;

        public event EventHandler<string?>? Ended;

        public Task StopAsync() => this.stopping ??= this.StopOnceAsync();

        async Task StopOnceAsync()
        {
            try
            {
                await this.inner.StopAsync();
            }
            catch
            {
                // Stopped badly: whatever was saved is still cropped (or kept whole), so the whole display's recording
                // isn't left behind in %TEMP%. The stop's own failure is what's thrown.
                try
                {
                    await this.finishing.Value;
                }
                catch (Exception)
                {
                }
                throw;
            }
            await this.finishing.Value;
        }

        async Task CropAsync()
        {
            var keep = false;
            try
            {
                await Crop(this.recording, this.path, this.display, this.area);
            }
            catch (Exception)
            {
                try
                {
                    if (File.Exists(this.recording))
                        File.Move(this.recording, this.path, overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The destination is held open: the whole display's recording is left where it was made.
                    keep = true;
                }
            }
            finally
            {
                try
                {
                    if (!keep)
                        File.Delete(this.recording);
                }
                catch (IOException)
                {
                }
            }
        }

        /// <summary>The part of the display's recording that's the area, re-encoded to a movie of its own size.</summary>
        static async Task Crop(string source, string destination, Rect display, Rect area)
        {
            var clip = await MediaClip.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(source));
            var video = clip.GetVideoEncodingProperties();
            // The recording may be smaller than the display (downscaled); the area is measured against it.
            var sx = video.Width > 0 ? video.Width / (double)(display.Right - display.Left) : 1;
            var sy = video.Height > 0 ? video.Height / (double)(display.Bottom - display.Top) : 1;
            var x = Math.Round((area.Left - display.Left) * sx);
            var y = Math.Round((area.Top - display.Top) * sy);
            // Even, as H.264 needs.
            var width = Math.Max(2, (int)Math.Round((area.Right - area.Left) * sx) & ~1);
            var height = Math.Max(2, (int)Math.Round((area.Bottom - area.Top) * sy) & ~1);

            clip.VideoEffectDefinitions.Add(new VideoTransformEffectDefinition
            {
                CropRectangle = new global::Windows.Foundation.Rect(x, y, width, height),
                OutputSize = new global::Windows.Foundation.Size(width, height)
            });
            var composition = new MediaComposition();
            composition.Clips.Add(clip);

            var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.Auto);
            profile.Video.Width = (uint)width;
            profile.Video.Height = (uint)height;
            if (video.FrameRate.Numerator > 0)
            {
                profile.Video.FrameRate.Numerator = video.FrameRate.Numerator;
                profile.Video.FrameRate.Denominator = video.FrameRate.Denominator;
            }
            profile.Video.Bitrate = (uint)Math.Clamp(width * height * 8L, 1_000_000, 40_000_000);
            profile.Audio = null;

            var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(Path.GetFullPath(destination))!);
            var file = await folder.CreateFileAsync(Path.GetFileName(destination), CreationCollisionOption.ReplaceExisting);
            var result = await composition.RenderToFileAsync(file, MediaTrimmingPreference.Precise, profile);
            if (result != TranscodeFailureReason.None)
                throw new IOException(result.ToString());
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
    static extern bool GetWindowDisplayAffinity(IntPtr window, out uint affinity);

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

    [DllImport("user32.dll")]
    static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    static readonly IntPtr PerMonitorAwareV2 = -4;

    [DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Rect value, int size);
}
