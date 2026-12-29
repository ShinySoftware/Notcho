using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Channels;
using Shiny;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// The system's on-device language model (FoundationModels, macOS 26 and later), for the Assistant. FoundationModels is
/// Swift only, so it's reached through Notcho's own small Swift library (<c>src/Notcho.OnDevice</c>, built with the app
/// into Contents/MonoBundle as libNotchoOnDevice.dylib): a request goes as JSON, and each snapshot of the reply comes
/// back through a C callback on the library's thread, into a channel the reply is read from.
/// </summary>
/// <remarks>
/// The library is loaded by its path under <see cref="AppContext.BaseDirectory"/> (which Program.Main points at
/// MonoBundle, also under NativeAOT) and called through function pointers, so nothing needs a resolver or reflection.
/// Below macOS 26 it's never loaded at all.
/// </remarks>
[Singleton]
sealed class MacOnDeviceModel : IOnDeviceModel
{
    const string LibraryName = "libNotchoOnDevice.dylib";

    // What the library's callback says it is (OnDeviceModel.swift).
    const int SnapshotEvent = 0;
    const int DoneEvent = 1;
    const int ErrorEvent = 2;
    const long CancelledError = 10;

    readonly Lazy<Library?> library = new(Load);

    /// <summary>The library's functions, once it's loaded.</summary>
    sealed unsafe class Library
    {
        public int CallAvailability() => this.Availability();

        public int CallContextSize() => this.ContextSize();

        public void CallCancel(long handle) => this.Cancel(handle);

        /// <summary>Starts a reply to the request (NUL-terminated UTF-8 JSON), its callbacks going to <paramref name="context"/>.</summary>
        public long Start(byte[] json, nint context)
        {
            fixed (byte* text = json)
                return this.Respond(text, context, &OnEvent);
        }

        public delegate* unmanaged<int> Availability;
        public delegate* unmanaged<int> ContextSize;
        public delegate* unmanaged<byte*, nint, delegate* unmanaged<nint, int, byte*, long, long, void>, long> Respond;
        public delegate* unmanaged<long, void> Cancel;
    }

    static unsafe Library? Load()
    {
        if (!OperatingSystem.IsMacOSVersionAtLeast(26))
            return null;
        var path = Path.Combine(AppContext.BaseDirectory, LibraryName);
        if (!NativeLibrary.TryLoad(path, out var handle))
            return null;
        var loaded = new Library();
        var found = NativeLibrary.TryGetExport(handle, "notcho_ondevice_availability", out var availability)
            & NativeLibrary.TryGetExport(handle, "notcho_ondevice_context_size", out var contextSize)
            & NativeLibrary.TryGetExport(handle, "notcho_ondevice_respond", out var respond)
            & NativeLibrary.TryGetExport(handle, "notcho_ondevice_cancel", out var cancel);
        if (!found)
            return null;
        loaded.Availability = (delegate* unmanaged<int>)availability;
        loaded.ContextSize = (delegate* unmanaged<int>)contextSize;
        loaded.Respond = (delegate* unmanaged<byte*, nint, delegate* unmanaged<nint, int, byte*, long, long, void>, long>)respond;
        loaded.Cancel = (delegate* unmanaged<long, void>)cancel;
        return loaded;
    }

    public OnDeviceModelState State => this.library.Value is { } lib
        ? lib.CallAvailability() switch
        {
            0 => OnDeviceModelState.Available,
            2 => OnDeviceModelState.NotEligible,
            3 => OnDeviceModelState.IntelligenceOff,
            4 => OnDeviceModelState.NotReady,
            _ => OnDeviceModelState.Unsupported
        }
        : OnDeviceModelState.Unsupported;

    public int ContextSize => this.library.Value is { } lib ? lib.CallContextSize() : 0;

    public async IAsyncEnumerable<OnDeviceUpdate> RespondAsync(OnDeviceRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var lib = this.library.Value ?? throw new OnDeviceModelException(OnDeviceModelError.Unavailable, null);
        cancellationToken.ThrowIfCancellationRequested();

        var reply = new Reply();
        // Freed by the library's last call, which always comes (cancelled or not), so it never outlives the reply.
        var context = GCHandle.ToIntPtr(GCHandle.Alloc(reply));
        var json = Json(request);
        var handle = lib.Start(json, context);

        using var stop = cancellationToken.Register(() => lib.CallCancel(handle));
        var finished = false;
        try
        {
            await foreach (var update in reply.Updates.Reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
            {
                finished = update.IsDone;
                yield return update;
            }
            finished = true;
        }
        finally
        {
            // Left before the end (the reader stopped): the model stops too.
            if (!finished)
                lib.CallCancel(handle);
        }
    }

    /// <summary>The request as the library reads it, ending in the NUL its C string needs.</summary>
    static byte[] Json(OnDeviceRequest request)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("instructions", request.Instructions);
            writer.WriteStartArray("history");
            foreach (var turn in request.History)
            {
                writer.WriteStartObject();
                writer.WriteBoolean("fromUser", turn.FromUser);
                writer.WriteString("text", turn.Text);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteString("prompt", request.Prompt);
            if (request.Temperature is { } temperature)
                writer.WriteNumber("temperature", temperature);
            if (request.MaxOutputTokens is { } max)
                writer.WriteNumber("maxOutputTokens", max);
            writer.WriteEndObject();
        }
        buffer.WriteByte(0);
        return buffer.ToArray();
    }

    /// <summary>One reply's updates, from the library's thread to the reader.</summary>
    sealed class Reply
    {
        // Only the newest snapshot matters (each is the whole reply so far), so a slow reader skips the ones between.
        public readonly Channel<OnDeviceUpdate> Updates = Channel.CreateBounded<OnDeviceUpdate>(new BoundedChannelOptions(8)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = true
        });
    }

    [UnmanagedCallersOnly]
    static unsafe void OnEvent(nint context, int kind, byte* text, long a, long b)
    {
        var handle = GCHandle.FromIntPtr(context);
        if (handle.Target is not Reply reply)
            return;
        var words = text == null ? null : Marshal.PtrToStringUTF8((nint)text);
        switch (kind)
        {
            case SnapshotEvent:
                reply.Updates.Writer.TryWrite(new OnDeviceUpdate(words ?? ""));
                break;
            case DoneEvent:
                reply.Updates.Writer.TryWrite(new OnDeviceUpdate("", true, a >= 0 ? (int)a : null, b >= 0 ? (int)b : null));
                reply.Updates.Writer.TryComplete();
                handle.Free();
                break;
            case ErrorEvent:
                reply.Updates.Writer.TryComplete(a == CancelledError ? new OperationCanceledException() : new OnDeviceModelException(ErrorOf(a), words));
                handle.Free();
                break;
        }
    }

    static OnDeviceModelError ErrorOf(long code) => code switch
    {
        1 => OnDeviceModelError.ContextExceeded,
        2 => OnDeviceModelError.AssetsUnavailable,
        3 => OnDeviceModelError.Guardrail,
        4 => OnDeviceModelError.UnsupportedLanguage,
        5 => OnDeviceModelError.RateLimited,
        6 => OnDeviceModelError.Busy,
        7 => OnDeviceModelError.Refusal,
        8 => OnDeviceModelError.Unavailable,
        _ => OnDeviceModelError.Other
    };
}
