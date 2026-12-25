using System.Runtime.InteropServices;
using AppKit;
using AudioToolbox;
using CoreFoundation;
using CoreMedia;
using Foundation;
using ScreenCaptureKit;
using Shiny;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// What the Mac plays, heard through a ScreenCaptureKit stream with sound and the smallest picture it can have (thrown
/// away), the way Meeting minutes hears the other side of a call. It needs Screen Recording, the permission Capture asks
/// for (and remembers asking for, by the same key). Notcho's own sounds are left out.
/// </summary>
[Singleton]
sealed class MacComputerSound : IComputerSound
{
    const string CoreGraphicsLibrary = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    /// <summary>Capture's key, set once the system's prompt has been shown, so a refusal reads as one rather than "not asked yet".</summary>
    const string AskedKey = "CapturePermissionAsked";

    [DllImport(CoreGraphicsLibrary)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool CGPreflightScreenCaptureAccess();

    [DllImport(CoreGraphicsLibrary)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool CGRequestScreenCaptureAccess();

    /// <summary>ScreenCaptureKit's sound came with macOS 13.</summary>
    public bool IsSupported => OperatingSystem.IsMacOSVersionAtLeast(13);

    public bool CanHear => CGPreflightScreenCaptureAccess();

    public bool Denied => !CGPreflightScreenCaptureAccess() && NSUserDefaults.StandardUserDefaults.BoolForKey(AskedKey);

    public Task RequestAsync()
    {
        if (CGPreflightScreenCaptureAccess())
            return Task.CompletedTask;
        if (NSUserDefaults.StandardUserDefaults.BoolForKey(AskedKey))
        {
            // Asked before: the system won't ask again, so open where it's changed.
            NSWorkspace.SharedWorkspace.OpenUrl(new NSUrl("x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture"));
            return Task.CompletedTask;
        }
        NSUserDefaults.StandardUserDefaults.SetBool(true, AskedKey);
        CGRequestScreenCaptureAccess();
        return Task.CompletedTask;
    }

    public async Task<IComputerSoundCapture> StartAsync(SoundSamples samples, CancellationToken ct)
    {
        if (!this.IsSupported)
            throw new InvalidOperationException("Hearing the Mac's sound needs macOS 13.");
        if (!CGPreflightScreenCaptureAccess())
            throw new InvalidOperationException("Screen Recording isn't allowed for Notcho.");
        // A stream needs something on screen to capture, even for sound alone: the main display, its picture thrown away.
        using var content = await SCShareableContent.GetShareableContentAsync(false, true);
        ct.ThrowIfCancellationRequested();
        var display = content.Displays.FirstOrDefault() ?? throw new InvalidOperationException("No display to capture from.");
        using var filter = new SCContentFilter(display, [], [], SCContentFilterOption.Exclude);
        return await MacSoundCapture.StartAsync(filter, samples);
    }
}

/// <summary>
/// One stream of the Mac's sound, mixed down to mono and handed over as it arrives. The stream's picture (it has to have
/// one) is two pixels a second, and dropped.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("macos13.0")]
sealed class MacSoundCapture : NSObject, ISCStreamOutput, IComputerSoundCapture
{
    const int SampleRate = 48_000;

    readonly SoundSamples samples;
    readonly DispatchQueue queue = new("net.shiny.notcho.sound");
    readonly Watcher watcher;
    readonly List<SCStreamOutputType> outputs = [];
    float[] raw = [];
    float[] mono = [];
    SCStream? stream;
    int stopped;

    MacSoundCapture(SoundSamples samples)
    {
        this.samples = samples;
        this.watcher = new Watcher(this);
    }

    public event EventHandler<string?>? Ended;

    public static async Task<MacSoundCapture> StartAsync(SCContentFilter filter, SoundSamples samples)
    {
        var config = new SCStreamConfiguration
        {
            Width = 2,
            Height = 2,
            MinimumFrameInterval = new CMTime(1, 1),
            QueueDepth = 3,
            CapturesAudio = true,
            SampleRate = SampleRate,
            ChannelCount = 2,
            ExcludesCurrentProcessAudio = true
        };
        var capture = new MacSoundCapture(samples);
        try
        {
            var stream = new SCStream(filter, config, capture.watcher);
            capture.stream = stream;
            capture.AddOutputTo(stream, SCStreamOutputType.Screen);
            capture.AddOutputTo(stream, SCStreamOutputType.Audio);
            var capturing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            stream.StartCapture(e =>
            {
                if (e == null)
                    capturing.TrySetResult();
                else
                    capturing.TrySetException(new InvalidOperationException(e.LocalizedDescription));
            });
            await capturing.Task;
            return capture;
        }
        catch
        {
            capture.Release();
            capture.Dispose();
            throw;
        }
    }

    void AddOutputTo(SCStream stream, SCStreamOutputType type)
    {
        if (!stream.AddStreamOutput(this, type, this.queue, out var error))
            throw new InvalidOperationException(error?.LocalizedDescription ?? "ScreenCaptureKit refused the output.");
        this.outputs.Add(type);
    }

    [Export("stream:didOutputSampleBuffer:ofType:")]
    public void DidOutputSampleBuffer(SCStream stream, CMSampleBuffer sampleBuffer, SCStreamOutputType type)
    {
        try
        {
            if (type == SCStreamOutputType.Audio && sampleBuffer.IsValid && sampleBuffer.DataIsReady && Volatile.Read(ref this.stopped) == 0)
                this.Hand(sampleBuffer);
        }
        finally
        {
            // Released now rather than when the collector gets to it, or ScreenCaptureKit runs out of buffers.
            sampleBuffer.Dispose();
        }
    }

    /// <summary>
    /// The buffer as mono: 32-bit float as ScreenCaptureKit sends it, each channel's samples one after the other when it's
    /// not interleaved (as it usually isn't), else frame by frame.
    /// </summary>
    void Hand(CMSampleBuffer sample)
    {
        var format = sample.GetAudioFormatDescription()?.AudioStreamBasicDescription;
        if (format is not { } description || description.BitsPerChannel != 32 || !description.FormatFlags.HasFlag(AudioFormatFlags.IsFloat))
            return;
        using var block = sample.GetDataBuffer();
        if (block == null)
            return;
        var count = (int)(block.DataLength / sizeof(float));
        if (count == 0)
            return;
        if (this.raw.Length < count)
            this.raw = new float[count];
        unsafe
        {
            fixed (float* to = this.raw)
                block.CopyDataBytes(0, (nuint)(count * sizeof(float)), (IntPtr)to);
        }
        var channels = Math.Max(1, (int)description.ChannelsPerFrame);
        var frames = count / channels;
        if (this.mono.Length < frames)
            this.mono = new float[frames];
        var planar = description.FormatFlags.HasFlag(AudioFormatFlags.IsNonInterleaved);
        for (var f = 0; f < frames; f++)
        {
            var sum = 0f;
            for (var c = 0; c < channels; c++)
                sum += planar ? this.raw[c * frames + f] : this.raw[f * channels + c];
            this.mono[f] = sum / channels;
        }
        var rate = description.SampleRate > 0 ? (int)description.SampleRate : SampleRate;
        this.samples(this.mono.AsSpan(0, frames), rate);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this.stopped, 1) != 0)
            return;
        if (this.stream is { } stream)
        {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            stream.StopCapture(_ => done.TrySetResult());
            await done.Task;
        }
        this.Release();
        this.Dispose();
    }

    /// <summary>The stream stopped without being asked: Screen Recording taken away, the menu bar's stop control, an error.</summary>
    void OnStopped(NSError? error)
    {
        if (Volatile.Read(ref this.stopped) != 0)
            return;
        this.Ended?.Invoke(this, error?.LocalizedDescription);
    }

    /// <summary>The stream holds this object through its outputs, so neither goes until they're removed.</summary>
    void Release()
    {
        var stream = this.stream;
        this.stream = null;
        if (stream == null)
            return;
        foreach (var type in this.outputs)
            stream.RemoveStreamOutput(this, type, out _);
        this.outputs.Clear();
        stream.Dispose();
        this.watcher.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            this.queue.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>Hears the stream stopping on its own; a separate object, as the stream holds its delegate weakly.</summary>
    sealed class Watcher(MacSoundCapture capture) : SCStreamDelegate
    {
        public override void DidStop(SCStream stream, NSError error) => capture.OnStopped(error);
    }
}
