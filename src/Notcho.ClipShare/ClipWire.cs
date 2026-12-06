using System.Net;
using System.Text.Json.Serialization;

namespace Notcho.ClipShare;

/// <summary>What the wire is made of: the service advertised, the routes, and the reasons a request is turned down.</summary>
public static class ClipProtocol
{
    /// <summary>The mDNS service type each Notcho sharing its clipboard advertises (and Info.plist declares).</summary>
    public const string ServiceType = "_notchoclip._tcp";

    /// <summary>The protocol version, in the mDNS record as <c>v</c>. A Notcho of another version can't be paired with.</summary>
    public const string Version = "1";

    public const int DefaultPort = 47951;

    /// <summary>POST: the first half of pairing, the server's SRP salt and public value back.</summary>
    public const string PairStartPath = "/clip/v1/pair/start";

    /// <summary>POST: the second half, the client's SRP public value and proof; the server's proof back.</summary>
    public const string PairFinishPath = "/clip/v1/pair/finish";

    /// <summary>DELETE: the caller has stopped sharing with this Notcho, so this one forgets it too.</summary>
    public const string PairPath = "/clip/v1/pair";

    /// <summary>POST: something copied. <c>text/plain; charset=utf-8</c> or <c>image/png</c>.</summary>
    public const string ItemPath = "/clip/v1/item";

    /// <summary>The sender's name on an item, URL-encoded: only shown, as who it's from is its certificate.</summary>
    public const string NameHeader = "X-Notcho-Name";

    public const string TextType = "text/plain";
    public const string ImageType = "image/png";

    /// <summary>The most text sent, in UTF-8 bytes.</summary>
    public const int MaxTextBytes = 4 * 1024 * 1024;

    /// <summary>The largest image sent, as PNG.</summary>
    public const int MaxImageBytes = 50 * 1024 * 1024;

    // The mDNS record's keys, as Drop's.
    public const string IdKey = "id";
    public const string FingerprintKey = "fp";
    public const string VersionKey = "v";
    public const string OsKey = "os";
}

/// <summary>Why a request was turned down, as the receiver says it. The sender words it for its user.</summary>
public static class ClipReasons
{
    /// <summary>This Notcho isn't showing a pairing code.</summary>
    public const string NotPairing = "not-pairing";
    public const string WrongCode = "wrong-code";
    public const string NotPaired = "not-paired";
    public const string Busy = "busy";
    public const string TooBig = "too-big";
    public const string Bad = "bad-request";
    public const string Unreachable = "unreachable";
    public const string Failed = "failed";
}

/// <summary>Another Notcho, as its mDNS record describes it.</summary>
/// <param name="Key">The record's full name: what the list is kept by.</param>
public sealed record ClipPeer(string Key, string Id, string Name, string Fingerprint, IReadOnlyList<IPAddress> Addresses, int Port, string? Os, bool Compatible);

/// <summary>Something copied: text, or an image as PNG.</summary>
public sealed record ClipContent(string? Text, byte[]? Png)
{
    public static ClipContent OfText(string text) => new(text, null);
    public static ClipContent OfImage(byte[] png) => new(null, png);

    [JsonIgnore]
    public bool IsImage => this.Png != null;
}

/// <summary>Something copied on a paired Notcho, as the receiver sees it.</summary>
public sealed record ClipReceived(string Fingerprint, string SenderName, ClipContent Content);

/// <summary>A Notcho paired with, from either end.</summary>
public sealed record ClipPairedPeer(string Fingerprint, string Id, string Name);

public sealed record ClipPairStart(string SenderId, string SenderName);

public sealed record ClipPairChallenge(string SessionId, string Salt, string B);

public sealed record ClipPairFinish(string SessionId, string A, string M1);

/// <summary>The server's proof that it knew the code too, and who it is.</summary>
public sealed record ClipPairDone(string M2, string Id, string Name);

public sealed record ClipRefused(string Reason);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ClipPairStart))]
[JsonSerializable(typeof(ClipPairChallenge))]
[JsonSerializable(typeof(ClipPairFinish))]
[JsonSerializable(typeof(ClipPairDone))]
[JsonSerializable(typeof(ClipRefused))]
public sealed partial class ClipJson : JsonSerializerContext;
