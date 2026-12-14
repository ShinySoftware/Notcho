using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>
/// Clipboard sharing: text and images copied here go to the computers paired through Notcho pairing with the clipboard
/// switched on for them, and theirs are put on the clipboard here, into the history with the name of the computer they
/// came from. Pairing, finding the others and the link itself are Notcho pairing's (<see cref="INotchoPairing"/>); this
/// is only what's copied, on the "clipboard" channel (<see cref="ClipboardChannel"/>). Each computer's Clipboard switch in
/// Settings ▸ Computers is the only switch.
/// </summary>
[Singleton]
public sealed class ClipShareService
{
    /// <summary>A message's first byte: what the rest of it is.</summary>
    const byte TextKind = 1;
    const byte ImageKind = 2;

    /// <summary>The most text sent, in UTF-8 bytes.</summary>
    public const int MaxTextBytes = 4 * 1024 * 1024;

    /// <summary>The largest image sent, as PNG.</summary>
    public const int MaxImageBytes = 50 * 1024 * 1024;

    readonly ClipShareSettings settings;
    readonly ClipboardService clipboard;
    readonly INotchoPairing pairing;
    readonly IDispatcher dispatcher;
    readonly ILogger<ClipShareService> logger;
    string? lastShared;
    bool started;

    public ClipShareService(ClipShareSettings settings, ClipboardService clipboard, INotchoPairing pairing, IDispatcher dispatcher, ILogger<ClipShareService> logger)
    {
        this.settings = settings;
        this.clipboard = clipboard;
        this.pairing = pairing;
        this.dispatcher = dispatcher;
        this.logger = logger;
    }

    /// <summary>Copies go out and come in now: Notcho pairing is on the network.</summary>
    public bool IsOn => this.pairing.IsOn;

    /// <summary>The paired computers with the clipboard switched on, whether or not they're on the network now.</summary>
    public IReadOnlyList<NotchoComputer> SharingWith => this.pairing.Computers.Where(c => this.pairing.IsFeatureOn(c.Id, ClipboardFeature.FeatureId)).ToList();

    /// <summary>Takes in clipboard sharing's own pairings and its old switch, then follows what's copied. Once, at startup.</summary>
    public void Start()
    {
        if (this.started)
            return;
        this.started = true;
        this.Adopt();
        this.RetireSwitch();
        this.clipboard.Copied += (_, copy) => _ = this.ShareAsync(copy);
    }

    /// <summary>
    /// The Notchos clipboard sharing paired with before Notcho pairing: each becomes a paired computer with the clipboard
    /// on, and the old list is cleared, so this happens once. Both computers adopt each other, as each kept the other.
    /// </summary>
    void Adopt()
    {
        var paired = this.settings.ClipSharePaired;
        if (paired.Count == 0)
            return;
        foreach (var parts in paired.Select(p => p.Split('|')).Where(p => p.Length == 4 && p[0].Length > 0))
            this.pairing.Adopt(parts[0], parts[1], parts[2], [ClipboardFeature.FeatureId]);
        this.settings.ClipSharePaired = [];
    }

    /// <summary>
    /// Clipboard sharing had a switch of its own, off until turned on, as well as each computer's. With it gone, a computer
    /// that never turned it on would start sharing with every computer it had paired (for Notcho Drop or Settings sync), so
    /// its clipboard switches are turned off here, once. One that had it on keeps its computers' switches as they were.
    /// </summary>
    void RetireSwitch()
    {
        if (this.settings.ClipShareEnabled)
            return;
        foreach (var computer in this.pairing.Computers)
            this.pairing.Set(computer.Id, ClipboardFeature.FeatureId, false);
        this.settings.ClipShareEnabled = true;
    }

    // ---------------------------------------------------------------------------------------------
    // Sending
    // ---------------------------------------------------------------------------------------------

    async Task ShareAsync(ClipboardCopy copy)
    {
        try
        {
            if (!this.IsOn)
                return;
            var body = copy.Png is { } png ? Encode(ImageKind, png) : Encode(TextKind, Encoding.UTF8.GetBytes(copy.Text ?? ""));
            if (!Fits(body))
                return;
            // Off the main thread: an image can be megabytes. Back on it after, where everything here changes.
            var hash = await Task.Run(() => Hash(body));
            // What just arrived from another computer (which some heads report as a copy) or was just sent isn't sent
            // again, so two computers never pass the same copy back and forth.
            if (hash == this.lastShared || !this.IsOn)
                return;

            var targets = this.SharingWith.Where(c => c.IsOnline).ToList();
            if (targets.Count == 0)
                return;
            // Only once it's really sent: copied with nobody online, it still goes when copied again later.
            this.lastShared = hash;
            foreach (var computer in targets)
                _ = this.pairing.SendAsync(computer.Id, ClipboardChannel.ChannelId, body);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Clipboard sharing: sending a copy failed");
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Receiving
    // ---------------------------------------------------------------------------------------------

    /// <summary>A copy from a paired computer, on a network thread: put on the clipboard here, on the main thread.</summary>
    internal Task<byte[]?> ReceiveAsync(NotchoComputer from, byte[] body)
    {
        if (Decode(body) is not { } copy)
            return Task.FromResult<byte[]?>(null);
        // Hashed here, on the network's thread: an image can be megabytes, too slow for the main thread.
        var hash = Hash(body);
        this.dispatcher.Dispatch(() =>
        {
            this.lastShared = hash;
            if (copy.Kind == ImageKind)
                this.clipboard.ReceiveImage(copy.Bytes, from.Name);
            else
                this.clipboard.Receive(Encoding.UTF8.GetString(copy.Bytes), from.Name);
        });
        return Task.FromResult<byte[]?>(null);
    }

    // ---------------------------------------------------------------------------------------------
    // The message
    // ---------------------------------------------------------------------------------------------

    /// <summary>A copy as it goes on the wire: its kind in the first byte, then the text in UTF-8 or the PNG.</summary>
    internal static byte[] Encode(byte kind, byte[] bytes)
    {
        var body = new byte[bytes.Length + 1];
        body[0] = kind;
        bytes.CopyTo(body, 1);
        return body;
    }

    /// <summary>A copy as it came, or null when it's empty or of a kind this Notcho doesn't know.</summary>
    internal static (byte Kind, byte[] Bytes)? Decode(byte[] body)
    {
        if (body.Length < 2 || body[0] is not (TextKind or ImageKind))
            return null;
        return (body[0], body[1..]);
    }

    static bool Fits(byte[] body) => body.Length > 1 && body.Length - 1 <= (body[0] == ImageKind ? MaxImageBytes : MaxTextBytes);

    static string Hash(byte[] body) => Convert.ToHexString(SHA256.HashData(body));
}

/// <summary>Clipboard sharing as a feature of Notcho pairing: a switch per computer in Settings ▸ Computers, on for a new one.</summary>
sealed class ClipboardFeature(ClipboardFeatureLocalized l) : INotchoFeature
{
    /// <summary>Stored with each computer's switches: never renamed.</summary>
    public const string FeatureId = "clipboard";

    public string Id => FeatureId;
    public string Name => l.Name;
    public string Description => l.Description;
    public string Symbol => "doc.on.clipboard";
    public bool OnAtFirst => true;
}

/// <summary>Where copies from the paired computers arrive.</summary>
sealed class ClipboardChannel(ClipShareService share) : INotchoChannel
{
    /// <summary>On the wire: never renamed.</summary>
    public const string ChannelId = "clipboard";

    public string Id => ChannelId;
    public string FeatureId => ClipboardFeature.FeatureId;
    public int MaxBytes => ClipShareService.MaxImageBytes + 1;

    public Task<byte[]?> ReceiveAsync(NotchoComputer from, byte[] body, CancellationToken cancellationToken) => share.ReceiveAsync(from, body);
}
