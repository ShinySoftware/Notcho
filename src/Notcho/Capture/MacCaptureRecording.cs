using System.Diagnostics;
using AudioToolbox;
using AVFoundation;
using CoreFoundation;
using CoreGraphics;
using CoreMedia;
using CoreVideo;
using Foundation;
using ScreenCaptureKit;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// A screen recording: an <see cref="SCStream"/>'s frames (and its system audio and microphone, when asked for) written
/// as they arrive by an AVAssetWriter, H.264 and AAC in a QuickTime movie. The file starts at the first frame with
/// pixels in it; frames ScreenCaptureKit marks idle (nothing on screen changed) carry none and are passed over, and the
/// movie simply holds the last picture through them.
/// </summary>
sealed class MacCaptureRecording : NSObject, ISCStreamOutput, ICaptureRecording
{
    const int FrameRate = 30;
    // Thrown from the static start as well as the instance: no instance to take it from there.
    static readonly MacCaptureRecordingLocalized L = new(Strings.For<MacCaptureRecording>());

    readonly AVAssetWriter writer;
    readonly AVAssetWriterInput video;
    readonly AVAssetWriterInput? audio;
    readonly AVAssetWriterInput? microphone;
    readonly DispatchQueue queue = new("net.shiny.notcho.capture");
    readonly Stopwatch clock = new();
    readonly object gate = new();
    readonly Watcher watcher;
    /// <summary>The outputs added to the stream, removed again when it's let go (the stream holds this object through them).</summary>
    readonly List<SCStreamOutputType> outputs = [];
    SCStream? stream;
    bool started;
    bool finished;
    Task? stopping;

    MacCaptureRecording(AVAssetWriter writer, AVAssetWriterInput video, AVAssetWriterInput? audio, AVAssetWriterInput? microphone)
    {
        this.writer = writer;
        this.video = video;
        this.audio = audio;
        this.microphone = microphone;
        this.watcher = new Watcher(this);
    }

    public TimeSpan Elapsed => this.clock.Elapsed;

    public event EventHandler<string?>? Ended;

    /// <summary>Starts the stream and the writer; returns once ScreenCaptureKit has started capturing.</summary>
    /// <param name="source">The part of the display an area is cropped to, in points; null for all of it.</param>
    public static async Task<MacCaptureRecording> StartAsync(SCContentFilter filter, CGRect? source, (int Width, int Height) pixels, CaptureSettings settings, string path)
    {
        if (File.Exists(path))
            File.Delete(path); // AVAssetWriter refuses to overwrite

        var writer = AVAssetWriter.FromUrl(NSUrl.FromFilename(path), AVFileTypes.QuickTimeMovie.GetConstant()!, out var error)
            ?? throw new IOException(L.NotCreatedFormat(error?.LocalizedDescription ?? ""));

        var video = new AVAssetWriterInput(AVMediaTypes.Video.GetConstant()!, new AVVideoSettingsCompressed(new NSDictionary(
            AVVideo.CodecKey, AVVideoCodecType.H264.GetConstant()!,
            AVVideo.WidthKey, NSNumber.FromInt32(pixels.Width),
            AVVideo.HeightKey, NSNumber.FromInt32(pixels.Height),
            AVVideo.CompressionPropertiesKey, new NSDictionary(
                AVVideo.AverageBitRateKey, NSNumber.FromInt32(Bitrate(pixels.Width, pixels.Height)),
                AVVideo.ExpectedSourceFrameRateKey, NSNumber.FromInt32(FrameRate),
                AVVideo.MaxKeyFrameIntervalKey, NSNumber.FromInt32(FrameRate * 2)
            )
        )))
        {
            ExpectsMediaDataInRealTime = true
        };
        Add(writer, video);

        var audio = settings.SystemAudio ? Sound(2) : null;
        if (audio != null)
            Add(writer, audio);
        var microphone = settings.Microphone && OperatingSystem.IsMacOSVersionAtLeast(15) ? Sound(1) : null;
        if (microphone != null)
            Add(writer, microphone);

        var config = new SCStreamConfiguration
        {
            Width = (nuint)pixels.Width,
            Height = (nuint)pixels.Height,
            MinimumFrameInterval = new CMTime(1, FrameRate),
            // What the H.264 encoder takes, so frames go to it without a conversion.
            PixelFormat = CVPixelFormatType.CV420YpCbCr8BiPlanarVideoRange,
            ShowsCursor = settings.ShowCursor,
            QueueDepth = 6,
            CapturesAudio = audio != null,
            SampleRate = 48_000,
            ChannelCount = 2,
            // Notcho's own sounds (a timer's alert) stay out of it.
            ExcludesCurrentProcessAudio = true
        };
        if (source is { } rect)
            config.SourceRect = rect;
        if (microphone != null && OperatingSystem.IsMacOSVersionAtLeast(15))
            config.CaptureMicrophone = true;

        var recording = new MacCaptureRecording(writer, video, audio, microphone);
        try
        {
            var stream = new SCStream(filter, config, recording.watcher);
            recording.stream = stream;
            AddOutput(stream, recording, SCStreamOutputType.Screen);
            if (audio != null)
                AddOutput(stream, recording, SCStreamOutputType.Audio);
            if (microphone != null && OperatingSystem.IsMacOSVersionAtLeast(15))
                AddOutput(stream, recording, SCStreamOutputType.Microphone);

            if (!writer.StartWriting())
                throw new IOException(L.NotStartedFormat(writer.Error?.LocalizedDescription ?? ""));

            var capturing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            stream.StartCapture(e =>
            {
                if (e == null)
                    capturing.TrySetResult();
                else
                    capturing.TrySetException(new InvalidOperationException(e.LocalizedDescription));
            });
            await capturing.Task;
        }
        catch
        {
            if (writer.Status == AVAssetWriterStatus.Writing)
                writer.CancelWriting();
            // Never handed out, so nothing else lets the stream and the writer go.
            recording.Dispose();
            throw;
        }
        return recording;
    }

    /// <summary>Plenty for text on screen to stay sharp: about 0.1 bits a pixel each frame, between 2 and 40 Mbps.</summary>
    static int Bitrate(int width, int height) => (int)Math.Clamp((long)width * height * FrameRate / 10, 2_000_000, 40_000_000);

    static AVAssetWriterInput Sound(int channels) => new(AVMediaTypes.Audio.GetConstant()!, new AudioSettings
    {
        Format = AudioFormatType.MPEG4AAC,
        NumberChannels = channels,
        SampleRate = 48_000,
        EncoderBitRate = channels * 96_000
    })
    {
        ExpectsMediaDataInRealTime = true
    };

    static void Add(AVAssetWriter writer, AVAssetWriterInput input)
    {
        if (!writer.CanAddInput(input))
            throw new InvalidOperationException(L.SettingsRejected);
        writer.AddInput(input);
    }

    void AddOutputTo(SCStream stream, SCStreamOutputType type)
    {
        if (!stream.AddStreamOutput(this, type, this.queue, out var error))
            throw new InvalidOperationException(L.RefusedFormat(error?.LocalizedDescription ?? ""));
        this.outputs.Add(type);
    }

    static void AddOutput(SCStream stream, MacCaptureRecording recording, SCStreamOutputType type) => recording.AddOutputTo(stream, type);

    [Export("stream:didOutputSampleBuffer:ofType:")]
    public void DidOutputSampleBuffer(SCStream stream, CMSampleBuffer sampleBuffer, SCStreamOutputType type)
    {
        try
        {
            if (sampleBuffer.IsValid && sampleBuffer.DataIsReady)
                this.Write(sampleBuffer, type);
        }
        finally
        {
            // Released now rather than when the collector gets to it, or ScreenCaptureKit runs out of buffers.
            sampleBuffer.Dispose();
        }
    }

    void Write(CMSampleBuffer sample, SCStreamOutputType type)
    {
        lock (this.gate)
        {
            if (this.finished)
                return;

            if (type == SCStreamOutputType.Screen)
            {
                if (!HasPixels(sample))
                    return;
                if (!this.started)
                {
                    this.writer.StartSessionAtSourceTime(sample.PresentationTimeStamp);
                    this.started = true;
                    this.clock.Start();
                }
                if (this.video.ReadyForMoreMediaData)
                    this.video.AppendSampleBuffer(sample);
                return;
            }

            // Sound before the first frame would start the movie with nothing to see.
            var input = type == SCStreamOutputType.Audio ? this.audio : this.microphone;
            if (this.started && input is { ReadyForMoreMediaData: true })
                input.AppendSampleBuffer(sample);
        }
    }

    /// <summary>A complete frame: ScreenCaptureKit also sends idle and blank ones, which carry no picture.</summary>
    static bool HasPixels(CMSampleBuffer sample)
    {
        var attachments = sample.GetSampleAttachments(false);
        var info = attachments.Length > 0 ? attachments[0]?.Dictionary : null;
        if (info?[SCStreamFrameInfoKeys.Status] is NSNumber status && status.Int64Value != (long)SCFrameStatus.Complete)
            return false;
        using var pixels = sample.GetImageBuffer();
        return pixels != null;
    }

    public Task StopAsync()
    {
        lock (this.gate)
            return this.stopping ??= this.FinishAsync();
    }

    async Task FinishAsync()
    {
        try
        {
            await this.WriteOutAsync();
        }
        finally
        {
            // Finished, failed or empty, it's over: the stream and the writer (and the native buffers they hold) go now.
            this.Release();
        }
    }

    async Task WriteOutAsync()
    {
        if (this.stream is { } stream)
        {
            var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            // Already stopped (by the system, or an error) reports an error, which changes nothing here.
            stream.StopCapture(_ => stopped.TrySetResult());
            await stopped.Task;
        }

        bool any;
        lock (this.gate)
        {
            this.finished = true;
            any = this.started;
        }
        this.clock.Stop();

        if (!any)
        {
            this.writer.CancelWriting();
            throw new InvalidOperationException(L.NothingRecorded);
        }

        this.video.MarkAsFinished();
        this.audio?.MarkAsFinished();
        this.microphone?.MarkAsFinished();
        await this.writer.FinishWritingAsync();
        if (this.writer.Status != AVAssetWriterStatus.Completed)
            throw new IOException(L.NotFinishedFormat(this.writer.Error?.LocalizedDescription ?? ""));
    }

    /// <summary>The stream stopped without being asked: the menu bar's stop control, the window closing, an error.</summary>
    void OnStopped(NSError? error)
    {
        _ = Task.Run(async () =>
        {
            string? why = error?.LocalizedDescription;
            try
            {
                await this.StopAsync();
            }
            catch (Exception ex)
            {
                why = ex.Message;
            }
            this.Ended?.Invoke(this, why);
        });
    }

    /// <summary>
    /// The stream holds this object through its outputs and this object holds the stream, so neither goes until the
    /// outputs are removed; the writer and its inputs go with them.
    /// </summary>
    void Release()
    {
        SCStream? stream;
        lock (this.gate)
        {
            this.finished = true;
            stream = this.stream;
            this.stream = null;
        }
        if (stream != null)
        {
            foreach (var type in this.outputs)
                stream.RemoveStreamOutput(this, type, out _);
            this.outputs.Clear();
            stream.Dispose();
        }
        this.video.Dispose();
        this.audio?.Dispose();
        this.microphone?.Dispose();
        this.writer.Dispose();
        this.watcher.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.Release();
            this.queue.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>Hears the stream stopping on its own; a separate object, as the stream holds its delegate weakly.</summary>
    sealed class Watcher(MacCaptureRecording recording) : SCStreamDelegate
    {
        public override void DidStop(SCStream stream, NSError error) => recording.OnStopped(error);
    }
}
