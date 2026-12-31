using System.Buffers;
using Microsoft.Extensions.Logging;
using Notcho.AirPlay;

namespace Notcho.Linux;

/// <summary>
/// A device's H.264 or H.265 decoded by GStreamer in process: frames go into an <c>appsrc</c> as Annex B (start codes in
/// place of the lengths, the parameter sets in front of the first picture of each format), through libav's decoder
/// (<c>gstreamer1.0-libav</c>), converted to BGRA and pulled from an <c>appsink</c> on a thread of their own. The latest
/// picture is kept for the window and a screenshot, in two buffers taken in turn so nothing is made for each one.
/// </summary>
sealed class LinuxAirPlayVideo : IDisposable
{
    /// <summary>The decoder for each codec, libav's: one package has both, and every distribution has it.</summary>
    public static string Decoder(VideoCodec codec) => codec == VideoCodec.H265 ? "avdec_h265" : "avdec_h264";

    readonly ILogger logger;
    readonly Lock gate = new();
    Gst.Pipeline? pipeline;
    IntPtr source;
    VideoCodec? codec;
    byte[]? headers;
    Thread? puller;
    byte[]? latest;
    byte[]? spare;
    bool disposed;

    public LinuxAirPlayVideo(ILogger logger) => this.logger = logger;

    /// <summary>The latest picture's size, or nothing before the first.</summary>
    public (int Width, int Height)? Size { get; private set; }

    /// <summary>A picture was decoded, on the pulling thread.</summary>
    public event Action? Decoded;

    /// <summary>A new format: a pipeline for its codec (made again only when the codec changes), its parameter sets put in front of the next picture.</summary>
    public void SetFormat(VideoFormat format)
    {
        lock (this.gate)
        {
            if (this.disposed)
                return;
            if (this.codec != format.Codec || this.pipeline == null)
                this.Start(format.Codec);
            this.headers = AnnexB.ParameterSets(format);
        }
    }

    void Start(VideoCodec codec)
    {
        this.Stop();
        var caps = codec == VideoCodec.H265 ? "video/x-h265" : "video/x-h264";
        // Live, stamped as it arrives, shown at once: a mirror is about now, never about catching up.
        var pipeline = Gst.Launch(
            $"appsrc name=source is-live=true do-timestamp=true format=time caps=\"{caps},stream-format=byte-stream,alignment=au\" ! " +
            $"{Decoder(codec)} ! videoconvert ! video/x-raw,format=BGRA ! appsink name=sink sync=false max-buffers=2 drop=true");
        this.source = pipeline.Element("source");
        var sink = pipeline.Element("sink");
        pipeline.Play();
        this.pipeline = pipeline;
        this.codec = codec;
        var thread = new Thread(() => this.PullAll(pipeline, sink)) { IsBackground = true, Name = "AirPlay pictures" };
        this.puller = thread;
        thread.Start();
        this.logger.LogInformation("AirPlay: {Codec} decoder started", codec);
    }

    /// <summary>One picture, its bytes lent and handed back here.</summary>
    public void Push(VideoFrame frame)
    {
        try
        {
            lock (this.gate)
            {
                if (this.pipeline == null)
                    return;
                var headers = this.headers ?? [];
                var length = headers.Length + frame.Data.Length;
                var bytes = ArrayPool<byte>.Shared.Rent(length);
                try
                {
                    headers.CopyTo(bytes, 0);
                    var picture = bytes.AsSpan(headers.Length, frame.Data.Length);
                    frame.Data.Span.CopyTo(picture);
                    if (!AnnexB.FromLengths(picture))
                        return;
                    Gst.Push(this.source, bytes.AsSpan(0, length));
                    this.headers = null;
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(bytes);
                }
            }
        }
        finally
        {
            frame.Release();
        }
    }

    void PullAll(Gst.Pipeline pipeline, IntPtr sink)
    {
        var said = false;
        while (true)
        {
            lock (this.gate)
            {
                if (this.disposed || this.pipeline != pipeline)
                    return;
            }
            Gst.Pull(sink, TimeSpan.FromMilliseconds(200), this.Keep);
            if (!said && pipeline.TakeError() is { } error)
            {
                said = true;
                this.logger.LogWarning("AirPlay: the decoder stopped ({Error})", error);
            }
        }
    }

    void Keep(int width, int height, ReadOnlySpan<byte> data)
    {
        var size = width * height * 4;
        if (data.Length < size)
            return;
        var buffer = Interlocked.Exchange(ref this.spare, null);
        if (buffer == null || buffer.Length != size)
            buffer = new byte[size];
        data[..size].CopyTo(buffer);
        lock (this.gate)
        {
            this.spare = this.latest;
            this.latest = buffer;
            this.Size = (width, height);
        }
        this.Decoded?.Invoke();
    }

    /// <summary>The latest picture as a texture, copied while it's held, or nothing before the first.</summary>
    public Gdk.MemoryTexture? Texture()
    {
        lock (this.gate)
        {
            if (this.latest == null || this.Size is not { } size || this.latest.Length != size.Width * size.Height * 4)
                return null;
            using var bytes = GLib.Bytes.New(this.latest);
            return Gdk.MemoryTexture.New(size.Width, size.Height, Gdk.MemoryFormat.B8g8r8a8, bytes, (nuint)(size.Width * 4));
        }
    }

    void Stop()
    {
        var pipeline = this.pipeline;
        this.pipeline = null;
        this.source = IntPtr.Zero;
        this.codec = null;
        // The puller sees the pipeline has changed within its wait, and goes; then it's let go of.
        var thread = this.puller;
        this.puller = null;
        if (pipeline != null)
            _ = Task.Run(() =>
            {
                thread?.Join(TimeSpan.FromSeconds(1));
                pipeline.Dispose();
            });
    }

    public void Dispose()
    {
        lock (this.gate)
        {
            this.disposed = true;
            this.Stop();
        }
    }
}
