using System.Security.Cryptography;
using System.Text;

namespace Notcho.Services;

/// <summary>What's on a clipboard, as it goes from one computer to another with the pointer: text, or a picture as PNG.</summary>
public sealed class KvmClip
{
    string? hash;

    public KvmClip(bool isImage, byte[] bytes)
    {
        this.IsImage = isImage;
        this.Bytes = bytes;
    }

    /// <summary>A picture (PNG); else text, in UTF-8.</summary>
    public bool IsImage { get; }

    public byte[] Bytes { get; }

    /// <summary>The text, for a clip that's text.</summary>
    public string Text => this.IsImage ? "" : Encoding.UTF8.GetString(this.Bytes);

    /// <summary>What it is, worked out the first time it's asked (off the main thread: a picture can be megabytes).</summary>
    public string Hash => this.hash ??= (this.IsImage ? "i" : "t") + Convert.ToHexString(SHA256.HashData(this.Bytes));

    /// <summary>A copy as a clip, or null for one that's empty or bigger than the feature takes across.</summary>
    public static KvmClip? From(string? text, byte[]? png)
    {
        if (png is { Length: > 0 })
            return png.Length <= KvmClipboard.MaxImageBytes ? new KvmClip(true, png) : null;
        if (String.IsNullOrEmpty(text))
            return null;
        var bytes = Encoding.UTF8.GetBytes(text);
        return bytes.Length <= KvmClipboard.MaxTextBytes ? new KvmClip(false, bytes) : null;
    }
}

/// <summary>
/// The clipboard going with the pointer: what's on this computer's clipboard now, as far as the feature has seen (copied
/// here, or put there from another computer), and what each other computer is known to have, so a crossing sends it only
/// when it's changed since that computer last had it, either way. Home sends as the pointer crosses; the guest sends
/// back as it leaves. Tested; thread-safe, as copies come on the main thread and crossings off it.
/// </summary>
public sealed class KvmClipboard
{
    /// <summary>The most text taken across, in UTF-8 bytes.</summary>
    public const int MaxTextBytes = 4 * 1024 * 1024;

    /// <summary>The largest picture taken across, as PNG: a screenshot of a big display, not a poster.</summary>
    public const int MaxImageBytes = 24 * 1024 * 1024;

    readonly Lock gate = new();
    /// <summary>What each other computer has, by its id: what it was sent, or what it sent.</summary>
    readonly Dictionary<string, string> known = [];
    KvmClip? latest;

    /// <summary>Something's on the clipboard here now: copied here, or put there from another computer some other way.</summary>
    public void Now(KvmClip? clip)
    {
        if (clip == null)
            return;
        lock (this.gate)
            this.latest = clip;
    }

    /// <summary>Another computer sent its clipboard: it's this one's now, and that computer is known to have it.</summary>
    public void Received(string from, KvmClip clip)
    {
        var hash = clip.Hash;
        lock (this.gate)
        {
            this.latest = clip;
            this.known[from] = hash;
        }
    }

    /// <summary>
    /// What to send a computer the pointer is going to or coming back from: the clipboard here, unless it already has
    /// it (or nothing's been seen here yet). Once taken, it's known to have it.
    /// </summary>
    public KvmClip? ToSend(string to)
    {
        KvmClip? clip;
        lock (this.gate)
            clip = this.latest;
        if (clip == null)
            return null;
        // Hashed outside the lock: a picture can take a moment.
        var hash = clip.Hash;
        lock (this.gate)
        {
            if (this.known.GetValueOrDefault(to) == hash)
                return null;
            this.known[to] = hash;
            return clip;
        }
    }

    /// <summary>A computer that didn't get what it was sent (offline, an older Notcho): it's sent again next time.</summary>
    public void NotSent(string to, KvmClip clip)
    {
        lock (this.gate)
        {
            if (this.known.GetValueOrDefault(to) == clip.Hash)
                this.known.Remove(to);
        }
    }
}
