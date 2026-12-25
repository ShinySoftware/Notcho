using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;
using static Notcho.Windows.CoreAudio;

namespace Notcho.Windows;

/// <summary>
/// What the PC plays, through WASAPI loopback: the default output's mix, read in the engine's own format on a thread of its
/// own and mixed down to mono. No permission is needed, and nothing is added to what plays. The default output changing
/// underneath ends the capture (Windows invalidates the stream); the next listener starts it on the new one.
/// Source-generated COM (<see cref="CoreAudio"/>), so it runs under NativeAOT.
/// </summary>
[Singleton]
sealed class WindowsComputerSound : IComputerSound
{
    public bool IsSupported => true;

    public bool CanHear => true;

    public bool Denied => false;

    public Task RequestAsync() => Task.CompletedTask;

    public Task<IComputerSoundCapture> StartAsync(SoundSamples samples, CancellationToken ct)
        => Task.Run<IComputerSoundCapture>(() => WindowsSoundCapture.Start(samples), ct);
}

/// <summary>One loopback stream, read until disposed.</summary>
sealed class WindowsSoundCapture : IComputerSoundCapture
{
    const int SharedMode = 0;
    const int LoopbackFlag = 0x00020000;
    /// <summary>The engine's buffer, in 100 ns units: 200 ms, read every 10 ms.</summary>
    const long BufferDuration = 2_000_000;
    const uint SilentFlag = 0x2;
    const ushort FormatPcm = 1;
    const ushort FormatFloat = 3;
    const ushort FormatExtensible = 0xFFFE;
    static readonly Guid FloatSubFormat = new("00000003-0000-0010-8000-00aa00389b71");

    readonly IAudioClient client;
    readonly IAudioCaptureClient capture;
    readonly SoundSamples samples;
    readonly int channels;
    readonly int sampleRate;
    readonly bool isFloat;
    readonly int bits;
    readonly Thread thread;
    readonly CancellationTokenSource stopping = new();
    float[] mono = [];

    WindowsSoundCapture(IAudioClient client, IAudioCaptureClient capture, SoundSamples samples, int channels, int sampleRate, bool isFloat, int bits)
    {
        this.client = client;
        this.capture = capture;
        this.samples = samples;
        this.channels = channels;
        this.sampleRate = sampleRate;
        this.isFloat = isFloat;
        this.bits = bits;
        this.thread = new Thread(this.Read) { IsBackground = true, Name = "Notcho sound" };
    }

    public event EventHandler<string?>? Ended;

    public static WindowsSoundCapture Start(SoundSamples samples)
    {
        ComInterop.JoinMultithreadedApartment();
        var enumerator = NewEnumerator();
        IMMDevice? device = null;
        IAudioClient? client = null;
        try
        {
            Check(enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Console, out device), "find the output");
            var clientId = AudioClientId;
            Check(device!.Activate(ref clientId, ComInterop.ClsCtxAll, IntPtr.Zero, out var activated), "open the output");
            client = ComInterop.Take<IAudioClient>(activated) ?? throw new InvalidOperationException("Windows didn't open the output.");
            Check(client.GetMixFormat(out var format), "read the output's format");
            int channels, rate, bits;
            bool isFloat;
            try
            {
                var tag = (ushort)Marshal.ReadInt16(format, 0);
                channels = Marshal.ReadInt16(format, 2);
                rate = Marshal.ReadInt32(format, 4);
                bits = Marshal.ReadInt16(format, 14);
                // WAVEFORMATEXTENSIBLE's SubFormat follows the 18-byte WAVEFORMATEX, its 2-byte samples and 4-byte mask.
                isFloat = tag == FormatFloat || (tag == FormatExtensible && Marshal.PtrToStructure<Guid>(format + 24) == FloatSubFormat);
                if (isFloat ? bits != 32 : !(tag is FormatPcm or FormatExtensible && bits == 16))
                    throw new InvalidOperationException("The output's format isn't one Notcho reads.");
                Check(client.Initialize(SharedMode, LoopbackFlag, BufferDuration, 0, format, IntPtr.Zero), "start hearing the output");
            }
            finally
            {
                Marshal.FreeCoTaskMem(format);
            }
            var captureId = AudioCaptureClientId;
            Check(client.GetService(ref captureId, out var service), "read the output");
            var capture = ComInterop.Take<IAudioCaptureClient>(service) ?? throw new InvalidOperationException("Windows didn't let the output be read.");
            var started = new WindowsSoundCapture(client, capture, samples, Math.Max(1, channels), rate, isFloat, bits);
            Check(client.Start(), "start the stream");
            started.thread.Start();
            client = null;
            return started;
        }
        finally
        {
            ComInterop.Release(client);
            ComInterop.Release(device);
            ComInterop.Release(enumerator);
        }
    }

    static void Check(int result, string what)
    {
        if (result < 0)
            throw new InvalidOperationException($"Couldn't {what} (0x{result:X8}).");
    }

    void Read()
    {
        ComInterop.JoinMultithreadedApartment();
        string? why = null;
        try
        {
            while (!this.stopping.IsCancellationRequested)
            {
                var result = this.capture.GetNextPacketSize(out var waiting);
                if (result < 0)
                {
                    why = $"The output went away (0x{result:X8}).";
                    break;
                }
                if (waiting == 0)
                {
                    Thread.Sleep(10);
                }
                else
                {
                    why = this.TakePacket();
                    if (why != null)
                        break;
                }
            }
        }
        catch (Exception ex)
        {
            why = ex.Message;
        }
        if (!this.stopping.IsCancellationRequested)
            this.Ended?.Invoke(this, why);
    }

    /// <summary>One packet handed over as mono; why it couldn't be read, or null.</summary>
    string? TakePacket()
    {
        var result = this.capture.GetBuffer(out var data, out var frames, out var flags, out _, out _);
        if (result < 0)
            return $"The output went away (0x{result:X8}).";
        try
        {
            var count = (int)frames;
            if (this.mono.Length < count)
                this.mono = new float[count];
            if ((flags & SilentFlag) != 0)
                Array.Clear(this.mono, 0, count);
            else
                this.MixDown(data, count);
            this.samples(this.mono.AsSpan(0, count), this.sampleRate);
        }
        finally
        {
            this.capture.ReleaseBuffer(frames);
        }
        return null;
    }

    unsafe void MixDown(IntPtr data, int frames)
    {
        if (this.isFloat && this.bits == 32)
        {
            var source = (float*)data;
            for (var f = 0; f < frames; f++)
            {
                var sum = 0f;
                for (var c = 0; c < this.channels; c++)
                    sum += source[f * this.channels + c];
                this.mono[f] = sum / this.channels;
            }
        }
        else
        {
            var source = (short*)data;
            for (var f = 0; f < frames; f++)
            {
                var sum = 0f;
                for (var c = 0; c < this.channels; c++)
                    sum += source[f * this.channels + c] / 32768f;
                this.mono[f] = sum / this.channels;
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        if (this.stopping.IsCancellationRequested)
            return ValueTask.CompletedTask;
        this.stopping.Cancel();
        this.thread.Join(TimeSpan.FromSeconds(1));
        this.client.Stop();
        ComInterop.Release(this.capture);
        ComInterop.Release(this.client);
        this.stopping.Dispose();
        return ValueTask.CompletedTask;
    }
}
