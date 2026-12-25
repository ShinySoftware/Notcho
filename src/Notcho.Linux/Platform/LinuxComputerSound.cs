using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// What the computer plays, from the sound server's monitor of the default output (<c>@DEFAULT_MONITOR@</c>), which
/// PulseAudio and PipeWire's pipewire-pulse both offer: a record stream through libpulse-simple, read as 48 kHz mono float
/// on a thread of its own (the server mixes it down). Called directly, never through another program, and under X11 or
/// Wayland alike. Without libpulse-simple there's nothing to hear with, and features hide what needs it.
/// </summary>
[Singleton]
sealed partial class LinuxComputerSound : IComputerSound
{
    internal const string Library = "libpulse-simple.so.0";

    readonly Lazy<bool> present = new(() =>
    {
        if (!NativeLibrary.TryLoad(Library, out var handle))
            return false;
        NativeLibrary.Free(handle);
        return true;
    });

    public bool IsSupported => this.present.Value;

    public bool CanHear => this.IsSupported;

    public bool Denied => false;

    public Task RequestAsync() => Task.CompletedTask;

    public Task<IComputerSoundCapture> StartAsync(SoundSamples samples, CancellationToken ct)
        => Task.Run<IComputerSoundCapture>(() => LinuxSoundCapture.Start(samples), ct);
}

/// <summary>One record stream from the monitor, read until disposed.</summary>
sealed partial class LinuxSoundCapture : IComputerSoundCapture
{
    const int SampleRate = 48_000;
    const int StreamRecord = 2;
    const int SampleFloat32Le = 5;
    /// <summary>Samples read at a time: about 21 ms, a frame of the analysis.</summary>
    const int Block = 1024;

    [StructLayout(LayoutKind.Sequential)]
    struct SampleSpec
    {
        public int Format;
        public uint Rate;
        public byte Channels;
    }

    /// <summary>How the server buffers the stream: a fragment of one block, so samples come as they're played.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct BufferAttributes
    {
        public uint MaxLength;
        public uint TargetLength;
        public uint PreBuffer;
        public uint MinimumRequest;
        public uint FragmentSize;
    }

    [LibraryImport(LinuxComputerSound.Library, EntryPoint = "pa_simple_new", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr New(string? server, string name, int direction, string? device, string streamName, ref SampleSpec spec, IntPtr channelMap, ref BufferAttributes attributes, out int error);

    [LibraryImport(LinuxComputerSound.Library, EntryPoint = "pa_simple_read")]
    private static unsafe partial int ReadInto(IntPtr stream, void* data, nuint bytes, out int error);

    [LibraryImport(LinuxComputerSound.Library, EntryPoint = "pa_simple_free")]
    private static partial void Free(IntPtr stream);

    [LibraryImport("libpulse.so.0", EntryPoint = "pa_strerror")]
    private static partial IntPtr ErrorText(int error);

    readonly IntPtr stream;
    readonly SoundSamples samples;
    readonly Thread thread;
    readonly float[] block = new float[Block];
    volatile bool stopped;

    LinuxSoundCapture(IntPtr stream, SoundSamples samples)
    {
        this.stream = stream;
        this.samples = samples;
        this.thread = new Thread(this.Read) { IsBackground = true, Name = "Notcho sound" };
    }

    public event EventHandler<string?>? Ended;

    public static LinuxSoundCapture Start(SoundSamples samples)
    {
        var spec = new SampleSpec { Format = SampleFloat32Le, Rate = SampleRate, Channels = 1 };
        var bytes = (uint)(Block * sizeof(float));
        var attributes = new BufferAttributes { MaxLength = uint.MaxValue, TargetLength = uint.MaxValue, PreBuffer = uint.MaxValue, MinimumRequest = uint.MaxValue, FragmentSize = bytes };
        var stream = New(null, "Notcho", StreamRecord, "@DEFAULT_MONITOR@", "What's playing", ref spec, IntPtr.Zero, ref attributes, out var error);
        if (stream == IntPtr.Zero)
            throw new InvalidOperationException($"Couldn't hear the sound server: {Describe(error)}");
        var capture = new LinuxSoundCapture(stream, samples);
        capture.thread.Start();
        return capture;
    }

    static string Describe(int error)
    {
        try
        {
            return Marshal.PtrToStringUTF8(ErrorText(error)) ?? error.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return error.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    unsafe void Read()
    {
        string? why = null;
        while (!this.stopped)
        {
            int result, error;
            fixed (float* to = this.block)
                result = ReadInto(this.stream, to, (nuint)(Block * sizeof(float)), out error);
            if (result < 0)
            {
                why = Describe(error);
                break;
            }
            if (!this.stopped)
                this.samples(this.block, SampleRate);
        }
        if (!this.stopped)
            this.Ended?.Invoke(this, why);
    }

    public ValueTask DisposeAsync()
    {
        if (this.stopped)
            return ValueTask.CompletedTask;
        this.stopped = true;
        // A read under way returns within a block (about 21 ms); the stream is freed only once it has. One that never does
        // (a sink suspended mid-read) keeps the stream rather than freeing it under the read.
        if (this.thread.Join(TimeSpan.FromSeconds(1)))
            Free(this.stream);
        return ValueTask.CompletedTask;
    }
}
