using System.Diagnostics;
using System.Globalization;
using Shiny;
using Tmds.DBus.Protocol;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// Virtual displays on Linux: the desktop portal's ScreenCast with a virtual source (type 4), where the desktop itself
/// makes a monitor and streams it over PipeWire. Each display is a portal session of its own: <c>CreateSession</c>,
/// <c>SelectSources</c> (virtual, kept until revoked), <c>Start</c>; the stream's PipeWire node is then read by
/// GStreamer once for the display's life, its frames kept for a window to show (the desktop sends one only when the
/// display changes, so a window can't start a read of its own). The display lives as long as
/// its session and its stream is read: closing the session, or Notcho quitting, takes it away.
/// </summary>
/// <remarks>
/// <para>
/// Wayland only, and only where the portal offers virtual sources (GNOME 47+ and Plasma 6 do; wlroots' doesn't): X11
/// has no general way to add a monitor. The desktop's dialog asks the first time; the restore token it gives back is
/// kept per display (in Notcho's local data, never synced or backed up), so the same display comes back without it.
/// </para>
/// <para>
/// The size is asked for in the stream's format (GStreamer caps on what <c>pipewiresrc</c> reads), which the desktop
/// makes the monitor's size where it honours it; where it won't (KDE has been reported to give 1920 × 1080 whatever is
/// asked), the read fails, and it's read again at whatever size the desktop gives, which the card says
/// (<see cref="Note"/>). Like Shiny.ScreenRecorder, the node is read through the PipeWire daemon's own socket rather than
/// <c>OpenPipeWireRemote</c>'s descriptor, which only a sandboxed app needs and which a child process can't be handed
/// from .NET: Notcho isn't sandboxed.
/// </para>
/// <para>
/// These monitors aren't among the graphics card's connectors the Display tab lists, so their cards show without one
/// (<see cref="ListedAsMonitor"/>). When the desktop ends a session (the person stops it from the desktop's sharing
/// indicator) or its stream stops, <see cref="Ended"/> says so.
/// </para>
/// </remarks>
[Singleton]
sealed class LinuxVirtualDisplays : IVirtualDisplays
{
    const string Portal = "org.freedesktop.portal.Desktop";
    const string PortalPath = "/org/freedesktop/portal/desktop";
    const string ScreenCast = "org.freedesktop.portal.ScreenCast";
    const string Request = "org.freedesktop.portal.Request";
    const string Session = "org.freedesktop.portal.Session";
    const uint VirtualSource = 4;
    /// <summary>The portal version that has virtual sources and restore tokens.</summary>
    const uint FirstVersion = 4;
    const uint PersistUntilRevoked = 2;
    const uint CursorEmbedded = 2;
    const string GStreamer = "gst-launch-1.0";
    /// <summary>A read that fails this soon after it starts couldn't agree on the size.</summary>
    static readonly TimeSpan RefusedWithin = TimeSpan.FromSeconds(4);

    /// <summary>
    /// GStreamer run so it ends with Notcho, however Notcho ends: the shell starts it and waits on it, while a second
    /// shell reads the pipe Notcho holds to the shell's input (fd 3, as a job in the background is given nothing to read)
    /// and ends GStreamer once that closes. Otherwise a reader would wait for ever on a stream the desktop took away with
    /// Notcho's session. The watcher writes nowhere, so it never holds the frames' pipe open.
    /// </summary>
    const string WithNotcho = "exec 3<&0; \"$@\" & reader=$!; (cat <&3; kill $reader) >/dev/null 2>&1 & wait $reader";
    static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(3);

    readonly LinuxVirtualDisplaysLocalized l;
    readonly object sync = new();
    readonly Dictionary<uint, Cast> casts = [];
    readonly Lazy<bool> supported;
    readonly Lazy<bool> cursorEmbedded;
    int tokens;

    public LinuxVirtualDisplays(Notcho.Linux.LinuxVirtualDisplaysLocalized l)
    {
        this.l = l;
        this.supported = new(() => X11.IsWaylandSession && HasGStreamer() && Probe(p => VersionOf(p) >= FirstVersion && (SourceTypes(p) & VirtualSource) != 0));
        this.cursorEmbedded = new(() => Probe(p => p.TryGetValue("AvailableCursorModes", out var modes) && (modes.Unwrap().GetUInt32() & CursorEmbedded) != 0));
    }

    public event EventHandler<uint>? Ended;

    /// <summary>A Wayland session whose portal makes virtual screens, with GStreamer to read them.</summary>
    public bool IsSupported => this.supported.Value;

    /// <summary>The Display tab's sizes up to 4K; no HiDPI (the desktop scales a monitor itself).</summary>
    public VirtualDisplayAbilities Abilities { get; } = new(3840, 2160, []);

    public bool ListedAsMonitor => false;

    /// <summary>Never among the monitors read: a name of its own.</summary>
    public string MonitorId(VirtualDisplaySpec spec) => $"notcho-virtual-{spec.Serial}";

    public string? Note(uint serial)
    {
        lock (this.sync)
            return this.casts.TryGetValue(serial, out var cast) && !cast.Sized ? this.l.OwnSize : null;
    }

    /// <summary>
    /// A session with the desktop for one virtual screen (its dialog shows unless the display's restore token is still
    /// good), and its stream read so the screen stays.
    /// </summary>
    public async Task CreateAsync(VirtualDisplaySpec spec)
    {
        await this.RemoveAsync(spec.Serial);
        var connection = await InputPortal.ConnectAsync();
        var session = await this.CreateSessionAsync(connection);
        try
        {
            await this.SelectSourcesAsync(connection, session, Tokens.Get(spec.Serial));
            var results = await this.RequestAsync(connection, "Start", "osa{sv}", (string token, ref MessageWriter w) =>
            {
                w.WriteObjectPath(session);
                w.WriteString("");
                var options = w.WriteDictionaryStart();
                w.WriteDictionaryEntryStart();
                w.WriteString("handle_token");
                w.WriteVariantString(token);
                w.WriteDictionaryEnd(options);
            });
            if (!results.TryGetValue("streams", out var streams) || streams.Unwrap().Count == 0)
                throw new InvalidOperationException(this.l.NoStream);
            var node = streams.Unwrap().GetItem(0).GetItem(0).GetUInt32();
            if (results.TryGetValue("restore_token", out var restore))
                Tokens.Set(spec.Serial, restore.Unwrap().GetString());

            var cast = new Cast(this, spec, session, node);
            lock (this.sync)
                this.casts[spec.Serial] = cast;
            cast.Watch(await connection.WatchSignalAsync(
                Portal, session, Session, "Closed",
                static (Message _, object? _) => true,
                (Notification<bool> n) =>
                {
                    if (n.HasValue)
                        this.End(spec.Serial);
                },
                ObserverFlags.None,
                emitOnCapturedContext: false));
            cast.Read();
        }
        catch
        {
            Cast? made;
            lock (this.sync)
                this.casts.Remove(spec.Serial, out made);
            made?.Stop();
            await CloseSessionAsync(connection, session);
            throw;
        }
    }

    public async Task RemoveAsync(uint serial)
    {
        Cast? cast;
        lock (this.sync)
            this.casts.Remove(serial, out cast);
        if (cast == null)
            return;
        cast.Stop();
        await CloseSessionAsync(await InputPortal.ConnectAsync(), cast.SessionPath);
    }

    /// <summary>A window over the display's own read, which goes on whether or not a window shows it.</summary>
    public IVirtualDisplayWindow OpenWindow(VirtualDisplaySpec spec)
    {
        Cast? cast;
        lock (this.sync)
            this.casts.TryGetValue(spec.Serial, out cast);
        if (cast == null)
            throw new InvalidOperationException(this.l.NoStream);
        return new LinuxVirtualDisplayWindow(cast.Frames, spec, this.l);
    }

    /// <summary>The desktop closed the session, or the stream stopped for good: the display has gone.</summary>
    void End(uint serial)
    {
        Cast? cast;
        lock (this.sync)
            this.casts.Remove(serial, out cast);
        if (cast == null)
            return;
        cast.Stop();
        _ = Task.Run(async () => await CloseSessionAsync(await InputPortal.ConnectAsync(), cast.SessionPath));
        this.Ended?.Invoke(this, serial);
    }

    async Task<string> CreateSessionAsync(DBusConnection connection)
    {
        var sessionToken = this.NextToken();
        var results = await this.RequestAsync(connection, "CreateSession", "a{sv}", (string token, ref MessageWriter w) =>
        {
            var options = w.WriteDictionaryStart();
            w.WriteDictionaryEntryStart();
            w.WriteString("handle_token");
            w.WriteVariantString(token);
            w.WriteDictionaryEntryStart();
            w.WriteString("session_handle_token");
            w.WriteVariantString(sessionToken);
            w.WriteDictionaryEnd(options);
        });
        return results.TryGetValue("session_handle", out var handle)
            ? handle.Unwrap().GetString()
            : throw new InvalidOperationException(this.l.RefusedFormat("CreateSession"));
    }

    Task SelectSourcesAsync(DBusConnection connection, string session, string? restoreToken)
    {
        var cursor = this.cursorEmbedded.Value;
        return this.RequestAsync(connection, "SelectSources", "oa{sv}", (string token, ref MessageWriter w) =>
        {
            w.WriteObjectPath(session);
            var options = w.WriteDictionaryStart();
            w.WriteDictionaryEntryStart();
            w.WriteString("handle_token");
            w.WriteVariantString(token);
            w.WriteDictionaryEntryStart();
            w.WriteString("types");
            w.WriteVariantUInt32(VirtualSource);
            w.WriteDictionaryEntryStart();
            w.WriteString("multiple");
            w.WriteVariantBool(false);
            w.WriteDictionaryEntryStart();
            w.WriteString("persist_mode");
            w.WriteVariantUInt32(PersistUntilRevoked);
            if (cursor)
            {
                w.WriteDictionaryEntryStart();
                w.WriteString("cursor_mode");
                w.WriteVariantUInt32(CursorEmbedded);
            }
            if (restoreToken != null)
            {
                w.WriteDictionaryEntryStart();
                w.WriteString("restore_token");
                w.WriteVariantString(restoreToken);
            }
            w.WriteDictionaryEnd(options);
        });
    }

    /// <summary>Writes a portal call's arguments, given the handle token its request will answer on.</summary>
    delegate void RequestWriter(string token, ref MessageWriter writer);

    /// <summary>
    /// A portal call that answers through a Request object: listened for before it's asked, so a quick answer isn't
    /// missed. Cancelled when the person closes the desktop's dialog; throws when the portal refuses.
    /// </summary>
    async Task<Dictionary<string, VariantValue>> RequestAsync(DBusConnection connection, string member, string signature, RequestWriter write)
    {
        var token = this.NextToken();
        var sender = (connection.UniqueName ?? "").TrimStart(':').Replace('.', '_');
        var path = $"{PortalPath}/request/{sender}/{token}";
        var answered = new TaskCompletionSource<(uint Code, Dictionary<string, VariantValue> Results)>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watch = await connection.WatchSignalAsync(
            Portal, path, Request, "Response",
            static (Message message, object? _) =>
            {
                var reader = message.GetBodyReader();
                var code = reader.ReadUInt32();
                return (code, reader.ReadDictionaryOfStringToVariantValue());
            },
            (Notification<(uint Code, Dictionary<string, VariantValue> Results)> n) =>
            {
                if (n.HasValue)
                    answered.TrySetResult(n.Value);
            },
            ObserverFlags.None,
            emitOnCapturedContext: false);

        await connection.CallMethodAsync(DBus.Call(connection, Portal, PortalPath, ScreenCast, member, signature, (ref w) => write(token, ref w)));
        var (code, results) = await answered.Task;
        return code switch
        {
            0 => results,
            1 => throw new OperationCanceledException(this.l.Cancelled),
            _ => throw new InvalidOperationException(this.l.RefusedFormat(member))
        };
    }

    static async Task CloseSessionAsync(DBusConnection connection, string session)
    {
        try
        {
            await connection.CallMethodAsync(DBus.Call(connection, Portal, session, Session, "Close"));
        }
        catch
        {
            // Closed already (the desktop ended it): nothing left to close.
        }
    }

    string NextToken() => $"notcho{Environment.ProcessId}_{Interlocked.Increment(ref this.tokens)}";

    static bool HasGStreamer() => Command.Read(GStreamer, "--version") != null;

    /// <summary>The portal's ScreenCast properties, read off the main thread and given up on after a moment.</summary>
    static bool Probe(Func<Dictionary<string, VariantValue>, bool> check)
    {
        try
        {
            var read = Task.Run(() => DBus.GetAll(DBusConnection.Session, Portal, PortalPath, ScreenCast));
            return read.Wait(ProbeTimeout) && check(read.Result);
        }
        catch
        {
            return false;
        }
    }

    static uint VersionOf(Dictionary<string, VariantValue> properties)
        => properties.TryGetValue("version", out var version) ? version.Unwrap().GetUInt32() : 0;

    static uint SourceTypes(Dictionary<string, VariantValue> properties)
        => properties.TryGetValue("AvailableSourceTypes", out var types) ? types.Unwrap().GetUInt32() : 0;

    /// <summary>
    /// GStreamer reading a stream at a size: from the PipeWire node, held to the display's size where the desktop
    /// takes it, then whatever follows (the frames, for a window to show).
    /// </summary>
    public static ProcessStartInfo Pipeline(uint node, VirtualDisplaySpec spec, bool sized, IEnumerable<string> then)
    {
        var args = new List<string> { GStreamer, "-q", "pipewiresrc", $"path={node.ToString(CultureInfo.InvariantCulture)}", "always-copy=true" };
        if (sized)
            args.AddRange(["!", $"video/x-raw,width={spec.PixelWidth.ToString(CultureInfo.InvariantCulture)},height={spec.PixelHeight.ToString(CultureInfo.InvariantCulture)}"]);
        args.Add("!");
        args.AddRange(then);
        var info = Command.Info("sh", false, ["-c", WithNotcho, "sh", .. args]);
        info.RedirectStandardInput = true;
        info.RedirectStandardError = true;
        return info;
    }

    /// <summary>
    /// One virtual display: its portal session, its stream's node, and GStreamer reading the stream for as long as the
    /// display lives, which keeps the monitor there, its frames kept for a window (<see cref="VirtualFrames"/>). One reader
    /// for the display's life, never one per window: the desktop sends a frame only when the display changes, so a reader
    /// that joined later would have nothing to show until it did.
    /// </summary>
    sealed class Cast(LinuxVirtualDisplays owner, VirtualDisplaySpec spec, string session, uint node)
    {
        readonly object gate = new();
        Process? reader;
        IDisposable? closedWatch;
        DateTime started;
        bool stopped;

        public string SessionPath { get; } = session;

        public uint Node { get; } = node;

        public VirtualFrames Frames { get; } = new(spec);

        /// <summary>The desktop took the size asked for; false once a read at that size failed and it's read at the desktop's own.</summary>
        public bool Sized { get; private set; } = true;

        public void Watch(IDisposable watch) => this.closedWatch = watch;

        /// <summary>Starts reading; a read that fails at once is tried without the size.</summary>
        public void Read()
        {
            lock (this.gate)
            {
                if (this.stopped || this.reader != null)
                    return;
                var info = Pipeline(this.Node, spec, this.Sized, this.Frames.Pipeline());
                info.RedirectStandardOutput = true;
                var process = new Process { StartInfo = info, EnableRaisingEvents = true };
                process.Exited += (_, _) => this.Exited(process);
                try
                {
                    process.Start();
                    // Read and dropped, so a chatty GStreamer can't fill the pipe and stall.
                    process.ErrorDataReceived += (_, _) => { };
                    process.BeginErrorReadLine();
                    var output = process.StandardOutput.BaseStream;
                    new Thread(() => this.Frames.Read(output)) { IsBackground = true, Name = "Virtual display frames" }.Start();
                }
                catch
                {
                    process.Dispose();
                    throw new InvalidOperationException(owner.l.NoGStreamer);
                }
                this.reader = process;
                this.started = DateTime.UtcNow;
            }
        }

        public void Stop()
        {
            lock (this.gate)
            {
                this.stopped = true;
                var process = this.reader;
                this.reader = null;
                Kill(process);
                this.closedWatch?.Dispose();
            }
        }

        void Exited(Process process)
        {
            bool retry;
            lock (this.gate)
            {
                // Stopped by Notcho: nothing to do.
                if (this.reader != process || this.stopped)
                    return;
                this.reader = null;
                retry = this.Sized && DateTime.UtcNow - this.started < RefusedWithin;
                if (retry)
                    this.Sized = false;
            }
            process.Dispose();
            if (retry)
                this.Read();
            else
            {
                this.Frames.Stop();
                owner.End(spec.Serial);
            }
        }

        static void Kill(Process? process)
        {
            if (process == null)
                return;
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Gone already.
            }
            process.Dispose();
        }
    }

    /// <summary>
    /// The desktop's restore token per display, so its dialog isn't shown each time the same display is made: a file in
    /// Notcho's local data, one "serial|token" line each, this computer's alone.
    /// </summary>
    static class Tokens
    {
        static readonly object Gate = new();
        static string Path => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Notcho", "virtual-display-tokens");

        public static string? Get(uint serial)
        {
            lock (Gate)
                return Read().GetValueOrDefault(serial);
        }

        public static void Set(uint serial, string token)
        {
            lock (Gate)
            {
                var all = Read();
                all[serial] = token;
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                File.WriteAllLines(Path, all.Select(p => $"{p.Key.ToString(CultureInfo.InvariantCulture)}|{p.Value}"));
            }
        }

        static Dictionary<uint, string> Read()
        {
            if (!File.Exists(Path))
                return [];
            return File.ReadAllLines(Path)
                .Select(line => line.Split('|', 2))
                .Where(parts => parts.Length == 2 && parts[1].Length > 0)
                .Select(parts => (Ok: uint.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var serial), Serial: serial, Token: parts[1]))
                .Where(p => p.Ok)
                .GroupBy(p => p.Serial)
                .ToDictionary(g => g.Key, g => g.Last().Token);
        }
    }
}
