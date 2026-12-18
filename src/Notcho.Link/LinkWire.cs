using System.Net;
using System.Text.Json.Serialization;

namespace Notcho.Link;

/// <summary>What the wire is made of: the service advertised, the routes, and the headers.</summary>
public static class LinkProtocol
{
    /// <summary>The mDNS service type each Notcho advertises while Notcho pairing is on (and Info.plist declares).</summary>
    public const string ServiceType = "_notcholink._tcp";

    /// <summary>The protocol version, in the mDNS record as <c>v</c>. A Notcho of another version can't be paired with.</summary>
    public const string Version = "1";

    public const int DefaultPort = 47952;

    /// <summary>POST: the first half of pairing, the server's SRP salt and public value back.</summary>
    public const string PairStartPath = "/link/v1/pair/start";

    /// <summary>POST: the second half, the client's SRP public value and proof; the server's proof back.</summary>
    public const string PairFinishPath = "/link/v1/pair/finish";

    /// <summary>DELETE: the caller has removed this Notcho, so this one forgets it too.</summary>
    public const string PairPath = "/link/v1/pair";

    /// <summary>POST <c>{ChannelPath}{channel}</c>: a feature's message, its bytes as the body; the reply's bytes back.</summary>
    public const string ChannelPath = "/link/v1/c/";

    /// <summary>
    /// GET <c>{StreamPath}{stream}</c>, upgraded to a WebSocket: a feature's stream, binary frames both ways until either
    /// end closes it (<see cref="LinkPipe"/>). Named and checked as a channel is.
    /// </summary>
    public const string StreamPath = "/link/v1/s/";

    /// <summary>The largest frame a stream carries either way. A stream is for small things often, not for files.</summary>
    public const int MaxStreamFrameBytes = 64 * 1024;

    /// <summary>The sender's name on a message, URL-encoded: only shown, as who it's from is its certificate.</summary>
    public const string NameHeader = "X-Notcho-Name";

    public const string BodyType = "application/octet-stream";

    /// <summary>The largest reply read back, whatever the channel.</summary>
    public const int MaxReplyBytes = 64 * 1024 * 1024;

    // The mDNS record's keys, as Drop's.
    public const string IdKey = "id";
    public const string FingerprintKey = "fp";
    public const string VersionKey = "v";
    public const string OsKey = "os";

    /// <summary>Whether a channel's name is one the wire carries: lower case letters, digits and dashes, 1 to 32 of them.</summary>
    public static bool IsChannelName(string? name)
        => name is { Length: > 0 and <= 32 } && name.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');
}

/// <summary>Why a request was turned down, as the receiver says it. The sender words it for its user.</summary>
public static class LinkReasons
{
    /// <summary>This Notcho isn't showing a pairing code.</summary>
    public const string NotPairing = "not-pairing";
    public const string WrongCode = "wrong-code";
    public const string NotPaired = "not-paired";
    /// <summary>Paired, but the feature the channel belongs to is off for the sender here.</summary>
    public const string NotAllowed = "not-allowed";
    /// <summary>No feature here listens on that channel (an older Notcho, or one without the feature).</summary>
    public const string UnknownChannel = "unknown-channel";
    public const string Busy = "busy";
    public const string TooBig = "too-big";
    public const string Bad = "bad-request";
    public const string Unreachable = "unreachable";
    public const string Failed = "failed";
}

/// <summary>Another Notcho, as its mDNS record describes it.</summary>
/// <param name="Key">The record's full name: what the list is kept by.</param>
public sealed record LinkPeer(string Key, string Id, string Name, string Fingerprint, IReadOnlyList<IPAddress> Addresses, int Port, string? Os, bool Compatible);

/// <summary>A Notcho paired with, from either end.</summary>
public sealed record LinkPairedPeer(string Fingerprint, string Id, string Name);

/// <summary>A feature's message from a paired Notcho, as the receiver sees it.</summary>
public sealed record LinkMessage(string Fingerprint, string SenderName, string Channel, byte[] Body);

/// <summary>How opening a stream went: the pipe when the other side took it, else why not (one of <see cref="LinkReasons"/>).</summary>
public sealed record LinkOpenResult(LinkPipe? Pipe, string? Reason)
{
    public static LinkOpenResult Refused(string reason) => new(null, reason);
}

public sealed record LinkPairStart(string SenderId, string SenderName);

public sealed record LinkPairChallenge(string SessionId, string Salt, string B);

public sealed record LinkPairFinish(string SessionId, string A, string M1);

/// <summary>The server's proof that it knew the code too, and who it is.</summary>
public sealed record LinkPairDone(string M2, string Id, string Name);

public sealed record LinkRefused(string Reason);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LinkPairStart))]
[JsonSerializable(typeof(LinkPairChallenge))]
[JsonSerializable(typeof(LinkPairFinish))]
[JsonSerializable(typeof(LinkPairDone))]
[JsonSerializable(typeof(LinkRefused))]
public sealed partial class LinkJson : JsonSerializerContext;
