using System.Globalization;
using Notcho.Lighting;
using Notcho.Services;
using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// Hue, Govee, Elgato and Litra lights on the deck. Keys turn a light, a room or every light on, off or over, brighter, dimmer, a colour
/// or a white, each key naming its lights; and there's a brightness dial and a warmth dial for every target, since a dial
/// has no settings of its own. Ids are saved in deck layouts: never renamed (a dial's carries its target's key).
/// </summary>
sealed class LightsDeckActions : IDeckActionSource
{
    const string DialPrefix = "dial.lights.";
    const string WarmthPrefix = "dial.lightswarmth.";
    const int WarmthMinimum = 2200;
    const int WarmthMaximum = 6500;

    readonly LightsService lights;
    readonly LightsDeckActionsLocalized l;
    readonly IReadOnlyList<DeckAction> actions;
    (IReadOnlyList<Light> For, IReadOnlyList<DeckDialAction> Dials) dials = ([], []);
    /// <summary>The white each warmth dial last set, for when its lights are on a colour (or off) and don't say.</summary>
    readonly Dictionary<string, double> warmthSet = [];

    public LightsDeckActions(LightsService lights, LightsDeckActionsLocalized l)
    {
        this.lights = lights;
        this.l = l;
        this.actions = this.Build().ToList();
        lights.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>After the deck's own and the live keys, before Presentation's.</summary>
    public int Order => 84;

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;

    /// <summary>A brightness and a warmth dial per target, built again only when the lights found change.</summary>
    public IEnumerable<DeckDialAction> Dials
    {
        get
        {
            var known = this.lights.Lights;
            if (!ReferenceEquals(this.dials.For, known))
                this.dials = (known, this.BuildDials().ToList());
            return this.dials.Dials;
        }
    }

    bool HasLights() => this.lights.Lights.Count > 0;

    /// <summary>Which lights a key changes: every light, a room, or one light.</summary>
    DeckParameter Target() => new("target", this.l.Lights, DeckParameterKind.Choice, LightsService.All)
    {
        Choices = () => this.lights.Targets(this.l.AllLights).Select(t => new DeckChoice(t.Key, t.Name)).ToList()
    };

    DeckParameter BrightnessParameter() => new("brightness", this.l.Brightness, DeckParameterKind.Number, "100", "%", 1, 100);

    string TargetOf(Deck.DeckKey key) => key.Parameter("target") ?? LightsService.All;

    string Describe(Deck.DeckKey key) => this.lights.NameOf(this.TargetOf(key), this.l.AllLights) ?? this.l.Lights;

    IEnumerable<DeckAction> Build()
    {
        var group = this.l.GroupLights;
        yield return new DeckAction
        {
            Id = "lights.toggle", Name = this.l.ToggleLights, Group = group, Look = Look("lightbulb", "lightbulb", Yellow, stateful: true),
            Parameters = [this.Target()], Available = this.HasLights,
            Run = (k, _) => this.lights.ToggleAsync(this.TargetOf(k)),
            State = k => new DeckActionState(this.lights.IsOn(this.TargetOf(k)) == true),
            Describe = this.Describe
        };
        yield return new DeckAction
        {
            Id = "lights.on", Name = this.l.LightsOn, Group = group, Look = Look("lightbulb", null, Yellow),
            Parameters = [this.Target()], Available = this.HasLights,
            Run = (k, _) => this.lights.SetAsync(this.TargetOf(k), new LightCommand { On = true }),
            Describe = k => this.l.OnFormat(this.Describe(k))
        };
        yield return new DeckAction
        {
            Id = "lights.off", Name = this.l.LightsOff, Group = group, Look = Look("power"),
            Parameters = [this.Target()], Available = this.HasLights,
            Run = (k, _) => this.lights.SetAsync(this.TargetOf(k), LightCommand.Off()),
            Describe = k => this.l.OffFormat(this.Describe(k))
        };
        DeckParameter color = new("color", this.l.Colour, DeckParameterKind.Choice, "#FF8000") { Choices = this.Colours };
        yield return new DeckAction
        {
            Id = "lights.color", Name = this.l.LightsColour, Group = group, Look = Look("palette", null, Orange),
            Parameters = [this.Target(), color, this.BrightnessParameter()], Available = this.HasLights,
            Run = (k, _) =>
            {
                var rgb = RgbColor.TryFromHex(k.Parameter("color") ?? "#FF8000", out var c) ? c : RgbColor.White;
                return this.lights.SetAsync(this.TargetOf(k), LightCommand.Rgb(rgb, this.Percent(k, "lights.color")));
            },
            Describe = k => this.Colours().FirstOrDefault(c => c.Value == (k.Parameter("color") ?? "#FF8000"))?.Title ?? this.l.Colour
        };
        DeckParameter warmth = new("kelvin", this.l.White, DeckParameterKind.Choice, "4000") { Choices = this.Whites };
        yield return new DeckAction
        {
            Id = "lights.white", Name = this.l.LightsWhite, Group = group, Look = Look("sun", null, Yellow),
            Parameters = [this.Target(), warmth, this.BrightnessParameter()], Available = this.HasLights,
            Run = (k, _) =>
            {
                var kelvin = Int32.TryParse(k.Parameter("kelvin"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 4000;
                return this.lights.SetAsync(this.TargetOf(k), LightCommand.White(kelvin, this.Percent(k, "lights.white")));
            },
            Describe = k => this.Whites().FirstOrDefault(c => c.Value == (k.Parameter("kelvin") ?? "4000"))?.Title ?? this.l.White
        };
        DeckParameter step = new("step", this.l.Step, DeckParameterKind.Number, "20", "%", 1, 100);
        yield return new DeckAction
        {
            Id = "lights.brighter", Name = this.l.LightsBrighter, Group = group, Look = Look("plus"),
            Parameters = [this.Target(), step], Available = this.HasLights,
            Run = (k, _) => this.lights.StepAsync(this.TargetOf(k), this.Number(k, "lights.brighter", "step") / 100),
            Describe = _ => this.l.Brighter
        };
        yield return new DeckAction
        {
            Id = "lights.dimmer", Name = this.l.LightsDimmer, Group = group, Look = Look("minus"),
            Parameters = [this.Target(), step], Available = this.HasLights,
            Run = (k, _) => this.lights.StepAsync(this.TargetOf(k), -this.Number(k, "lights.dimmer", "step") / 100),
            Describe = _ => this.l.Dimmer
        };
    }

    double Number(Deck.DeckKey key, string actionId, string name) => this.actions.First(a => a.Id == actionId).Number(key, name);

    double Percent(Deck.DeckKey key, string actionId) => this.Number(key, actionId, "brightness") / 100;

    IReadOnlyList<DeckChoice> Colours() =>
    [
        new("#FF0000", this.l.Red), new("#FF8000", this.l.Orange), new("#FFD000", this.l.Yellow), new("#00FF40", this.l.Green),
        new("#00E0FF", this.l.Cyan), new("#0040FF", this.l.Blue), new("#8000FF", this.l.Purple), new("#FF40A0", this.l.Pink)
    ];

    IReadOnlyList<DeckChoice> Whites() =>
    [
        new("2700", this.l.Warm), new("4000", this.l.Neutral), new("5000", this.l.Daylight), new("6500", this.l.Cool)
    ];

    IEnumerable<DeckDialAction> BuildDials()
    {
        foreach (var target in this.lights.Targets(this.l.AllLights))
        {
            var key = target.Key;
            yield return new DeckDialAction
            {
                Id = DialPrefix + key, Name = this.l.BrightnessFormat(target.Name), Look = Look("lightbulb", "lightbulb", Yellow, stateful: true),
                Available = () => this.lights.Resolve(key).Count > 0,
                Minimum = () => 0, Maximum = () => 100, DefaultStep = 5,
                // Off reads as nought, so turning the dial up turns them on.
                Value = () => Math.Round((this.lights.Brightness(key) ?? 0) * 100),
                Format = v => v <= 0 ? this.l.Off : $"{v:0}%",
                Set = v => v <= 0 ? this.lights.SetAsync(key, LightCommand.Off()) : this.lights.SetAsync(key, LightCommand.Dim(v / 100)),
                IsActive = () => this.lights.IsOn(key) == true,
                Press = () => this.lights.ToggleAsync(key)
            };

            // Warmth only where a light can take a white or a colour.
            var tinted = this.lights.Resolve(key).Any(x => x.Supports(LightCapabilities.ColorTemperature) || x.Supports(LightCapabilities.Color));
            if (tinted)
            {
                yield return new DeckDialAction
                {
                    Id = WarmthPrefix + key, Name = this.l.WarmthFormat(target.Name), Look = Look("sun", "sun", Orange, stateful: true),
                    Available = () => this.lights.Resolve(key).Count > 0,
                    Minimum = () => WarmthMinimum, Maximum = () => WarmthMaximum, DefaultStep = 100,
                    Value = () => this.lights.Kelvin(key) ?? this.warmthSet.GetValueOrDefault(key, 4000),
                    Format = v => $"{v:0} K",
                    Set = v =>
                    {
                        this.warmthSet[key] = v;
                        return this.lights.SetAsync(key, LightCommand.White((int)v, this.lights.Brightness(key) ?? 1));
                    },
                    IsActive = () => this.lights.IsOn(key) == true,
                    Press = () => this.lights.ToggleAsync(key)
                };
            }
        }
    }
}
