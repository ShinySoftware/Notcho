using System.Text.Json;
using System.Text.Json.Serialization;

namespace Notcho.Lighting.Hue;

/// <summary>Credentials for one paired bridge. Persist these; pairing needs the physical link button.</summary>
/// <param name="BridgeIp">The bridge's LAN address.</param>
/// <param name="Username">The application key (v1 "username", CLIP v2 <c>hue-application-key</c>).</param>
public sealed record HueBridgeConnection(string BridgeIp, string Username);

/// <summary>Thrown when the Hue bridge reports an error.</summary>
public sealed class HueException(string message, int errorType = 0) : Exception(message)
{
    public const int UnauthorizedUser = 1;
    public const int LinkButtonNotPressed = 101;

    /// <summary>The bridge's error type (see https://developers.meethue.com — "Error messages").</summary>
    public int ErrorType => errorType;
}

internal sealed class HueDiscoveryEntry
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("internalipaddress")] public string? InternalIpAddress { get; set; }
}

// Command / registration responses are an array of {"success":{...}} or {"error":{...}}.
internal sealed class HueResult
{
    [JsonPropertyName("success")] public JsonElement? Success { get; set; }
    [JsonPropertyName("error")] public HueError? Error { get; set; }
}

internal sealed class HueError
{
    [JsonPropertyName("type")] public int Type { get; set; }
    [JsonPropertyName("description")] public string? Description { get; set; }
}

internal sealed class HueLightDto
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    // "Extended color light" | "Color light" | "Color temperature light" | "Dimmable light" | "On/Off plug-in unit"
    [JsonPropertyName("type")] public string? Type { get; set; }
    [JsonPropertyName("modelid")] public string? ModelId { get; set; }
    [JsonPropertyName("productname")] public string? ProductName { get; set; }
    [JsonPropertyName("state")] public HueLightStateDto? State { get; set; }
}

internal sealed class HueLightStateDto
{
    [JsonPropertyName("on")] public bool On { get; set; }
    [JsonPropertyName("bri")] public int? Bri { get; set; }
    [JsonPropertyName("hue")] public int? Hue { get; set; }
    [JsonPropertyName("sat")] public int? Sat { get; set; }
    [JsonPropertyName("xy")] public double[]? Xy { get; set; }
    [JsonPropertyName("ct")] public int? Ct { get; set; }
    // "hs" | "xy" | "ct"; absent on non-color lights
    [JsonPropertyName("colormode")] public string? ColorMode { get; set; }
    [JsonPropertyName("reachable")] public bool? Reachable { get; set; }
}

internal sealed class HueGroupDto
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    // "Room" | "Zone" | "LightGroup" | "Entertainment" | ...
    [JsonPropertyName("type")] public string? Type { get; set; }
    [JsonPropertyName("lights")] public List<string> Lights { get; set; } = [];
}

internal sealed class HueSceneDto
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    // "GroupScene" (a room's or zone's, as the Hue app makes them) | "LightScene" (older apps')
    [JsonPropertyName("type")] public string? Type { get; set; }
    [JsonPropertyName("group")] public string? Group { get; set; }
    // Made by an app for itself and cleaned up by the bridge: never one a person chose.
    [JsonPropertyName("recycle")] public bool Recycle { get; set; }
}

/// <summary>A scene set up in the Hue app, for a room or a zone.</summary>
/// <param name="Id">The bridge's id for it: what recalls it.</param>
/// <param name="Room">The room's or zone's name.</param>
public sealed record HueScene(string Id, string Name, string Room);

[JsonSerializable(typeof(List<HueDiscoveryEntry>))]
[JsonSerializable(typeof(List<HueResult>))]
[JsonSerializable(typeof(HueLightDto))]
[JsonSerializable(typeof(Dictionary<string, HueLightDto>))]
[JsonSerializable(typeof(Dictionary<string, HueGroupDto>))]
[JsonSerializable(typeof(Dictionary<string, HueSceneDto>))]
internal partial class HueJsonContext : JsonSerializerContext;
