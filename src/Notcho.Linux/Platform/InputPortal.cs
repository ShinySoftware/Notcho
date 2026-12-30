using Tmds.DBus.Protocol;

namespace Notcho.Linux;

/// <summary>
/// The desktop portal: GlobalShortcuts (<see cref="PortalGlobalKeys"/>), RemoteDesktop (<see cref="PortalTyping"/>),
/// ScreenCast (<see cref="LinuxVirtualDisplays"/>) and Screenshot (<see cref="LinuxScreenCapture"/>). Every portal call
/// that answers through a Request goes on this connection, never <c>DBusConnection.Session</c>: that one connects by
/// itself as it's first used, and refuses <c>UniqueName</c>, which a Request's path is made from. On a session bus
/// connection of its own, which tells the portal Notcho's app id before
/// anything else (the host Registry, xdg-desktop-portal 1.19 and later): a desktop remembers the shortcuts it bound and
/// the typing it allowed by that id, and an app outside a sandbox has none otherwise. Older portals have no Registry, and
/// go by the .desktop file the app was started from.
/// </summary>
static class InputPortal
{
    public const string Service = "org.freedesktop.portal.Desktop";
    public const string Path = "/org/freedesktop/portal/desktop";
    public const string GlobalShortcuts = "org.freedesktop.portal.GlobalShortcuts";
    public const string RemoteDesktop = "org.freedesktop.portal.RemoteDesktop";
    public const string Session = "org.freedesktop.portal.Session";
    const string Registry = "org.freedesktop.host.portal.Registry";
    /// <summary>The desktop entry's id, which is also GTK's application id.</summary>
    const string AppId = "net.shiny.notcho";

    static Task<DBusConnection>? connecting;

    /// <summary>The connection, made and registered once.</summary>
    public static Task<DBusConnection> ConnectAsync() => connecting ??= Connect();

    static async Task<DBusConnection> Connect()
    {
        var connection = new DBusConnection(DBusAddress.Session!);
        await connection.ConnectAsync().ConfigureAwait(false);
        try
        {
            await connection.CallMethodAsync(DBus.Call(connection, Service, Path, Registry, "Register", "sa{sv}", (ref w) =>
            {
                w.WriteString(AppId);
                var options = w.WriteDictionaryStart();
                w.WriteDictionaryEnd(options);
            })).ConfigureAwait(false);
        }
        catch (DBusErrorReplyException)
        {
            // An older portal, or Notcho already known by its sandbox or its .desktop file.
        }
        return connection;
    }

    /// <summary>
    /// The portal's version of an interface, or null where the desktop doesn't have it (wlroots desktops have no
    /// GlobalShortcuts; GNOME before 48 neither), or there's no portal or session bus at all. Waits at most a moment, as
    /// it's asked while the app starts.
    /// </summary>
    public static uint? Version(string @interface)
    {
        if (DBusAddress.Session == null)
            return null;
        try
        {
            var asking = Task.Run(async () =>
            {
                var connection = await ConnectAsync().ConfigureAwait(false);
                var version = await DBus.Get(connection, Service, Path, @interface, "version").ConfigureAwait(false);
                return (uint?)version.Unwrap().GetUInt32();
            });
            return asking.Wait(TimeSpan.FromSeconds(2)) ? asking.Result : null;
        }
        catch (AggregateException)
        {
            return null;
        }
    }

    /// <summary>A token for a request or a session, unique to this run.</summary>
    public static string Token() => $"notcho{Guid.NewGuid():N}";

    /// <summary>
    /// Calls a portal method that answers through a Request (most do) and waits for its Response: the code (0 done, 1 the
    /// person said no, 2 anything else) and the results. The caller writes <paramref name="token"/> as the call's
    /// <c>handle_token</c>; the Response is listened for before the call, so a quick answer isn't missed.
    /// </summary>
    public static async Task<(uint Code, Dictionary<string, VariantValue> Results)> RequestAsync(
        DBusConnection connection, string @interface, string member, string signature, string token, DBus.BodyWriter write, CancellationToken cancellationToken = default)
    {
        var sender = (connection.UniqueName ?? "").TrimStart(':').Replace('.', '_');
        var request = $"{Path}/request/{sender}/{token}";
        var answered = new TaskCompletionSource<(uint, Dictionary<string, VariantValue>)>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watch = await connection.WatchSignalAsync(
            Service, request, "org.freedesktop.portal.Request", "Response",
            static (Message message, object? _) =>
            {
                var reader = message.GetBodyReader();
                var code = reader.ReadUInt32();
                return (code, reader.ReadDictionaryOfStringToVariantValue());
            },
            (Notification<(uint, Dictionary<string, VariantValue>)> n) =>
            {
                if (n.HasValue)
                    answered.TrySetResult(n.Value);
            },
            ObserverFlags.None,
            emitOnCapturedContext: false
        ).ConfigureAwait(false);

        await connection.CallMethodAsync(DBus.Call(connection, Service, Path, @interface, member, signature, write)).ConfigureAwait(false);
        using var giveUp = cancellationToken.Register(() => answered.TrySetCanceled(cancellationToken));
        return await answered.Task.ConfigureAwait(false);
    }

    /// <summary>Closes a portal session; one already gone is no matter.</summary>
    public static async Task CloseAsync(DBusConnection connection, string session)
    {
        try
        {
            await connection.CallMethodAsync(DBus.Call(connection, Service, session, Session, "Close")).ConfigureAwait(false);
        }
        catch (DBusErrorReplyException)
        {
        }
    }
}
