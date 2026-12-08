using System.Buffers;

namespace Notcho.AirPlay;

public enum VideoCodec
{
    H264,
    H265
}

public enum AudioCodec
{
    /// <summary>Apple Lossless: AirPlay audio from Music and the like.</summary>
    Alac,
    /// <summary>AAC-LC.</summary>
    Aac,
    /// <summary>AAC-ELD: the sound of a mirrored screen.</summary>
    AacEld
}

/// <summary>
/// The parameter sets a decoder starts from: SPS and PPS for H.264, VPS, SPS and PPS for H.265. Sent at the
/// start and whenever the picture changes size (a rotation).
/// </summary>
/// <param name="Width">The picture's size in pixels, as the device gives it.</param>
public sealed record VideoFormat(VideoCodec Codec, IReadOnlyList<byte[]> ParameterSets, int Width, int Height);

/// <summary>An encoded picture: NAL units, each after a 4-byte big-endian length (as VideoToolbox takes them).</summary>
/// <remarks>
/// Its bytes may be lent from <see cref="ArrayPool{T}.Shared"/>: the mirror stream's are, as pictures come 30 to
/// 60 times a second and a key frame is big enough for the large object heap. Whoever handles a frame last (the
/// window that decodes it) calls <see cref="Release"/> once it's done with it, which hands the bytes back; nothing
/// reads <see cref="Data"/> after that. A sink that keeps frames (to replay them later) simply doesn't release
/// them until then; a frame never released is only collected, as any array is.
/// </remarks>
public sealed class VideoFrame
{
    byte[]? lent;

    /// <param name="timestamp">When the device captured it, on its own clock, in seconds.</param>
    public VideoFrame(byte[] data, double timestamp)
    {
        this.Data = data;
        this.Timestamp = timestamp;
    }

    VideoFrame(byte[] lent, int length, double timestamp)
    {
        this.lent = lent;
        this.Data = lent.AsMemory(0, length);
        this.Timestamp = timestamp;
    }

    /// <summary>A frame of the first <paramref name="length"/> bytes of an array rented from the shared pool, handed back on <see cref="Release"/>.</summary>
    internal static VideoFrame Lent(byte[] rented, int length, double timestamp) => new(rented, length, timestamp);

    public ReadOnlyMemory<byte> Data { get; }

    /// <summary>When the device captured it, on its own clock, in seconds.</summary>
    public double Timestamp { get; }

    /// <summary>Hands lent bytes back to the pool; only the first call does anything.</summary>
    public void Release()
    {
        var lent = Interlocked.Exchange(ref this.lent, null);
        if (lent != null)
            ArrayPool<byte>.Shared.Return(lent);
    }

    /// <summary>
    /// The picture can be decoded on its own: it holds an IDR slice (H.264, NAL type 5) or an IRAP picture
    /// (H.265, NAL types 16 to 21). A recording starts at one.
    /// </summary>
    public bool IsKeyFrame(VideoCodec codec)
    {
        var data = this.Data.Span;
        var at = 0;
        while (at + 4 < data.Length)
        {
            var length = (data[at] << 24) | (data[at + 1] << 16) | (data[at + 2] << 8) | data[at + 3];
            if (length <= 0 || at + 4L + length > data.Length)
                return false;
            var header = data[at + 4];
            var key = codec == VideoCodec.H265 ? ((header >> 1) & 0x3F) is >= 16 and <= 21 : (header & 0x1F) == 5;
            if (key)
                return true;
            at += 4 + length;
        }
        return false;
    }
}

public sealed record AudioFormat(AudioCodec Codec, int SampleRate, int Channels, int SamplesPerFrame);

/// <summary>One encoded audio frame, decrypted.</summary>
/// <param name="RtpTimestamp">Its position in the stream, in samples.</param>
public sealed record AudioPacket(byte[] Data, uint RtpTimestamp, ushort Sequence);

/// <summary>
/// Where a connection's stream goes: set on the connection (see <see cref="AirPlayConnection.Sink"/>) when
/// it connects. Called from the connection's own threads, never the main one.
/// </summary>
public interface IMirrorSink
{
    /// <summary>The device said who it is (in SETUP).</summary>
    void Identified(string name, string model);

    void VideoFormatChanged(VideoFormat format);

    void VideoFrameReceived(VideoFrame frame);

    void AudioFormatChanged(AudioFormat format);

    void AudioPacketReceived(AudioPacket packet);

    /// <summary>The device's volume, in decibels: -30 (quietest) to 0, or -144 for muted.</summary>
    void VolumeChanged(double decibels);

    /// <summary>The device stopped mirroring (the screen went away) but may still be connected.</summary>
    void VideoStopped();

    /// <summary>The device stopped sending sound.</summary>
    void AudioStopped();
}
