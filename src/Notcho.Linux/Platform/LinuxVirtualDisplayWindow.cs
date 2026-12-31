using System.Globalization;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// A virtual display shown live in a GTK window of its own, as the Mac's is: share this one window in a call and the
/// others see a clean desktop at the display's size. It shows the display's frames as the display's own read hands them
/// over (<see cref="VirtualFrames"/>), the latest at once as it opens, in a picture scaled to the window.
/// </summary>
/// <remarks>
/// The window never reads the stream itself: the desktop sends a virtual monitor's picture only when something on it
/// changes, so a reader that joined later would show nothing while the monitor was still. Keep on top asks the window
/// manager on X11 (the head runs GTK through XWayland where it can); on Wayland itself nothing can float a window, and the
/// switch does nothing there. Called on GTK's main thread; frames arrive on the reading thread and are handed to it.
/// </remarks>
sealed class LinuxVirtualDisplayWindow : IVirtualDisplayWindow
{
    const int IdlePriority = 200;
    /// <summary>How big the window is when it fits: as wide as this, never more than the display.</summary>
    const int FitWidth = 960;

    readonly VirtualDisplaySpec spec;
    readonly VirtualFrames frames;
    readonly Gtk.Window window;
    readonly Gtk.Picture picture;
    /// <summary>What the window says when the display's stream stops on its own.</summary>
    readonly string ended;
    Gdk.MemoryTexture? texture;
    /// <summary>A frame is waiting for GTK's main thread: later ones wait until it's shown, and the latest is shown then.</summary>
    int pending;
    bool keepOnTop;
    bool disposed;

    public LinuxVirtualDisplayWindow(VirtualFrames frames, VirtualDisplaySpec spec, LinuxVirtualDisplaysLocalized l)
    {
        this.spec = spec;
        this.frames = frames;
        this.ended = l.StreamEnded;

        this.picture = Gtk.Picture.New();
        this.picture.SetContentFit(Gtk.ContentFit.Contain);
        this.picture.SetCanShrink(true);
        this.window = Gtk.Window.New();
        this.window.SetTitle(l.WindowTitleFormat($"{spec.Width} × {spec.Height}"));
        this.window.SetChild(this.picture);
        this.window.OnCloseRequest += (_, _) =>
        {
            // The service closes it when it hears; the display stays.
            this.Closed?.Invoke(this, EventArgs.Empty);
            return true;
        };
        this.window.OnMap += (_, _) => X11.Above(this.window, this.keepOnTop);
        this.Resize(AirPlayWindowSize.Fit);
        this.window.Present();

        frames.Arrived += this.OnArrived;
        frames.Stopped += this.OnStopped;
        // What the display shows now, which may not change for a while.
        this.OnArrived();
        if (frames.HasStopped)
            this.OnStopped();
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
            X11.Above(this.window, value);
        }
    }

    /// <summary>The display's pixels, half of them, or a comfortable size; the picture scales to whatever the window is.</summary>
    public void Resize(AirPlayWindowSize size)
    {
        var scale = size switch
        {
            AirPlayWindowSize.Actual => 1.0,
            AirPlayWindowSize.Half => 0.5,
            _ => Math.Min(1.0, (double)FitWidth / this.spec.Width)
        };
        this.window.SetDefaultSize((int)(this.spec.Width * scale), (int)(this.spec.Height * scale));
    }

    public ValueTask DisposeAsync()
    {
        if (this.disposed)
            return ValueTask.CompletedTask;
        this.disposed = true;
        this.frames.Arrived -= this.OnArrived;
        this.frames.Stopped -= this.OnStopped;
        this.window.Destroy();
        this.texture?.Dispose();
        this.texture = null;
        return ValueTask.CompletedTask;
    }

    /// <summary>A new frame, on the reading thread: shown on GTK's main thread unless one is already waiting there.</summary>
    void OnArrived()
    {
        if (Interlocked.Exchange(ref this.pending, 1) == 0)
            GLib.Functions.IdleAdd(IdlePriority, this.Show);
    }

    void OnStopped() => GLib.Functions.IdleAdd(IdlePriority, () =>
    {
        if (!this.disposed)
        {
            this.Problem = this.ended;
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
        return false;
    });

    bool Show()
    {
        Volatile.Write(ref this.pending, 0);
        if (this.disposed)
            return false;
        var texture = this.frames.Texture();
        if (texture == null)
            return false;
        this.picture.SetPaintable(texture);
        this.texture?.Dispose();
        this.texture = texture;
        return false;
    }
}

/// <summary>
/// A virtual display's frames as its one reader hands them over, scaled to at most <see cref="MaxWidth"/> across, BGRA,
/// at most <see cref="PerSecond"/> a second: the latest kept for a window opened later, and each said as it comes. The
/// desktop sends a frame only when the display changes, so a still display costs nothing.
/// </summary>
sealed class VirtualFrames
{
    public const int MaxWidth = 1280;
    public const int PerSecond = 15;

    readonly Lock gate = new();
    byte[]? latest;
    byte[]? spare;

    public VirtualFrames(VirtualDisplaySpec spec)
    {
        var scale = Math.Min(1.0, (double)MaxWidth / spec.PixelWidth);
        this.Width = Even(spec.PixelWidth * scale);
        this.Height = Even(spec.PixelHeight * scale);
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>The display's stream stopped for good.</summary>
    public bool HasStopped { get; private set; }

    /// <summary>A frame came, on the reading thread.</summary>
    public event Action? Arrived;

    /// <summary>The display's stream stopped for good, on whichever thread heard it.</summary>
    public event Action? Stopped;

    /// <summary>What GStreamer writes after reading the stream: the frames converted, scaled and paced for <see cref="Read"/>.</summary>
    public IEnumerable<string> Pipeline()
    {
        var caps = String.Create(CultureInfo.InvariantCulture, $"video/x-raw,format=BGRA,width={this.Width},height={this.Height},framerate={PerSecond}/1");
        return ["videoconvert", "!", "videoscale", "!", "videorate", "!", caps, "!", "fdsink", "fd=1"];
    }

    /// <summary>
    /// Whole frames off GStreamer's output until it ends, into two buffers taken in turn, so nothing is made for each
    /// frame: the one just read becomes the latest, and the one it replaces is read into next.
    /// </summary>
    public void Read(Stream stream)
    {
        var size = this.Width * this.Height * 4;
        try
        {
            while (true)
            {
                var buffer = Interlocked.Exchange(ref this.spare, null) ?? new byte[size];
                stream.ReadExactly(buffer);
                lock (this.gate)
                {
                    this.spare = this.latest;
                    this.latest = buffer;
                }
                this.Arrived?.Invoke();
            }
        }
        catch (EndOfStreamException)
        {
            // GStreamer stopped: the display's read decides what that means.
        }
        catch (IOException)
        {
            // The same, from a pipe closed under the read.
        }
    }

    /// <summary>The latest frame as a texture, copied while it's held, or nothing before the first.</summary>
    public Gdk.MemoryTexture? Texture()
    {
        lock (this.gate)
        {
            if (this.latest == null)
                return null;
            using var bytes = GLib.Bytes.New(this.latest);
            return Gdk.MemoryTexture.New(this.Width, this.Height, Gdk.MemoryFormat.B8g8r8a8Premultiplied, bytes, (nuint)(this.Width * 4));
        }
    }

    public void Stop()
    {
        this.HasStopped = true;
        this.Stopped?.Invoke();
    }

    static int Even(double value) => Math.Max(2, (int)value / 2 * 2);
}
