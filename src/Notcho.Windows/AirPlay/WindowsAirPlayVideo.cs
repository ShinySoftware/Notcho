using System.Buffers;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Notcho.AirPlay;

namespace Notcho.Windows;

/// <summary>
/// A device's H.264 or H.265 decoded by Media Foundation's decoder (the HEVC Video Extensions' for H.265), in low
/// latency mode so each picture comes out as it goes in: fed Annex B (<see cref="AnnexB"/>), the parameter sets in front
/// of the first picture of each format, and read out as NV12. The latest picture is kept as it came; it's turned into
/// BGRA only when something shows it (<see cref="Bgra"/>), so a picture nobody looked at costs no conversion.
/// </summary>
sealed class WindowsAirPlayVideo : IDisposable
{
    const long PictureTicks = 333_333;

    readonly ILogger logger;
    readonly Lock gate = new();
    readonly Lock pictureGate = new();
    IMFTransform? decoder;
    VideoCodec? codec;
    byte[]? headers;
    IMFSample? output;
    IntPtr outputPointer;
    IMFMediaBuffer? outputBuffer;
    int outputSize;
    int decodedWidth;
    int decodedHeight;
    int stride;
    (int Width, int Height) shown;
    long time;
    bool warned;
    bool disposed;

    /// <summary>The latest picture, NV12 at <see cref="stride"/>, and the one being filled next.</summary>
    byte[]? latest;
    byte[]? spare;
    int latestStride;
    int latestPlaneHeight;
    (int Width, int Height)? size;
    /// <summary>The latest picture as BGRA, made from it when first asked for, and which picture it was made from.</summary>
    byte[]? bgra;
    long converted = -1;
    long pictures;

    public WindowsAirPlayVideo(ILogger logger) => this.logger = logger;

    /// <summary>The latest picture's size, or nothing before the first.</summary>
    public (int Width, int Height)? Size
    {
        get
        {
            lock (this.pictureGate)
                return this.size;
        }
    }

    /// <summary>A picture was decoded, on the receiver's thread.</summary>
    public event Action? Decoded;

    public void SetFormat(VideoFormat format)
    {
        lock (this.gate)
        {
            if (this.disposed)
                return;
            this.shown = (format.Width, format.Height);
            this.headers = AnnexB.ParameterSets(format);
            if (this.codec == format.Codec && this.decoder != null)
                return;
            this.Stop();
            var decoder = MediaFoundation.Decoder(format.Codec == VideoCodec.H265 ? MediaFoundation.Hevc : MediaFoundation.H264);
            if (decoder == null)
            {
                this.logger.LogWarning("AirPlay: Windows has no {Codec} decoder", format.Codec);
                return;
            }
            if (decoder.GetAttributes(out var attributes) >= 0 && ComInterop.Take<IMFAttributes>(attributes) is { } settings)
            {
                // Each picture out as soon as it's in: a mirror is about now, never about smoothness.
                settings.SetUINT32(in MediaFoundation.LowLatencyKey, 1);
                ComInterop.Release(settings);
            }
            var input = MediaFoundation.NewType();
            input.SetGUID(in MediaFoundation.MajorTypeKey, in MediaFoundation.VideoMajor);
            input.SetGUID(in MediaFoundation.SubtypeKey, format.Codec == VideoCodec.H265 ? MediaFoundation.Hevc : MediaFoundation.H264);
            input.SetUINT64(in MediaFoundation.FrameSizeKey, ((ulong)(uint)format.Width << 32) | (uint)format.Height);
            var accepted = decoder.SetInputType(0, input, 0);
            ComInterop.Release(input);
            if (accepted < 0 || !this.PickOutput(decoder))
            {
                this.logger.LogWarning("AirPlay: the {Codec} decoder didn't take the stream (0x{Result:X8})", format.Codec, accepted);
                ComInterop.Release(decoder);
                return;
            }
            decoder.ProcessMessage(MediaFoundation.MessageBeginStreaming, 0);
            decoder.ProcessMessage(MediaFoundation.MessageStartOfStream, 0);
            this.decoder = decoder;
            this.codec = format.Codec;
            this.warned = false;
            this.logger.LogInformation("AirPlay: {Codec} decoder started", format.Codec);
        }
    }

    /// <summary>NV12 out, at the size the decoder says now: at the start, and again when the stream changes.</summary>
    bool PickOutput(IMFTransform decoder)
    {
        for (uint index = 0; ; index++)
        {
            if (decoder.GetOutputAvailableType(0, index, out var pointer) < 0)
                return false;
            var type = ComInterop.Take<IMFMediaType>(pointer);
            if (type == null)
                return false;
            try
            {
                if (type.GetGUID(in MediaFoundation.SubtypeKey, out var subtype) >= 0 && subtype == MediaFoundation.Nv12)
                {
                    if (decoder.SetOutputType(0, type, 0) < 0)
                        return false;
                    type.GetUINT64(in MediaFoundation.FrameSizeKey, out var frame);
                    (this.decodedWidth, this.decodedHeight) = MediaFoundation.Split(frame);
                    this.stride = type.GetUINT32(in MediaFoundation.DefaultStrideKey, out var stride) >= 0 && (int)stride > 0 ? (int)stride : this.decodedWidth;
                    decoder.GetOutputStreamInfo(0, out var info);
                    var needed = Math.Max((int)info.Size, this.stride * this.decodedHeight * 3 / 2);
                    if (needed != this.outputSize)
                    {
                        this.LetGoOfOutput();
                        this.outputBuffer = MediaFoundation.NewBuffer(needed);
                        (this.output, this.outputPointer) = MediaFoundation.NewSampleWithPointer();
                        this.output.AddBuffer(this.outputBuffer);
                        this.outputSize = needed;
                    }
                    return true;
                }
            }
            finally
            {
                ComInterop.Release(type);
            }
        }
    }

    /// <summary>One picture, its bytes lent and handed back here.</summary>
    public void Push(VideoFrame frame)
    {
        try
        {
            lock (this.gate)
            {
                if (this.decoder is { } decoder)
                    this.Decode(decoder, frame.Data.Span);
            }
        }
        catch (Exception ex)
        {
            if (!this.warned)
                this.logger.LogWarning(ex, "AirPlay: a picture couldn't be decoded");
            this.warned = true;
        }
        finally
        {
            frame.Release();
        }
    }

    void Decode(IMFTransform decoder, ReadOnlySpan<byte> picture)
    {
        var headers = this.headers ?? [];
        var length = headers.Length + picture.Length;
        var bytes = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            headers.CopyTo(bytes, 0);
            picture.CopyTo(bytes.AsSpan(headers.Length));
            if (!AnnexB.FromLengths(bytes.AsSpan(headers.Length, picture.Length)))
                return;
            var buffer = MediaFoundation.NewBuffer(length);
            var sample = MediaFoundation.NewSample();
            try
            {
                Marshal.ThrowExceptionForHR(buffer.Lock(out var data, out _, out _));
                Marshal.Copy(bytes, 0, data, length);
                buffer.Unlock();
                buffer.SetCurrentLength((uint)length);
                sample.AddBuffer(buffer);
                sample.SetSampleTime(this.time);
                sample.SetSampleDuration(PictureTicks);
                this.time += PictureTicks;
                var result = decoder.ProcessInput(0, sample, 0);
                // Full: take out what's ready, then it takes this one.
                if (result == MediaFoundation.NotAccepting)
                {
                    this.Drain(decoder);
                    result = decoder.ProcessInput(0, sample, 0);
                }
                Marshal.ThrowExceptionForHR(result);
                this.headers = null;
            }
            finally
            {
                ComInterop.Release(sample);
                ComInterop.Release(buffer);
            }
            this.Drain(decoder);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(bytes);
        }
    }

    /// <summary>Every picture the decoder has ready, kept as it comes out.</summary>
    unsafe void Drain(IMFTransform decoder)
    {
        while (this.output != null && this.outputBuffer != null)
        {
            this.outputBuffer.SetCurrentLength(0);
            var request = new MediaFoundation.OutputBuffer { Sample = this.outputPointer };
            var result = decoder.ProcessOutput(0, 1, ref request, out _);
            if (request.Events != IntPtr.Zero)
                Marshal.Release(request.Events);
            if (result == MediaFoundation.NeedMoreInput)
                return;
            if (result == MediaFoundation.StreamChange)
            {
                // The real size, now the decoder has read the parameter sets; a rotation brings another.
                if (!this.PickOutput(decoder))
                    return;
                continue;
            }
            Marshal.ThrowExceptionForHR(result);
            this.outputBuffer.Lock(out var data, out _, out var current);
            try
            {
                this.Keep(new ReadOnlySpan<byte>((void*)data, (int)current));
            }
            finally
            {
                this.outputBuffer.Unlock();
            }
        }
    }

    void Keep(ReadOnlySpan<byte> nv12)
    {
        var planeHeight = this.decodedHeight;
        var length = this.stride * planeHeight * 3 / 2;
        if (nv12.Length < length || this.stride == 0)
            return;
        // What the device sent, never the decoder's padding to whole blocks.
        var width = Math.Min(this.shown.Width > 0 ? this.shown.Width : this.decodedWidth, this.decodedWidth);
        var height = Math.Min(this.shown.Height > 0 ? this.shown.Height : this.decodedHeight, this.decodedHeight);
        var first = false;
        lock (this.pictureGate)
        {
            var buffer = this.spare is { } kept && kept.Length == length ? kept : new byte[length];
            nv12[..length].CopyTo(buffer);
            this.spare = this.latest;
            this.latest = buffer;
            this.latestStride = this.stride;
            this.latestPlaneHeight = planeHeight;
            first = this.size == null;
            this.size = (width, height);
            this.pictures++;
        }
        if (first)
            this.logger.LogInformation("AirPlay: first picture decoded, {Width}x{Height}", width, height);
        this.Decoded?.Invoke();
    }

    /// <summary>
    /// The latest picture as top-down BGRA (opaque) and its size, converted once per picture from NV12, BT.709 video
    /// range as a device sends it; nothing before the first.
    /// </summary>
    public (byte[] Pixels, int Width, int Height)? Bgra()
    {
        lock (this.pictureGate)
        {
            if (this.latest is not { } nv12 || this.size is not { } size)
                return null;
            var length = size.Width * size.Height * 4;
            if (this.converted != this.pictures || this.bgra?.Length != length)
            {
                if (this.bgra?.Length != length)
                    this.bgra = new byte[length];
                Nv12.ToBgra(nv12, this.latestStride, this.latestPlaneHeight, size.Width, size.Height, this.bgra);
                this.converted = this.pictures;
            }
            return (this.bgra, size.Width, size.Height);
        }
    }

    void Stop()
    {
        if (this.decoder is { } decoder)
        {
            decoder.ProcessMessage(MediaFoundation.MessageFlush, 0);
            ComInterop.Release(decoder);
        }
        this.decoder = null;
        this.codec = null;
    }

    public void Dispose()
    {
        lock (this.gate)
        {
            this.disposed = true;
            this.Stop();
            this.LetGoOfOutput();
        }
    }

    void LetGoOfOutput()
    {
        ComInterop.Release(this.output);
        ComInterop.Release(this.outputBuffer);
        if (this.outputPointer != IntPtr.Zero)
            Marshal.Release(this.outputPointer);
        this.output = null;
        this.outputBuffer = null;
        this.outputPointer = IntPtr.Zero;
        this.outputSize = 0;
    }
}

/// <summary>NV12 (a plane of luma, then one of interleaved chroma at half size) to BGRA, BT.709 video range.</summary>
static class Nv12
{
    public static void ToBgra(ReadOnlySpan<byte> nv12, int stride, int planeHeight, int width, int height, Span<byte> bgra)
    {
        var chroma = nv12[(stride * planeHeight)..];
        for (var y = 0; y < height; y++)
        {
            var luma = nv12.Slice(y * stride, width);
            var uv = chroma.Slice(y / 2 * stride);
            var row = bgra.Slice(y * width * 4, width * 4);
            for (var x = 0; x < width; x++)
            {
                // Fixed point, scaled by 1024: 1.164 (Y), 1.793 (R from V), 0.213 and 0.533 (G), 2.112 (B from U).
                var c = (luma[x] - 16) * 1192;
                var u = uv[x & ~1] - 128;
                var v = uv[(x & ~1) + 1] - 128;
                row[x * 4] = Clamp((c + 2163 * u) >> 10);
                row[x * 4 + 1] = Clamp((c - 218 * u - 546 * v) >> 10);
                row[x * 4 + 2] = Clamp((c + 1836 * v) >> 10);
                row[x * 4 + 3] = 255;
            }
        }
    }

    static byte Clamp(int value) => (byte)Math.Clamp(value, 0, 255);
}
