using Microsoft.Extensions.Logging;
using Notcho.Platform;
using Tmds.DBus.Protocol;

namespace Notcho.Linux;

/// <summary>
/// The text picked in the app in front, through AT-SPI on the accessibility bus: the active window of each app the
/// registry lists, searched for the object with the keyboard (its FOCUSED state), and that object's Text selection. A
/// password field (its role) is never read. Nothing is copied, so the clipboard and the app are left alone. Works under
/// X11 and Wayland alike, for apps that speak AT-SPI (GTK's, Qt's with it on, browsers').
/// </summary>
[Singleton]
sealed class LinuxSelectedText(ILogger<LinuxSelectedText> logger) : ISelectedText, IDisposable
{
    const string Registry = "org.a11y.atspi.Registry";
    const string RootPath = "/org/a11y/atspi/accessible/root";
    const string Accessible = "org.a11y.atspi.Accessible";
    const string TextInterface = "org.a11y.atspi.Text";
    const uint Active = 1u << 1;
    const uint Focused = 1u << 12;
    const uint PasswordRole = 40;

    /// <summary>The most objects looked at for the focused one, so a huge document can't hold a press up.</summary>
    const int MostLooked = 3000;

    readonly SemaphoreSlim gate = new(1, 1);
    DBusConnection? bus;

    public bool IsSupported => true;

    public bool IsTrusted => true;

    public async Task<string?> ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            var bus = await this.BusAsync().ConfigureAwait(false);
            var focused = await FocusedAsync(bus, cancellationToken).ConfigureAwait(false);
            if (focused is not { } node || await RoleOf(bus, node).ConfigureAwait(false) == PasswordRole)
                return null;
            var count = await bus.CallMethodAsync(
                DBus.Call(bus, node.Bus, node.Path, TextInterface, "GetNSelections"),
                static (Message reply, object? _) => reply.GetBodyReader().ReadInt32()).ConfigureAwait(false);
            if (count < 1)
                return null;
            var (start, end) = await bus.CallMethodAsync(
                DBus.Call(bus, node.Bus, node.Path, TextInterface, "GetSelection", "i", (ref w) => w.WriteInt32(0)),
                static (Message reply, object? _) =>
                {
                    var reader = reply.GetBodyReader();
                    return (reader.ReadInt32(), reader.ReadInt32());
                }).ConfigureAwait(false);
            if (end <= start)
                return null;
            var text = await bus.CallMethodAsync(
                DBus.Call(bus, node.Bus, node.Path, TextInterface, "GetText", "ii", (ref w) =>
                {
                    w.WriteInt32(start);
                    w.WriteInt32(end);
                }),
                static (Message reply, object? _) => reply.GetBodyReader().ReadString()).ConfigureAwait(false);
            return string.IsNullOrEmpty(text) ? null : text;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "The selection couldn't be read through AT-SPI");
            return null;
        }
    }

    /// <summary>The object with the keyboard: searched breadth first under each app's active window.</summary>
    static async Task<Node?> FocusedAsync(DBusConnection bus, CancellationToken ct)
    {
        var apps = await Children(bus, new Node(Registry, RootPath)).ConfigureAwait(false);
        var waiting = new Queue<Node>();
        foreach (var app in apps)
        {
            var windows = await Children(bus, app).ConfigureAwait(false);
            foreach (var window in windows)
            {
                if ((await StatesOf(bus, window).ConfigureAwait(false) & Active) != 0)
                    waiting.Enqueue(window);
            }
        }
        var looked = 0;
        while (waiting.Count > 0 && looked < MostLooked)
        {
            ct.ThrowIfCancellationRequested();
            var node = waiting.Dequeue();
            looked++;
            if ((await StatesOf(bus, node).ConfigureAwait(false) & Focused) != 0)
                return node;
            foreach (var child in await Children(bus, node).ConfigureAwait(false))
                waiting.Enqueue(child);
        }
        return null;
    }

    async Task<DBusConnection> BusAsync()
    {
        await this.gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this.bus != null)
                return this.bus;
            var address = await DBusConnection.Session.CallMethodAsync(
                DBus.Call(DBusConnection.Session, "org.a11y.Bus", "/org/a11y/bus", "org.a11y.Bus", "GetAddress"),
                static (Message reply, object? _) => reply.GetBodyReader().ReadString()).ConfigureAwait(false);
            var connection = new DBusConnection(address);
            await connection.ConnectAsync().ConfigureAwait(false);
            this.bus = connection;
            return connection;
        }
        finally
        {
            this.gate.Release();
        }
    }

    static async Task<List<Node>> Children(DBusConnection bus, Node node)
    {
        try
        {
            return await bus.CallMethodAsync(
                DBus.Call(bus, node.Bus, node.Path, Accessible, "GetChildren"),
                static (Message reply, object? _) =>
                {
                    var reader = reply.GetBodyReader();
                    var found = new List<Node>();
                    var end = reader.ReadArrayStart(DBusType.Struct);
                    while (reader.HasNext(end))
                    {
                        reader.AlignStruct();
                        var child = new Node(reader.ReadString(), reader.ReadObjectPathAsString());
                        if (!child.IsNull)
                            found.Add(child);
                    }
                    return found;
                }).ConfigureAwait(false);
        }
        catch (DBusErrorReplyException)
        {
            // An app gone, or one that doesn't answer for an object: its part of the tree is passed over.
            return [];
        }
    }

    static async Task<uint> StatesOf(DBusConnection bus, Node node)
    {
        try
        {
            return await bus.CallMethodAsync(
                DBus.Call(bus, node.Bus, node.Path, Accessible, "GetState"),
                static (Message reply, object? _) =>
                {
                    var words = reply.GetBodyReader().ReadArrayOfUInt32();
                    return words.Length > 0 ? words[0] : 0u;
                }).ConfigureAwait(false);
        }
        catch (DBusErrorReplyException)
        {
            return 0;
        }
    }

    static Task<uint> RoleOf(DBusConnection bus, Node node)
        => bus.CallMethodAsync(
            DBus.Call(bus, node.Bus, node.Path, Accessible, "GetRole"),
            static (Message reply, object? _) => reply.GetBodyReader().ReadUInt32());

    public void Dispose() => this.bus?.Dispose();

    /// <summary>An accessible object: the bus name of its app and its path there.</summary>
    readonly record struct Node(string Bus, string Path)
    {
        public bool IsNull => string.IsNullOrEmpty(this.Bus) || this.Path == "/org/a11y/atspi/null";
    }
}
