using Microsoft.Extensions.Logging;
using Notcho.AirPlay;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// A mirrored device in a GTK window of its own, as the Mac's is: shown once the first picture is decoded, sized to the
/// picture, and following it when it turns. The pictures are <see cref="LinuxAirPlayVideo"/>'s, the sound
/// <see cref="LinuxAirPlayAudio"/>'s, both GStreamer in process.
/// </summary>
/// <remarks>
/// Made and changed on GTK's main thread; the stream's calls come on the receiver's threads, and a picture is handed to
/// the main thread only when none is waiting there, so a slow redraw shows the latest rather than queuing. Keep on top asks
/// the window manager on X11, as virtual displays' windows do; under Wayland itself nothing can float a window.
/// </remarks>
sealed class LinuxAirPlayWindow : IAirPlayWindow
{
    const int IdlePriority = 200;

    readonly ILogger logger;
    readonly LinuxAirPlayVideo video;
    readonly LinuxAirPlayAudio audio;
    readonly Gtk.Window window;
    readonly Gtk.Picture picture;
    Gdk.MemoryTexture? texture;
    (int Width, int Height)? shownSize;
    AirPlayWindowSize chosen = AirPlayWindowSize.Fit;
    int pending;
    bool keepOnTop;
    bool shown;
    bool closing;

    public LinuxAirPlayWindow(string title, ILogger logger)
    {
        this.logger = logger;
        this.video = new LinuxAirPlayVideo(logger);
        this.audio = new LinuxAirPlayAudio(logger);
        this.video.Decoded += this.OnDecoded;

        this.picture = Gtk.Picture.New();
        this.picture.SetContentFit(Gtk.ContentFit.Contain);
        this.picture.SetCanShrink(true);
        this.window = Gtk.Window.New();
        this.window.SetTitle(title);
        this.window.SetChild(this.picture);
        this.window.OnCloseRequest += (_, _) =>
        {
            // The service disconnects the device when it hears, and disposes of this.
            if (!this.closing)
                this.Closed?.Invoke(this, EventArgs.Empty);
            return true;
        };
        this.window.OnMap += (_, _) => X11.Above(this.window, this.keepOnTop);
    }

    public string Title
    {
        get => this.window.GetTitle() ?? "";
        set => this.window.SetTitle(value);
    }

    public bool KeepOnTop
    {
        get => this.keepOnTop;
        set
        {
            if (this.keepOnTop == value)
                return;
            this.keepOnTop = value;
            X11.Above(this.window, value);
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public (int Width, int Height)? PictureSize => this.video.Size;

    /// <summary>Not on Linux yet: the tab and the deck don't offer it (<see cref="LinuxAirPlayDisplay.CanRecord"/>).</summary>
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
            this.logger.LogWarning(ex, "AirPlay: GStreamer couldn't decode {Codec}", format.Codec);
        }
    }

    public void VideoFrameReceived(VideoFrame frame) => this.video.Push(frame);

    public void AudioFormatChanged(AudioFormat format) => this.audio.SetFormat(format);

    public void AudioPacketReceived(AudioPacket packet) => this.audio.Push(packet);

    public void VolumeChanged(double decibels) => this.audio.SetVolume(decibels);

    public void VideoStopped()
    {
    }

    public void AudioStopped() => this.audio.Stop();

    void OnDecoded()
    {
        if (Interlocked.Exchange(ref this.pending, 1) == 0)
            GLib.Functions.IdleAdd(IdlePriority, this.Show);
    }

    // ---------------------------------------------------------------------------------------------
    // The window (main thread)
    // ---------------------------------------------------------------------------------------------

    bool Show()
    {
        Volatile.Write(ref this.pending, 0);
        if (this.closing)
            return false;
        var texture = this.video.Texture();
        if (texture == null)
            return false;
        this.picture.SetPaintable(texture);
        this.texture?.Dispose();
        this.texture = texture;

        var size = (texture.GetWidth(), texture.GetHeight());
        if (this.shownSize != size)
        {
            if (this.shownSize == null)
                this.logger.LogInformation("AirPlay: first picture decoded, {Width}x{Height}", size.Item1, size.Item2);
            this.shownSize = size;
            this.Apply(this.chosen);
            if (!this.shown)
            {
                this.shown = true;
                this.window.Present();
            }
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
        return false;
    }

    public void Resize(AirPlayWindowSize size)
    {
        this.chosen = size;
        this.Apply(size);
    }

    /// <summary>The picture's pixels, half of them, or as big as fits in nine tenths of the display, never bigger than that.</summary>
    void Apply(AirPlayWindowSize size)
    {
        if (this.shownSize is not { } picture)
            return;
        var room = this.Room();
        var fit = Math.Min(room.Width * 0.9 / picture.Width, room.Height * 0.9 / picture.Height);
        var scale = size switch
        {
            AirPlayWindowSize.Actual => 1.0,
            AirPlayWindowSize.Half => 0.5,
            _ => fit
        };
        scale = Math.Min(scale, fit);
        var width = Math.Max(160, (int)(picture.Width * scale));
        var height = Math.Max(160, (int)(picture.Height * scale));
        // GTK 4 resizes a window that's up to its default size too.
        this.window.SetDefaultSize(width, height);
    }

    /// <summary>The display the window is on, or the first, in GTK's units.</summary>
    (int Width, int Height) Room()
    {
        var display = Gdk.Display.GetDefault();
        var surface = this.window.GetSurface();
        var monitor = surface != null ? display?.GetMonitorAtSurface(surface) : null;
        monitor ??= display?.GetMonitors().GetObject(0) as Gdk.Monitor;
        if (monitor == null)
            return (1280, 720);
        monitor.GetGeometry(out var bounds);
        return (bounds.Width, bounds.Height);
    }

    /// <summary>The latest picture at its full size, as a PNG.</summary>
    public Task<bool> SaveScreenshotAsync(string path)
    {
        try
        {
            using var texture = this.video.Texture();
            if (texture == null)
                return Task.FromResult(false);
            return Task.FromResult(texture.SaveToPng(path));
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "AirPlay: the screenshot couldn't be saved");
            return Task.FromResult(false);
        }
    }

    public void StartRecording(string path, AirPlayRecordingOptions options)
    {
    }

    public Task<IReadOnlyList<string>> StopRecordingAsync() => Task.FromResult<IReadOnlyList<string>>([]);

    public ValueTask DisposeAsync()
    {
        if (this.closing)
            return ValueTask.CompletedTask;
        this.closing = true;
        this.video.Decoded -= this.OnDecoded;
        this.video.Dispose();
        this.audio.Dispose();
        this.window.Destroy();
        this.texture?.Dispose();
        this.texture = null;
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// Linux shows mirrored devices, a <see cref="LinuxAirPlayWindow"/> each, when GStreamer has every element the two
/// pipelines use: its base and good plugins (on every GNOME and KDE desktop) and libav's decoders, which the package
/// recommends. Without one the receiver isn't advertised and the tab names the packages to install. GStreamer reads
/// which plugins there are as it starts, so the answer is kept until Notcho restarts, as the message says.
/// </summary>
[Singleton]
sealed class LinuxAirPlayDisplay(Notcho.Linux.LinuxAirPlayDisplayLocalized l) : IAirPlayDisplay
{
    /// <summary>Each element the pipelines make, and the package it comes in on Debian and Ubuntu, and on Fedora.</summary>
    internal static readonly (string Element, string Debian, string Fedora)[] Needed =
    [
        ("appsrc", "gstreamer1.0-plugins-base", "gstreamer1-plugins-base"),
        ("appsink", "gstreamer1.0-plugins-base", "gstreamer1-plugins-base"),
        ("videoconvert", "gstreamer1.0-plugins-base", "gstreamer1-plugins-base"),
        ("audioconvert", "gstreamer1.0-plugins-base", "gstreamer1-plugins-base"),
        ("audioresample", "gstreamer1.0-plugins-base", "gstreamer1-plugins-base"),
        ("volume", "gstreamer1.0-plugins-base", "gstreamer1-plugins-base"),
        ("autoaudiosink", "gstreamer1.0-plugins-good", "gstreamer1-plugins-good"),
        (LinuxAirPlayVideo.Decoder(VideoCodec.H264), "gstreamer1.0-libav", "gstreamer1-libav"),
        (LinuxAirPlayAudio.Decoder(AudioCodec.AacEld), "gstreamer1.0-libav", "gstreamer1-libav"),
        (LinuxAirPlayAudio.Decoder(AudioCodec.Alac), "gstreamer1.0-libav", "gstreamer1-libav")
    ];

    readonly Lazy<string?> missing = new(() => Describe(l));
    readonly Lazy<bool> h265 = new(() => Gst.Has(LinuxAirPlayVideo.Decoder(VideoCodec.H265)));

    public IAirPlayWindow Open(string title, ILogger logger) => new LinuxAirPlayWindow(title, logger);

    /// <summary>Recording isn't built on Linux yet.</summary>
    public bool CanRecord => false;

    public string? Missing => this.missing.Value;

    public bool CanShowH265 => this.h265.Value;

    static string? Describe(Notcho.Linux.LinuxAirPlayDisplayLocalized l)
    {
        if (!Gst.IsAvailable)
            return l.NoGStreamer;
        var lacking = Needed.Where(n => !Gst.Has(n.Element)).ToList();
        if (lacking.Count == 0)
            return null;
        return l.NoPluginsFormat(
            string.Join(", ", lacking.Select(n => n.Debian).Distinct()),
            string.Join(", ", lacking.Select(n => n.Fedora).Distinct()));
    }
}
