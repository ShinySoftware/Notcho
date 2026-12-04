using System.Text;

namespace Notcho.AirPlay;

/// <summary>
/// What the receiver advertises: the two Bonjour services an iPhone looks for before it lists a screen
/// mirroring receiver, and their TXT records. The values are those of an Apple TV 3 doing legacy (FairPlay)
/// pairing, the profile every third-party receiver presents.
/// </summary>
public static class AirPlayRecords
{
    public const string AirPlayService = "_airplay._tcp";
    public const string RaopService = "_raop._tcp";

    /// <summary>
    /// Screen mirroring, audio and FairPlay SAPv2.5, without the bits for streaming video by URL or HomeKit
    /// pairing (neither is spoken here).
    /// </summary>
    public const long Features = 0x5A7FFEE6;

    /// <summary>Bit 42, "screen multi codec": devices may send H.265, which 4K needs.</summary>
    public const long H265Feature = 1L << 42;

    /// <summary>The features as TXT records give them: the low 32 bits, then the high ones after a comma when there are any.</summary>
    public static string FeaturesText(bool h265)
    {
        var features = Features | (h265 ? H265Feature : 0);
        var high = (uint)(features >> 32);
        return high == 0 ? $"0x{(uint)features:X}" : $"0x{(uint)features:X},0x{high:X}";
    }
    public const string Model = "AppleTV3,2";
    public const string SourceVersion = "220.68";
    public const int StatusFlags = 0x44;

    /// <summary>The <c>_airplay._tcp</c> instance is the receiver's name.</summary>
    public static string AirPlayInstance(string name) => name;

    /// <summary>The <c>_raop._tcp</c> instance is the device id before the name: "AABBCCDDEEFF@Notcho".</summary>
    public static string RaopInstance(AirPlayIdentity identity, string name) => $"{identity.DeviceIdHex}@{name}";

    public static IReadOnlyDictionary<string, string> AirPlayTxt(AirPlayIdentity identity, AirPlayOptions options) => new Dictionary<string, string>
    {
        ["deviceid"] = identity.DeviceId,
        ["features"] = FeaturesText(options.H265),
        ["flags"] = "0x4",
        ["pw"] = options.RequireCode ? "true" : "false",
        ["model"] = Model,
        ["pi"] = identity.InstanceId.ToString(),
        ["pk"] = Convert.ToHexString(identity.PublicKey).ToLowerInvariant(),
        ["srcvers"] = SourceVersion,
        ["vv"] = "2"
    };

    public static IReadOnlyDictionary<string, string> RaopTxt(AirPlayIdentity identity, AirPlayOptions options) => new Dictionary<string, string>
    {
        ["txtvers"] = "1",
        ["ch"] = "2",
        ["cn"] = "0,1,2,3",
        ["da"] = "true",
        ["et"] = "0,3,5",
        ["vv"] = "2",
        ["ft"] = FeaturesText(options.H265),
        ["am"] = Model,
        ["md"] = "0,1,2",
        ["rhd"] = "5.6.0.0",
        ["pw"] = options.RequireCode ? "true" : "false",
        // 0x80: a password is needed.
        ["sf"] = options.RequireCode ? "0x84" : "0x4",
        ["sr"] = "44100",
        ["ss"] = "16",
        ["sv"] = "false",
        ["tp"] = "UDP",
        ["vs"] = SourceVersion,
        ["vn"] = "65537",
        ["pk"] = Convert.ToHexString(identity.PublicKey).ToLowerInvariant()
    };

    /// <summary>A TXT record as DNS carries it (length-prefixed "key=value" strings): <c>/info</c> repeats it as data.</summary>
    public static byte[] TxtBytes(IReadOnlyDictionary<string, string> txt)
    {
        using var stream = new MemoryStream();
        foreach (var (key, value) in txt)
        {
            var entry = Encoding.UTF8.GetBytes($"{key}={value}");
            stream.WriteByte((byte)entry.Length);
            stream.Write(entry);
        }
        return stream.ToArray();
    }

    /// <summary>
    /// The reply to <c>GET /info</c>. The display it describes is what the device encodes at. A device's first
    /// <c>/info</c> asks only for one TXT record (its <c>qualifier</c>), and gets only that.
    /// </summary>
    public static Dictionary<string, object> Info(AirPlayIdentity identity, string name, AirPlayOptions options, string? qualifier = null)
    {
        if (qualifier == "txtAirPlay")
            return new Dictionary<string, object> { ["txtAirPlay"] = TxtBytes(AirPlayTxt(identity, options)) };
        if (qualifier == "txtRAOP")
            return new Dictionary<string, object> { ["txtRAOP"] = TxtBytes(RaopTxt(identity, options)) };

        List<object> Formats() =>
        [
            new Dictionary<string, object> { ["type"] = 100, ["audioInputFormats"] = 67108860, ["audioOutputFormats"] = 67108860 },
            new Dictionary<string, object> { ["type"] = 101, ["audioInputFormats"] = 67108860, ["audioOutputFormats"] = 67108860 }
        ];
        List<object> Latencies() =>
        [
            new Dictionary<string, object> { ["type"] = 100, ["audioType"] = "default", ["inputLatencyMicros"] = 0, ["outputLatencyMicros"] = 0 },
            new Dictionary<string, object> { ["type"] = 101, ["audioType"] = "default", ["inputLatencyMicros"] = 0, ["outputLatencyMicros"] = 0 }
        ];

        return new Dictionary<string, object>
        {
            ["txtAirPlay"] = TxtBytes(AirPlayTxt(identity, options)),
            ["txtRAOP"] = TxtBytes(RaopTxt(identity, options)),
            ["deviceID"] = identity.DeviceId,
            ["features"] = Features | (options.H265 ? H265Feature : 0),
            ["keepAliveLowPower"] = true,
            ["keepAliveSendStatsAsBody"] = true,
            ["macAddress"] = identity.DeviceId,
            ["model"] = Model,
            ["name"] = name,
            ["pi"] = identity.InstanceId.ToString(),
            ["pk"] = identity.PublicKey,
            ["sourceVersion"] = SourceVersion,
            ["statusFlags"] = StatusFlags,
            ["vv"] = 2,
            ["audioFormats"] = Formats(),
            ["audioLatencies"] = Latencies(),
            ["displays"] = new List<object>
            {
                new Dictionary<string, object>
                {
                    ["uuid"] = "e0ff8a27-6738-3d56-8a16-cc53aacee925",
                    ["widthPhysical"] = 0,
                    ["heightPhysical"] = 0,
                    ["width"] = options.Width,
                    ["height"] = options.Height,
                    ["widthPixels"] = options.Width,
                    ["heightPixels"] = options.Height,
                    ["rotation"] = false,
                    ["refreshRate"] = 1.0 / 60,
                    ["maxFPS"] = options.MaxFps,
                    ["overscanned"] = false,
                    ["features"] = 14
                }
            }
        };
    }
}
