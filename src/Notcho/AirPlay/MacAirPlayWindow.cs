using AppKit;
using AVFoundation;
using CoreFoundation;
using CoreGraphics;
using CoreImage;
using CoreMedia;
using CoreVideo;
using Foundation;
using ImageIO;
using Microsoft.Extensions.Logging;
using Notcho.Platform;
using Notcho.AirPlay;
using AudioFormat = Notcho.AirPlay.AudioFormat;

namespace Notcho.MacOS;

/// <summary>
/// One mirrored device on the Mac: its own window (outside the notch), the picture decoded by VideoToolbox and shown
/// in a sample buffer layer, its sound, the latest picture kept for screenshots, and a recording when there's one.
/// </summary>
sealed class MacAirPlayWindow : NSObject, IAirPlayWindow, INSWindowDelegate
{
    readonly ILogger logger;
    readonly NSWindow window;
    readonly AVSampleBufferDisplayLayer layer = new();
    readonly MacVideoDecoder decoder;
    readonly MacAudioPlayer audio;
    readonly Lock gate = new();
    readonly CIContext context = CIContext.Create();
    CVPixelBuffer? latest;
    (int Width, int Height)? size;
    MacAirPlayRecorder? recorder;
    AirPlayWindowSize chosen = AirPlayWindowSize.Fit;
    VideoCodec codec = VideoCodec.H264;
    bool shown;
    bool closing;

    public MacAirPlayWindow(string title, ILogger logger)
    {
        this.logger = logger;
        this.decoder = new MacVideoDecoder(this.OnDecoded, logger);
        this.audio = new MacAudioPlayer(logger);
        this.audio.Decoded += samples => this.recorder?.AppendSound(samples);

        // The value of AVLayerVideoGravityResizeAspect, which this binding takes as a plain string.
        this.layer.VideoGravity = "AVLayerVideoGravityResizeAspect";
        this.layer.BackgroundColor = NSColor.Black.CGColor;
        var view = new NSView(new CGRect(0, 0, 360, 640)) { WantsLayer = true };
        view.Layer = this.layer;

        this.window = new NSWindow(new CGRect(0, 0, 360, 640), NSWindowStyle.Titled | NSWindowStyle.Closable | NSWindowStyle.Miniaturizable | NSWindowStyle.Resizable, NSBackingStore.Buffered, false)
        {
            Title = title,
            ContentView = view,
            BackgroundColor = NSColor.Black,
            Delegate = this
        };
        this.window.ReleaseWhenClosed(false);
        this.window.Center();
    }

    public string Title
    {
        get => this.window.Title;
        set => this.window.Title = value;
    }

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
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public (int Width, int Height)? PictureSize
    {
        get
        {
            lock (this.gate)
                return this.size;
        }
    }

    public bool IsRecording => this.recorder != null;

    public TimeSpan RecordingElapsed => this.recorder?.Elapsed ?? TimeSpan.Zero;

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
        this.codec = format.Codec;
        this.decoder.SetFormat(format);
    }

    public void VideoFrameReceived(VideoFrame frame)
    {
        // The frame's bytes are lent from a pool: copied into the sample, then handed back.
        bool key;
        CMSampleBuffer? wrapped;
        try
        {
            wrapped = this.decoder.Wrap(frame);
            key = frame.IsKeyFrame(this.codec);
        }
        finally
        {
            frame.Release();
        }

        using var sample = wrapped;
        if (sample == null)
            return;
        // Marked, so a recording knows where it can be cut and seeked to.
        if (!key && sample.GetSampleAttachments(true) is [{ } first, ..])
            first.NotSync = true;
        if (this.recorder is { } recorder && this.decoder.Format is { } format)
            recorder.AppendEncoded(sample, format, key);
        this.decoder.Decode(sample);
    }

    public void AudioFormatChanged(AudioFormat format) => this.audio.SetFormat(format);

    public void AudioPacketReceived(AudioPacket packet) => this.audio.Play(packet);

    public void VolumeChanged(double decibels) => this.audio.SetVolume(decibels);

    public void VideoStopped()
    {
    }

    public void AudioStopped() => this.audio.Stop();

    /// <summary>A decoded picture: shown at once, kept for a screenshot, and recorded on a canvas when that's on.</summary>
    void OnDecoded(CVPixelBuffer pixels, CMTime time)
    {
        var dimensions = ((int)pixels.Width, (int)pixels.Height);
        if (this.size == null)
            this.logger.LogInformation("AirPlay: first picture decoded, {Width}x{Height}", dimensions.Item1, dimensions.Item2);
        bool resized;
        // VideoToolbox lends the buffer for the callback only: our own reference keeps it.
        var kept = ObjCRuntime.Runtime.GetINativeObject<CVPixelBuffer>(pixels.Handle, false)!;
        lock (this.gate)
        {
            this.latest?.Dispose();
            this.latest = kept;
            resized = this.size != dimensions;
            this.size = dimensions;
        }

        this.recorder?.AppendDecoded(pixels, time);
        this.Show(pixels, time);
        if (resized)
            DispatchQueue.MainQueue.DispatchAsync(this.Fit);
    }

    void Show(CVPixelBuffer pixels, CMTime time)
    {
        using var format = CMVideoFormatDescription.CreateForImageBuffer(pixels, out _);
        if (format == null)
            return;
        var timing = new CMSampleTimingInfo { PresentationTimeStamp = time, DecodeTimeStamp = CMTime.Invalid, Duration = CMTime.Invalid };
        using var sample = CMSampleBuffer.CreateReadyWithImageBuffer(pixels, format, ref timing, out _);
        if (sample == null)
            return;
        // Shown as soon as it arrives rather than at its timestamp: a mirror is about now.
        if (sample.GetSampleAttachments(true) is [{ } first, ..])
            first.DisplayImmediately = true;

        if (this.layer.SampleBufferRenderer.Status == AVQueuedSampleBufferRenderingStatus.Failed)
        {
            this.logger.LogWarning("AirPlay: the display layer failed ({Error}); flushed", this.layer.SampleBufferRenderer.Error?.LocalizedDescription);
            this.layer.SampleBufferRenderer.Flush();
        }
        this.layer.SampleBufferRenderer.Enqueue(sample);
    }

    // ---------------------------------------------------------------------------------------------
    // The window (main thread)
    // ---------------------------------------------------------------------------------------------

    /// <summary>The picture's size or shape changed (the first picture, a rotation): the window follows it.</summary>
    void Fit()
    {
        if (this.closing || this.PictureSize is not { } picture)
            return;
        this.window.ContentAspectRatio = new CGSize(picture.Width, picture.Height);
        this.Apply(this.chosen);
        if (!this.shown)
        {
            this.shown = true;
            this.window.Center();
            this.window.OrderFrontRegardless();
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Resize(AirPlayWindowSize size)
    {
        this.chosen = size;
        this.Apply(size);
    }

    void Apply(AirPlayWindowSize size)
    {
        if (this.PictureSize is not { } picture)
            return;
        var screen = this.window.Screen ?? NSScreen.MainScreen;
        var visible = screen.VisibleFrame;
        var scale = screen.BackingScaleFactor;
        var actual = new CGSize(picture.Width / scale, picture.Height / scale);
        var wanted = size switch
        {
            AirPlayWindowSize.Actual => actual,
            AirPlayWindowSize.Half => new CGSize(actual.Width / 2, actual.Height / 2),
            _ => actual
        };

        // Never bigger than the screen; Fit is as big as fits.
        var room = new CGSize(visible.Width * 0.9, visible.Height * 0.9);
        var fit = Math.Min(room.Width / picture.Width, room.Height / picture.Height);
        if (size == AirPlayWindowSize.Fit || wanted.Width > room.Width || wanted.Height > room.Height)
            wanted = new CGSize(picture.Width * fit, picture.Height * fit);

        var frame = this.window.FrameRectFor(new CGRect(0, 0, wanted.Width, wanted.Height));
        var old = this.window.Frame;
        // Grown or shrunk about its centre, kept on the screen.
        var x = Math.Clamp(old.GetMidX() - frame.Width / 2, visible.X, visible.Right - frame.Width);
        var y = Math.Clamp(old.GetMidY() - frame.Height / 2, visible.Y, visible.Bottom - frame.Height);
        this.window.SetFrame(new CGRect(x, y, frame.Width, frame.Height), true, true);
    }

    public Task<bool> SaveScreenshotAsync(string path)
    {
        CVPixelBuffer? pixels;
        lock (this.gate)
            pixels = this.latest is { } latest ? ObjCRuntime.Runtime.GetINativeObject<CVPixelBuffer>(latest.Handle, false) : null;
        if (pixels == null)
            return Task.FromResult(false);

        return Task.Run(() =>
        {
            using (pixels)
            {
                using var image = new CIImage(pixels);
                using var cg = this.context.CreateCGImage(image, image.Extent);
                if (cg == null)
                    return false;
                using var destination = CGImageDestination.Create(NSUrl.FromFilename(path), "public.png", 1);
                if (destination == null)
                    return false;
                destination.AddImage(cg, (NSDictionary?)null);
                return destination.Close();
            }
        });
    }

    public void StartRecording(string path, AirPlayRecordingOptions options)
    {
        if (this.recorder != null)
            return;
        this.recorder = new MacAirPlayRecorder(path, options);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task<IReadOnlyList<string>> StopRecordingAsync()
    {
        if (this.recorder is not { } recorder)
            return [];
        this.recorder = null;
        this.Changed?.Invoke(this, EventArgs.Empty);
        return await recorder.StopAsync();
    }

    [Export("windowWillClose:")]
    public void WillClose(NSNotification notification)
    {
        if (!this.closing)
            this.Closed?.Invoke(this, EventArgs.Empty);
    }

    public async ValueTask DisposeAsync()
    {
        if (this.closing)
            return;
        this.closing = true;
        if (this.recorder != null)
            await this.StopRecordingAsync();
        this.decoder.Dispose();
        this.audio.Dispose();
        this.window.Close();
        this.layer.SampleBufferRenderer.Flush();
        lock (this.gate)
        {
            this.latest?.Dispose();
            this.latest = null;
        }
    }
}

/// <summary>The Mac shows mirrored devices: a <see cref="MacAirPlayWindow"/> each.</summary>
[Singleton]
sealed class MacAirPlayDisplay : IAirPlayDisplay
{
    public IAirPlayWindow Open(string title, ILogger logger) => new MacAirPlayWindow(title, logger);
}
