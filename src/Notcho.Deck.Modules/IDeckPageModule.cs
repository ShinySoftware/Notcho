using System.Text.Json.Serialization.Metadata;

namespace Notcho.Deck.Modules;

/// <summary>
/// A phone page's part of the Deck's server: one socket per phone at <c>/api/p/{Id}</c>. Registered by the chip that has
/// the data (<c>chip.DeckPage&lt;T&gt;()</c>). The server does everything around it (the upgrade, the Origin, the token,
/// the frame limit, revoking and stopping), so <see cref="RunAsync"/> only ever meets a phone that's paired.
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

    /// <summary>The socket's limits: read when a phone connects.</summary>
    DeckSocketOptions Socket { get; }

    /// <summary>
    /// One paired phone, from the moment it's authenticated until its socket ends. However it ends (the phone went, it
    /// was revoked, the page was hidden, the server stopped), <paramref name="closed"/> fires and
    /// <see cref="IDeckPeer.ReceiveAsync"/> stops; let go of what the phone held in a <c>finally</c>.
    /// </summary>
    Task RunAsync(IDeckPeer peer, CancellationToken closed);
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
