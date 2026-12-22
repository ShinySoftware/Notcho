using System.Globalization;
using System.Text.Json.Serialization;
using Shiny.UniversalHubs;

namespace Notcho.Deck;

// The lights module's hub: the phone app's Lights page showing every light Notcho found (Hue, Govee, Elgato, Litra), by
// room, and setting them (on or off, brightness, a colour, a white). Every change, made from the phone or not (a key, a
// dial, presentation mode, the light's own app as the next read finds it), comes back as the whole view, so the phone
// only ever draws what the computer says.

/// <summary>
/// The computer's lights as a phone sees and sets them, at <c>/api/p/lights</c> (<see cref="LightsRoutes.Module"/>). The
/// phone joins once connected; from then it hears <see cref="Changed"/> with everything: on joining, and whenever a light
/// is found, gone, or changes.
/// </summary>
[UniversalHubContract]
public interface ILightsHub
{
    /// <summary>Start hearing the lights: how they are now comes at once, as <see cref="Changed"/>.</summary>
    Task Join();

    /// <summary>A command from the phone; one that doesn't check out (<see cref="LightsCommand.Checked"/>) is ignored.</summary>
    Task Do(LightsCommand command);

    /// <summary>
    /// A strip's value as it's dragged (<see cref="LightsAction.Brightness"/>, <see cref="LightsAction.White"/> or
    /// <see cref="LightsAction.Colour"/>): sent without waiting for an answer, and only the newest of each strip, by
    /// <paramref name="strip"/>, so a slow line jumps to where the finger is.
    /// </summary>
    /// <param name="strip">Which strip: its light and what it sets, as the page names it.</param>
    [HubDelivery(HubDelivery.Latest, Key = 0)]
    void Slide(string strip, LightsCommand command);

    /// <summary>Everything a phone shows. Only the newest matters: one still waiting for a slow phone is replaced by the next.</summary>
    [HubDelivery(HubDelivery.Latest)]
    event Action<LightsView> Changed;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(LightsView))]
[JsonSerializable(typeof(LightsCommand))]
public sealed partial class LightsJson : JsonSerializerContext;

/// <summary>Where the lights module lives.</summary>
public static class LightsRoutes
{
    /// <summary>The lights module's id (the Lights chip's), and its hub's name. Never renamed.</summary>
    public const string Module = "lights";

    /// <summary>The target that means every light, as the Deck's keys store it.</summary>
    public const string All = "all";

    /// <summary>The start of a room's target; the room's name follows.</summary>
    public const string RoomPrefix = "room:";
}

/// <summary>The commands, as the computer runs them.</summary>
public enum LightsAction
{
    /// <summary>Turn <see cref="LightsCommand.Target"/> on or off, by <see cref="LightsCommand.On"/>.</summary>
    Power,

    /// <summary>Set <see cref="LightsCommand.Target"/>'s brightness to <see cref="LightsCommand.Brightness"/> (turning it on).</summary>
    Brightness,

    /// <summary>Set <see cref="LightsCommand.Target"/> to <see cref="LightsCommand.Colour"/> (turning it on).</summary>
    Colour,

    /// <summary>Set <see cref="LightsCommand.Target"/> to the white <see cref="LightsCommand.Kelvin"/> (turning it on).</summary>
    White,

    /// <summary>Recall the scene whose key is <see cref="LightsCommand.Target"/> (a Hue scene, set up in the Hue app).</summary>
    Scene
}

/// <summary>One command from a phone.</summary>
/// <param name="Target">What it changes: <see cref="LightsRoutes.All"/>, a room (<see cref="LightsRoutes.RoomPrefix"/>) or a
/// light's key, as the view gave them; a scene's key for <see cref="LightsAction.Scene"/>.</param>
/// <param name="On">On or off, for <see cref="LightsAction.Power"/>: what to leave it at, not a toggle, so a press made on a
/// view that's out of date still does what it showed.</param>
/// <param name="Brightness">0.01..1, for <see cref="LightsAction.Brightness"/>.</param>
/// <param name="Colour">#RRGGBB, for <see cref="LightsAction.Colour"/>.</param>
/// <param name="Kelvin">A white, for <see cref="LightsAction.White"/>; the computer keeps it to each light's own range.</param>
public readonly record struct LightsCommand(LightsAction Action, string Target, bool On = false, double Brightness = 0, string? Colour = null, int Kelvin = 0)
{
    /// <summary>The longest target taken from a phone; a light's key is far shorter.</summary>
    public const int MaxTargetLength = 512;

    /// <summary>The dimmest a light is set from the phone: 1%, since nought is what off is for.</summary>
    public const double MinimumBrightness = 0.01;

    /// <summary>The whites a phone may ask for at all; each light's own range is narrower.</summary>
    public const int MinimumKelvin = 1000;

    /// <summary>The coolest white a phone may ask for.</summary>
    public const int MaximumKelvin = 10000;

    /// <summary>
    /// The command as the computer runs it: a brightness kept to 1%..100%, a colour as #RRGGBB, a white kept to what any
    /// light takes, and only what the action uses carried; null for an action it doesn't know, no target, a colour that
    /// isn't one, or a brightness that isn't a number. What comes off the wire is whatever the phone sent.
    /// </summary>
    public LightsCommand? Checked()
    {
        if (!Enum.IsDefined(this.Action) || String.IsNullOrEmpty(this.Target) || this.Target.Length > MaxTargetLength)
            return null;
        return this.Action switch
        {
            LightsAction.Power => new LightsCommand(this.Action, this.Target, On: this.On),
            LightsAction.Brightness when Double.IsFinite(this.Brightness) => new LightsCommand(this.Action, this.Target, Brightness: Math.Clamp(this.Brightness, MinimumBrightness, 1)),
            LightsAction.Colour when KeyFaces.NormalizeColor(this.Colour) is { } colour => new LightsCommand(this.Action, this.Target, Colour: colour),
            LightsAction.White => new LightsCommand(this.Action, this.Target, Kelvin: Math.Clamp(this.Kelvin, MinimumKelvin, MaximumKelvin)),
            LightsAction.Scene => new LightsCommand(this.Action, this.Target),
            _ => null
        };
    }
}

/// <summary>A light, a room or every light, as a phone sees it.</summary>
/// <param name="Key">What a command names it by: a light's key, a room's target, or <see cref="LightsRoutes.All"/>.</param>
/// <param name="Name">Its name; empty for every light, which the phone names in its own language.</param>
/// <param name="Room">The room it's in (a light), or the room it is (a room); null for every light, or a light in none.</param>
/// <param name="Kind">Whose light it is (Philips Hue, Govee, Elgato, Logitech Litra), for a light; null for a group.</param>
/// <param name="On">Any of it is on.</param>
/// <param name="Brightness">0..1: the brightness of what's on (averaged), or of what was last set when it's off.</param>
/// <param name="Colour">The colour it's showing, #RRGGBB; null when it's on a white or can't say.</param>
/// <param name="Kelvin">The white it's on; null when it's on a colour or can't say.</param>
/// <param name="Known">Its state was read or set at least once: until then the controls show defaults.</param>
/// <param name="Reachable">Its lights answered the last read.</param>
/// <param name="Reports">It says what it's doing when asked; a Litra doesn't, so it shows what Notcho last set.</param>
/// <param name="Dims">It (any of its lights) takes a brightness.</param>
/// <param name="Colours">It takes a colour.</param>
/// <param name="Whites">It takes a white: a colour temperature of its own, or made from colour.</param>
/// <param name="KelvinMinimum">The warmest white it takes.</param>
/// <param name="KelvinMaximum">The coolest white it takes.</param>
/// <param name="Count">How many lights it is.</param>
public sealed record LightView(
    string Key,
    string Name,
    string? Room,
    string? Kind,
    bool On,
    double Brightness,
    string? Colour,
    int? Kelvin,
    bool Known,
    bool Reachable,
    bool Reports,
    bool Dims,
    bool Colours,
    bool Whites,
    int KelvinMinimum,
    int KelvinMaximum,
    int Count = 1);

/// <summary>A scene set up in the light's own app (the Hue app's), recalled whole.</summary>
/// <param name="Key">What a <see cref="LightsAction.Scene"/> command names it by.</param>
/// <param name="Room">The room (or zone) it's for, as the app named it; null when it's for none.</param>
public sealed record LightSceneView(string Key, string Name, string? Room);

/// <summary>Every light, as a phone sees it.</summary>
/// <param name="Groups">Every light first, then each room, by name.</param>
/// <param name="Lights">Each light, rooms in order and lights by name in each, then the ones in no room.</param>
/// <param name="Scenes">The scenes there are to recall, by room then name.</param>
public sealed record LightsView(LightView[] Groups, LightView[] Lights, LightSceneView[] Scenes)
{
    /// <summary>No lights at all.</summary>
    public static readonly LightsView Empty = new([], [], []);

    /// <summary>The same in everything a phone shows (the arrays compared by what's in them, which a record doesn't do).</summary>
    public bool SameAs(LightsView? other)
        => other != null
            && this.Groups.SequenceEqual(other.Groups)
            && this.Lights.SequenceEqual(other.Lights)
            && this.Scenes.SequenceEqual(other.Scenes);
}

/// <summary>
/// Colours as the lights' controls work with them, on the computer and the phone alike: #RRGGBB from a hue and a
/// saturation (a colour wheel's two parts, at full brightness, since a light's brightness is its own control), the hue and
/// saturation back from #RRGGBB, and the colour a white looks.
/// </summary>
public static class LightColours
{
    /// <summary>#RRGGBB for a hue (0..360, wrapping) and a saturation (0..1), at full value.</summary>
    public static string FromHueSaturation(double hue, double saturation)
    {
        var h = ((hue % 360) + 360) % 360 / 60;
        var s = Math.Clamp(Double.IsFinite(saturation) ? saturation : 0, 0, 1);
        var sector = (int)Math.Floor(h) % 6;
        var f = h - Math.Floor(h);
        var p = 1 - s;
        var q = 1 - s * f;
        var t = 1 - s * (1 - f);
        var (r, g, b) = sector switch
        {
            0 => (1d, t, p),
            1 => (q, 1d, p),
            2 => (p, 1d, t),
            3 => (p, q, 1d),
            4 => (t, p, 1d),
            _ => (1d, p, q)
        };
        return Hex(r * 255, g * 255, b * 255);
    }

    /// <summary>The hue (0..360) and saturation (0..1) of #RRGGBB; (0, 0) for a grey or something that isn't a colour.</summary>
    public static (double Hue, double Saturation) HueSaturation(string? colour)
    {
        if (KeyFaces.NormalizeColor(colour) is not { } hex)
            return (0, 0);
        var (r8, g8, b8) = KeyFaces.Rgb(hex);
        double r = r8 / 255d, g = g8 / 255d, b = b8 / 255d;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;
        if (max <= 0 || delta <= 0)
            return (0, 0);
        double hue;
        if (max == r)
            hue = 60 * (((g - b) / delta) % 6);
        else if (max == g)
            hue = 60 * ((b - r) / delta + 2);
        else
            hue = 60 * ((r - g) / delta + 4);
        return ((hue + 360) % 360, delta / max);
    }

    /// <summary>
    /// The colour a white of <paramref name="kelvin"/> looks (Tanner Helland's fit of a black body), for drawing it: a
    /// warm white's swatch, a white slider's track.
    /// </summary>
    public static string FromKelvin(int kelvin)
    {
        var t = Math.Clamp(kelvin, 1000, 40000) / 100.0;
        var r = t <= 66 ? 255 : 329.698727446 * Math.Pow(t - 60, -0.1332047592);
        var g = t <= 66 ? 99.4708025861 * Math.Log(t) - 161.1195681661 : 288.1221695283 * Math.Pow(t - 60, -0.0755148492);
        var b = t >= 66 ? 255 : t <= 19 ? 0 : 138.5177312231 * Math.Log(t - 10) - 305.0447927307;
        return Hex(r, g, b);
    }

    static string Hex(double r, double g, double b)
        => String.Create(CultureInfo.InvariantCulture, $"#{Byte(r):X2}{Byte(g):X2}{Byte(b):X2}");

    static byte Byte(double v) => (byte)Math.Clamp(Math.Round(v), 0, 255);
}
