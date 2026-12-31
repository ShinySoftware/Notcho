using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Tmds.DBus.Protocol;

namespace Notcho.Linux;

/// <summary>
/// The pointer and keyboard driven under Wayland through the desktop portal's RemoteDesktop, for
/// <see cref="LinuxRemoteInput"/>: a session with the keyboard and the pointer and, so the pointer can be put at a place
/// (the Keyboard and Mouse feature does), the screens as ScreenCast streams, whose places say where each display is. The
/// desktop asks the person once (its own dialog), and hands back a restore token that's kept on this computer, so later
/// sessions start without asking until the person takes it back in the desktop's settings.
/// </summary>
/// <remarks>
/// Calls come from any thread, never two at once, and are sent in order by one worker, as the portal's are D-Bus calls.
/// While there's no session (the dialog still up, or turned down) input is dropped rather than kept: a click arriving a
/// minute late would land somewhere else. Keys go by the kernel's code, text by keysym. GNOME shows its screen-sharing
/// indicator while the session is open.
/// </remarks>
sealed class PortalRemoteDesktop
{
    const uint KeyboardDevice = 1;
    const uint PointerDevice = 2;
    const uint MonitorSource = 1;
    const uint PersistUntilRevoked = 2;
    const string ScreenCast = "org.freedesktop.portal.ScreenCast";

    readonly ILogger logger;
    readonly uint version;
    readonly SemaphoreSlim starting = new(1, 1);
    readonly string tokenFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Notcho", "remote-input.token");
    readonly Channel<Func<DBusConnection, string, Task>> queue = Channel.CreateBounded<Func<DBusConnection, string, Task>>(
        new BoundedChannelOptions(256) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });
    DBusConnection? connection;
    volatile string? session;
    /// <summary>The displays the session's streams are of: each stream's node and where it is on the desktop.</summary>
    volatile IReadOnlyList<(uint Node, int X, int Y, int Width, int Height)> streams = [];
    IDisposable? closedWatch;
    int asking;

    public PortalRemoteDesktop(ILogger logger, uint version)
    {
        this.logger = logger;
        this.version = version;
        _ = Task.Run(this.RunAsync);
    }

    /// <summary>There's a session now, or one was allowed before and comes back without asking.</summary>
    public bool IsAllowed => this.session != null || (this.version >= 2 && File.Exists(this.tokenFile));

    /// <summary>Starts the session (the desktop's dialog the first time), unless there is one.</summary>
    public void Ask() => this.Begin();

    public void Move(double dx, double dy) => this.Send((c, s) => this.Call(c, s, "NotifyPointerMotion", "oa{sv}dd", (ref w) =>
    {
        w.WriteDouble(dx);
        w.WriteDouble(dy);
    }));

    /// <summary>The pointer at a place on the desktop, on the stream of the display it's on; nothing where no display has it.</summary>
    public void MoveTo(double x, double y) => this.Send((c, s) =>
    {
        foreach (var (node, sx, sy, width, height) in this.streams.Where(t => x >= t.X && x < t.X + t.Width && y >= t.Y && y < t.Y + t.Height).Take(1))
        {
            return this.Call(c, s, "NotifyPointerMotionAbsolute", "oa{sv}udd", (ref w) =>
            {
                w.WriteUInt32(node);
                w.WriteDouble(x - sx);
                w.WriteDouble(y - sy);
            });
        }
        return Task.CompletedTask;
    });

    /// <summary>A button by the kernel's code (<c>BTN_LEFT</c> and the rest), down or up.</summary>
    public void Button(int code, bool down) => this.Send((c, s) => this.Call(c, s, "NotifyPointerButton", "oa{sv}iu", (ref w) =>
    {
        w.WriteInt32(code);
        w.WriteUInt32(down ? 1u : 0u);
    }));

    /// <summary>A scroll, positive down and right: by pixels, as a trackpad's, or by a wheel's notches.</summary>
    public void Scroll(double dx, double dy, bool lines) => this.Send(async (c, s) =>
    {
        if (!lines)
        {
            await this.Call(c, s, "NotifyPointerAxis", "oa{sv}dd", (ref w) =>
            {
                w.WriteDouble(dx);
                w.WriteDouble(dy);
            }, finish: true).ConfigureAwait(false);
            return;
        }
        // Axis 0 is up and down, 1 across.
        foreach (var (axis, steps) in new[] { (0u, (int)Math.Round(dy)), (1u, (int)Math.Round(dx)) }.Where(a => a.Item2 != 0))
        {
            await this.Call(c, s, "NotifyPointerAxisDiscrete", "oa{sv}ui", (ref w) =>
            {
                w.WriteUInt32(axis);
                w.WriteInt32(steps);
            }).ConfigureAwait(false);
        }
    });

    /// <summary>A key by the kernel's code, down or up.</summary>
    public void Key(int code, bool down) => this.Send((c, s) => this.Call(c, s, "NotifyKeyboardKeycode", "oa{sv}iu", (ref w) =>
    {
        w.WriteInt32(code);
        w.WriteUInt32(down ? 1u : 0u);
    }));

    /// <summary>A keysym down and up, which the desktop finds in its own keymap: for text.</summary>
    public void Keysym(uint keysym) => this.Send(async (c, s) =>
    {
        foreach (var down in new[] { true, false })
        {
            await this.Call(c, s, "NotifyKeyboardKeysym", "oa{sv}iu", (ref w) =>
            {
                w.WriteInt32((int)keysym);
                w.WriteUInt32(down ? 1u : 0u);
            }).ConfigureAwait(false);
        }
    });

    void Send(Func<DBusConnection, string, Task> call)
    {
        if (this.session == null)
        {
            this.Begin();
            return;
        }
        this.queue.Writer.TryWrite(call);
    }

    Task Call(DBusConnection connection, string session, string member, string signature, DBus.BodyWriter write, bool finish = false)
        => connection.CallMethodAsync(DBus.Call(connection, InputPortal.Service, InputPortal.Path, InputPortal.RemoteDesktop, member, signature, (ref w) =>
        {
            w.WriteObjectPath(session);
            var options = w.WriteDictionaryStart();
            if (finish)
            {
                w.WriteDictionaryEntryStart();
                w.WriteString("finish");
                w.WriteVariantBool(true);
            }
            w.WriteDictionaryEnd(options);
            write(ref w);
        }));

    async Task RunAsync()
    {
        await foreach (var call in this.queue.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            if (this.session is { } session && this.connection is { } connection)
            {
                try
                {
                    await call(connection, session).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is DBusErrorReplyException or DBusConnectionException)
                {
                    this.logger.LogWarning(ex, "The desktop portal didn't take input");
                    this.session = null;
                }
            }
        }
    }

    /// <summary>Starts the session in the background, once at a time.</summary>
    void Begin()
    {
        if (this.session != null || Interlocked.Exchange(ref this.asking, 1) == 1)
            return;
        _ = Task.Run(async () =>
        {
            try
            {
                await this.EnsureSessionAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is DBusErrorReplyException or DBusConnectionException)
            {
                this.logger.LogWarning(ex, "The desktop portal's remote desktop didn't start");
            }
            finally
            {
                Interlocked.Exchange(ref this.asking, 0);
            }
        });
    }

    async Task EnsureSessionAsync()
    {
        await this.starting.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this.session != null)
                return;
            var connection = this.connection ??= await InputPortal.ConnectAsync().ConfigureAwait(false);
            var made = await this.CreateSessionAsync(connection).ConfigureAwait(false);
            if (made == null)
                return;
            if (!await this.SelectDevicesAsync(connection, made).ConfigureAwait(false)
                || !await this.SelectSourcesAsync(connection, made).ConfigureAwait(false)
                || !await this.StartAsync(connection, made).ConfigureAwait(false))
            {
                await InputPortal.CloseAsync(connection, made).ConfigureAwait(false);
                return;
            }
            this.closedWatch?.Dispose();
            this.closedWatch = await connection.WatchSignalAsync(
                InputPortal.Service, made, InputPortal.Session, "Closed",
                (Notification _) =>
                {
                    this.session = null;
                    this.streams = [];
                },
                ObserverFlags.None,
                emitOnCapturedContext: false
            ).ConfigureAwait(false);
            this.session = made;
        }
        finally
        {
            this.starting.Release();
        }
    }

    async Task<string?> CreateSessionAsync(DBusConnection connection)
    {
        var token = InputPortal.Token();
        var sessionToken = InputPortal.Token();
        var (code, results) = await InputPortal.RequestAsync(connection, InputPortal.RemoteDesktop, "CreateSession", "a{sv}", token, (ref w) =>
        {
            var options = w.WriteDictionaryStart();
            w.WriteDictionaryEntryStart();
            w.WriteString("handle_token");
            w.WriteVariantString(token);
            w.WriteDictionaryEntryStart();
            w.WriteString("session_handle_token");
            w.WriteVariantString(sessionToken);
            w.WriteDictionaryEnd(options);
        }).ConfigureAwait(false);
        if (code != 0 || !results.TryGetValue("session_handle", out var handle))
            return null;
        var value = handle.Unwrap();
        return value.Type == VariantValueType.ObjectPath ? value.GetObjectPathAsString() : value.GetString();
    }

    async Task<bool> SelectDevicesAsync(DBusConnection connection, string session)
    {
        var token = InputPortal.Token();
        var persists = this.version >= 2;
        var restore = persists ? this.ReadToken() : null;
        var (code, _) = await InputPortal.RequestAsync(connection, InputPortal.RemoteDesktop, "SelectDevices", "oa{sv}", token, (ref w) =>
        {
            w.WriteObjectPath(session);
            var options = w.WriteDictionaryStart();
            w.WriteDictionaryEntryStart();
            w.WriteString("handle_token");
            w.WriteVariantString(token);
            w.WriteDictionaryEntryStart();
            w.WriteString("types");
            w.WriteVariantUInt32(KeyboardDevice | PointerDevice);
            if (persists)
            {
                w.WriteDictionaryEntryStart();
                w.WriteString("persist_mode");
                w.WriteVariantUInt32(PersistUntilRevoked);
            }
            if (restore != null)
            {
                w.WriteDictionaryEntryStart();
                w.WriteString("restore_token");
                w.WriteVariantString(restore);
            }
            w.WriteDictionaryEnd(options);
        }).ConfigureAwait(false);
        return code == 0;
    }

    /// <summary>Every display, as streams of the same session, for where they are; a desktop that won't is no matter.</summary>
    async Task<bool> SelectSourcesAsync(DBusConnection connection, string session)
    {
        var token = InputPortal.Token();
        try
        {
            var (code, _) = await InputPortal.RequestAsync(connection, ScreenCast, "SelectSources", "oa{sv}", token, (ref w) =>
            {
                w.WriteObjectPath(session);
                var options = w.WriteDictionaryStart();
                w.WriteDictionaryEntryStart();
                w.WriteString("handle_token");
                w.WriteVariantString(token);
                w.WriteDictionaryEntryStart();
                w.WriteString("types");
                w.WriteVariantUInt32(MonitorSource);
                w.WriteDictionaryEntryStart();
                w.WriteString("multiple");
                w.WriteVariantBool(true);
                w.WriteDictionaryEnd(options);
            }).ConfigureAwait(false);
            return code == 0;
        }
        catch (DBusErrorReplyException ex)
        {
            // A desktop without ScreenCast in a remote desktop session: the pointer is only moved by, never put.
            this.logger.LogInformation(ex, "The desktop didn't share its displays with the remote desktop session");
            return true;
        }
    }

    async Task<bool> StartAsync(DBusConnection connection, string session)
    {
        var token = InputPortal.Token();
        var (code, results) = await InputPortal.RequestAsync(connection, InputPortal.RemoteDesktop, "Start", "osa{sv}", token, (ref w) =>
        {
            w.WriteObjectPath(session);
            w.WriteString("");
            var options = w.WriteDictionaryStart();
            w.WriteDictionaryEntryStart();
            w.WriteString("handle_token");
            w.WriteVariantString(token);
            w.WriteDictionaryEnd(options);
        }).ConfigureAwait(false);
        if (code != 0)
        {
            this.logger.LogInformation("The desktop didn't let Notcho drive it ({Code})", code);
            return false;
        }
        if (results.TryGetValue("restore_token", out var restore))
            this.WriteToken(restore.Unwrap().GetString());
        if (results.TryGetValue("streams", out var streams))
            this.streams = ReadStreams(streams.Unwrap());
        return !results.TryGetValue("devices", out var devices) || (devices.Unwrap().GetUInt32() & PointerDevice) != 0;
    }

    /// <summary>The streams' nodes and places: <c>a(ua{sv})</c>, each with <c>position</c> and <c>size</c>.</summary>
    static List<(uint Node, int X, int Y, int Width, int Height)> ReadStreams(VariantValue streams)
    {
        var read = new List<(uint, int, int, int, int)>();
        for (var i = 0; i < streams.Count; i++)
        {
            var stream = streams.GetItem(i);
            var node = stream.GetItem(0).GetUInt32();
            var properties = stream.GetItem(1);
            var (x, y, width, height) = (0, 0, 0, 0);
            foreach (var (key, raw) in properties.GetDictionary<string, VariantValue>())
            {
                var value = raw.Unwrap();
                if (key == "position")
                    (x, y) = (value.GetItem(0).GetInt32(), value.GetItem(1).GetInt32());
                else if (key == "size")
                    (width, height) = (value.GetItem(0).GetInt32(), value.GetItem(1).GetInt32());
            }
            read.Add((node, x, y, width, height));
        }
        return read;
    }

    string? ReadToken()
    {
        try
        {
            return File.Exists(this.tokenFile) ? File.ReadAllText(this.tokenFile).Trim() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    void WriteToken(string token)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(this.tokenFile)!);
            File.WriteAllText(this.tokenFile, token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this.logger.LogWarning(ex, "The desktop's restore token couldn't be kept");
        }
    }
}
