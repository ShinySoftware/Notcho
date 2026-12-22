using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Shiny.UniversalHubs;

namespace Notcho.Deck.Modules;

/// <summary>
/// A phone page's part of the Deck's server, at <c>/api/p/{Id}</c>: a socket of its own (<see cref="IDeckSocketModule"/>)
/// or a hub (<see cref="IDeckHubModule"/>). Registered by the chip that has the data (<c>chip.DeckPage&lt;T&gt;()</c>). The
/// server does everything around it (the upgrade, the Origin, the token, revoking, stopping, hiding), so the module only
/// ever meets a phone that's paired.
/// </summary>
public interface IDeckPageModule
{
    /// <summary>The module id: the route <c>/api/p/{id}</c>, and what a phone page lists in its modules. Never renamed.</summary>
    string Id { get; }

    /// <summary>What Settings ▸ Deck ▸ Phone pages calls it, in Notcho's language. Read when the page is drawn.</summary>
    DeckPageInfo Info { get; }

    /// <summary>
    /// Whether this computer can do it at all. A feature that's merely switched off stays shown and says so on the phone;
    /// the user's own hide switch is the Deck's, not the module's.
    /// </summary>
    bool IsShown { get; }

    /// <summary><see cref="IsShown"/> changed. May be raised on any thread.</summary>
    event EventHandler? Changed;

    /// <summary>
    /// What a paired phone must be allowed for this page (an <c>IWebGrant</c>'s id, given phone by phone in Settings ▸ Paired Devices),
    /// or null when any paired phone may use it. The server refuses a phone without it before the module hears of it, and
    /// closes its connections when it's taken away.
    /// </summary>
    string? Grant => null;
}

/// <summary>A module with a socket of its own: one per phone, its frames tuned to the feature (Remote's and Gamepad's latency).</summary>
public interface IDeckSocketModule : IDeckPageModule
{
    /// <summary>The socket's limits: read when a phone connects.</summary>
    DeckSocketOptions Socket { get; }

    /// <summary>
    /// One paired phone, from the moment it's authenticated until its socket ends. However it ends (the phone went, it
    /// was revoked, the page was hidden, the server stopped), <paramref name="closed"/> fires and
    /// <see cref="IDeckPeer.ReceiveAsync"/> stops; let go of what the phone held in a <c>finally</c>.
    /// </summary>
    Task RunAsync(IDeckPeer peer, CancellationToken closed);
}

/// <summary>
/// A module whose phone side is a Shiny.UniversalHubs hub, named by its <see cref="IDeckPageModule.Id"/> and served over
/// HTTP only, on the Deck's own server, behind its checks. The phone's device id is the connection's user
/// (<c>Context.UserId</c>), set by the server from the token, never by the phone.
/// </summary>
public interface IDeckHubModule : IDeckPageModule
{
    /// <summary>Its hub, as the server adds it: <see cref="DeckHub.For{THub}"/>.</summary>
    DeckHub Hub { get; }
}

/// <summary>
/// A hub module's hub, by its type, for a server that doesn't know the type: added to the Deck's hub server (with what the
/// hub needs from DI), and its connections closed or watched.
/// </summary>
public abstract class DeckHub
{
    /// <param name="services">What <typeparamref name="THub"/> needs that the hub server doesn't have: the module, usually.</param>
    /// <param name="hub">
    /// What this hub needs beyond the server's own setup: its calls run one at a time in order (<c>CallsInOrder</c>), the
    /// largest file it takes (<c>Files</c>).
    /// </param>
    public static DeckHub For<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THub>(Action<IServiceCollection> services, Action<UniversalHubBuilder>? hub = null) where THub : class
        => new Typed<THub>(services, hub);

    /// <summary>Adds the hub as <paramref name="name"/>, served as the server says (<paramref name="serve"/>: HTTP, its checks).</summary>
    public abstract void Add(IServiceCollection services, UniversalServerBuilder server, string name, Action<UniversalHubBuilder> serve);

    /// <summary>Closes the connections <paramref name="which"/> picks, held ones too, telling the phones why.</summary>
    public abstract Task<int> DisconnectAsync(IServiceProvider hubs, Func<HubConnectedClient, bool> which, string reason);

    /// <summary>Who's connected now.</summary>
    public abstract IReadOnlyList<HubConnectedClient> Clients(IServiceProvider hubs);

    /// <summary>Hears every connection made and ended, until the hub server goes.</summary>
    public abstract void Watch(IServiceProvider hubs, EventHandler<HubConnectedClient> connected, EventHandler<HubClientDisconnectedEventArgs> disconnected);

    sealed class Typed<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THub>(Action<IServiceCollection> needs, Action<UniversalHubBuilder>? own) : DeckHub where THub : class
    {
        public override void Add(IServiceCollection services, UniversalServerBuilder server, string name, Action<UniversalHubBuilder> serve)
        {
            needs(services);
            server.AddHub<THub>(name, hub =>
            {
                serve(hub);
                own?.Invoke(hub);
            });
        }

        public override Task<int> DisconnectAsync(IServiceProvider hubs, Func<HubConnectedClient, bool> which, string reason)
            => hubs.GetRequiredService<IHubContext<THub>>().Disconnect(which, reason);

        public override IReadOnlyList<HubConnectedClient> Clients(IServiceProvider hubs)
            => hubs.GetRequiredService<IHubContext<THub>>().ConnectedClients;

        public override void Watch(IServiceProvider hubs, EventHandler<HubConnectedClient> connected, EventHandler<HubClientDisconnectedEventArgs> disconnected)
        {
            var context = hubs.GetRequiredService<IHubContext<THub>>();
            context.ClientConnected += connected;
            context.ClientDisconnected += disconnected;
        }
    }
}

/// <summary>A module as Settings shows it.</summary>
/// <param name="Name">Its page's name, as the phone's bar names it.</param>
/// <param name="Symbol">An SF Symbol name for its row.</param>
public sealed record DeckPageInfo(string Name, string Symbol);

/// <summary>A module's socket: how big a frame may be, how often it's pinged, and how much may wait to go to a slow phone.</summary>
public sealed record DeckSocketOptions
{
    /// <summary>The largest frame a phone may send; a bigger one closes the socket.</summary>
    public int MaxFrame { get; init; } = 16 * 1024;

    public TimeSpan KeepAlive { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Off by default: frames of tens of bytes only get bigger deflated, and slower.</summary>
    public bool Deflate { get; init; }

    /// <summary>Frames waiting to go to the phone; past this, the oldest are dropped, so a slow phone never holds anyone up.</summary>
    public int Outbox { get; init; } = 16;
}

/// <summary>One authenticated phone on a module's socket.</summary>
public interface IDeckPeer
{
    string DeviceId { get; }

    string DeviceName { get; }

    /// <summary>Queues a frame for the phone, through the server's bounded outbox (the oldest dropped when it's full). Never waits on the network.</summary>
    ValueTask SendAsync<T>(T frame, JsonTypeInfo<T> type);

    /// <summary>The phone's text frames, parsed; ones that don't parse are skipped. Ends when the socket does. One reader only.</summary>
    IAsyncEnumerable<T> ReceiveAsync<T>(JsonTypeInfo<T> type);
}

/// <summary>
/// Optional, on a module: files a phone fetches with its token at <c>GET /api/p/{id}/f/{name}</c> (thumbnails). The server
/// checks the token and the name (no <c>/</c>, <c>\</c> or <c>..</c>) and caps the size before this is asked.
/// </summary>
public interface IDeckFiles
{
    /// <summary>The file, or null for a 404.</summary>
    ValueTask<DeckFile?> GetAsync(string deviceId, string name, CancellationToken ct);
}

/// <summary>A file for a phone: its bytes and content type.</summary>
public sealed record DeckFile(string ContentType, ReadOnlyMemory<byte> Content);

/// <summary>
/// Optional, on a module: files a phone uploads to the computer, resumably (tus 1.0), at <c>/api/p/{id}/u</c>. The server
/// checks the token on every request (create, <c>PATCH</c>, <c>HEAD</c>), ties each upload to the phone that made it,
/// refuses an <c>Upload-Length</c> over <see cref="MaxUploadBytes"/> and stops reading at it, keeps the unfinished ones in
/// <c>{UploadFolder}/.partial</c> for an hour after their last byte, and deletes a phone's when it's revoked. The module
/// says where they land and whether it takes them; it never sees a request, and the phone never picks a path.
/// </summary>
public interface IDeckUploads
{
    /// <summary>The largest upload taken, in bytes.</summary>
    long MaxUploadBytes { get; }

    /// <summary>
    /// The module's own folder for uploads (under Notcho's app data): a finished upload lands here under a name the server
    /// makes (a GUID, with the phone's extension when it's a plain one), unfinished ones in its <c>.partial</c>.
    /// </summary>
    string UploadFolder { get; }

    /// <summary>Whether this phone may start an upload now (the module's switch, say); false refuses it with a 403.</summary>
    bool AcceptsUploads(string deviceId);

    /// <summary>
    /// An upload is whole and in <see cref="UploadFolder"/>: the module owns the file from here (checks it, keeps it or
    /// deletes it). Asked inside the request that sent the last byte, so anything slow belongs in the background. If this
    /// throws, the server deletes the file.
    /// </summary>
    Task UploadedAsync(DeckUpload upload, CancellationToken ct);
}

/// <summary>A finished upload.</summary>
/// <param name="Id">The tus upload id: the last part of the address the phone uploaded to, so it can tell which one this was.</param>
/// <param name="FileName">The phone's name for the file, as text only: never part of <paramref name="Path"/>.</param>
/// <param name="Path">Where the file is now, in the module's <see cref="IDeckUploads.UploadFolder"/>.</param>
public sealed record DeckUpload(string DeviceId, string Id, string FileName, string Path, long Length);
