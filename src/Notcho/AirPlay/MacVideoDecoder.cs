using CoreMedia;
using CoreVideo;
using Microsoft.Extensions.Logging;
using Notcho.AirPlay;
using VideoToolbox;

namespace Notcho.MacOS;

/// <summary>
/// H.264 or H.265 from a mirrored device, decoded in hardware by VideoToolbox. Each picture comes out as a
/// <see cref="CVPixelBuffer"/>; a new format (a rotation) starts a new session.
/// </summary>
sealed class MacVideoDecoder : IDisposable
{
    readonly Action<CVPixelBuffer, CMTime> decoded;
    readonly ILogger logger;
    readonly Lock gate = new();
    VTDecompressionSession? session;
    CMVideoFormatDescription? format;
    int failures;
    int decodeErrors;

    public MacVideoDecoder(Action<CVPixelBuffer, CMTime> decoded, ILogger logger)
    {
        this.decoded = decoded;
        this.logger = logger;
    }

    /// <summary>The format the frames are in now: what a passthrough recording writes them with.</summary>
    public CMVideoFormatDescription? Format
    {
        get
        {
            lock (this.gate)
                return this.format;
        }
    }

    public void SetFormat(VideoFormat video)
    {
        lock (this.gate)
        {
            var description = video.Codec == VideoCodec.H265
                ? CMVideoFormatDescription.FromHevcParameterSets(video.ParameterSets.ToList(), 4, null!, out var hevcError)
                : CMVideoFormatDescription.FromH264ParameterSets(video.ParameterSets.ToList(), 4, out var error);
            if (description == null)
            {
                this.logger.LogWarning("AirPlay: VideoToolbox didn't take the {Codec} parameter sets", video.Codec);
                return;
            }

            this.format = description;
            // A new session for every format: they're rare (the start, a rotation), and that's always safe.
            this.session?.WaitForAsynchronousFrames();
            this.session?.Dispose();
            var attributes = new CVPixelBufferAttributes
            {
                // What the display layer, the encoder and Core Image all take without converting.
                PixelFormatType = CVPixelFormatType.CV420YpCbCr8BiPlanarVideoRange,
                MetalCompatibility = true
            };
            this.session = VTDecompressionSession.Create(this.OnDecoded, description, null, attributes);
            if (this.session == null)
                this.logger.LogWarning("AirPlay: VideoToolbox couldn't start a {Codec} decoder", video.Codec);
            else
                this.logger.LogInformation("AirPlay: {Codec} decoder started for {Width}x{Height}", video.Codec, description.Dimensions.Width, description.Dimensions.Height);
        }
    }

    /// <summary>A frame wrapped for Core Media (one sample, its NAL units length-prefixed), or null before the format is known.</summary>
    public CMSampleBuffer? Wrap(VideoFrame frame)
    {
        CMVideoFormatDescription? description;
        lock (this.gate)
            description = this.format;
        if (description == null)
            return null;

        // The sample holds the native block; this wrapper's reference is let go once the sample is made.
        using var block = Copy(frame.Data.Span, out var blockError);
        if (block == null)
        {
            if (this.failures++ < 5)
                this.logger.LogWarning("AirPlay: couldn't wrap a frame ({Error})", blockError);
            return null;
        }

        var timing = new[] { new CMSampleTimingInfo { PresentationTimeStamp = CMTime.FromSeconds(frame.Timestamp, 90_000), DecodeTimeStamp = CMTime.Invalid, Duration = CMTime.Invalid } };
        var sample = CMSampleBuffer.CreateReady(block, description, 1, timing, [(nuint)frame.Data.Length], out var sampleError);
        if (sample == null && this.failures++ < 5)
            this.logger.LogWarning("AirPlay: couldn't make a sample of a frame ({Error})", sampleError);
        return sample;
    }

    /// <summary>
    /// A block of Core Media's own memory holding a copy of <paramref name="data"/>. Not one wrapping a managed
    /// array: that pins the array for as long as the sample lives, and a frame's bytes go back to a pool at once.
    /// </summary>
    internal static unsafe CMBlockBuffer? Copy(ReadOnlySpan<byte> data, out CMBlockBufferError error)
    {
        var length = (nuint)data.Length;
        var block = CMBlockBuffer.FromMemoryBlock(IntPtr.Zero, length, null, 0, length, CMBlockBufferFlags.AssureMemoryNow, out error);
        if (block == null)
            return null;
        fixed (byte* bytes = data)
            error = block.ReplaceDataBytes((IntPtr)bytes, 0, length);
        if (error == CMBlockBufferError.None)
            return block;
        block.Dispose();
        return null;
    }

    public void Decode(CMSampleBuffer sample)
    {
        lock (this.gate)
        {
            if (this.session == null)
                return;
            var status = this.session.DecodeFrame(sample, VTDecodeFrameFlags.EnableAsynchronousDecompression | VTDecodeFrameFlags.EnableTemporalProcessing, IntPtr.Zero, out _);
            if (status != VTStatus.Ok && this.failures++ < 5)
                this.logger.LogWarning("AirPlay: a frame didn't decode ({Status})", status);
        }
    }

    void OnDecoded(IntPtr sourceFrame, VTStatus status, VTDecodeInfoFlags flags, CVImageBuffer? buffer, CMTime presentationTimeStamp, CMTime presentationDuration)
    {
        if (status == VTStatus.Ok && buffer is CVPixelBuffer pixels)
            this.decoded(pixels, presentationTimeStamp);
        else if (this.decodeErrors++ < 5)
            this.logger.LogWarning("AirPlay: VideoToolbox returned {Status} with {Buffer}", status, buffer?.GetType().Name ?? "no picture");
    }

    public void Dispose()
    {
        lock (this.gate)
        {
            this.session?.WaitForAsynchronousFrames();
            this.session?.Dispose();
            this.session = null;
        }
    }
}
