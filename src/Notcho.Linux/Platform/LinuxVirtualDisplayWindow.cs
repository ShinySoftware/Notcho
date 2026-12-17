using System.Diagnostics;
using System.Globalization;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// A virtual display shown live in a GTK window of its own, as the Mac's is: share this one window in a call and the
/// others see a clean desktop at the display's size. GStreamer reads the display's PipeWire stream (taking over from
/// the display's own read, which starts again when the window closes), scales it to at most <see cref="MaxFrameWidth"/>
/// across and writes raw frames to its output, which are shown in a picture, scaled to the window, a few a second.
/// </summary>
/// <remarks>
/// Keep on top asks the window manager on X11 (the head runs GTK through XWayland where it can); on Wayland itself
/// nothing can float a window, and the switch does nothing there. Called on GTK's main thread; frames are read on a
/// thread of their own and handed to it.
/// </remarks>
sealed class LinuxVirtualDisplayWindow : IVirtualDisplayWindow
{
    const int MaxFrameWidth = 1280;
    const int FramesPerSecond = 15;
    const int IdlePriority = 200;
    /// <summary>How big the window is when it fits: as wide as this, never more than the display.</summary>
    const int FitWidth = 960;

    readonly VirtualDisplaySpec spec;
    readonly Action resume;
    readonly Gtk.Window window;
    readonly Gtk.Picture picture;
    readonly Process? reader;
    readonly int frameWidth;
    readonly int frameHeight;
    /// <summary>What the window says when GStreamer stops on its own.</summary>
    readonly string ended;
    Gdk.MemoryTexture? texture;
    /// <summary>A frame is waiting for GTK's main thread: later ones are dropped until it's shown.</summary>
    int pending;
    bool keepOnTop;
    bool disposed;

    public LinuxVirtualDisplayWindow(uint node, VirtualDisplaySpec spec, bool sized, LinuxVirtualDisplaysLocalized l, Action resume)
    {
        this.spec = spec;
        this.resume = resume;
        this.ended = l.StreamEnded;
        var scale = Math.Min(1.0, (double)MaxFrameWidth / spec.PixelWidth);
        this.frameWidth = Even(spec.PixelWidth * scale);
        this.frameHeight = Even(spec.PixelHeight * scale);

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

        var caps = $"video/x-raw,format=BGRA,width={this.frameWidth.ToString(CultureInfo.InvariantCulture)},height={this.frameHeight.ToString(CultureInfo.InvariantCulture)},framerate={FramesPerSecond.ToString(CultureInfo.InvariantCulture)}/1";
        var info = LinuxVirtualDisplays.Pipeline(node, spec, sized, ["videoconvert", "!", "videoscale", "!", "videorate", "!", caps, "!", "fdsink", "fd=1"]);
        info.RedirectStandardOutput = true;
        try
        {
            this.reader = Process.Start(info);
            if (this.reader != null)
            {
                this.reader.ErrorDataReceived += (_, _) => { };
                this.reader.BeginErrorReadLine();
                var thread = new Thread(this.ReadFrames) { IsBackground = true, Name = "Virtual display frames" };
                thread.Start(this.reader);
            }
        }
        catch
        {
            this.Problem = l.NoGStreamer;
        }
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
        try
        {
            this.reader?.Kill();
        }
        catch
        {
            // Gone already.
        }
        this.reader?.Dispose();
        this.window.Destroy();
        this.texture?.Dispose();
        this.texture = null;
        // The display's own read again, so it stays without the window.
        this.resume();
        return ValueTask.CompletedTask;
    }

    /// <summary>Whole frames off GStreamer's output, each handed to GTK's main thread unless the last is still waiting.</summary>
    void ReadFrames(object? state)
    {
        var process = (Process)state!;
        var size = this.frameWidth * this.frameHeight * 4;
        var stream = process.StandardOutput.BaseStream;
        try
        {
            while (!this.disposed)
            {
                var frame = new byte[size];
                stream.ReadExactly(frame);
                if (Interlocked.Exchange(ref this.pending, 1) == 0)
                    GLib.Functions.IdleAdd(IdlePriority, () => this.Show(frame));
            }
        }
        catch (EndOfStreamException)
        {
            // GStreamer stopped: said below, unless the window was closed.
        }
        catch (IOException)
        {
            // The same, from a pipe closed under the read.
        }
        if (!this.disposed)
            GLib.Functions.IdleAdd(IdlePriority, () =>
            {
                this.Problem = this.ended;
                this.Changed?.Invoke(this, EventArgs.Empty);
                return false;
            });
    }

    bool Show(byte[] frame)
    {
        Volatile.Write(ref this.pending, 0);
        if (this.disposed)
            return false;
        // GLib takes its own copy, so the frame is let go of once the texture's made.
        using var bytes = GLib.Bytes.New(frame);
        var texture = Gdk.MemoryTexture.New(this.frameWidth, this.frameHeight, Gdk.MemoryFormat.B8g8r8a8Premultiplied, bytes, (nuint)(this.frameWidth * 4));
        this.picture.SetPaintable(texture);
        this.texture?.Dispose();
        this.texture = texture;
        return false;
    }

    static int Even(double value) => Math.Max(2, (int)value / 2 * 2);
}
