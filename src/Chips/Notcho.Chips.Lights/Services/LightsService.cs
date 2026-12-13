using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Lighting;
using Notcho.Lighting.Govee;
using Notcho.Lighting.Hue;

namespace Notcho.Services;

/// <summary>Something the Deck's light keys and dials act on: every light, a room's, or one.</summary>
/// <param name="Key">What a key stores: <see cref="LightsService.All"/>, <c>room:&lt;name&gt;</c>, or a light's key.</param>
public sealed record LightTarget(string Key, string Name);

/// <summary>
/// Philips Hue and Govee lights on the local network, for the Deck: finding them, pairing the Hue bridge, and turning
/// lights, rooms or all of them on and off, brighter, dimmer or a colour. Both are spoken to directly on the network (Hue's
/// bridge over its local API, Govee's LAN Control over UDP); nothing goes through either company's cloud. What each light
/// is doing is read every 30 seconds while there are lights, and kept as commands are sent, so keys show on or off.
/// </summary>
/// <remarks>Registered as itself: Shiny's generator would otherwise register it only by its interfaces.</remarks>
[Singleton(AsSelf = true)]
public sealed class LightsService : IChipLifecycle, IRefreshable, IDisposable
{
    /// <summary>The target that means every light.</summary>
    public const string All = "all";

    /// <summary>The start of a room's target; the room's name follows.</summary>
    public const string RoomPrefix = "room:";

    /// <summary>Where the paired bridge's key is kept: this computer's alone, never in a backup.</summary>
    public const string HueKeySecret = "LightsHueKey";

    /// <summary>An optional Govee developer key, only for the names lights were given in the Govee app.</summary>
    public const string GoveeApiKeySecret = "LightsGoveeApiKey";

    static readonly TimeSpan StatesEvery = TimeSpan.FromSeconds(30);

    readonly LightsSettings settings;
    readonly Secrets secrets;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly ILogger logger;
    readonly LightsServiceLocalized l;
    readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(8) };
    readonly HueLightProvider hue;
    readonly GoveeLightProvider govee;
    readonly ConcurrentDictionary<string, LightState> states = new();
    readonly SemaphoreSlim reading = new(1, 1);
    IReadOnlyList<Light> lights;
    DateTimeOffset statesRead = DateTimeOffset.MinValue;

    public LightsService(LightsSettings settings, Secrets secrets, IDispatcher dispatcher, TimeProvider time, ILogger<LightsService> logger, Notcho.Services.LightsServiceLocalized l)
    {
        this.l = l;
        this.settings = settings;
        this.secrets = secrets;
        this.dispatcher = dispatcher;
        this.time = time;
        this.logger = logger;
        this.hue = new HueLightProvider(httpClient: this.http, time: time);
        this.govee = new GoveeLightProvider(new GoveeOptions(), this.http, time: time);
        this.lights = settings.LightsKnown;
        this.Configure();
        settings.Changed += (_, key) =>
        {
            if (key == nameof(LightsSettings.LightsKnown))
                this.lights = settings.LightsKnown;
            this.Configure();
            this.Raise();
        };
    }

    /// <summary>Lights were found, a state changed, a search started or ended, or the bridge was paired or forgotten. On the main thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Every light the last search found, Hue's then Govee's, each by name.</summary>
    public IReadOnlyList<Light> Lights => this.lights;

    /// <summary>The paired Hue bridge's address, or null.</summary>
    public string? HueBridge => this.hue.Connection?.BridgeIp;

    public bool IsSearching { get; private set; }

    /// <summary>Why the last search couldn't reach the Hue bridge, or null.</summary>
    public string? HueProblem { get; private set; }

    /// <summary>Why the last search couldn't look for Govee lights, or null.</summary>
    public string? GoveeProblem { get; private set; }

    /// <summary>Lights in the Govee account (with an API key) that the last search didn't find: LAN Control is off on them.</summary>
    public IReadOnlyList<string> GoveeMissing => this.govee.MissingFromNetwork;

    /// <summary>The Deck's targets: every light, then each room, then each light.</summary>
    public IReadOnlyList<LightTarget> Targets(string allName) =>
    [
        new LightTarget(All, allName),
        .. this.lights.Select(l => l.Room).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).Select(r => new LightTarget(RoomPrefix + r, r)),
        .. this.lights.Select(l => new LightTarget(l.Key, l.Name))
    ];

    /// <summary>The lights a target means; none for one that's gone (a light no longer found, a room emptied).</summary>
    public IReadOnlyList<Light> Resolve(string? target) => Resolve(this.lights, target);

    internal static IReadOnlyList<Light> Resolve(IReadOnlyList<Light> lights, string? target) => target switch
    {
        null or "" or All => lights,
        _ when target.StartsWith(RoomPrefix, StringComparison.Ordinal) => lights.Where(l => String.Equals(l.Room, target[RoomPrefix.Length..], StringComparison.OrdinalIgnoreCase)).ToList(),
        _ => lights.Where(l => l.Key == target).ToList()
    };

    /// <summary>The name of a target, for a key's label; null when it names nothing that's known.</summary>
    public string? NameOf(string? target, string allName)
        => target is null or "" or All ? allName : this.Targets(allName).FirstOrDefault(t => t.Key == target)?.Name;

    /// <summary>A light's state as last read or set; null before it's known.</summary>
    public LightState? StateOf(Light light) => this.states.TryGetValue(light.Key, out var state) ? state : null;

    /// <summary>Whether any of the target's lights is on; null while none of their states is known.</summary>
    public bool? IsOn(string? target) => AnyOn(this.Resolve(target).Select(this.StateOf).OfType<LightState>().ToList());

    internal static bool? AnyOn(IReadOnlyList<LightState> known) => known.Count == 0 ? null : known.Any(s => s.On && s.Reachable);

    /// <summary>The target's lights that are on, their brightness averaged (0..1); null when none is on or known.</summary>
    public double? Brightness(string? target)
    {
        var on = this.Resolve(target).Select(this.StateOf).OfType<LightState>().Where(s => s.On && s.Reachable).ToList();
        return on.Count == 0 ? null : on.Average(s => s.Brightness);
    }

    /// <summary>The white the target's lights are at, in kelvin (the first that says); null when none is on a white.</summary>
    public int? Kelvin(string? target)
        => this.Resolve(target).Select(this.StateOf).OfType<LightState>().FirstOrDefault(s => s.On && s.ColorTemperatureKelvin != null)?.ColorTemperatureKelvin;

    // ---------------------------------------------------------------------------------------------
    // Commands
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Sends a command to every light of a target at once (Hue's bridge paces its own). Throws when it reached none of
    /// them, with the first light's reason; a target that's partly reached counts as done.
    /// </summary>
    public async Task SetAsync(string? target, LightCommand command)
    {
        var lights = this.Resolve(target);
        if (lights.Count == 0)
            throw new InvalidOperationException(this.l.NoLights);

        var results = await Task.WhenAll(lights.Select(l => this.SendAsync(l, command))).ConfigureAwait(true);
        this.Raise();
        if (results.All(r => r != null))
            throw new InvalidOperationException(results.First());
    }

    /// <summary>Turns the target off when any of it is on, and on otherwise.</summary>
    public Task ToggleAsync(string? target) => this.SetAsync(target, new LightCommand { On = this.IsOn(target) != true });

    /// <summary>Brighter or dimmer by <paramref name="step"/> (0..1), from the target's brightness now; turned on if it's off.</summary>
    public Task StepAsync(string? target, double step)
    {
        var now = this.Brightness(target) ?? 0;
        var next = Math.Clamp(now + step, 0.01, 1);
        return this.SetAsync(target, LightCommand.Dim(next));
    }

    /// <summary>Sends one light a command, and keeps what it's doing now; the reason it failed, or null.</summary>
    async Task<string?> SendAsync(Light light, LightCommand command)
    {
        try
        {
            await this.ProviderOf(light).SetAsync(light, command).ConfigureAwait(false);
            var before = this.StateOf(light) ?? new LightState(false, 1);
            this.states[light.Key] = Apply(before, command);
            return null;
        }
        catch (Exception ex) when (ex is HueException or GoveeException or HttpRequestException or InvalidOperationException or TaskCanceledException or System.Net.Sockets.SocketException)
        {
            this.logger.LogWarning(ex, "Couldn't change the light {Light}", light.Name);
            return ex.Message;
        }
    }

    /// <summary>What a light is doing after a command lands on what it was doing.</summary>
    internal static LightState Apply(LightState state, LightCommand command) => state with
    {
        On = command.On ?? (command.Brightness != null || command.Color != null || command.ColorTemperatureKelvin != null || state.On),
        Brightness = command.Brightness ?? state.Brightness,
        Color = command.Color ?? (command.ColorTemperatureKelvin != null ? null : state.Color),
        ColorTemperatureKelvin = command.Color != null ? null : command.ColorTemperatureKelvin ?? state.ColorTemperatureKelvin,
        Reachable = true
    };

    ILightProvider ProviderOf(Light light) => light.ProviderId switch
    {
        HueLightProvider.ProviderId when this.hue.IsConfigured => this.hue,
        HueLightProvider.ProviderId => throw new InvalidOperationException(this.l.HueNotPaired),
        GoveeLightProvider.ProviderId when this.settings.LightsGoveeOn => this.govee,
        _ => throw new InvalidOperationException(this.l.GoveeOff)
    };

    // ---------------------------------------------------------------------------------------------
    // Finding lights, and the Hue bridge
    // ---------------------------------------------------------------------------------------------

    /// <summary>Hue bridges on the network: asked by mDNS first, then Philips' discovery service.</summary>
    public async Task<IReadOnlyList<string>> FindBridgesAsync()
    {
        try
        {
            return await HueLightProvider.DiscoverBridgesAsync(this.http).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            this.logger.LogInformation(ex, "Couldn't find a Hue bridge");
            return [];
        }
    }

    /// <summary>
    /// Pairs with a bridge whose link button was pressed in the last 30 seconds, keeps its key, and looks for its lights.
    /// Throws <see cref="HueException"/> (<see cref="HueException.LinkButtonNotPressed"/>) when the button wasn't pressed.
    /// </summary>
    public async Task PairHueAsync(string bridgeIp)
    {
        var name = Environment.MachineName.Split('.')[0];
        var connection = await HueLightProvider.RegisterAsync(this.http, bridgeIp.Trim(), $"notcho#{name}").ConfigureAwait(true);
        this.secrets.Set(HueKeySecret, connection.Username);
        this.settings.LightsHueBridge = connection.BridgeIp;
        this.Configure();
        await this.SearchAsync().ConfigureAwait(true);
    }

    /// <summary>Forgets the bridge and its lights. The bridge keeps Notcho in its list of apps until removed in the Hue app.</summary>
    public void ForgetHue()
    {
        this.secrets.Set(HueKeySecret, null);
        this.settings.LightsHueBridge = null;
        this.settings.LightsKnown = this.lights.Where(l => l.ProviderId != HueLightProvider.ProviderId).ToList();
    }

    /// <summary>The optional Govee developer key, for names; empty clears it.</summary>
    public string GoveeApiKey
    {
        get => this.secrets.Get(GoveeApiKeySecret) ?? "";
        set
        {
            this.secrets.Set(GoveeApiKeySecret, String.IsNullOrWhiteSpace(value) ? null : value.Trim());
            this.Configure();
        }
    }

    /// <summary>
    /// Looks for lights: the paired bridge's, and Govee's on the network. A provider that fails keeps the lights it had, so
    /// a bridge that's off for a moment doesn't take every key's light with it.
    /// </summary>
    public async Task SearchAsync()
    {
        if (this.IsSearching)
            return;
        this.IsSearching = true;
        this.Raise();
        try
        {
            var hueLights = await this.FindAsync(this.hue, this.hue.IsConfigured, p => this.HueProblem = p).ConfigureAwait(true);
            var goveeLights = await this.FindAsync(this.govee, this.settings.LightsGoveeOn, p => this.GoveeProblem = p).ConfigureAwait(true);
            var found = (hueLights ?? this.lights.Where(l => l.ProviderId == HueLightProvider.ProviderId && this.hue.IsConfigured))
                .Concat(goveeLights ?? this.lights.Where(l => l.ProviderId == GoveeLightProvider.ProviderId && this.settings.LightsGoveeOn))
                .DistinctBy(l => l.Key)
                .ToList();
            this.settings.LightsKnown = found;
            this.lights = found;
            this.govee.Remember(found);
            this.statesRead = DateTimeOffset.MinValue;
            await this.ReadStatesAsync(CancellationToken.None).ConfigureAwait(true);
        }
        finally
        {
            this.IsSearching = false;
            this.Raise();
        }
    }

    /// <summary>One provider's lights; null when it's off or failed (its problem said through <paramref name="problem"/>).</summary>
    async Task<IReadOnlyList<Light>?> FindAsync(ILightProvider provider, bool on, Action<string?> problem)
    {
        problem(null);
        if (!on)
            return [];
        try
        {
            return await provider.GetLightsAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is HueException or GoveeException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            this.logger.LogWarning(ex, "Couldn't look for {Provider} lights", provider.DisplayName);
            problem(ex.Message);
            return null;
        }
    }

    /// <summary>Reads what every light is doing: Hue's in one request, Govee's one light at a time.</summary>
    async Task ReadStatesAsync(CancellationToken ct)
    {
        if (this.lights.Count == 0 || !await this.reading.WaitAsync(0, ct).ConfigureAwait(false))
            return;
        try
        {
            if (this.hue.IsConfigured && this.lights.Any(l => l.ProviderId == HueLightProvider.ProviderId))
            {
                var hueStates = await this.hue.GetStatesAsync(ct).ConfigureAwait(false);
                foreach (var (id, state) in hueStates)
                    this.states[$"{HueLightProvider.ProviderId}:{id}"] = state;
            }

            var goveeLights = this.settings.LightsGoveeOn ? this.lights.Where(l => l.ProviderId == GoveeLightProvider.ProviderId).ToList() : [];
            foreach (var light in goveeLights)
            {
                var snapshot = await this.govee.CaptureAsync(light, ct).ConfigureAwait(false);
                this.states[light.Key] = snapshot.State;
            }
            this.statesRead = this.time.GetUtcNow();
        }
        catch (Exception ex) when (ex is HueException or GoveeException or HttpRequestException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException)
        {
            this.logger.LogInformation(ex, "Couldn't read the lights' states");
        }
        finally
        {
            this.reading.Release();
        }
        this.Raise();
    }

    // ---------------------------------------------------------------------------------------------
    // The chip's lifecycle
    // ---------------------------------------------------------------------------------------------

    /// <summary>The paired bridge from settings and secrets, and Govee's addresses and key.</summary>
    void Configure()
    {
        var key = this.secrets.Get(HueKeySecret);
        this.hue.Connection = this.settings.LightsHueBridge is { } bridge && key != null ? new HueBridgeConnection(bridge, key) : null;
        this.govee.Options.ManualAddresses = this.settings.LightsGoveeAddresses.ToList();
        this.govee.Options.ApiKey = this.secrets.Get(GoveeApiKeySecret);
    }

    public Task StartAsync(CancellationToken ct)
    {
        this.govee.Remember(this.lights);
        // What the lights are doing, so keys start right; nothing at all when no light was ever found.
        _ = this.ReadStatesAsync(CancellationToken.None);
        return Task.CompletedTask;
    }

    public Task RefreshAsync(CancellationToken ct)
        => this.time.GetUtcNow() - this.statesRead < StatesEvery ? Task.CompletedTask : this.ReadStatesAsync(ct);

    void Raise()
    {
        if (this.dispatcher.IsDispatchRequired)
            this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));
        else
            this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        this.hue.Dispose();
        this.govee.Dispose();
        this.http.Dispose();
        this.reading.Dispose();
    }
}
