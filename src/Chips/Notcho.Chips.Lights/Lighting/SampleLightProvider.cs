namespace Notcho.Lighting;

/// <summary>
/// Made-up lights that only live in memory, for seeing the Lights page and the keys without a Hue bridge or a Govee strip:
/// a debug build's DevFlow action and the tests add them to <see cref="Services.LightsService"/> for the session. They're
/// never saved with the lights found, and they go when Notcho quits.
/// </summary>
public sealed class SampleLightProvider : ILightProvider
{
    public const string ProviderId = "sample";

    const LightCapabilities Dimmable = LightCapabilities.OnOff | LightCapabilities.Brightness | LightCapabilities.Transitions;
    const LightCapabilities Everything = Dimmable | LightCapabilities.Color | LightCapabilities.ColorTemperature;

    readonly Lock gate = new();
    readonly Dictionary<string, LightState> states;

    public SampleLightProvider()
    {
        this.Lights =
        [
            new Light(ProviderId, "floor", "Floor lamp", Everything, "Hue Signe", "Living room"),
            new Light(ProviderId, "tv", "TV strip", Dimmable | LightCapabilities.Color, "Govee H6159", "Living room"),
            new Light(ProviderId, "key", "Key Light", Dimmable | LightCapabilities.ColorTemperature, "Elgato Key Light", "Office"),
            new Light(ProviderId, "desk", "Desk lamp", Dimmable, "Hue White", "Office"),
            new Light(ProviderId, "bedside", "Bedside", Everything, "Hue Go", "Bedroom"),
            new Light(ProviderId, "glow", "Litra Glow", Dimmable | LightCapabilities.ColorTemperature, "Litra Glow")
        ];
        this.states = new Dictionary<string, LightState>
        {
            ["floor"] = new(true, 0.7, new RgbColor(255, 140, 60)),
            ["tv"] = new(true, 0.45, new RgbColor(60, 90, 255)),
            ["key"] = new(true, 0.8, null, 4800),
            ["desk"] = new(false, 0.6),
            ["bedside"] = new(false, 0.3, null, 2700),
            ["glow"] = new(true, 0.5, null, 5000)
        };
        this.Scenes =
        [
            new SampleScene("relax", "Relax", "Living room", LightCommand.White(2700, 0.55)),
            new SampleScene("movie", "Movie night", "Living room", LightCommand.Rgb(new RgbColor(120, 40, 255), 0.2)),
            new SampleScene("focus", "Concentrate", "Office", LightCommand.White(5500, 1)),
            new SampleScene("night", "Nightlight", "Bedroom", LightCommand.Rgb(new RgbColor(255, 90, 20), 0.05))
        ];
    }

    public string Id => ProviderId;

    public string DisplayName => "Sample";

    public bool IsConfigured => true;

    /// <summary>The made-up lights, in rooms, with one in none.</summary>
    public IReadOnlyList<Light> Lights { get; }

    /// <summary>A scene per room, as Hue's would be.</summary>
    public IReadOnlyList<SampleScene> Scenes { get; }

    public Task<IReadOnlyList<Light>> GetLightsAsync(CancellationToken ct = default) => Task.FromResult(this.Lights);

    /// <summary>What a made-up light is showing now.</summary>
    public LightState? StateOf(Light light)
    {
        lock (this.gate)
            return this.states.GetValueOrDefault(light.Id);
    }

    public Task SetAsync(Light light, LightCommand command, CancellationToken ct = default)
    {
        lock (this.gate)
        {
            var before = this.states.GetValueOrDefault(light.Id) ?? new LightState(false, 1);
            this.states[light.Id] = Services.LightsService.Apply(before, Services.LightsService.ForLight(light, command));
        }
        return Task.CompletedTask;
    }

    /// <summary>Sets each light of a scene's room as the scene has it.</summary>
    public async Task RecallAsync(string sceneId)
    {
        var scene = this.Scenes.FirstOrDefault(s => s.Id == sceneId) ?? throw new InvalidOperationException($"No sample scene '{sceneId}'");
        foreach (var light in this.Lights.Where(l => l.Room == scene.Room))
            await this.SetAsync(light, scene.Command).ConfigureAwait(false);
    }

    public Task<LightSnapshot> CaptureAsync(Light light, CancellationToken ct = default)
        => Task.FromResult(new LightSnapshot(light, this.StateOf(light) ?? new LightState(false, 1), null, DateTimeOffset.UtcNow));

    public Task RestoreAsync(LightSnapshot snapshot, CancellationToken ct = default)
    {
        lock (this.gate)
            this.states[snapshot.Light.Id] = snapshot.State;
        return Task.CompletedTask;
    }
}

/// <summary>A made-up scene: what it sets each light of its room to.</summary>
public sealed record SampleScene(string Id, string Name, string Room, LightCommand Command);
