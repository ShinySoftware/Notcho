using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Notcho.Lighting.Elgato;

/// <summary>
/// Elgato's Wi-Fi lights (Key Light, Key Light Air, Key Light Mini, and the Light Strip's white) over the HTTP API each
/// one serves on the network, port 9123, as Elgato's Control Center does; no account, no cloud. Found by mDNS
/// (<see cref="ServiceType"/>) and at addresses typed in Settings. A light takes <c>PUT /elgato/lights</c> with
/// <c>{"numberOfLights":1,"lights":[{"on":1,"brightness":0-100,"temperature":143-344}]}</c>, the temperature in mireds
/// (a million over the kelvin: 143 is about 7000 K, 344 about 2900 K), and answers with what it's doing now. A Light Strip
/// that reports a hue takes a colour too, as a hue and a saturation.
/// </summary>
public sealed class ElgatoLightProvider : ILightProvider
{
    public const string ProviderId = "elgato";

    /// <summary>The DNS-SD service every Elgato light advertises.</summary>
    public const string ServiceType = "_elg._tcp";

    /// <summary>The port the lights serve their API on.</summary>
    public const int Port = 9123;

    public const int MinimumMired = 143;
    public const int MaximumMired = 344;

    /// <summary>The dimmest the lights take: Elgato's own app goes no lower, and lower may not light at all.</summary>
    const int MinimumBrightness = 3;

    readonly HttpClient http;
    readonly Func<CancellationToken, Task<IReadOnlyList<string>>>? discover;
    readonly TimeProvider time;

    /// <param name="discover">Finds lights on the network by mDNS, each as "address:port"; null where there's no mDNS.</param>
    public ElgatoLightProvider(HttpClient http, Func<CancellationToken, Task<IReadOnlyList<string>>>? discover = null, TimeProvider? time = null)
    {
        this.http = http;
        this.discover = discover;
        this.time = time ?? TimeProvider.System;
    }

    public string Id => ProviderId;
    public string DisplayName => "Elgato";

    /// <summary>Nothing to pair: any light on the network answers.</summary>
    public bool IsConfigured => true;

    /// <summary>Lights' addresses to ask directly ("192.168.1.50", or with a port), for ones mDNS doesn't find.</summary>
    public List<string> ManualAddresses { get; set; } = [];

    // ---- the API's numbers ----

    /// <summary>A white in kelvin as the light's mireds, within what it takes.</summary>
    internal static int ToMired(int kelvin) => Math.Clamp((int)Math.Round(1_000_000.0 / Math.Max(kelvin, 1)), MinimumMired, MaximumMired);

    /// <summary>The light's mireds as kelvin, to the nearest 50 K as Elgato's app shows them.</summary>
    internal static int ToKelvin(int mired) => (int)Math.Round(1_000_000.0 / Math.Clamp(mired, MinimumMired, MaximumMired) / 50) * 50;

    /// <summary>A brightness of 0..1 as the light's percent: 0 its dimmest that still lights.</summary>
    internal static int ToPercent(double brightness) => Math.Clamp((int)Math.Round(brightness * 100), MinimumBrightness, 100);

    /// <summary>"192.168.1.50" or "light.local:9123" as the address a request goes to, with the port.</summary>
    internal static string WithPort(string address)
    {
        var trimmed = address.Trim();
        return trimmed.Contains(':') ? trimmed : $"{trimmed}:{Port}";
    }

    /// <summary>
    /// The body that changes a light: only what the command sets, and only what the light can do. A colour on a white light
    /// is left out, as Hue leaves it out; a colour wins over a white on a light that takes both.
    /// </summary>
    internal static JsonObject BuildBody(Light light, LightCommand command)
    {
        var state = new JsonObject();
        if (command.On is { } on)
            state["on"] = on ? 1 : 0;
        if (command.Brightness is { } brightness)
            state["brightness"] = ToPercent(brightness);
        if (command.Color is { } color && light.Supports(LightCapabilities.Color))
        {
            var (hue, saturation) = HueSaturation(color);
            state["hue"] = hue;
            state["saturation"] = saturation;
        }
        else if (command.Color == null && command.ColorTemperatureKelvin is { } kelvin)
        {
            state["temperature"] = ToMired(kelvin);
        }
        return new JsonObject { ["numberOfLights"] = 1, ["lights"] = new JsonArray(state) };
    }

    /// <summary>What a light reports in <c>/elgato/lights</c>, normalised; null when it reports no light.</summary>
    internal static LightState? StateOf(JsonNode? lights)
    {
        if (lights?["lights"] is not JsonArray { Count: > 0 } array || array[0] is not JsonObject first)
            return null;
        var on = Int(first, "on") == 1;
        var brightness = (Int(first, "brightness") ?? 100) / 100.0;
        RgbColor? color = null;
        int? kelvin = null;
        if (Int(first, "temperature") is { } mired && mired > 0)
            kelvin = ToKelvin(mired);
        else if (Number(first, "hue") is { } hue && Number(first, "saturation") is { } saturation)
            color = FromHueSaturation(hue, saturation);
        return new LightState(on, brightness, color, kelvin);
    }

    /// <summary>Whether what a light reports says it takes a colour (a Light Strip says its hue).</summary>
    internal static bool TakesColour(JsonNode? lights) => lights?["lights"] is JsonArray { Count: > 0 } array && array[0] is JsonObject first && first.ContainsKey("hue");

    // ---- ILightProvider ----

    /// <summary>Every light mDNS finds and every typed address that answers, each by its serial number.</summary>
    public async Task<IReadOnlyList<Light>> GetLightsAsync(CancellationToken ct = default)
    {
        var found = this.discover != null ? await this.discover(ct).ConfigureAwait(false) : [];
        var addresses = found.Concat(this.ManualAddresses.Select(WithPort)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var lights = await Task.WhenAll(addresses.Select(a => this.DescribeAsync(a, ct))).ConfigureAwait(false);
        return lights
            .OfType<Light>()
            .DistinctBy(l => l.Id)
            .OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>The light at an address, from its accessory info and what it's doing; null when nothing answers there.</summary>
    async Task<Light?> DescribeAsync(string address, CancellationToken ct)
    {
        try
        {
            var info = await this.GetAsync(address, "accessory-info", ct).ConfigureAwait(false);
            var lights = await this.GetAsync(address, "lights", ct).ConfigureAwait(false);
            var product = Text(info, "productName") ?? "Elgato light";
            var name = Text(info, "displayName") ?? product;
            var capabilities = LightCapabilities.OnOff | LightCapabilities.Brightness | LightCapabilities.ColorTemperature;
            if (TakesColour(lights))
                capabilities |= LightCapabilities.Color;
            return new Light(ProviderId, Text(info, "serialNumber") ?? address, name, capabilities, product, Address: address);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            // Not a light, or not answering: a typed address that's wrong is simply not found.
            return null;
        }
    }

    public async Task SetAsync(Light light, LightCommand command, CancellationToken ct = default)
    {
        var body = BuildBody(light, command);
        if (body["lights"]![0]!.AsObject().Count == 0)
            return;
        using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await this.http.PutAsync(Url(AddressOf(light), "lights"), content, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    /// <summary>What the light is doing; unreachable (not thrown) when it doesn't answer.</summary>
    public async Task<LightSnapshot> CaptureAsync(Light light, CancellationToken ct = default)
    {
        LightState state;
        try
        {
            var lights = await this.GetAsync(AddressOf(light), "lights", ct).ConfigureAwait(false);
            state = StateOf(lights) ?? new LightState(false, 1, Reachable: false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            state = new LightState(false, 1, Reachable: false);
        }
        return new LightSnapshot(light, state, null, this.time.GetUtcNow());
    }

    /// <summary>Puts back what was captured: its white or colour, its brightness, and on or off, in one request.</summary>
    public Task RestoreAsync(LightSnapshot snapshot, CancellationToken ct = default)
    {
        var state = snapshot.State;
        var command = new LightCommand { On = state.On, Brightness = state.Brightness, Color = state.Color, ColorTemperatureKelvin = state.ColorTemperatureKelvin };
        return this.SetAsync(snapshot.Light, command, ct);
    }

    /// <summary>One of the light's resources, as JSON.</summary>
    async Task<JsonNode?> GetAsync(string address, string resource, CancellationToken ct)
    {
        var text = await this.http.GetStringAsync(Url(address, resource), ct).ConfigureAwait(false);
        return JsonNode.Parse(text);
    }

    static string AddressOf(Light light) => light.Address ?? throw new InvalidOperationException($"{light.Name} has no address");

    static string Url(string address, string resource) => $"http://{WithPort(address)}/elgato/{resource}";

    static string? Text(JsonNode? node, string name) => node?[name] is JsonValue value && value.TryGetValue<string>(out var text) && text.Trim().Length > 0 ? text.Trim() : null;

    static int? Int(JsonObject node, string name) => Number(node, name) is { } number ? (int)Math.Round(number) : null;

    static double? Number(JsonObject node, string name)
        => node[name] is JsonValue value && Double.TryParse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;

    /// <summary>A colour as the Light Strip's hue (0–360) and saturation (0–100); its brightness is the command's.</summary>
    internal static (double Hue, double Saturation) HueSaturation(RgbColor color)
    {
        double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;
        var hue = delta == 0 ? 0
            : max == r ? 60 * ((g - b) / delta % 6)
            : max == g ? 60 * ((b - r) / delta + 2)
            : 60 * ((r - g) / delta + 4);
        if (hue < 0)
            hue += 360;
        var saturation = max == 0 ? 0 : delta / max * 100;
        return (Math.Round(hue, 1), Math.Round(saturation, 1));
    }

    /// <summary>The Light Strip's hue and saturation as a colour at full value, for showing.</summary>
    internal static RgbColor FromHueSaturation(double hue, double saturation)
    {
        var s = Math.Clamp(saturation, 0, 100) / 100;
        var h = (hue % 360 + 360) % 360 / 60;
        var x = s * (1 - Math.Abs(h % 2 - 1));
        var (r, g, b) = (int)h switch
        {
            0 => (s, x, 0.0),
            1 => (x, s, 0.0),
            2 => (0.0, s, x),
            3 => (0.0, x, s),
            4 => (x, 0.0, s),
            _ => (s, 0.0, x)
        };
        var m = 1 - s;
        return new RgbColor(Byte(r + m), Byte(g + m), Byte(b + m));

        static byte Byte(double v) => (byte)Math.Clamp(Math.Round(v * 255), 0, 255);
    }
}
