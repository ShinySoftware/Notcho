using System.Runtime.InteropServices;
using Shiny;
using Shiny.Audio;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// A recording's sound through GStreamer, the media framework GNOME and KDE desktops already have (it's what their own
/// players use): <c>decodebin</c> reads whatever the installed plugins can, and the core's <c>audioconvert</c> and
/// <c>audioresample</c> make 16 kHz mono 16-bit samples of it, written raw and then given a WAV header here, so nothing
/// past the base plugins is needed. A kind no installed plugin reads is <see cref="NotSupportedException"/>; without
/// GStreamer at all it isn't available.
/// </summary>
[Singleton]
sealed class LinuxAudioExtractor : IAudioExtractor
{
    const string Gst = "libgstreamer-1.0.so.0";
    const string GLib = "libglib-2.0.so.0";
    const int SampleRate = 16000;
    const int StateNull = 1;
    const int StatePlaying = 4;
    const int MessageEos = 1;
    const int MessageError = 2;
    const int FormatTime = 3;
    const int StreamTypeNotFound = 4;
    const int StreamCodecNotFound = 6;

    /// <summary>Where a GstMessage's type is: after its GstMiniObject, 64 bytes on a 64-bit system (GStreamer 1.x's ABI).</summary>
    const int MessageTypeOffset = 64;

    /// <summary>Where a GError's message is: after its domain and code.</summary>
    const int ErrorMessageOffset = 8;

    static readonly Lazy<bool> started = new(Start);

    public bool IsAvailable => started.Value;

    public Task ExtractAsync(string input, string wav, IProgress<double>? progress, CancellationToken cancellationToken)
        => Task.Run(() => Extract(input, wav, progress, cancellationToken), cancellationToken);

    static bool Start()
    {
        if (!Environment.Is64BitProcess || !NativeLibrary.TryLoad(Gst, out _))
            return false;
        try
        {
            var ok = gst_init_check(IntPtr.Zero, IntPtr.Zero, out var error) != 0;
            TakeError(error);
            return ok;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    static void Extract(string input, string wav, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (!started.Value)
            throw new NotSupportedException(Path.GetExtension(input));

        var raw = wav + ".pcm";
        try
        {
            Decode(input, raw, progress, cancellationToken);
            using var output = File.Create(wav);
            using var writer = new WavWriter(output, SampleRate, 1, 16, leaveOpen: true);
            using var pcm = File.OpenRead(raw);
            var buffer = new byte[64 * 1024];
            int read;
            while ((read = pcm.Read(buffer)) > 0)
                writer.Write(buffer.AsSpan(0, read));
            writer.Finish();
        }
        catch
        {
            File.Delete(wav);
            throw;
        }
        finally
        {
            File.Delete(raw);
        }
    }

    static void Decode(string input, string raw, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var description = $"filesrc location={Quote(input)} ! decodebin ! audioconvert ! audioresample ! " +
                          $"audio/x-raw,format=S16LE,rate={SampleRate},channels=1,layout=interleaved ! filesink location={Quote(raw)}";
        var pipeline = gst_parse_launch(description, out var parseError);
        var parseProblem = TakeError(parseError);
        if (pipeline == IntPtr.Zero)
            throw new InvalidOperationException(parseProblem.Message ?? "GStreamer can't read it.");

        var bus = gst_element_get_bus(pipeline);
        try
        {
            gst_element_set_state(pipeline, StatePlaying);
            var lastReport = -1.0;
            var playing = true;
            while (playing)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var message = gst_bus_timed_pop_filtered(bus, 200_000_000UL, MessageEos | MessageError);
                if (message == IntPtr.Zero)
                {
                    lastReport = Report(pipeline, progress, lastReport);
                }
                else
                {
                    var type = Marshal.ReadInt32(message, MessageTypeOffset);
                    var problem = type == MessageError ? ErrorOf(message) : default;
                    gst_mini_object_unref(message);
                    if (type == MessageError)
                    {
                        throw problem.Domain == gst_stream_error_quark() && problem.Code is StreamTypeNotFound or StreamCodecNotFound
                            ? new NotSupportedException(Path.GetExtension(input))
                            : new InvalidOperationException(problem.Message ?? "GStreamer couldn't read it.");
                    }
                    playing = false;
                }
            }
        }
        finally
        {
            gst_element_set_state(pipeline, StateNull);
            gst_object_unref(bus);
            gst_object_unref(pipeline);
        }
    }

    static double Report(IntPtr pipeline, IProgress<double>? progress, double lastReport)
    {
        if (progress == null ||
            gst_element_query_position(pipeline, FormatTime, out var position) == 0 ||
            gst_element_query_duration(pipeline, FormatTime, out var duration) == 0 ||
            duration <= 0)
            return lastReport;
        var at = Math.Clamp((double)position / duration, 0, 1);
        if (at - lastReport < 0.01)
            return lastReport;
        progress.Report(at);
        return at;
    }

    /// <summary>A path as a quoted value in a pipeline's description.</summary>
    static string Quote(string path) => "\"" + Path.GetFullPath(path).Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    static (uint Domain, int Code, string? Message) ErrorOf(IntPtr message)
    {
        gst_message_parse_error(message, out var error, out var debug);
        g_free(debug);
        return TakeError(error);
    }

    /// <summary>A GError's domain, code and message, the GError freed.</summary>
    static (uint Domain, int Code, string? Message) TakeError(IntPtr error)
    {
        if (error == IntPtr.Zero)
            return default;
        var taken = ((uint)Marshal.ReadInt32(error), Marshal.ReadInt32(error, 4), Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(error, ErrorMessageOffset)));
        g_error_free(error);
        return taken;
    }

    [DllImport(Gst)]
    static extern int gst_init_check(IntPtr argc, IntPtr argv, out IntPtr error);

    [DllImport(Gst)]
    static extern IntPtr gst_parse_launch([MarshalAs(UnmanagedType.LPUTF8Str)] string description, out IntPtr error);

    [DllImport(Gst)]
    static extern int gst_element_set_state(IntPtr element, int state);

    [DllImport(Gst)]
    static extern IntPtr gst_element_get_bus(IntPtr element);

    [DllImport(Gst)]
    static extern IntPtr gst_bus_timed_pop_filtered(IntPtr bus, ulong timeout, int types);

    [DllImport(Gst)]
    static extern void gst_message_parse_error(IntPtr message, out IntPtr error, out IntPtr debug);

    [DllImport(Gst)]
    static extern uint gst_stream_error_quark();

    [DllImport(Gst)]
    static extern int gst_element_query_position(IntPtr element, int format, out long position);

    [DllImport(Gst)]
    static extern int gst_element_query_duration(IntPtr element, int format, out long duration);

    [DllImport(Gst)]
    static extern void gst_mini_object_unref(IntPtr miniObject);

    [DllImport(Gst)]
    static extern void gst_object_unref(IntPtr gstObject);

    [DllImport(GLib)]
    static extern void g_error_free(IntPtr error);

    [DllImport(GLib)]
    static extern void g_free(IntPtr memory);
}
