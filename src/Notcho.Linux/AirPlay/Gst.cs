using System.Runtime.InteropServices;

namespace Notcho.Linux;

/// <summary>
/// The few GStreamer calls a mirrored device needs, in process: a pipeline from a description, buffers pushed into an
/// <c>appsrc</c> (which keeps each packet whole, as a pipe wouldn't) and pictures pulled from an <c>appsink</c>. Only
/// calls without variable arguments, so <c>LibraryImport</c> takes them as they are; properties are set from text
/// (<c>gst_util_set_object_arg</c>). GStreamer is what GNOME's and KDE's own players use, so it's there; the decoders are
/// <c>gstreamer1.0-libav</c>'s (<see cref="Has"/>).
/// </summary>
static partial class Gst
{
    const string Core = "libgstreamer-1.0.so.0";
    const string App = "libgstapp-1.0.so.0";
    const string GLib = "libglib-2.0.so.0";

    public const int StateNull = 1;
    public const int StatePlaying = 4;
    public const int MessageEos = 1;
    public const int MessageError = 2;
    const int MapRead = 1;

    /// <summary>Where a GstMessage's type is: after its GstMiniObject, 64 bytes on a 64-bit system (GStreamer 1.x's ABI).</summary>
    const int MessageTypeOffset = 64;

    /// <summary>GstMapInfo on a 64-bit system: the memory, the flags (padded), then the data and its size.</summary>
    const int MapInfoSize = 104;
    const int MapDataOffset = 16;
    const int MapSizeOffset = 24;

    static readonly Lazy<bool> Started = new(Start);

    /// <summary>GStreamer is here and started.</summary>
    public static bool IsAvailable => Started.Value;

    /// <summary>An element of this name can be made: its plugin is installed.</summary>
    public static bool Has(string element)
    {
        if (!Started.Value)
            return false;
        var factory = gst_element_factory_find(element);
        if (factory == IntPtr.Zero)
            return false;
        gst_object_unref(factory);
        return true;
    }

    static bool Start()
    {
        if (!Environment.Is64BitProcess || !NativeLibrary.TryLoad(Core, out _) || !NativeLibrary.TryLoad(App, out _))
            return false;
        try
        {
            var ok = gst_init_check(IntPtr.Zero, IntPtr.Zero, out var error) != 0;
            if (error != IntPtr.Zero)
                g_error_free(error);
            return ok;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>A pipeline from its description, playing; throws with GStreamer's reason when it can't be made.</summary>
    public static Pipeline Launch(string description)
    {
        if (!Started.Value)
            throw new InvalidOperationException("GStreamer isn't installed.");
        var pipeline = gst_parse_launch(description, out var error);
        var reason = error != IntPtr.Zero ? Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(error, 8)) ?? "error" : null;
        if (error != IntPtr.Zero)
            g_error_free(error);
        // A missing element still gives a pipeline, short of it, with the error beside it: that's no pipeline at all.
        if (pipeline != IntPtr.Zero && reason != null)
            gst_object_unref(pipeline);
        if (pipeline == IntPtr.Zero || reason != null)
            throw new InvalidOperationException(reason ?? "GStreamer couldn't make the pipeline.");
        return new Pipeline(pipeline);
    }

    /// <summary>A playing pipeline and the elements of it that are fed and read, let go of with it.</summary>
    public sealed class Pipeline : IDisposable
    {
        readonly IntPtr pipeline;
        readonly IntPtr bus;
        readonly List<IntPtr> elements = [];
        int disposed;

        internal Pipeline(IntPtr pipeline)
        {
            this.pipeline = pipeline;
            this.bus = gst_element_get_bus(pipeline);
        }

        /// <summary>An element by its <c>name=</c>, kept until the pipeline goes.</summary>
        public IntPtr Element(string name)
        {
            var element = gst_bin_get_by_name(this.pipeline, name);
            if (element == IntPtr.Zero)
                throw new InvalidOperationException($"No element named {name}.");
            this.elements.Add(element);
            return element;
        }

        public void Play() => gst_element_set_state(this.pipeline, StatePlaying);

        /// <summary>Whether the pipeline has stopped with an error, and GStreamer's words for it.</summary>
        public string? TakeError()
        {
            var message = gst_bus_pop_filtered(this.bus, MessageError);
            if (message == IntPtr.Zero)
                return null;
            gst_message_parse_error(message, out var error, out var debug);
            var reason = error != IntPtr.Zero ? Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(error, 8)) : "error";
            if (error != IntPtr.Zero)
                g_error_free(error);
            g_free(debug);
            gst_mini_object_unref(message);
            return reason;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this.disposed, 1) != 0)
                return;
            gst_element_set_state(this.pipeline, StateNull);
            foreach (var element in this.elements)
                gst_object_unref(element);
            gst_object_unref(this.bus);
            gst_object_unref(this.pipeline);
        }
    }

    /// <summary>Sets a property from its text, as a pipeline's description would.</summary>
    public static void Set(IntPtr element, string property, string value) => gst_util_set_object_arg(element, property, value);

    /// <summary>What an <c>appsrc</c> says it pushes.</summary>
    public static void SetCaps(IntPtr appsrc, string caps)
    {
        var parsed = gst_caps_from_string(caps);
        if (parsed == IntPtr.Zero)
            throw new ArgumentException($"Not caps: {caps}");
        gst_app_src_set_caps(appsrc, parsed);
        gst_mini_object_unref(parsed);
    }

    /// <summary>One packet into an <c>appsrc</c>, copied into a buffer of its own that GStreamer then owns.</summary>
    public static unsafe void Push(IntPtr appsrc, ReadOnlySpan<byte> data)
    {
        var buffer = gst_buffer_new_allocate(IntPtr.Zero, (nuint)data.Length, IntPtr.Zero);
        if (buffer == IntPtr.Zero)
            return;
        fixed (byte* bytes = data)
            gst_buffer_fill(buffer, 0, (IntPtr)bytes, (nuint)data.Length);
        gst_app_src_push_buffer(appsrc, buffer);
    }

    /// <summary>
    /// The next picture from an <c>appsink</c>, waiting at most <paramref name="timeout"/>: its size from its caps and
    /// its bytes handed to <paramref name="read"/> while they're mapped. False when none came in time.
    /// </summary>
    public static unsafe bool Pull(IntPtr appsink, TimeSpan timeout, ReadAction read)
    {
        var sample = gst_app_sink_try_pull_sample(appsink, (ulong)(timeout.Ticks * 100));
        if (sample == IntPtr.Zero)
            return false;
        try
        {
            var caps = gst_sample_get_caps(sample);
            var structure = caps != IntPtr.Zero ? gst_caps_get_structure(caps, 0) : IntPtr.Zero;
            if (structure == IntPtr.Zero || gst_structure_get_int(structure, "width", out var width) == 0 || gst_structure_get_int(structure, "height", out var height) == 0)
                return true;
            var buffer = gst_sample_get_buffer(sample);
            var info = stackalloc byte[MapInfoSize];
            if (buffer == IntPtr.Zero || gst_buffer_map(buffer, (IntPtr)info, MapRead) == 0)
                return true;
            try
            {
                var data = *(byte**)(info + MapDataOffset);
                var size = *(nuint*)(info + MapSizeOffset);
                read(width, height, new ReadOnlySpan<byte>(data, (int)size));
            }
            finally
            {
                gst_buffer_unmap(buffer, (IntPtr)info);
            }
            return true;
        }
        finally
        {
            gst_mini_object_unref(sample);
        }
    }

    public delegate void ReadAction(int width, int height, ReadOnlySpan<byte> data);

    [LibraryImport(Core)]
    private static partial int gst_init_check(IntPtr argc, IntPtr argv, out IntPtr error);

    [LibraryImport(Core, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr gst_parse_launch(string description, out IntPtr error);

    [LibraryImport(Core, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr gst_element_factory_find(string name);

    [LibraryImport(Core)]
    private static partial int gst_element_set_state(IntPtr element, int state);

    [LibraryImport(Core)]
    private static partial IntPtr gst_element_get_bus(IntPtr element);

    [LibraryImport(Core)]
    private static partial IntPtr gst_bus_pop_filtered(IntPtr bus, int types);

    [LibraryImport(Core)]
    private static partial void gst_message_parse_error(IntPtr message, out IntPtr error, out IntPtr debug);

    [LibraryImport(Core, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr gst_bin_get_by_name(IntPtr bin, string name);

    [LibraryImport(Core, StringMarshalling = StringMarshalling.Utf8)]
    private static partial void gst_util_set_object_arg(IntPtr gobject, string name, string value);

    [LibraryImport(Core, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr gst_caps_from_string(string caps);

    [LibraryImport(Core)]
    private static partial IntPtr gst_caps_get_structure(IntPtr caps, uint index);

    [LibraryImport(Core, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int gst_structure_get_int(IntPtr structure, string field, out int value);

    [LibraryImport(Core)]
    private static partial IntPtr gst_buffer_new_allocate(IntPtr allocator, nuint size, IntPtr parameters);

    [LibraryImport(Core)]
    private static partial nuint gst_buffer_fill(IntPtr buffer, nuint offset, IntPtr source, nuint size);

    [LibraryImport(Core)]
    private static partial int gst_buffer_map(IntPtr buffer, IntPtr info, int flags);

    [LibraryImport(Core)]
    private static partial void gst_buffer_unmap(IntPtr buffer, IntPtr info);

    [LibraryImport(Core)]
    private static partial IntPtr gst_sample_get_buffer(IntPtr sample);

    [LibraryImport(Core)]
    private static partial IntPtr gst_sample_get_caps(IntPtr sample);

    [LibraryImport(Core)]
    private static partial void gst_mini_object_unref(IntPtr miniObject);

    [LibraryImport(Core)]
    private static partial void gst_object_unref(IntPtr gstObject);

    [LibraryImport(App)]
    private static partial void gst_app_src_set_caps(IntPtr appsrc, IntPtr caps);

    [LibraryImport(App)]
    private static partial int gst_app_src_push_buffer(IntPtr appsrc, IntPtr buffer);

    [LibraryImport(App)]
    private static partial IntPtr gst_app_sink_try_pull_sample(IntPtr appsink, ulong timeout);

    [LibraryImport(GLib)]
    private static partial void g_error_free(IntPtr error);

    [LibraryImport(GLib)]
    private static partial void g_free(IntPtr memory);
}
