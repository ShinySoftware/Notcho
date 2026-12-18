using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;

namespace Notcho.Chips;

/// <summary>Another of the person's computers, paired with this one through Notcho pairing.</summary>
/// <param name="Id">Its Notcho's id: what each feature's switch for it is kept by.</param>
/// <param name="Fingerprint">Its certificate's SHA-256, lowercase hex: who it really is, whatever it calls itself.</param>
/// <param name="IsOnline">It's on the network now, so a message can reach it.</param>
public sealed record NotchoComputer(string Id, string Name, string Fingerprint, DateTimeOffset PairedAt, bool IsOnline);

/// <summary>A Notcho on the network, as it advertises itself.</summary>
/// <param name="Key">What <see cref="INotchoPairing.PairAsync"/> takes to pair with it.</param>
/// <param name="Os">"macos", "windows" or "linux", when it says.</param>
/// <param name="Compatible">It speaks this Notcho's version of pairing; one that doesn't needs updating first.</param>
public sealed record NearbyComputer(string Key, string Name, string? Os, bool IsPaired, bool Compatible);

/// <summary>
/// Something a pair of computers can do together (sharing the clipboard, taking each other's files, syncing settings),
/// switched on or off computer by computer in Settings ▸ Computers. A chip registers one with
/// <c>chip.NotchoFeature&lt;T&gt;()</c>, and its channels (<see cref="INotchoChannel"/>) name it, so a message for a
/// feature that's off for its sender never reaches the feature.
/// </summary>
public interface INotchoFeature
{
    /// <summary>Stored with each computer's switches: lower case, unique, never renamed.</summary>
    string Id { get; }

    /// <summary>What Settings ▸ Computers calls it, in Notcho's language.</summary>
    string Name { get; }

    /// <summary>What having it on does, for its row.</summary>
    string Description { get; }

    /// <summary>An SF Symbol for its row (with a Segoe glyph in the Windows head's SymbolGlyphs).</summary>
    string Symbol { get; }

    /// <summary>
    /// Whether a computer has it until it's turned off for that computer: true for what only shares (the clipboard), false
    /// for what changes this computer (its settings).
    /// </summary>
    bool OnAtFirst { get; }

    /// <summary>Whether this computer can do it at all; one it can't isn't listed.</summary>
    bool IsAvailable => true;
}

/// <summary>
/// Where a feature's messages from the other computers arrive: a name on the wire, the feature it belongs to, and how big
/// a message may be. A chip registers one with <c>chip.NotchoChannel&lt;T&gt;()</c>; others send to it with
/// <see cref="INotchoPairing.SendAsync"/>. A message is taken only from a paired computer with the channel's feature on
/// for it, here and on the sender.
/// </summary>
public interface INotchoChannel
{
    /// <summary>On the wire: lower case letters, digits and dashes, unique, never renamed.</summary>
    string Id { get; }

    /// <summary>The <see cref="INotchoFeature.Id"/> whose switch lets a computer send here.</summary>
    string FeatureId { get; }

    /// <summary>The largest message taken, in bytes; anything bigger is turned away before it's read.</summary>
    int MaxBytes { get; }

    /// <summary>
    /// A message from <paramref name="from"/>: the reply's bytes, or null for none. Called on a network thread, so a
    /// channel moves to the main thread itself for anything that needs it. A throw fails the request for the sender.
    /// </summary>
    Task<byte[]?> ReceiveAsync(NotchoComputer from, byte[] body, CancellationToken cancellationToken);
}

/// <summary>
/// Where a feature's streams from the other computers arrive: for what goes back and forth many times a second (the
/// pointer and keys of a computer being driven from another), which a message per request can't carry. A chip registers
/// one with <c>chip.NotchoStream&lt;T&gt;()</c>; others open it with <see cref="INotchoPairing.OpenStreamAsync"/>. Opened
/// only by a paired computer with the stream's feature on for it, here and on the opener.
/// </summary>
public interface INotchoStream
{
    /// <summary>On the wire: lower case letters, digits and dashes, unique among streams, never renamed.</summary>
    string Id { get; }

    /// <summary>The <see cref="INotchoFeature.Id"/> whose switch lets a computer open it.</summary>
    string FeatureId { get; }

    /// <summary>
    /// A computer opened the stream: use the pipe until done with it. The pipe closes when this returns, so it returns
    /// only when the feature is finished with it or the pipe has closed (<paramref name="cancellationToken"/>, cancelled
    /// then too). Called on a network thread.
    /// </summary>
    Task AcceptAsync(NotchoComputer from, INotchoPipe pipe, CancellationToken cancellationToken);
}

/// <summary>
/// One open stream with another computer: binary frames both ways, in order, each at most
/// <see cref="MaxFrameBytes"/>. Closed when either end disposes it, the computer is removed, its feature is turned off at
/// either end, or Notcho pairing stops.
/// </summary>
public interface INotchoPipe : IAsyncDisposable
{
    /// <summary>The largest frame a stream carries.</summary>
    const int MaxFrameBytes = 64 * 1024;

    /// <summary>The other computer.</summary>
    NotchoComputer Computer { get; }

    bool IsOpen { get; }

    /// <summary>Cancelled once the pipe has closed, from either end.</summary>
    CancellationToken Closed { get; }

    /// <summary>Sends a frame: false once the pipe has closed. Never throws for the network. From any thread, one at a time in order.</summary>
    ValueTask<bool> SendAsync(ReadOnlyMemory<byte> frame, CancellationToken cancellationToken = default);

    /// <summary>Every frame from the other end until the pipe closes. One reader only.</summary>
    IAsyncEnumerable<ReadOnlyMemory<byte>> ReceiveAllAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Notcho pairing: this computer with the person's other computers, for every feature that works between them. One list
/// of computers, paired once with a code shown on one and typed on the other, each with a switch per feature
/// (<see cref="INotchoFeature"/>), behind Settings ▸ Computers. A feature asks it rather than pairing computers of its own,
/// and talks to the others through it (<see cref="SendAsync"/>, <see cref="INotchoChannel"/>), over HTTPS where both ends
/// show their certificate. Phones and browsers pair separately, through <see cref="IWebPairing"/>.
/// </summary>
/// <remarks>Its members may be read on any thread; <see cref="Changed"/> is raised on the main thread.</remarks>
public interface INotchoPairing
{
    /// <summary>Whether this computer is on the network for the others now: advertised, and taking pairings and messages.</summary>
    bool IsOn { get; }

    /// <summary>Why it couldn't start, if it couldn't.</summary>
    string? Error { get; }

    /// <summary>This computer's own Notcho id, as the others know it.</summary>
    string Id { get; }

    /// <summary>The name the others see this computer by.</summary>
    string Name { get; }

    /// <summary>The paired computers, by name.</summary>
    IReadOnlyList<NotchoComputer> Computers { get; }

    /// <summary>Notchos on the network now, paired or not, by name.</summary>
    IReadOnlyList<NearbyComputer> Nearby { get; }

    /// <summary>Shows a code for another computer to type, for a few minutes or until it's used.</summary>
    void BeginPairing();

    void EndPairing();

    /// <summary>The code another computer pairs with, while this one is pairing.</summary>
    string? Code { get; }

    /// <summary>When <see cref="Code"/> stops working.</summary>
    DateTimeOffset CodeExpiresAt { get; }

    /// <summary>Pairs with a computer nearby showing <paramref name="code"/>: null when it worked, else the reason to show.</summary>
    Task<string?> PairAsync(string nearbyKey, string code);

    /// <summary>Removes a computer, and tells it so when it's there, so it removes this one too.</summary>
    void Remove(string computerId);

    /// <summary>Every feature the running chips registered that this computer can do, in the order they came.</summary>
    IReadOnlyList<INotchoFeature> Features { get; }

    /// <summary>Whether a feature is on for a computer: as it was set for that computer, else as the feature starts.</summary>
    bool IsFeatureOn(string computerId, string featureId);

    /// <summary>Turns a feature on or off for a computer.</summary>
    void Set(string computerId, string featureId, bool on);

    /// <summary>
    /// Sends a message to a paired computer's channel: the reply (empty for none), or null when it's offline or turned it
    /// away (the feature off at either end, an older Notcho without the channel). Never throws for the network.
    /// </summary>
    Task<byte[]?> SendAsync(string computerId, string channelId, byte[] body, CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens a stream to a paired computer: the pipe, or null when it's offline or turned it away (the feature off at either
    /// end, an older Notcho without the stream). Never throws for the network.
    /// </summary>
    Task<INotchoPipe?> OpenStreamAsync(string computerId, string streamId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes in a computer paired before Notcho pairing (clipboard sharing's own list), with <paramref name="featureIds"/>
    /// on for it. One already paired keeps its switches, and has these turned on.
    /// </summary>
    void Adopt(string fingerprint, string id, string name, IEnumerable<string> featureIds);

    /// <summary>Anything above changed. On the main thread.</summary>
    event EventHandler? Changed;
}

/// <summary>A chip's settings as Settings sync lists them, with its switch.</summary>
/// <param name="Problem">Why it isn't synced now, when it can't be (another computer has a newer version of it).</param>
public sealed record SyncedChip(string Id, string Name, bool IsOn, string? Problem);

/// <summary>
/// Settings sync as Settings ▸ Computers shows it: each chip's settings with a switch, and how syncing went. Kept by
/// Notcho itself (it holds every chip's settings), over Notcho pairing's "sync" feature.
/// </summary>
public interface ISettingsSync
{
    /// <summary>Every running chip with settings that can travel, by name.</summary>
    IReadOnlyList<SyncedChip> Chips { get; }

    /// <summary>Turns syncing a chip's settings on or off, for every computer, on this one.</summary>
    void Set(string chipId, bool on);

    /// <summary>When settings last came from or went to a computer, in this run.</summary>
    DateTimeOffset? LastSynced(string computerId);

    /// <summary>Anything above changed. On the main thread.</summary>
    event EventHandler? Changed;
}

public static class NotchoPairingExtensions
{
    /// <summary>Something this chip does between paired computers (see <see cref="INotchoFeature"/>), with a switch per computer in Settings ▸ Computers.</summary>
    public static ChipBuilder NotchoFeature<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(this ChipBuilder chip) where T : class, INotchoFeature
    {
        chip.Services.AddSingleton<INotchoFeature, T>();
        return chip;
    }

    /// <summary>Where this chip's messages from paired computers arrive (see <see cref="INotchoChannel"/>).</summary>
    public static ChipBuilder NotchoChannel<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(this ChipBuilder chip) where T : class, INotchoChannel
    {
        chip.Services.AddSingleton<INotchoChannel, T>();
        return chip;
    }

    /// <summary>Where this chip's streams from paired computers arrive (see <see cref="INotchoStream"/>).</summary>
    public static ChipBuilder NotchoStream<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(this ChipBuilder chip) where T : class, INotchoStream
    {
        chip.Services.AddSingleton<INotchoStream, T>();
        return chip;
    }
}
