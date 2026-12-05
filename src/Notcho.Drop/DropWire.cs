using System.Text.Json.Serialization;

namespace Notcho.Drop;

/// <summary>What the wire is made of: the service advertised, the routes, and the reasons an offer is turned down.</summary>
public static class DropProtocol
{
    /// <summary>The mDNS service type each Notcho receiving files advertises (and Info.plist declares).</summary>
    public const string ServiceType = "_notchodrop._tcp";

    /// <summary>The protocol version, in the mDNS record as <c>v</c>. A Notcho lists one it doesn't understand, greyed out.</summary>
    public const string Version = "1";

    public const int DefaultPort = 47950;

    public const string OfferPath = "/drop/v1/offer";

    /// <summary>Followed by <c>/{transferId}</c> to cancel, and <c>/{transferId}/{index}</c> to send a file.</summary>
    public const string TransferPath = "/drop/v1/";

    // The mDNS record's keys.
    public const string IdKey = "id";
    public const string FingerprintKey = "fp";
    public const string VersionKey = "v";
    public const string OsKey = "os";
}

/// <summary>Why an offer was turned down, as the receiver says it. The sender words it for its user.</summary>
public static class DropReasons
{
    public const string Declined = "declined";
    public const string Off = "off";
    public const string TrustedOnly = "trusted-only";
    public const string Busy = "busy";
    public const string NoRoom = "no-room";
    public const string TimedOut = "timed-out";
    public const string BadOffer = "bad-offer";
    public const string Unreachable = "unreachable";
    public const string Failed = "failed";
    public const string Cancelled = "cancelled";
}

/// <summary>One thing offered: a file, or a folder (sent as a zip and unpacked on arrival). Size is what's sent.</summary>
public sealed record DropFile(string Name, long Size, bool Folder);

/// <summary>The sender's offer. Who it is comes from its certificate, not from these fields: the name is only shown.</summary>
public sealed record DropOffer(string SenderId, string SenderName, IReadOnlyList<DropFile> Files);

/// <summary>Accepted: where the files go, and the token that lets them in.</summary>
public sealed record DropAccepted(string TransferId, string Token);

/// <summary>Turned down, with one of <see cref="DropReasons"/>.</summary>
public sealed record DropRefused(string Reason);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(DropOffer))]
[JsonSerializable(typeof(DropAccepted))]
[JsonSerializable(typeof(DropRefused))]
public sealed partial class DropJson : JsonSerializerContext;
