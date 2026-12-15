using System.Diagnostics;
using System.Runtime.InteropServices;
using AudioToolbox;
using AVFoundation;
using CoreGraphics;
using CoreImage;
using CoreMedia;
using CoreVideo;
using Foundation;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// Records a mirrored device to .mov. Original writes the device's H.264/H.265 as it comes (no re-encoding), one
/// file per picture size, so a rotation starts the next file. Canvas re-encodes every picture onto a fixed
/// canvas, letterboxed in a colour, so it's one file whatever the device does. Sound is encoded to AAC.
/// </summary>
sealed class MacAirPlayRecorder
{
    const int SampleRate = 44100;
    const int Channels = 2;

    static readonly MacAirPlayRecorderLocalized L = new(Strings.For<MacAirPlayRecorder>());

    readonly string path;
    readonly AirPlayRecordingOptions options;
    readonly Lock gate = new();
    readonly List<string> files = [];
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly CIContext context = CIContext.Create();
    readonly CIColor background;
    AVAssetWriter? writer;
    AVAssetWriterInput? video;
    AVAssetWriterInput? audio;
    AVAssetWriterInputPixelBufferAdaptor? adaptor;
    CMFormatDescription? writing;
    CMAudioFormatDescription? pcm;
    CMTime? sessionStart;
    // The device's clock minus ours (in seconds) at the latest picture: lines the sound up with the pictures.
    double? videoOffset;
    double? audioStart;
    long audioFrames;
    bool stopped;

    public MacAirPlayRecorder(string path, AirPlayRecordingOptions options)
    {
        this.path = path;
        this.options = options;
        this.background = CIColor.FromRgb(Hex(options.Background, 1), Hex(options.Background, 3), Hex(options.Background, 5));
    }

    public TimeSpan Elapsed => this.clock.Elapsed;

    static nfloat Hex(string hex, int at) => int.TryParse(hex.AsSpan(at, 2), System.Globalization.NumberStyles.HexNumber, null, out var value) ? value / 255f : 0;

    double Now => this.clock.Elapsed.TotalSeconds;

    /// <summary>
    /// An encoded picture (Original mode), in the format it was encoded with. A file starts at a key frame: the
    /// pictures before one would refer to pictures it doesn't have.
    /// </summary>
    public void AppendEncoded(CMSampleBuffer sample, CMVideoFormatDescription format, bool keyFrame)
    {
        if (this.options.Mode != AirPlayRecordingMode.Original)
            return;
        lock (this.gate)
        {
            if (this.stopped)
                return;
            this.videoOffset = sample.PresentationTimeStamp.Seconds - this.Now;

            // A different picture size can't go in the same track: that file is finished and the next begun.
            if (this.writing != null && !SameSize(this.writing, format))
                this.Finish();
            if (this.writer == null && !keyFrame)
                return;
            if (this.writer == null)
            {
                this.Open(format);
                this.writing = format;
            }
            this.StartSession(sample.PresentationTimeStamp);
            if (this.video is { ReadyForMoreMediaData: true })
                this.video.AppendSampleBuffer(sample);
        }
    }

    /// <summary>A decoded picture (Canvas mode): scaled to fit the canvas and centred on its colour.</summary>
    public void AppendDecoded(CVPixelBuffer pixels, CMTime time)
    {
        if (this.options.Mode != AirPlayRecordingMode.Canvas)
            return;
        lock (this.gate)
        {
            if (this.stopped)
                return;
            this.videoOffset = time.Seconds - this.Now;
            if (this.writer == null)
                this.Open(null);
            this.StartSession(time);
            if (this.adaptor is not { } adaptor || this.video is not { ReadyForMoreMediaData: true } || adaptor.PixelBufferPool is not { } pool)
                return;

            using var canvas = pool.CreatePixelBuffer(null, out var error);
            if (canvas == null)
                return;
            using var image = new CIImage(pixels);
            var width = (double)this.options.CanvasWidth;
            var height = (double)this.options.CanvasHeight;
            var scale = Math.Min(width / image.Extent.Width, height / image.Extent.Height);
            var placed = image.ImageByApplyingTransform(CGAffineTransform.MakeScale((nfloat)scale, (nfloat)scale));
            placed = placed.ImageByApplyingTransform(CGAffineTransform.MakeTranslation((nfloat)((width - placed.Extent.Width) / 2), (nfloat)((height - placed.Extent.Height) / 2)));
            var backdrop = new CIImage(this.background).ImageByCroppingToRect(new CGRect(0, 0, width, height));
            this.context.Render(placed.CreateByCompositingOverImage(backdrop), canvas);
            adaptor.AppendPixelBufferWithPresentationTime(canvas, time);
        }
    }

    /// <summary>Decoded sound, 16-bit stereo: timed from when it arrives, against the pictures' clock.</summary>
    public void AppendSound(short[] samples)
    {
        lock (this.gate)
        {
            if (this.stopped || this.audio is not { } input || this.sessionStart == null || this.videoOffset is not { } offset)
                return;

            this.audioStart ??= this.Now + offset;
            var time = CMTime.FromSeconds(this.audioStart.Value + (double)this.audioFrames / SampleRate, SampleRate);
            this.audioFrames += samples.Length / Channels;
            if (!input.ReadyForMoreMediaData)
                return;

            using var sample = this.Sound(samples, time);
            if (sample != null)
                input.AppendSampleBuffer(sample);
        }
    }

    CMSampleBuffer? Sound(short[] samples, CMTime time)
    {
        if (this.pcm == null)
        {
            using var description = new AVAudioFormat(AVAudioCommonFormat.PCMInt16, SampleRate, Channels, interleaved: true);
            this.pcm = description.FormatDescription;
        }
        if (this.pcm == null)
            return null;

        // Copied into Core Media's own memory (no array pinned until the sample's collected); the sample holds
        // the native block, so this wrapper's reference is let go once it's made.
        using var block = MacVideoDecoder.Copy(MemoryMarshal.AsBytes(samples.AsSpan()), out _);
        return block == null ? null : CMSampleBuffer.CreateWithPacketDescriptions(block, this.pcm, samples.Length / Channels, time, null!, out _);
    }

    void StartSession(CMTime time)
    {
        if (this.sessionStart != null || this.writer == null)
            return;
        this.writer.StartSessionAtSourceTime(time);
        this.sessionStart = time;
    }

    /// <summary>A new file (the first, or the next after a rotation), with its picture and sound inputs.</summary>
    void Open(CMFormatDescription? passthrough)
    {
        var target = this.files.Count == 0 ? this.path : Next(this.path, this.files.Count + 1);
        if (File.Exists(target))
            File.Delete(target);

        var writer = AVAssetWriter.FromUrl(NSUrl.FromFilename(target), AVFileTypes.QuickTimeMovie.GetConstant()!, out var error)
            ?? throw new IOException(L.NotCreatedFormat(error?.LocalizedDescription ?? ""));

        AVAssetWriterInput video;
        if (passthrough != null)
        {
            video = new AVAssetWriterInput(AVMediaTypes.Video.GetConstant()!, (AVVideoSettingsCompressed?)null, passthrough) { ExpectsMediaDataInRealTime = true };
        }
        else
        {
            video = new AVAssetWriterInput(AVMediaTypes.Video.GetConstant()!, new AVVideoSettingsCompressed(new NSDictionary(
                AVVideo.CodecKey, AVVideoCodecType.H264.GetConstant()!,
                AVVideo.WidthKey, NSNumber.FromInt32(this.options.CanvasWidth),
                AVVideo.HeightKey, NSNumber.FromInt32(this.options.CanvasHeight),
                AVVideo.CompressionPropertiesKey, new NSDictionary(
                    AVVideo.AverageBitRateKey, NSNumber.FromInt32(Math.Clamp(this.options.CanvasWidth * this.options.CanvasHeight * 6, 4_000_000, 30_000_000)),
                    AVVideo.ExpectedSourceFrameRateKey, NSNumber.FromInt32(60)
                )
            )))
            {
                ExpectsMediaDataInRealTime = true
            };
            this.adaptor = new AVAssetWriterInputPixelBufferAdaptor(video, new CVPixelBufferAttributes
            {
                PixelFormatType = CVPixelFormatType.CV32BGRA,
                Width = this.options.CanvasWidth,
                Height = this.options.CanvasHeight
            });
        }
        Add(writer, video);

        var audio = new AVAssetWriterInput(AVMediaTypes.Audio.GetConstant()!, new AudioSettings
        {
            Format = AudioFormatType.MPEG4AAC,
            NumberChannels = Channels,
            SampleRate = SampleRate,
            EncoderBitRate = 160_000
        })
        {
            ExpectsMediaDataInRealTime = true
        };
        Add(writer, audio);

        if (!writer.StartWriting())
            throw new IOException(L.NotStartedFormat(writer.Error?.LocalizedDescription ?? ""));

        this.writer = writer;
        this.video = video;
        this.audio = audio;
        this.sessionStart = null;
        this.audioStart = null;
        this.audioFrames = 0;
        this.files.Add(target);
    }

    static void Add(AVAssetWriter writer, AVAssetWriterInput input)
    {
        if (!writer.CanAddInput(input))
            throw new InvalidOperationException(L.SettingsRejected);
        writer.AddInput(input);
    }

    /// <summary>"Screen Recording 2026-12-03 at 17.20.11 2.mov" after "… 17.20.11.mov".</summary>
    static string Next(string path, int number)
        => Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileNameWithoutExtension(path)} {number}{Path.GetExtension(path)}");

    static bool SameSize(CMFormatDescription a, CMFormatDescription b)
        => a is CMVideoFormatDescription va && b is CMVideoFormatDescription vb && va.Dimensions.Width == vb.Dimensions.Width && va.Dimensions.Height == vb.Dimensions.Height;

    /// <summary>Finishes the file being written (without waiting for it: <see cref="StopAsync"/> waits).</summary>
    void Finish()
    {
        if (this.writer is not { } writer)
            return;
        this.video?.MarkAsFinished();
        this.audio?.MarkAsFinished();
        if (this.sessionStart == null)
            writer.CancelWriting();
        else
            writer.FinishWriting(() => writer.Dispose());
        this.writer = null;
        this.video = null;
        this.audio = null;
        this.adaptor = null;
        this.writing = null;
    }

    /// <summary>Finishes writing: the files written, empty ones left out.</summary>
    public async Task<IReadOnlyList<string>> StopAsync()
    {
        AVAssetWriter? last;
        bool started;
        lock (this.gate)
        {
            this.stopped = true;
            last = this.writer;
            started = this.sessionStart != null;
            this.video?.MarkAsFinished();
            this.audio?.MarkAsFinished();
            this.writer = null;
        }

        if (last != null && started)
        {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            last.FinishWriting(() => done.TrySetResult());
            await done.Task;
            last.Dispose();
        }
        else
        {
            last?.CancelWriting();
        }

        // Earlier files (before a rotation) were finished on their own: give them a moment to close.
        await Task.Delay(200);
        return this.files.Where(f => File.Exists(f) && new FileInfo(f).Length > 0).ToList();
    }
}
