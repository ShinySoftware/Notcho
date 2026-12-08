using AppKit;
using AVFoundation;
using CoreFoundation;
using CoreGraphics;
using CoreMedia;
using CoreVideo;
using Foundation;
using ScreenCaptureKit;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// A virtual display shown live in a window of its own, as DeskPad does: share this one window in a call and the
/// others see a clean desktop at the display's size. ScreenCaptureKit streams the display (pointer included) into
/// a sample buffer layer, as the AirPlay window shows a device. Needs Screen Recording, as Capture does.
/// </summary>
/// <remarks>
/// A window showing a display, put on that display, would draw itself forever: it's moved back to the main display
/// when it lands there.
/// </remarks>
sealed class MacVirtualDisplayWindow : NSObject, IVirtualDisplayWindow, INSWindowDelegate, ISCStreamOutput
{
    const int FrameRate = 60;
    /// <summary>SCStreamErrorUserDeclined: Screen Recording isn't allowed.</summary>
    const long UserDeclined = -3801;

    readonly uint displayId;
    readonly VirtualDisplaySpec spec;
    readonly NSWindow window;
    readonly AVSampleBufferDisplayLayer layer = new();
    readonly DispatchQueue queue = new("notcho.virtualdisplay");
    readonly Watcher watcher;
    readonly MacVirtualDisplaysLocalized l;
    SCStream? stream;
    AirPlayWindowSize chosen = AirPlayWindowSize.Fit;
    bool closing;

    public MacVirtualDisplayWindow(uint displayId, VirtualDisplaySpec spec, MacVirtualDisplaysLocalized l)
    {
        this.l = l;
        this.displayId = displayId;
        this.spec = spec;
        this.watcher = new Watcher(this);

        // The value of AVLayerVideoGravityResizeAspect, which this binding takes as a plain string.
        this.layer.VideoGravity = "AVLayerVideoGravityResizeAspect";
        this.layer.BackgroundColor = NSColor.Black.CGColor;
        var view = new NSView(new CGRect(0, 0, 640, 360)) { WantsLayer = true };
        view.Layer = this.layer;

        this.window = new NSWindow(new CGRect(0, 0, 640, 360), NSWindowStyle.Titled | NSWindowStyle.Closable | NSWindowStyle.Miniaturizable | NSWindowStyle.Resizable, NSBackingStore.Buffered, false, NSScreen.MainScreen)
        {
            Title = $"Notcho {spec.Width} × {spec.Height}",
            ContentView = view,
            BackgroundColor = NSColor.Black,
            ReleasedWhenClosed = false,
            ContentAspectRatio = new CGSize(spec.Width, spec.Height),
            Delegate = this
        };
        this.Apply(this.chosen);
        this.window.Center();
        this.window.OrderFrontRegardless();
        _ = this.StartAsync();
    }

    public string? Problem { get; private set; }

    public event EventHandler? Closed;

    public event EventHandler? Changed;

    public bool KeepOnTop
    {
        get => this.window.Level == NSWindowLevel.Floating;
        set
        {
            // Floating is under the notch's Status level, so the notch still draws over it.
            this.window.Level = value ? NSWindowLevel.Floating : NSWindowLevel.Normal;
            this.window.CollectionBehavior = value
                ? NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.FullScreenAuxiliary
                : NSWindowCollectionBehavior.Default;
        }
    }

    async Task StartAsync()
    {
        try
        {
            using var content = await SCShareableContent.GetShareableContentAsync(false, true);
            var display = content.Displays.FirstOrDefault(d => d.DisplayId == this.displayId)
                ?? throw new InvalidOperationException(this.l.DisplayGone);
            // The stream keeps its own reference to the filter.
            using var filter = new SCContentFilter(display, Array.Empty<SCRunningApplication>(), Array.Empty<SCWindow>(), SCContentFilterOption.Exclude);
            using var config = new SCStreamConfiguration
            {
                Width = (nuint)this.spec.PixelWidth,
                Height = (nuint)this.spec.PixelHeight,
                MinimumFrameInterval = new CMTime(1, FrameRate),
                PixelFormat = CVPixelFormatType.CV32BGRA,
                ShowsCursor = true,
                QueueDepth = 5
            };
            var stream = new SCStream(filter, config, this.watcher);
            if (!stream.AddStreamOutput(this, SCStreamOutputType.Screen, this.queue, out var error))
            {
                stream.Dispose();
                throw new InvalidOperationException(error?.LocalizedDescription ?? "");
            }

            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            stream.StartCapture(e =>
            {
                if (e == null)
                    started.TrySetResult();
                else
                    started.TrySetException(new NSErrorException(e));
            });
            try
            {
                await started.Task;
            }
            catch
            {
                Release(stream, this);
                throw;
            }
            if (this.closing)
            {
                // Closed while it started: stopped and let go here, as DisposeAsync found no stream to stop.
                var stopped = new TaskCompletionSource();
                stream.StopCapture(_ => stopped.TrySetResult());
                await Task.WhenAny(stopped.Task, Task.Delay(2000));
                Release(stream, this);
                return;
            }
            this.stream = stream;
            this.Problem = null;
        }
        catch (NSErrorException ex) when (ex.Error.Code == UserDeclined)
        {
            this.Problem = this.l.AllowScreenRecording;
        }
        catch (NSErrorException ex)
        {
            this.Problem = ex.Error.LocalizedDescription;
        }
        catch (Exception ex)
        {
            this.Problem = ex.Message;
        }
        DispatchQueue.MainQueue.DispatchAsync(() => this.Changed?.Invoke(this, EventArgs.Empty));
    }

    [Export("stream:didOutputSampleBuffer:ofType:")]
    public void DidOutputSampleBuffer(SCStream stream, CMSampleBuffer sampleBuffer, SCStreamOutputType type)
    {
        try
        {
            if (type == SCStreamOutputType.Screen && sampleBuffer.IsValid && HasPixels(sampleBuffer))
                this.Show(sampleBuffer);
        }
        finally
        {
            // Released now rather than when the collector gets to it, or ScreenCaptureKit runs out of buffers.
            sampleBuffer.Dispose();
        }
    }

    void Show(CMSampleBuffer sample)
    {
        // Shown as it arrives rather than at its timestamp.
        if (sample.GetSampleAttachments(true) is { Length: > 0 } attachments)
            attachments[0].DisplayImmediately = true;
        if (this.layer.Status == AVQueuedSampleBufferRenderingStatus.Failed)
            this.layer.Flush();
        this.layer.Enqueue(sample);
    }

    /// <summary>A complete frame: ScreenCaptureKit also sends idle ones (nothing changed), which carry no picture.</summary>
    static bool HasPixels(CMSampleBuffer sample)
    {
        var attachments = sample.GetSampleAttachments(false);
        var info = attachments.Length > 0 ? attachments[0]?.Dictionary : null;
        if (info?[SCStreamFrameInfoKeys.Status] is NSNumber status && status.Int64Value != (long)SCFrameStatus.Complete)
            return false;
        using var pixels = sample.GetImageBuffer();
        return pixels != null;
    }

    public void Resize(AirPlayWindowSize size)
    {
        this.chosen = size;
        this.Apply(size);
    }

    /// <summary>Fit is as big as fits on the window's screen; Half and Actual are of the display's pixels, never bigger than the screen.</summary>
    void Apply(AirPlayWindowSize size)
    {
        var screen = this.window.Screen ?? NSScreen.MainScreen;
        var visible = screen.VisibleFrame;
        var scale = screen.BackingScaleFactor;
        var actual = new CGSize(this.spec.PixelWidth / scale, this.spec.PixelHeight / scale);
        var wanted = size == AirPlayWindowSize.Half ? new CGSize(actual.Width / 2, actual.Height / 2) : actual;

        var room = new CGSize(visible.Width * 0.9, visible.Height * 0.9);
        var fit = Math.Min(room.Width / this.spec.Width, room.Height / this.spec.Height);
        if (size == AirPlayWindowSize.Fit || wanted.Width > room.Width || wanted.Height > room.Height)
            wanted = new CGSize(this.spec.Width * fit, this.spec.Height * fit);

        var frame = this.window.FrameRectFor(new CGRect(0, 0, wanted.Width, wanted.Height));
        var old = this.window.Frame;
        var x = Math.Clamp(old.GetMidX() - frame.Width / 2, visible.X, visible.Right - frame.Width);
        var y = Math.Clamp(old.GetMidY() - frame.Height / 2, visible.Y, visible.Bottom - frame.Height);
        this.window.SetFrame(new CGRect(x, y, frame.Width, frame.Height), true, true);
    }

    /// <summary>Dragged onto the display it shows: back to the main display, centred.</summary>
    [Export("windowDidChangeScreen:")]
    public void DidChangeScreen(NSNotification notification)
    {
        if (this.window.Screen is not { } screen || ScreenId(screen) != this.displayId || NSScreen.MainScreen is not { } main)
            return;
        var frame = this.window.Frame;
        var visible = main.VisibleFrame;
        this.window.SetFrameOrigin(new CGPoint(visible.GetMidX() - frame.Width / 2, visible.GetMidY() - frame.Height / 2));
    }

    static uint ScreenId(NSScreen screen)
    {
        using var key = new NSString("NSScreenNumber");
        return screen.DeviceDescription.ObjectForKey(key) is NSNumber number ? number.UInt32Value : 0;
    }

    [Export("windowWillClose:")]
    public void WillClose(NSNotification notification)
    {
        if (!this.closing)
            this.Closed?.Invoke(this, EventArgs.Empty);
    }

    void OnStopped(NSError? error)
    {
        if (this.closing)
            return;
        this.Problem = error?.Code == UserDeclined ? this.l.AllowScreenRecording : error?.LocalizedDescription;
        DispatchQueue.MainQueue.DispatchAsync(() => this.Changed?.Invoke(this, EventArgs.Empty));
    }

    public async ValueTask DisposeAsync()
    {
        if (this.closing)
            return;
        this.closing = true;
        if (this.stream is { } stream)
        {
            var stopped = new TaskCompletionSource();
            stream.StopCapture(_ => stopped.TrySetResult());
            await Task.WhenAny(stopped.Task, Task.Delay(2000));
            Release(stream, this);
            this.stream = null;
        }
        this.window.Close();
        this.layer.Flush();
    }

    /// <summary>The stream holds its output (this window) and the window the stream: the output is removed so both can go.</summary>
    static void Release(SCStream stream, MacVirtualDisplayWindow output)
    {
        stream.RemoveStreamOutput(output, SCStreamOutputType.Screen, out _);
        stream.Dispose();
    }

    /// <summary>Hears the stream stopping on its own (the display went); a separate object, as the stream holds its delegate weakly.</summary>
    sealed class Watcher(MacVirtualDisplayWindow owner) : SCStreamDelegate
    {
        public override void DidStop(SCStream stream, NSError error) => owner.OnStopped(error);
    }
}
