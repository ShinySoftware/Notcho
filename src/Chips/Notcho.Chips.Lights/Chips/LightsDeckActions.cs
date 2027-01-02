using System.Globalization;
using Notcho.Deck;
using Notcho.Lighting;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// Hue, Govee, Elgato and Litra lights on the deck. Keys turn a light, a room or every light on, off or over, brighter, dimmer, any
/// colour or any white, set a light scene (a look of its own: a colour or a white at a brightness, or off, faded to), or
/// recall a scene from the Hue app, each key naming its lights; and there's a brightness, a warmth and a colour dial for
/// every target, since a dial has no settings of its own. Ids are saved in deck layouts: never renamed (a dial's carries
/// its target's key). Keys saved before any colour or white could be typed ("#FF8000", "4000") are the same values now.
/// </summary>
sealed class LightsDeckActions : IDeckActionSource
{
    const string DialPrefix = "dial.lights.";
    const string WarmthPrefix = "dial.lightswarmth.";
    const string HuePrefix = "dial.lightshue.";
    const int WarmthMinimum = 2200;
    const int WarmthMaximum = 6500;
    internal const string DefaultColour = "#FF8000";
    internal const string DefaultKelvin = "4000";
    internal const int KelvinMinimum = 2000;
    internal const int KelvinMaximum = 6500;

    /// <summary>What a light scene key sets: one of these, stored in its <c>look</c>.</summary>
    internal const string LookWhite = "white";
    internal const string LookColour = "color";
    internal const string LookBrightness = "dim";
    internal const string LookOff = "off";

    readonly LightsService lights;
    readonly LightsMusicSync music;
    readonly LightsDeckActionsLocalized l;
    readonly IReadOnlyList<DeckAction> actions;
    (IReadOnlyList<Light> For, IReadOnlyList<DeckDialAction> Dials) dials = ([], []);
    /// <summary>The white each warmth dial last set, for when its lights are on a colour (or off) and don't say.</summary>
    readonly Dictionary<string, double> warmthSet = [];
    /// <summary>The hue each colour dial last set, for when its lights are on a white (or off) and don't say.</summary>
    readonly Dictionary<string, double> hueSet = [];

    public LightsDeckActions(LightsService lights, LightsMusicSync music, LightsDeckActionsLocalized l)
    {
        this.lights = lights;
        this.music = music;
        this.l = l;
        this.actions = this.Build().ToList();
        lights.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        music.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>After the deck's own and the live keys, before Presentation's.</summary>
    public int Order => 84;

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;

    /// <summary>A brightness, a warmth and a colour dial per target, built again only when the lights found change.</summary>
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
        yield return new DeckAction
        {
            Id = "lights.color", Name = this.l.LightsColour, Group = group, Look = Look("droplet", null, Orange),
            Parameters = [this.Target(), this.ColourParameter(), this.BrightnessParameter()], Available = this.HasLights,
            Run = (k, _) => this.lights.SetAsync(this.TargetOf(k), LightCommand.Rgb(ColourOf(k), this.Percent(k, "lights.color"))),
            Describe = this.DescribeColour
        };
        yield return new DeckAction
        {
            Id = "lights.white", Name = this.l.LightsWhite, Group = group, Look = Look("sun", null, Yellow),
            Parameters = [this.Target(), this.KelvinParameter(), this.BrightnessParameter()], Available = this.HasLights,
            Run = (k, _) => this.lights.SetAsync(this.TargetOf(k), LightCommand.White(KelvinOf(k), this.Percent(k, "lights.white"))),
            Describe = this.DescribeWhite
        };
        DeckParameter look = new("look", this.l.SetTo, DeckParameterKind.Choice, LookWhite)
        {
            Choices = () => [new(LookWhite, this.l.AWhite), new(LookColour, this.l.AColour), new(LookBrightness, this.l.BrightnessOnly), new(LookOff, this.l.Off)]
        };
        DeckParameter fade = new("fade", this.l.Fade, DeckParameterKind.Number, "0", "s", 0, 60);
        yield return new DeckAction
        {
            Id = "lights.scene", Name = this.l.LightScene, Group = group, Look = Look("star", "lightbulb", Yellow),
            Parameters = [this.Target(), look, this.ColourParameter(), this.KelvinParameter(), this.BrightnessParameter(), fade], Available = this.HasLights,
            Run = (k, _) => this.lights.SetAsync(this.TargetOf(k), this.SceneCommand(k)),
            Describe = this.Describe
        };
        DeckParameter scene = new("scene", this.l.Scene, DeckParameterKind.Choice)
        {
            Choices = () => this.lights.Scenes.Select(s => new DeckChoice(s.Key, s.Room is { } room ? $"{room} · {s.Name}" : s.Name)).ToList()
        };
        yield return new DeckAction
        {
            Id = "lights.huescene", Name = this.l.HueScene, Group = group, Look = Look("star", null, Orange),
            Parameters = [scene], Available = () => this.lights.Scenes.Count > 0 || this.lights.HueBridge != null,
            Run = (k, _) => k.Parameter("scene") is { Length: > 0 } chosen ? this.lights.RecallSceneAsync(chosen) : Task.CompletedTask,
            Describe = k => this.lights.Scenes.FirstOrDefault(s => s.Key == k.Parameter("scene"))?.Name ?? this.l.HueScene
        };
        DeckParameter step = new("step", this.l.Step, DeckParameterKind.Number, "20", "%", 1, 100);
        yield return new DeckAction
        {
            Id = "lights.brighter", Name = this.l.LightsBrighter, Group = group, Look = Look("sun"),
            Parameters = [this.Target(), step], Available = this.HasLights,
            Run = (k, _) => this.lights.StepAsync(this.TargetOf(k), this.Number(k, "lights.brighter", "step") / 100),
            Describe = _ => this.l.Brighter
        };
        yield return new DeckAction
        {
            Id = "lights.dimmer", Name = this.l.LightsDimmer, Group = group, Look = Look("moon"),
            Parameters = [this.Target(), step], Available = this.HasLights,
            Run = (k, _) => this.lights.StepAsync(this.TargetOf(k), -this.Number(k, "lights.dimmer", "step") / 100),
            Describe = _ => this.l.Dimmer
        };
        yield return new DeckAction
        {
            Id = "lights.music", Name = this.l.LightsMusic, Group = group, Look = Look("music", "music", "#FF375F", stateful: true),
            Parameters = [this.Target()], Available = () => this.music.CanSync,
            Run = (k, _) => this.ToggleMusicAsync(this.TargetOf(k)),
            State = _ => new DeckActionState(this.music.IsOn),
            Button = _ => new ActionButton("music.note", Ui.Pink),
            Describe = k => this.l.MusicFormat(this.Describe(k))
        };
    }

    /// <summary>The lights following the music started or stopped; what kept it from starting is the key's error.</summary>
    async Task ToggleMusicAsync(string target)
    {
        await this.music.ToggleAsync(target);
        if (!this.music.IsOn && this.music.Problem is { } problem)
            throw new InvalidOperationException(problem);
    }

    /// <summary>Any colour, with the eight named ones as swatches; keys saved with one of them before keep it.</summary>
    DeckParameter ColourParameter() => new("color", this.l.Colour, DeckParameterKind.Colour, DefaultColour) { Choices = this.Colours };

    /// <summary>Any white from 2000 K to 6500 K, with the four named ones to pick; keys saved with one of them before keep it.</summary>
    DeckParameter KelvinParameter() => new("kelvin", this.l.White, DeckParameterKind.Number, DefaultKelvin, "K", KelvinMinimum, KelvinMaximum) { Choices = this.Whites };

    /// <summary>A key's colour: what it stores (#RRGGBB, or the three-digit kind), else the default orange.</summary>
    internal static RgbColor ColourOf(Deck.DeckKey key)
        => RgbColor.TryFromHex(Notcho.Deck.KeyFaces.NormalizeColor(key.Parameter("color")), out var colour) ? colour : RgbColor.FromHex(DefaultColour);

    /// <summary>A key's white, in kelvin: what it stores, kept to the range and to the nearest 100 K, else 4000 K.</summary>
    internal static int KelvinOf(Deck.DeckKey key)
    {
        var kelvin = Double.TryParse(key.Parameter("kelvin"), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && Double.IsFinite(n) ? n : Int32.Parse(DefaultKelvin, CultureInfo.InvariantCulture);
        return (int)Math.Round(Math.Clamp(kelvin, KelvinMinimum, KelvinMaximum) / 100, MidpointRounding.AwayFromZero) * 100;
    }

    /// <summary>What a light scene key sets: a white or a colour at its brightness, the brightness alone, or off, faded to.</summary>
    internal LightCommand SceneCommand(Deck.DeckKey key)
    {
        var fade = TimeSpan.FromSeconds(this.Number(key, "lights.scene", "fade"));
        var brightness = this.Percent(key, "lights.scene");
        return (key.Parameter("look") ?? LookWhite) switch
        {
            LookColour => LightCommand.Rgb(ColourOf(key), brightness, fade),
            LookBrightness => LightCommand.Dim(brightness, fade),
            LookOff => LightCommand.Off(fade),
            _ => LightCommand.White(KelvinOf(key), brightness, fade)
        };
    }

    string DescribeColour(Deck.DeckKey key)
    {
        var hex = ColourOf(key).ToHex();
        return this.Colours().FirstOrDefault(c => String.Equals(c.Value, hex, StringComparison.OrdinalIgnoreCase))?.Title ?? hex;
    }

    string DescribeWhite(Deck.DeckKey key)
    {
        var kelvin = KelvinOf(key).ToString(CultureInfo.InvariantCulture);
        return this.Whites().FirstOrDefault(c => c.Value == kelvin)?.Title ?? $"{kelvin} K";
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

            // A colour, round the wheel at full saturation, only where a light takes one.
            var coloured = this.lights.Resolve(key).Any(x => x.Supports(LightCapabilities.Color));
            if (coloured)
            {
                yield return new DeckDialAction
                {
                    Id = HuePrefix + key, Name = this.l.ColourFormat(target.Name), Look = Look("droplet", "droplet", Orange, stateful: true),
                    Available = () => this.lights.Resolve(key).Count > 0,
                    Minimum = () => 0, Maximum = () => 359, DefaultStep = 10,
                    Value = () => this.lights.Colour(key) is { } colour && LightColours.HueSaturation(colour.ToHex()) is { Saturation: > 0 } read
                        ? Math.Round(read.Hue)
                        : this.hueSet.GetValueOrDefault(key, 30),
                    Format = v => $"{v:0}°",
                    Set = v =>
                    {
                        this.hueSet[key] = v;
                        return this.lights.SetAsync(key, LightCommand.Rgb(RgbColor.FromHex(LightColours.FromHueSaturation(v, 1)), this.lights.Brightness(key) ?? 1));
                    },
                    IsActive = () => this.lights.IsOn(key) == true,
                    Press = () => this.lights.ToggleAsync(key)
                };
            }
        }
    }
}
