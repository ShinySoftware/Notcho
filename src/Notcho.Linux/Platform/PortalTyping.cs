using Microsoft.Extensions.Logging;
using Tmds.DBus.Protocol;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// Keys pressed in the app in front under Wayland, through the desktop portal's RemoteDesktop: a session with only the
/// keyboard, which the desktop asks the person about once (its own dialog), then kept for as long as Notcho runs. Where
/// the portal can (version 2 and later), the desktop hands back a restore token that's kept on this computer, so later
/// sessions start without asking again until the person takes it back in the desktop's settings.
/// </summary>
/// <remarks>
/// Keys are sent as keysyms, which the desktop finds in its own keymap, so Ctrl+V is right in every layout. GNOME shows
/// its screen-sharing indicator while the session is open. A character that isn't on any key of the layout may type
/// nothing (the desktop drops what it can't find), which is why Paste is Dictation's default.
/// </remarks>
sealed class PortalTyping
{
    /// <summary>Keyboard, among RemoteDesktop's device types.</summary>
    const uint KeyboardDevice = 1;
    /// <summary>Kept until the person takes it back, among RemoteDesktop's persist modes.</summary>
    const uint PersistUntilRevoked = 2;

    readonly ILogger logger;
    readonly uint version;
    readonly SemaphoreSlim starting = new(1, 1);
    readonly string tokenFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Notcho", "remote-desktop.token");
    DBusConnection? connection;
    volatile string? session;
    IDisposable? closedWatch;

    public PortalTyping(ILogger logger, uint version)
    {
        this.logger = logger;
        this.version = version;
    }

    /// <summary>Ctrl+V in the app in front; false when the desktop wouldn't let Notcho type (the dialog turned down).</summary>
    public Task<bool> PasteAsync() => this.SendAsync([LinuxKeys.ControlKeysym, LinuxKeys.PasteKeysym], chord: true);

    /// <summary>Types the text, a keysym a character; false when the desktop wouldn't let Notcho type.</summary>
    public Task<bool> TypeAsync(string text) => this.SendAsync(LinuxKeys.TextKeysyms(text), chord: false);

    /// <summary>
    /// The keys, each down and up in turn; or, as a chord, all down in order and up again the other way (Ctrl, V, V, Ctrl).
    /// </summary>
    async Task<bool> SendAsync(IReadOnlyList<uint> keysyms, bool chord)
    {
        try
        {
            if (!await this.EnsureSessionAsync().ConfigureAwait(false) || this.session is not { } session || this.connection is not { } connection)
                return false;
            var presses = chord
                ? keysyms.Select(k => (k, true)).Concat(keysyms.Reverse().Select(k => (k, false)))
                : keysyms.SelectMany(k => new[] { (k, true), (k, false) });
            foreach (var (keysym, down) in presses)
                await Notify(connection, session, keysym, down).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is DBusErrorReplyException or DBusConnectionException)
        {
            this.logger.LogWarning(ex, "The desktop portal didn't type");
            this.session = null;
            return false;
        }
    }

    static Task Notify(DBusConnection connection, string session, uint keysym, bool down)
        => connection.CallMethodAsync(DBus.Call(connection, InputPortal.Service, InputPortal.Path, InputPortal.RemoteDesktop, "NotifyKeyboardKeysym", "oa{sv}iu", (ref w) =>
        {
            w.WriteObjectPath(session);
            var options = w.WriteDictionaryStart();
            w.WriteDictionaryEnd(options);
            w.WriteInt32((int)keysym);
            w.WriteUInt32(down ? 1u : 0u);
        }));

    /// <summary>The session, started when there's none: the desktop's dialog the first time, the restore token after.</summary>
    async Task<bool> EnsureSessionAsync()
    {
        if (this.session != null)
            return true;
        await this.starting.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this.session != null)
                return true;
            var connection = this.connection ??= await InputPortal.ConnectAsync().ConfigureAwait(false);
            var made = await this.CreateSessionAsync(connection).ConfigureAwait(false);
            if (made == null)
                return false;
            if (!await this.SelectDevicesAsync(connection, made).ConfigureAwait(false) || !await this.StartAsync(connection, made).ConfigureAwait(false))
            {
                await InputPortal.CloseAsync(connection, made).ConfigureAwait(false);
                return false;
            }
            this.closedWatch?.Dispose();
            this.closedWatch = await connection.WatchSignalAsync(
                InputPortal.Service, made, InputPortal.Session, "Closed",
                (Notification _) => this.session = null,
                ObserverFlags.None,
                emitOnCapturedContext: false
            ).ConfigureAwait(false);
            this.session = made;
            return true;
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
            w.WriteVariantUInt32(KeyboardDevice);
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
            this.logger.LogInformation("The desktop didn't let Notcho type ({Code})", code);
            return false;
        }
        // A token is good for one session: the next one is handed back each time.
        if (results.TryGetValue("restore_token", out var restore))
            this.WriteToken(restore.Unwrap().GetString());
        return !results.TryGetValue("devices", out var devices) || (devices.Unwrap().GetUInt32() & KeyboardDevice) != 0;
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
