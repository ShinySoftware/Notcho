using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Net.Discovery;
using Notcho.Lighting;
using Notcho.Lighting.Elgato;
using Notcho.Lighting.Govee;
using Notcho.Lighting.Hue;
using Notcho.Lighting.Litra;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>Something the Deck's light keys and dials act on: every light, a room's, or one.</summary>
/// <param name="Key">What a key stores: <see cref="LightsService.All"/>, <c>room:&lt;name&gt;</c>, or a light's key.</param>
public sealed record LightTarget(string Key, string Name);

/// <summary>A scene set up in a light's own app (the Hue app's), recalled whole from the phone's Lights page or a key.</summary>
/// <param name="Key">What a key stores and the phone sends: the provider's id, a colon, and the scene's id.</param>
/// <param name="Room">The room or zone it's for, as the app named it; null when it's for none.</param>
public sealed record LightScene(string Key, string Name, string? Room);

/// <summary>
/// Philips Hue, Govee and Elgato lights on the local network and Logitech Litra lights on USB, for the Deck: finding them,
/// pairing the Hue bridge, and turning lights, rooms or all of them on and off, brighter, dimmer or a colour. Each is spoken
/// to directly (Hue's bridge over its local API, Govee's LAN Control over UDP, Elgato's lights over their own HTTP API, a
/// Litra over USB HID through <see cref="IHidDevices"/>); nothing goes through any company's cloud. What each light is
/// doing is read every 30 seconds while there are lights, and kept as commands are sent, so keys show on or off. A Litra
/// can't be read back, so its state is what was last sent; Litras plugged in or out are noticed on that same 30 seconds.
/// </summary>
/// <remarks>Registered as itself: Shiny's generator would otherwise register it only by its interfaces.</remarks>
[Singleton(AsSelf = true)]
public sealed class LightsService : IChipLifecycle, IRefreshable, IDisposable, ILightsSource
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

    /// <summary>How long a search listens for Elgato lights answering mDNS.</summary>
    static readonly TimeSpan ElgatoListen = TimeSpan.FromSeconds(3);

    readonly LightsSettings settings;
    readonly Secrets secrets;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly ILogger logger;
    readonly LightsServiceLocalized l;
    readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(8) };
    readonly HueLightProvider hue;
    readonly GoveeLightProvider govee;
    readonly ElgatoLightProvider elgato;
    readonly LitraLightProvider litra;
    readonly IMdnsManager? mdns;
    readonly ConcurrentDictionary<string, LightState> states = new();
    readonly SemaphoreSlim reading = new(1, 1);
    IReadOnlyList<Light> lights;
    IReadOnlyList<LightScene> scenes = [];
    DateTimeOffset statesRead = DateTimeOffset.MinValue;
    /// <summary>Made-up lights for the session (a debug build's DevFlow action, the tests); null until asked for.</summary>
    SampleLightProvider? samples;

    public LightsService(LightsSettings settings, Secrets secrets, IEnumerable<IHidDevices> hid, IEnumerable<IMdnsManager> mdns, IDispatcher dispatcher, TimeProvider time, ILogger<LightsService> logger, Notcho.Services.LightsServiceLocalized l)
    {
        this.mdns = mdns.FirstOrDefault();
        this.l = l;
        this.settings = settings;
        this.secrets = secrets;
        this.dispatcher = dispatcher;
        this.time = time;
        this.logger = logger;
        this.hue = new HueLightProvider(httpClient: this.http, time: time);
        this.govee = new GoveeLightProvider(new GoveeOptions(), this.http, time: time);
        this.elgato = new ElgatoLightProvider(this.http, this.mdns != null ? this.FindElgatoAsync : null, time);
        this.litra = new LitraLightProvider(hid.FirstOrDefault(), time);
        this.lights = settings.LightsKnown;
        this.Configure();
        settings.Changed += (_, key) =>
        {
            if (key == nameof(LightsSettings.LightsKnown))
                this.lights = this.WithSamples(settings.LightsKnown);
            this.Configure();
            this.Raise();
        };
    }

    /// <summary>Lights were found, a state changed, a search started or ended, or the bridge was paired or forgotten. On the main thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Every light the last search found, Hue's, Govee's, Elgato's then Litra's, each by name.</summary>
    public IReadOnlyList<Light> Lights => this.lights;

    /// <summary>The paired Hue bridge's address, or null.</summary>
    public string? HueBridge => this.hue.Connection?.BridgeIp;

    public bool IsSearching { get; private set; }

    /// <summary>Why the last search couldn't reach the Hue bridge, or null.</summary>
    public string? HueProblem { get; private set; }

    /// <summary>Why the last search couldn't look for Govee lights, or null.</summary>
    public string? GoveeProblem { get; private set; }

    /// <summary>Why the last search couldn't look for Elgato lights, or null.</summary>
    public string? ElgatoProblem { get; private set; }

    /// <summary>Why the last search couldn't look for Litra lights (Linux without the udev rule, mostly), or null.</summary>
    public string? LitraProblem { get; private set; }

    /// <summary>
    /// Lights were found, or there's something to find them by (a paired Hue bridge, Govee or Elgato addresses typed in):
    /// only then does presentation mode offer to turn lights on.
    /// </summary>
    public bool HasSetup => this.lights.Count > 0 || this.samples != null || this.hue.IsConfigured || this.settings.LightsGoveeAddresses.Count > 0 || this.settings.LightsElgatoAddresses.Count > 0;

    /// <summary>Whether this head can write to USB lights at all: a Litra is looked for only where it can.</summary>
    public bool CanUseLitra => this.litra.IsConfigured;

    /// <summary>Lights in the Govee account (with an API key) that the last search didn't find: LAN Control is off on them.</summary>
    public IReadOnlyList<string> GoveeMissing => this.govee.MissingFromNetwork;

    /// <summary>The scenes set up in the Hue app, by room then name; read at launch, with each search, and when a phone opens the Lights page.</summary>
    public IReadOnlyList<LightScene> Scenes => this.scenes;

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

    /// <summary>The colour the target's lights are showing (the first on a colour); null when none is.</summary>
    public RgbColor? Colour(string? target)
        => this.Resolve(target).Select(this.StateOf).OfType<LightState>().FirstOrDefault(s => s.On && s.Color != null)?.Color;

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

    /// <summary>
    /// Sends one light a command without saying the lights changed: for the music's lights, which send many a second,
    /// where every <see cref="Changed"/> would build Settings and the keys again. The reason it failed, or null.
    /// </summary>
    public Task<string?> SetQuietlyAsync(Light light, LightCommand command) => this.SendAsync(light, command);

    /// <summary>Turns the target off when any of it is on, and on otherwise.</summary>
    public Task ToggleAsync(string? target) => this.SetAsync(target, new LightCommand { On = this.IsOn(target) != true });

    /// <summary>Brighter or dimmer by <paramref name="step"/> (0..1), from the target's brightness now; turned on if it's off.</summary>
    public Task StepAsync(string? target, double step)
    {
        var now = this.Brightness(target) ?? 0;
        var next = Math.Clamp(now + step, 0.01, 1);
        return this.SetAsync(target, LightCommand.Dim(next));
    }

    /// <summary>
    /// Recalls a scene by its key (<see cref="LightScene.Key"/>), then reads the lights again once the bridge has had a
    /// moment to set them, so keys and the phone show what the scene did. Throws when the scene's provider isn't there.
    /// </summary>
    public async Task RecallSceneAsync(string scene)
    {
        if (scene.StartsWith(HueLightProvider.ProviderId + ":", StringComparison.Ordinal) && this.hue.IsConfigured)
            await this.hue.RecallSceneAsync(scene[(HueLightProvider.ProviderId.Length + 1)..]).ConfigureAwait(true);
        else if (scene.StartsWith(SampleLightProvider.ProviderId + ":", StringComparison.Ordinal) && this.samples != null)
            await this.samples.RecallAsync(scene[(SampleLightProvider.ProviderId.Length + 1)..]).ConfigureAwait(true);
        else
            throw new InvalidOperationException(this.l.HueNotPaired);
        // The bridge fades to a scene over 400 ms.
        await Task.Delay(TimeSpan.FromMilliseconds(600), this.time).ConfigureAwait(true);
        await this.ReadNowAsync().ConfigureAwait(true);
    }

    /// <summary>Sends one light a command, and keeps what it's doing now; the reason it failed, or null.</summary>
    async Task<string?> SendAsync(Light light, LightCommand command)
    {
        try
        {
            var taken = ForLight(light, command);
            await this.ProviderOf(light).SetAsync(light, taken).ConfigureAwait(false);
            var before = this.StateOf(light) ?? new LightState(false, 1);
            this.states[light.Key] = Apply(before, taken);
            return null;
        }
        catch (Exception ex) when (IsLightProblem(ex))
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

    /// <summary>
    /// A command as the light takes it: a colour on a light without one is left out (each provider leaves it out too), so
    /// what's kept of the light doesn't say it's showing a colour it can't.
    /// </summary>
    internal static LightCommand ForLight(Light light, LightCommand command)
    {
        if (command.Color != null && !light.Supports(LightCapabilities.Color))
            return command with { Color = null, ColorTemperatureKelvin = null };
        // A white the light can't show is the nearest it can, so what's kept of it is what it shows.
        if (command.Color == null && command.ColorTemperatureKelvin is { } kelvin && LightRange.Clamp(light, kelvin) != kelvin)
            return command with { ColorTemperatureKelvin = LightRange.Clamp(light, kelvin) };
        return command;
    }

    /// <summary>What a light that can't be reached, or won't take a command, throws: said and carried on from, never a crash.</summary>
    static bool IsLightProblem(Exception ex) => ex is HueException or GoveeException or HttpRequestException or InvalidOperationException
        or TaskCanceledException or System.Net.Sockets.SocketException or System.Text.Json.JsonException or IOException or UnauthorizedAccessException;

    ILightProvider ProviderOf(Light light) => light.ProviderId switch
    {
        HueLightProvider.ProviderId when this.hue.IsConfigured => this.hue,
        HueLightProvider.ProviderId => throw new InvalidOperationException(this.l.HueNotPaired),
        GoveeLightProvider.ProviderId when this.settings.LightsGoveeOn => this.govee,
        GoveeLightProvider.ProviderId => throw new InvalidOperationException(this.l.GoveeOff),
        ElgatoLightProvider.ProviderId when this.settings.LightsElgatoOn => this.elgato,
        ElgatoLightProvider.ProviderId => throw new InvalidOperationException(this.l.ElgatoOff),
        LitraLightProvider.ProviderId when this.settings.LightsLitraOn && this.litra.IsConfigured => this.litra,
        LitraLightProvider.ProviderId => throw new InvalidOperationException(this.l.LitraOff),
        SampleLightProvider.ProviderId when this.samples != null => this.samples,
        _ => throw new InvalidOperationException(this.l.NoLights)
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
        this.scenes = this.scenes.Where(s => !s.Key.StartsWith(HueLightProvider.ProviderId + ":", StringComparison.Ordinal)).ToList();
        this.settings.LightsKnown = Found(this.lights.Where(l => l.ProviderId != HueLightProvider.ProviderId));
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
    /// Looks for lights: the paired bridge's, Govee's and Elgato's on the network and Litras on USB, all at once. A provider
    /// that fails keeps the lights it had, so a bridge that's off for a moment doesn't take every key's light with it.
    /// </summary>
    public async Task SearchAsync()
    {
        if (this.IsSearching)
            return;
        this.IsSearching = true;
        this.Raise();
        try
        {
            var hueFinding = this.FindAsync(this.hue, this.hue.IsConfigured, p => this.HueProblem = p);
            var goveeFinding = this.FindAsync(this.govee, this.settings.LightsGoveeOn, p => this.GoveeProblem = p);
            var elgatoFinding = this.FindAsync(this.elgato, this.settings.LightsElgatoOn, p => this.ElgatoProblem = p);
            var litraFinding = this.FindAsync(this.litra, this.settings.LightsLitraOn && this.litra.IsConfigured, p => this.LitraProblem = p);
            await Task.WhenAll(hueFinding, goveeFinding, elgatoFinding, litraFinding).ConfigureAwait(true);
            var found = (hueFinding.Result ?? this.Kept(HueLightProvider.ProviderId, this.hue.IsConfigured))
                .Concat(goveeFinding.Result ?? this.Kept(GoveeLightProvider.ProviderId, this.settings.LightsGoveeOn))
                .Concat(elgatoFinding.Result ?? this.Kept(ElgatoLightProvider.ProviderId, this.settings.LightsElgatoOn))
                .Concat(litraFinding.Result ?? this.Kept(LitraLightProvider.ProviderId, this.settings.LightsLitraOn))
                .DistinctBy(l => l.Key)
                .ToList();
            this.settings.LightsKnown = found;
            this.lights = this.WithSamples(found);
            this.govee.Remember(found);
            this.statesRead = DateTimeOffset.MinValue;
            await this.ReadStatesAsync(CancellationToken.None).ConfigureAwait(true);
            await this.ReadScenesAsync().ConfigureAwait(true);
        }
        finally
        {
            this.IsSearching = false;
            this.Raise();
        }
    }

    /// <summary>The lights a provider had, kept while it's on and its search failed.</summary>
    IEnumerable<Light> Kept(string providerId, bool on) => on ? this.lights.Where(l => l.ProviderId == providerId) : [];

    /// <summary>Elgato lights answering mDNS, each as "address:port": the first IPv4 address each gives.</summary>
    async Task<IReadOnlyList<string>> FindElgatoAsync(CancellationToken ct)
    {
        try
        {
            var services = await this.mdns!.BrowseOnce(ElgatoLightProvider.ServiceType, ElgatoListen, ct).ConfigureAwait(false);
            return services.Select(ElgatoAddress).OfType<string>().ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // No multicast here: lights typed in Settings are still asked.
            this.logger.LogInformation(ex, "Couldn't look for Elgato lights by mDNS");
            return [];
        }
    }

    /// <summary>A found light's "address:port", or null while it's unresolved or has no IPv4 address.</summary>
    internal static string? ElgatoAddress(MdnsService service)
    {
        var address = service.Addresses.FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !System.Net.IPAddress.IsLoopback(a));
        return address == null ? null : $"{address}:{(service.Port > 0 ? service.Port : ElgatoLightProvider.Port)}";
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
        catch (Exception ex) when (IsLightProblem(ex))
        {
            this.logger.LogWarning(ex, "Couldn't look for {Provider} lights", provider.DisplayName);
            problem(ex.Message);
            return null;
        }
    }

    /// <summary>
    /// Reads what every light is doing: Hue's in one request, Govee's one light at a time, Elgato's all at once; a Litra
    /// only says what was last sent to it, and whether it's still plugged in.
    /// </summary>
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

            var elgatoLights = this.settings.LightsElgatoOn ? this.lights.Where(l => l.ProviderId == ElgatoLightProvider.ProviderId).ToList() : [];
            var elgatoStates = await Task.WhenAll(elgatoLights.Select(l => this.elgato.CaptureAsync(l, ct))).ConfigureAwait(false);
            foreach (var snapshot in elgatoStates)
                this.states[snapshot.Light.Key] = snapshot.State;

            var litraLights = this.settings.LightsLitraOn ? this.lights.Where(l => l.ProviderId == LitraLightProvider.ProviderId).ToList() : [];
            foreach (var (light, state) in litraLights.Select(l => (l, this.litra.StateOf(l))).Where(s => s.Item2 != null))
                this.states[light.Key] = state!;

            var sampleLights = this.samples?.Lights ?? [];
            foreach (var (light, state) in sampleLights.Select(l => (l, this.samples!.StateOf(l))).Where(s => s.Item2 != null))
                this.states[light.Key] = state!;
            this.statesRead = this.time.GetUtcNow();
        }
        catch (Exception ex) when (IsLightProblem(ex))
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

    /// <summary>The paired bridge from settings and secrets, Govee's addresses and key, and Elgato's addresses.</summary>
    void Configure()
    {
        var key = this.secrets.Get(HueKeySecret);
        this.hue.Connection = this.settings.LightsHueBridge is { } bridge && key != null ? new HueBridgeConnection(bridge, key) : null;
        this.govee.Options.ManualAddresses = this.settings.LightsGoveeAddresses.ToList();
        this.govee.Options.ApiKey = this.secrets.Get(GoveeApiKeySecret);
        this.elgato.ManualAddresses = this.settings.LightsElgatoAddresses.ToList();
    }

    public Task StartAsync(CancellationToken ct)
    {
        this.govee.Remember(this.lights);
        // Litras plugged in now, then what the lights are doing, so keys start right; nothing at all when no light was
        // ever found and no Litra is plugged in.
        _ = this.StartReadingAsync();
        return Task.CompletedTask;
    }

    async Task StartReadingAsync()
    {
        await this.NoticeLitrasAsync().ConfigureAwait(true);
        await this.ReadStatesAsync(CancellationToken.None).ConfigureAwait(true);
        await this.ReadScenesAsync().ConfigureAwait(true);
    }

    /// <summary>
    /// The scenes set up in the Hue app (and the sample lights' made-up ones), kept as they were when the bridge can't be
    /// reached. Nothing without a paired bridge or sample lights.
    /// </summary>
    async Task ReadScenesAsync()
    {
        IReadOnlyList<LightScene> hueScenes = this.scenes.Where(s => s.Key.StartsWith(HueLightProvider.ProviderId + ":", StringComparison.Ordinal)).ToList();
        if (this.hue.IsConfigured)
        {
            try
            {
                var read = await this.hue.GetScenesAsync().ConfigureAwait(true);
                hueScenes = read.Select(s => new LightScene($"{HueLightProvider.ProviderId}:{s.Id}", s.Name, s.Room)).ToList();
            }
            catch (Exception ex) when (IsLightProblem(ex))
            {
                this.logger.LogInformation(ex, "Couldn't read the Hue scenes");
            }
        }
        else
        {
            hueScenes = [];
        }
        var sampleScenes = this.samples?.Scenes.Select(s => new LightScene($"{SampleLightProvider.ProviderId}:{s.Id}", s.Name, s.Room)) ?? [];
        var scenes = hueScenes.Concat(sampleScenes).ToList();
        if (scenes.SequenceEqual(this.scenes))
            return;
        this.scenes = scenes;
        this.Raise();
    }

    /// <summary>
    /// Reads what every light is doing now, for the phone's Lights page as it opens and while it's open; the scenes too
    /// when <paramref name="scenes"/> (as it opens: they change only in the Hue app).
    /// </summary>
    public async Task ReadAsync(bool scenes)
    {
        await this.ReadNowAsync().ConfigureAwait(true);
        if (scenes)
            await this.ReadScenesAsync().ConfigureAwait(true);
    }

    /// <summary>
    /// Adds made-up lights in three rooms, with a scene for each, for this session only (never saved with the lights
    /// found): for seeing the Lights page and the keys without real lights. A debug build's DevFlow action, and the tests.
    /// </summary>
    public async Task ShowSamplesAsync()
    {
        this.samples ??= new SampleLightProvider();
        this.lights = this.WithSamples(this.lights);
        await this.ReadNowAsync().ConfigureAwait(true);
        await this.ReadScenesAsync().ConfigureAwait(true);
        this.Raise();
    }

    /// <summary>The lights found, with the sample lights after them while there are any.</summary>
    IReadOnlyList<Light> WithSamples(IEnumerable<Light> found)
        => [.. found.Where(l => l.ProviderId != SampleLightProvider.ProviderId), .. this.samples?.Lights ?? []];

    /// <summary>Lights to save as found: never the sample lights.</summary>
    static List<Light> Found(IEnumerable<Light> lights) => lights.Where(l => l.ProviderId != SampleLightProvider.ProviderId).ToList();

    public async Task RefreshAsync(CancellationToken ct)
    {
        if (this.time.GetUtcNow() - this.statesRead < StatesEvery)
            return;
        await this.NoticeLitrasAsync().ConfigureAwait(true);
        await this.ReadStatesAsync(ct).ConfigureAwait(true);
    }

    /// <summary>
    /// Reads what every light is doing now rather than waiting for the next 30 seconds, Litras plugged in since included:
    /// for presentation mode, which writes down what it'll put back.
    /// </summary>
    public async Task ReadNowAsync()
    {
        this.statesRead = DateTimeOffset.MinValue;
        await this.NoticeLitrasAsync().ConfigureAwait(true);
        await this.ReadStatesAsync(CancellationToken.None).ConfigureAwait(true);
    }

    /// <summary>
    /// Litras plugged in or out since the last look, taken into the lights without a search: listing USB devices is
    /// quick and stays on this computer, unlike a search of the network. Nothing when Litra is off or this head can't.
    /// </summary>
    internal async Task NoticeLitrasAsync()
    {
        if (!this.settings.LightsLitraOn || !this.litra.IsConfigured || this.IsSearching)
            return;
        try
        {
            var plugged = await Task.Run(() => this.litra.GetLightsAsync()).ConfigureAwait(true);
            var had = this.lights.Where(l => l.ProviderId == LitraLightProvider.ProviderId).ToList();
            if (plugged.Select(l => l.Key).Order().SequenceEqual(had.Select(l => l.Key).Order()))
                return;
            var lights = this.lights.Where(l => l.ProviderId != LitraLightProvider.ProviderId).Concat(plugged).ToList();
            this.settings.LightsKnown = Found(lights);
            this.lights = this.WithSamples(lights);
            this.LitraProblem = null;
            this.Raise();
        }
        catch (Exception ex) when (IsLightProblem(ex))
        {
            this.logger.LogInformation(ex, "Couldn't look for Litra lights");
        }
    }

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
