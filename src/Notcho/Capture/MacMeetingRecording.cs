using System.Diagnostics;
using AudioToolbox;
using AVFoundation;
using CoreFoundation;
using CoreMedia;
using Foundation;
using ScreenCaptureKit;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// A meeting being recorded: an <see cref="SCStream"/>'s system audio and microphone written as they arrive by an
/// AVAssetWriter, each its own AAC track of one QuickTime file. The file is written in fragments every few seconds, so
/// what was recorded is still there to transcribe if Notcho quits without finishing it. The stream's picture (it has to
/// have one) is two pixels a second, and never written.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("macos15.0")]
sealed class MacMeetingRecording : NSObject, ISCStreamOutput, IMeetingRecording
{
    const int SampleRate = 48_000;
    /// <summary>How often the file is made readable as it grows, should Notcho quit mid-meeting.</summary>
    static readonly CMTime FragmentEvery = new(5, 1);

    readonly AVAssetWriter writer;
    readonly AVAssetWriterInput? computer;
    readonly AVAssetWriterInput microphone;
    readonly DispatchQueue queue = new("net.shiny.notcho.meeting");
    readonly Stopwatch clock = new();
    readonly object gate = new();
    readonly Watcher watcher;
    readonly MacMeetingRecorderLocalized l;
    /// <summary>The outputs added to the stream, removed again when it's let go (the stream holds this object through them).</summary>
    readonly List<SCStreamOutputType> outputs = [];
    float[] samples = [];
    SCStream? stream;
    bool started;
    bool finished;
    double level;
    Task? stopping;

    MacMeetingRecording(AVAssetWriter writer, AVAssetWriterInput? computer, AVAssetWriterInput microphone, MacMeetingRecorderLocalized l)
    {
        this.writer = writer;
        this.computer = computer;
        this.microphone = microphone;
        this.l = l;
        this.watcher = new Watcher(this);
    }

    public TimeSpan Elapsed => this.clock.Elapsed;

    public double Level
    {
        get
        {
            lock (this.gate)
                return this.level;
        }
    }

    public event EventHandler<string?>? Ended;

    /// <summary>Starts the stream and the writer; returns once ScreenCaptureKit has started capturing.</summary>
    /// <param name="hearComputer">What the Mac plays is recorded too (Screen Recording is allowed and it's turned on).</param>
    /// <param name="microphoneId">The capture device's unique id; null for the system's default.</param>
    public static async Task<MacMeetingRecording> StartAsync(SCContentFilter filter, bool hearComputer, string? microphoneId, string path, MacMeetingRecorderLocalized l)
    {
        if (File.Exists(path))
            File.Delete(path); // AVAssetWriter refuses to overwrite

        var writer = AVAssetWriter.FromUrl(NSUrl.FromFilename(path), AVFileTypes.QuickTimeMovie.GetConstant()!, out var error)
            ?? throw new IOException(l.NotCreatedFormat(error?.LocalizedDescription ?? ""));
        writer.MovieFragmentInterval = FragmentEvery;

        var computer = hearComputer ? Sound(2) : null;
        if (computer != null)
            Add(writer, computer, l);
        var microphone = Sound(1);
        Add(writer, microphone, l);

        var config = new SCStreamConfiguration
        {
            // The picture a stream must have, as small and as rare as it can be.
            Width = 2,
            Height = 2,
            MinimumFrameInterval = new CMTime(1, 1),
            QueueDepth = 3,
            CapturesAudio = computer != null,
            SampleRate = SampleRate,
            ChannelCount = 2,
            // Notcho's own sounds (a timer's alert) stay out of it.
            ExcludesCurrentProcessAudio = true,
            CaptureMicrophone = true
        };
        if (microphoneId is { Length: > 0 })
            config.MicrophoneCaptureDeviceId = microphoneId;

        var recording = new MacMeetingRecording(writer, computer, microphone, l);
        try
        {
            var stream = new SCStream(filter, config, recording.watcher);
            recording.stream = stream;
            // Its frames are taken and dropped: without an output for them the stream complains of each one.
            recording.AddOutputTo(stream, SCStreamOutputType.Screen);
            if (computer != null)
                recording.AddOutputTo(stream, SCStreamOutputType.Audio);
            recording.AddOutputTo(stream, SCStreamOutputType.Microphone);

            if (!writer.StartWriting())
                throw new IOException(l.NotStartedFormat(writer.Error?.LocalizedDescription ?? ""));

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

    static AVAssetWriterInput Sound(int channels) => new(AVMediaTypes.Audio.GetConstant()!, new AudioSettings
    {
        Format = AudioFormatType.MPEG4AAC,
        NumberChannels = channels,
        SampleRate = SampleRate,
        EncoderBitRate = channels * 64_000
    })
    {
        ExpectsMediaDataInRealTime = true
    };

    static void Add(AVAssetWriter writer, AVAssetWriterInput input, MacMeetingRecorderLocalized l)
    {
        if (!writer.CanAddInput(input))
            throw new InvalidOperationException(l.SettingsRejected);
        writer.AddInput(input);
    }

    void AddOutputTo(SCStream stream, SCStreamOutputType type)
    {
        if (!stream.AddStreamOutput(this, type, this.queue, out var error))
            throw new InvalidOperationException(this.l.RefusedFormat(error?.LocalizedDescription ?? ""));
        this.outputs.Add(type);
    }

    [Export("stream:didOutputSampleBuffer:ofType:")]
    public void DidOutputSampleBuffer(SCStream stream, CMSampleBuffer sampleBuffer, SCStreamOutputType type)
    {
        try
        {
            if (type != SCStreamOutputType.Screen && sampleBuffer.IsValid && sampleBuffer.DataIsReady)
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
        var peak = Peak(sample);
        lock (this.gate)
        {
            if (this.finished)
                return;
            // A meter falls back slowly and jumps up at once, so speech reads as a steady bar rather than a flicker.
            this.level = Math.Max(Math.Sqrt(peak), this.level * 0.92);
            if (!this.started)
            {
                this.writer.StartSessionAtSourceTime(sample.PresentationTimeStamp);
                this.started = true;
                this.clock.Start();
            }
            var input = type == SCStreamOutputType.Audio ? this.computer : this.microphone;
            if (input is { ReadyForMoreMediaData: true })
                input.AppendSampleBuffer(sample);
        }
    }

    /// <summary>The loudest sample in a buffer, 0 to 1, for the meter: 32-bit float as ScreenCaptureKit sends it, else nothing.</summary>
    float Peak(CMSampleBuffer sample)
    {
        var format = sample.GetAudioFormatDescription()?.AudioStreamBasicDescription;
        if (format is not { } description || description.BitsPerChannel != 32 || !description.FormatFlags.HasFlag(AudioFormatFlags.IsFloat))
            return 0;
        using var block = sample.GetDataBuffer();
        if (block == null)
            return 0;
        var count = (int)(block.DataLength / sizeof(float));
        if (count == 0)
            return 0;
        if (this.samples.Length < count)
            this.samples = new float[count];
        unsafe
        {
            fixed (float* to = this.samples)
                block.CopyDataBytes(0, (nuint)(count * sizeof(float)), (IntPtr)to);
        }
        var peak = 0f;
        foreach (var value in this.samples.AsSpan(0, count))
            peak = Math.Max(peak, Math.Abs(value));
        return Math.Min(peak, 1f);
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
            throw new InvalidOperationException(this.l.NothingRecorded);
        }

        this.computer?.MarkAsFinished();
        this.microphone.MarkAsFinished();
        await this.writer.FinishWritingAsync();
        if (this.writer.Status != AVAssetWriterStatus.Completed)
            throw new IOException(this.l.NotFinishedFormat(this.writer.Error?.LocalizedDescription ?? ""));
    }

    /// <summary>The stream stopped without being asked: the menu bar's stop control, the microphone going, an error.</summary>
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
        this.computer?.Dispose();
        this.microphone.Dispose();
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
    sealed class Watcher(MacMeetingRecording recording) : SCStreamDelegate
    {
        public override void DidStop(SCStream stream, NSError error) => recording.OnStopped(error);
    }
}
