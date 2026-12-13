using System.Net.Sockets;
using System.Globalization;
using System.Net.Http.Json;
using System.Net.Security;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Notcho.Lighting.Hue;

public sealed class HueOptions
{
    /// <summary>
    /// Minimum gap between commands sent to the bridge. Hue recommends roughly
    /// 10 light commands/second; going faster just makes the bridge queue them
    /// and the show drifts out of time.
    /// </summary>
    public TimeSpan MinCommandInterval { get; set; } = TimeSpan.FromMilliseconds(80);

    /// <summary>Fade used when putting lights back after an effect.</summary>
    public TimeSpan RestoreTransition { get; set; } = TimeSpan.FromMilliseconds(400);




    /// <summary>
    /// How long what was last sent to a light is trusted, so a command can leave out what the light already has
    /// (see <see cref="HueLightProvider.WithoutUnchanged"/>). Kept short: the Hue app or a switch may change it.
    /// </summary>
    public TimeSpan SentStateLifetime { get; set; } = TimeSpan.FromSeconds(5);
}

/// <summary>
/// Philips Hue over the bridge's local v1 REST API (plain HTTP on the LAN). From ShinyTV's light control, without its
/// Entertainment streaming: the Deck sends commands, a few a second at most. Snapshots keep the bridge's native colour
/// mode (xy / ct / hs) so restores are exact rather than round-tripped through RGB.
/// </summary>
public sealed class HueLightProvider : ILightProvider, IDisposable
{
    public const string ProviderId = "hue";
    const string DiscoveryUrl = "https://discovery.meethue.com/";

    readonly HttpClient http;
    readonly bool ownsHttp;
    readonly HueOptions options;
    readonly TimeProvider time;
    readonly ILogger logger;
    readonly SemaphoreSlim throttle = new(1, 1);
    DateTimeOffset lastCommand = DateTimeOffset.MinValue;
    readonly Lock sentLock = new();
    readonly Dictionary<string, (JsonObject State, DateTimeOffset At)> sent = [];

    public HueLightProvider(HueBridgeConnection? connection = null, HttpClient? httpClient = null, HueOptions? options = null, TimeProvider? time = null, ILogger<HueLightProvider>? logger = null)
    {
        this.logger = logger ?? NullLogger<HueLightProvider>.Instance;
        Connection = connection;
        ownsHttp = httpClient is null;
        http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        this.options = options ?? new HueOptions();
        this.time = time ?? TimeProvider.System;
    }

    public string Id => ProviderId;
    public string DisplayName => "Philips Hue";

    /// <summary>The paired bridge. Set after <see cref="RegisterAsync"/> or from saved settings.</summary>
    public HueBridgeConnection? Connection { get; set; }

    public bool IsConfigured => Connection is not null;

    // ---- pairing ----

    /// <summary>
    /// Finds bridges on the local network: first by asking the network directly (mDNS, as
    /// the Hue app does), then through Philips' discovery service. That service is rate
    /// limited (roughly one call per 15 minutes per network), so offer a manual IP entry as well.
    /// </summary>
    public static async Task<IReadOnlyList<string>> DiscoverBridgesAsync(HttpClient http, CancellationToken ct = default)
    {
        try
        {
            var local = await HueMdnsDiscovery.FindAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
            if (local.Count > 0)
                return local;
        }
        catch (Exception ex) when (ex is SocketException or PlatformNotSupportedException)
        {
            // no multicast here (iOS without the entitlement, some sandboxes): ask Philips instead
        }

        var entries = await http.GetFromJsonAsync(DiscoveryUrl, HueJsonContext.Default.ListHueDiscoveryEntry, ct).ConfigureAwait(false);
        return entries?
            .Select(e => e.InternalIpAddress)
            .OfType<string>()
            .Where(ip => ip.Length > 0)
            .Distinct()
            .ToList() ?? [];
    }

    /// <summary>
    /// Creates an app user on the bridge. The bridge's physical link button must
    /// have been pressed within the last ~30 seconds, otherwise this throws a
    /// <see cref="HueException"/> with <see cref="HueException.LinkButtonNotPressed"/>.
    /// </summary>
    /// <param name="deviceType">Shown in the Hue app's list of connected apps; "app#device", max 40 chars.</param>
    public static async Task<HueBridgeConnection> RegisterAsync(
        HttpClient http, string bridgeIp, string deviceType = "notcho#deck", CancellationToken ct = default)
    {
        var body = new JsonObject
        {
            ["devicetype"] = deviceType.Length > 40 ? deviceType[..40] : deviceType
        };
        using var resp = await http.PostAsync($"http://{bridgeIp}/api", Json(body), ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        var results = await resp.Content.ReadFromJsonAsync(HueJsonContext.Default.ListHueResult, ct).ConfigureAwait(false);
        var first = results?.FirstOrDefault();

        if (first?.Success is { ValueKind: JsonValueKind.Object } success &&
            success.TryGetProperty("username", out var user) &&
            user.GetString() is { Length: > 0 } username)
        {
            return new HueBridgeConnection(bridgeIp, username);
        }

        throw new HueException(first?.Error?.Description ?? "Hue registration failed", first?.Error?.Type ?? 0);
    }

    // ---- ILightProvider ----

    public async Task<IReadOnlyList<Light>> GetLightsAsync(CancellationToken ct = default)
    {
        var lights = await GetAsync("lights", HueJsonContext.Default.DictionaryStringHueLightDto, ct).ConfigureAwait(false);

        // Rooms are a nicety for the UI; don't fail the listing over them.
        var roomByLight = new Dictionary<string, string>();
        try
        {
            var groups = await GetAsync("groups", HueJsonContext.Default.DictionaryStringHueGroupDto, ct).ConfigureAwait(false);
            foreach (var room in groups.Values.Where(g => g.Type == "Room" && g.Name is not null))
                foreach (var id in room.Lights)
                    roomByLight.TryAdd(id, room.Name!);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
        }

        return lights
            .Select(kv => new Light(
                ProviderId,
                kv.Key,
                kv.Value.Name ?? $"Hue light {kv.Key}",
                CapabilitiesFor(kv.Value.Type, kv.Value.State),
                kv.Value.ProductName ?? kv.Value.ModelId,
                roomByLight.GetValueOrDefault(kv.Key)))
            .OrderBy(l => l.Room)
            .ThenBy(l => l.Name)
            .ToList();
    }

    /// <summary>
    /// Every light's state, by light id, in one request: what the Deck's keys and dials show. A light the bridge can't
    /// reach comes back with <see cref="LightState.Reachable"/> false.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, LightState>> GetStatesAsync(CancellationToken ct = default)
    {
        var lights = await GetAsync("lights", HueJsonContext.Default.DictionaryStringHueLightDto, ct).ConfigureAwait(false);
        return lights.ToDictionary(kv => kv.Key, kv => StateOf(kv.Value.State ?? new HueLightStateDto()));
    }

    /// <summary>
    /// The scenes set up in the Hue app, each with its room's or zone's name, by room then name: the ones the Hue app
    /// shows (a room's or zone's), never one an app made for itself.
    /// </summary>
    public async Task<IReadOnlyList<HueScene>> GetScenesAsync(CancellationToken ct = default)
    {
        var scenes = await GetAsync("scenes", HueJsonContext.Default.DictionaryStringHueSceneDto, ct).ConfigureAwait(false);
        var groups = await GetAsync("groups", HueJsonContext.Default.DictionaryStringHueGroupDto, ct).ConfigureAwait(false);
        return Scenes(scenes, groups);
    }

    /// <summary>The scenes worth offering, from what the bridge lists (internal for tests).</summary>
    internal static IReadOnlyList<HueScene> Scenes(Dictionary<string, HueSceneDto> scenes, Dictionary<string, HueGroupDto> groups)
        => scenes
            .Where(kv => kv.Value is { Recycle: false, Type: "GroupScene", Name.Length: > 0, Group: not null })
            .Select(kv => (Id: kv.Key, Scene: kv.Value, Group: groups.GetValueOrDefault(kv.Value.Group!)))
            .Where(s => s.Group is { Name.Length: > 0, Type: "Room" or "Zone" })
            .Select(s => new HueScene(s.Id, s.Scene.Name!, s.Group!.Name!))
            .OrderBy(s => s.Room, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>
    /// Recalls a scene: the bridge sets each of its lights as the scene has it, in one request (group 0 holds every
    /// light, so the scene's own lights are the ones that change). What was last sent to its lights is forgotten.
    /// </summary>
    public async Task RecallSceneAsync(string sceneId, CancellationToken ct = default)
    {
        var conn = RequireConnection();
        lock (sentLock)
            sent.Clear();
        await ThrottleAsync(ct).ConfigureAwait(false);
        using var resp = await http.PutAsync($"http://{conn.BridgeIp}/api/{conn.Username}/groups/0/action", Json(new JsonObject { ["scene"] = sceneId }), ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var results = await resp.Content.ReadFromJsonAsync(HueJsonContext.Default.ListHueResult, ct).ConfigureAwait(false);
        if (results?.FirstOrDefault(r => r.Error is not null)?.Error is { } error)
            throw new HueException(error.Description ?? "Hue scene failed", error.Type);
    }

    /// <summary>A light's state as the bridge reports it, normalised.</summary>
    internal static LightState StateOf(HueLightStateDto s)
    {
        RgbColor? color = s.ColorMode switch
        {
            "xy" when s.Xy is [var cx, var cy, ..] => HueColor.ToRgb(new HueXy(cx, cy)),
            "hs" when s.Hue is { } h && s.Sat is { } sa => HueColor.FromHueSat(h, sa),
            _ => null
        };
        int? kelvin = s.ColorMode == "ct" && s.Ct is { } mired ? HueColor.ToKelvin(mired) : null;
        return new LightState(s.On, (s.Bri ?? 254) / 254.0, color, kelvin, Reachable: s.Reachable ?? true);
    }

    /// <summary>
    /// Sends only what changes. The bridge turns every attribute into its own Zigbee message and only gets about
    /// 25 a second through, so an effect re-sending "on", brightness and colour every step backs it up: the lights
    /// stall, then catch up all at once when the effect stops sending.
    /// </summary>
    public async Task SetAsync(Light light, LightCommand command, CancellationToken ct = default)
    {
        var body = WithoutUnchanged(BuildStateBody(light, command), KnownState(light.Id));
        if (!body.Any(kv => kv.Key != "transitiontime"))
            return;

        try
        {
            await PutStateAsync(light.Id, body, ct).ConfigureAwait(false);
            Remember(light.Id, body);
        }
        catch
        {
            Forget(light.Id);   // it may or may not have landed
            throw;
        }
    }

    public async Task<LightSnapshot> CaptureAsync(Light light, CancellationToken ct = default)
    {
        Forget(light.Id);
        var dto = await GetAsync($"lights/{light.Id}", HueJsonContext.Default.HueLightDto, ct).ConfigureAwait(false);
        var s = dto.State ?? new HueLightStateDto();

        var data = new Dictionary<string, string> { ["on"] = s.On ? "1" : "0" };
        if (s.Bri is { } bri) data["bri"] = Str(bri);
        if (s.ColorMode is { } mode) data["colormode"] = mode;
        if (s.Xy is [var x, var y, ..]) { data["x"] = Str(x); data["y"] = Str(y); }
        if (s.Ct is { } mireds) data["ct"] = Str(mireds);
        if (s.Hue is { } hue) data["hue"] = Str(hue);
        if (s.Sat is { } sat) data["sat"] = Str(sat);

        return new LightSnapshot(light, StateOf(s), data, time.GetUtcNow());
    }

    public async Task RestoreAsync(LightSnapshot snapshot, CancellationToken ct = default)
    {
        Forget(snapshot.Light.Id);
        var (restore, turnOff) = BuildRestoreBodies(snapshot, options.RestoreTransition);
        await PutStateAsync(snapshot.Light.Id, restore, ct).ConfigureAwait(false);

        // Color/brightness can't be set on a light that's off (bridge error 201),
        // so restore them while it's on, then switch it off again.
        if (turnOff is not null)
            await PutStateAsync(snapshot.Light.Id, turnOff, ct).ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (ownsHttp)
            http.Dispose();
        throttle.Dispose();
    }

    // ---- body builders (internal for tests) ----

    /// <summary>
    /// What a light can do, from the state it reports (a light with an <c>xy</c> takes colour, whatever it's called)
    /// and its type name for anything the state leaves out. Newer lights such as the gradient ones may carry a type
    /// name the list below doesn't know; going by the name alone made them on/off switches, which only blink.
    /// </summary>
    internal static LightCapabilities CapabilitiesFor(string? type, HueLightStateDto? state = null)
    {
        var t = type?.ToLowerInvariant() ?? "";
        const LightCapabilities dimmable = LightCapabilities.OnOff | LightCapabilities.Brightness | LightCapabilities.Transitions;

        var caps = LightCapabilities.OnOff;
        if (t.Contains("extended color")) caps = dimmable | LightCapabilities.Color | LightCapabilities.ColorTemperature;
        else if (t.Contains("color temperature")) caps = dimmable | LightCapabilities.ColorTemperature;
        else if (t.Contains("color")) caps = dimmable | LightCapabilities.Color;
        else if (t.Contains("dimmable")) caps = dimmable;

        if (state?.Bri is not null) caps |= dimmable;
        if (state?.Xy is { Length: >= 2 } || state?.Hue is not null) caps |= dimmable | LightCapabilities.Color;
        if (state?.Ct is not null) caps |= dimmable | LightCapabilities.ColorTemperature;
        return caps;
    }

    /// <summary>
    /// <paramref name="body"/> without the attributes <paramref name="known"/> says the light already has. A colour
    /// is resent when the light was last given a colour temperature (and the other way round), since that switches
    /// its colour mode.
    /// </summary>
    internal static JsonObject WithoutUnchanged(JsonObject body, JsonObject? known)
    {
        if (known is null)
            return body;

        var trimmed = new JsonObject();
        foreach (var (key, value) in body.Where(kv => IsNews(kv.Key, kv.Value)))
            trimmed[key] = value?.DeepClone();
        return trimmed;

        bool IsNews(string key, JsonNode? value) =>
            key == "transitiontime" || !known.TryGetPropertyValue(key, out var had) || !JsonNode.DeepEquals(had, value);
    }

    /// <summary>What the light holds after <paramref name="body"/> lands on top of <paramref name="known"/>.</summary>
    internal static JsonObject Apply(JsonObject? known, JsonObject body)
    {
        var state = known?.DeepClone().AsObject() ?? new JsonObject();
        foreach (var (key, value) in body.Where(kv => kv.Key != "transitiontime"))
            state[key] = value?.DeepClone();

        // one colour mode at a time
        if (body.ContainsKey("xy")) { state.Remove("ct"); state.Remove("hue"); state.Remove("sat"); }
        if (body.ContainsKey("ct")) { state.Remove("xy"); state.Remove("hue"); state.Remove("sat"); }
        if (body.ContainsKey("hue") || body.ContainsKey("sat")) { state.Remove("xy"); state.Remove("ct"); }
        return state;
    }

    JsonObject? KnownState(string lightId)
    {
        lock (sentLock)
            return KnownStateLocked(lightId);
    }

    void Remember(string lightId, JsonObject body)
    {
        lock (sentLock)
            sent[lightId] = (Apply(KnownStateLocked(lightId), body), time.GetUtcNow());
    }

    JsonObject? KnownStateLocked(string lightId) =>
        sent.TryGetValue(lightId, out var s) && time.GetUtcNow() - s.At < options.SentStateLifetime ? s.State : null;

    void Forget(string lightId)
    {
        lock (sentLock)
            sent.Remove(lightId);
    }

    internal static JsonObject BuildStateBody(Light light, LightCommand cmd)
    {
        var body = new JsonObject();

        if (cmd.On is { } on)
            body["on"] = on;

        if (cmd.Brightness is { } b && light.Supports(LightCapabilities.Brightness))
            body["bri"] = Math.Clamp((int)Math.Round(b * 254), 1, 254);

        if (cmd.Color is { } color)
        {
            if (light.Supports(LightCapabilities.Color))
                body["xy"] = Xy(HueColor.FromRgb(color));
        }
        else if (cmd.ColorTemperatureKelvin is { } k)
        {
            if (light.Supports(LightCapabilities.ColorTemperature))
                body["ct"] = HueColor.ToMired(k);
            else if (light.Supports(LightCapabilities.Color))
                body["xy"] = Xy(HueColor.FromRgb(RgbColor.FromKelvin(k)));
        }

        // The bridge defaults to a 400ms fade; effects need explicit control.
        if (body.Count > 0 && light.Supports(LightCapabilities.Transitions))
            body["transitiontime"] = Deciseconds(cmd.Transition);

        return body;
    }

    internal static (JsonObject Restore, JsonObject? TurnOff) BuildRestoreBodies(LightSnapshot snapshot, TimeSpan transition)
    {
        var data = snapshot.ProviderData ?? [];
        var wasOn = data.GetValueOrDefault("on") != "0";
        var supportsTransitions = snapshot.Light.Supports(LightCapabilities.Transitions);

        var body = new JsonObject { ["on"] = true };
        if (Int(data, "bri") is { } bri)
            body["bri"] = bri;

        switch (data.GetValueOrDefault("colormode"))
        {
            case "xy" when Dbl(data, "x") is { } x && Dbl(data, "y") is { } y:
                body["xy"] = new JsonArray(x, y);
                break;
            case "ct" when Int(data, "ct") is { } ct:
                body["ct"] = ct;
                break;
            case "hs" when Int(data, "hue") is { } hue && Int(data, "sat") is { } sat:
                body["hue"] = hue;
                body["sat"] = sat;
                break;
        }

        if (supportsTransitions)
            body["transitiontime"] = Deciseconds(transition);

        JsonObject? off = null;
        if (!wasOn)
        {
            off = new JsonObject { ["on"] = false };
            if (supportsTransitions)
                off["transitiontime"] = Deciseconds(transition);
        }
        return (body, off);
    }

    // ---- http ----

    async Task PutStateAsync(string lightId, JsonObject body, CancellationToken ct)
    {
        var conn = RequireConnection();
        await ThrottleAsync(ct).ConfigureAwait(false);

        using var resp = await http.PutAsync($"http://{conn.BridgeIp}/api/{conn.Username}/lights/{lightId}/state", Json(body), ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        var results = await resp.Content.ReadFromJsonAsync(HueJsonContext.Default.ListHueResult, ct).ConfigureAwait(false);
        if (results?.FirstOrDefault(r => r.Error is not null)?.Error is { } error)
            throw new HueException(error.Description ?? "Hue command failed", error.Type);
    }

    async Task<T> GetAsync<T>(string path, JsonTypeInfo<T> type, CancellationToken ct)
    {
        var conn = RequireConnection();
        using var resp = await http.GetAsync($"http://{conn.BridgeIp}/api/{conn.Username}/{path}", ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        // Errors (e.g. an unauthorised username) come back as an array instead of the expected object.
        if (text.TrimStart().StartsWith('['))
        {
            var error = JsonSerializer.Deserialize(text, HueJsonContext.Default.ListHueResult)?.FirstOrDefault()?.Error;
            throw new HueException(error?.Description ?? "Unexpected response from Hue bridge", error?.Type ?? 0);
        }
        return JsonSerializer.Deserialize(text, type) ?? throw new HueException("Empty response from Hue bridge");
    }

    async Task ThrottleAsync(CancellationToken ct)
    {
        await throttle.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var wait = lastCommand + options.MinCommandInterval - time.GetUtcNow();
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, ct).ConfigureAwait(false);
            lastCommand = time.GetUtcNow();
        }
        finally
        {
            throttle.Release();
        }
    }

    HueBridgeConnection RequireConnection() =>
        Connection ?? throw new InvalidOperationException("Hue bridge is not paired. Call RegisterAsync and set Connection first.");

    static StringContent Json(JsonNode body) => new(body.ToJsonString(), Encoding.UTF8, "application/json");

    static JsonArray Xy(HueXy xy) => new(Math.Round(xy.X, 4), Math.Round(xy.Y, 4));

    static int Deciseconds(TimeSpan t) => Math.Clamp((int)Math.Round(t.TotalMilliseconds / 100), 0, 65535);

    static string Str(IFormattable v) => v.ToString(null, CultureInfo.InvariantCulture);

    static int? Int(Dictionary<string, string> d, string key) =>
        d.TryGetValue(key, out var s) && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    static double? Dbl(Dictionary<string, string> d, string key) =>
        d.TryGetValue(key, out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
}
