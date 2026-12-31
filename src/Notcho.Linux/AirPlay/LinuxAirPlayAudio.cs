using System.Globalization;
using Microsoft.Extensions.Logging;
using Notcho.AirPlay;

namespace Notcho.Linux;

/// <summary>
/// A device's sound played by GStreamer in process: each packet into an <c>appsrc</c> (which keeps packets whole, as AAC
/// and Apple Lossless need), decoded by libav (<c>gstreamer1.0-libav</c>) from the same config every head starts from
/// (<see cref="AudioConfig"/>), at the device's volume, to the desktop's sound server.
/// </summary>
sealed class LinuxAirPlayAudio : IDisposable
{
    /// <summary>The decoder for each codec, libav's.</summary>
    public static string Decoder(AudioCodec codec) => codec == AudioCodec.Alac ? "avdec_alac" : "avdec_aac";

    readonly ILogger logger;
    readonly Lock gate = new();
    Gst.Pipeline? pipeline;
    IntPtr source;
    IntPtr volume;
    double level = 1;
    bool disposed;

    public LinuxAirPlayAudio(ILogger logger) => this.logger = logger;

    public void SetFormat(AudioFormat format)
    {
        lock (this.gate)
        {
            if (this.disposed)
                return;
            this.Stop();
            try
            {
                var pipeline = Gst.Launch(
                    $"appsrc name=source is-live=true do-timestamp=true format=time caps=\"{Caps(format)}\" ! " +
                    $"{Decoder(format.Codec)} ! audioconvert ! audioresample ! volume name=volume ! autoaudiosink");
                this.source = pipeline.Element("source");
                this.volume = pipeline.Element("volume");
                this.Apply();
                pipeline.Play();
                this.pipeline = pipeline;
                this.logger.LogInformation("AirPlay: {Codec} sound started", format.Codec);
            }
            catch (Exception ex)
            {
                this.logger.LogWarning(ex, "AirPlay: GStreamer couldn't play {Codec}", format.Codec);
            }
        }
    }

    /// <summary>What the <c>appsrc</c> says it pushes: AAC with its AudioSpecificConfig, or Apple Lossless with its atom.</summary>
    internal static string Caps(AudioFormat format)
    {
        var rate = $"rate=(int){AudioConfig.SampleRate},channels=(int){AudioConfig.Channels}";
        return AudioConfig.Specific(format) is { } config
            ? $"audio/mpeg,mpegversion=(int)4,stream-format=(string)raw,codec_data=(buffer){Convert.ToHexStringLower(config)},{rate}"
            : $"audio/x-alac,codec_data=(buffer){Convert.ToHexStringLower(AudioConfig.AlacAtom(format)!)},{rate}";
    }

    public void Push(AudioPacket packet)
    {
        lock (this.gate)
        {
            if (this.pipeline != null)
                Gst.Push(this.source, packet.Data);
        }
    }

    /// <summary>The device's volume, in decibels (-30 to 0, -144 muted), as a gain.</summary>
    public void SetVolume(double decibels)
    {
        lock (this.gate)
        {
            this.level = decibels <= -144 ? 0 : Math.Pow(10, Math.Clamp(decibels, -30, 0) / 20);
            this.Apply();
        }
    }

    void Apply()
    {
        if (this.volume != IntPtr.Zero)
            Gst.Set(this.volume, "volume", this.level.ToString("0.####", CultureInfo.InvariantCulture));
    }

    /// <summary>The device stopped sending sound: the pipeline goes until a new format comes.</summary>
    public void Stop()
    {
        lock (this.gate)
        {
            var pipeline = this.pipeline;
            this.pipeline = null;
            this.source = IntPtr.Zero;
            this.volume = IntPtr.Zero;
            pipeline?.Dispose();
        }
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
