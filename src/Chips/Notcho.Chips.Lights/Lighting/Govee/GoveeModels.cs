using System.Text.Json;
using System.Text.Json.Serialization;

namespace Notcho.Lighting.Govee;

// LAN API: every datagram is {"msg":{"cmd":"...","data":{...}}}.
// https://app-h5.govee.com/user-manual/wlan-guide

internal sealed class GoveeEnvelope
{
    [JsonPropertyName("msg")] public GoveeMessage? Msg { get; set; }
}

internal sealed class GoveeMessage
{
    [JsonPropertyName("cmd")] public string? Cmd { get; set; }
    [JsonPropertyName("data")] public JsonElement Data { get; set; }
}

internal sealed class GoveeScanData
{
    [JsonPropertyName("ip")] public string? Ip { get; set; }
    [JsonPropertyName("device")] public string? Device { get; set; }
    [JsonPropertyName("sku")] public string? Sku { get; set; }
}

internal sealed class GoveeStatusData
{
    [JsonPropertyName("onOff")] public int OnOff { get; set; }
    [JsonPropertyName("brightness")] public int Brightness { get; set; }
    [JsonPropertyName("color")] public GoveeRgb? Color { get; set; }
    [JsonPropertyName("colorTemInKelvin")] public int ColorTemInKelvin { get; set; }
}

internal sealed class GoveeRgb
{
    [JsonPropertyName("r")] public int R { get; set; }
    [JsonPropertyName("g")] public int G { get; set; }
    [JsonPropertyName("b")] public int B { get; set; }
}

// Cloud API (only used, optionally, for the friendly names people gave devices in the Govee app).
internal sealed class GoveeCloudDevices
{
    [JsonPropertyName("data")] public List<GoveeCloudDevice> Data { get; set; } = [];
}

internal sealed class GoveeCloudDevice
{
    [JsonPropertyName("device")] public string? Device { get; set; }
    [JsonPropertyName("sku")] public string? Sku { get; set; }
    [JsonPropertyName("deviceName")] public string? DeviceName { get; set; }
    [JsonPropertyName("type")] public string? Type { get; set; }
}

[JsonSerializable(typeof(GoveeEnvelope))]
[JsonSerializable(typeof(GoveeScanData))]
[JsonSerializable(typeof(GoveeStatusData))]
[JsonSerializable(typeof(GoveeCloudDevices))]
internal partial class GoveeJsonContext : JsonSerializerContext;
