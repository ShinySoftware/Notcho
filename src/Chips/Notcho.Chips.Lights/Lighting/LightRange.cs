using Notcho.Lighting.Elgato;
using Notcho.Lighting.Govee;
using Notcho.Lighting.Hue;
using Notcho.Lighting.Litra;

namespace Notcho.Lighting;

/// <summary>
/// The whites each kind of light takes, in kelvin, so a white slider covers the light's own range and a command for a
/// white it can't show is kept to the nearest it can (and what's kept of the light says so). A light that makes its whites
/// from colour takes the usual range.
/// </summary>
public static class LightRange
{
    /// <summary>The warmest white of a light that doesn't say otherwise (and of a light that makes its whites from colour).</summary>
    public const int DefaultMinimumKelvin = 2000;

    /// <summary>The coolest white of a light that doesn't say otherwise.</summary>
    public const int DefaultMaximumKelvin = 6500;

    /// <summary>The warmest and coolest white the light takes.</summary>
    public static (int Minimum, int Maximum) Kelvin(Light light) => light.ProviderId switch
    {
        // Hue's white-ambiance bulbs: 153 to 500 mireds.
        HueLightProvider.ProviderId => (2000, 6500),
        // Elgato's: 143 to 344 mireds, about 2900 K to 7000 K.
        ElgatoLightProvider.ProviderId => (2900, 7000),
        LitraLightProvider.ProviderId => (LitraLightProvider.MinimumKelvin, LitraLightProvider.MaximumKelvin),
        // Govee's colorwc takes 2000 K to 9000 K.
        GoveeLightProvider.ProviderId => (2000, 9000),
        _ => (DefaultMinimumKelvin, DefaultMaximumKelvin)
    };

    /// <summary>
    /// The whites any of the lights takes (the warmest of their warmest, the coolest of their coolest), for a room's or
    /// every light's slider: each light is then kept to its own. The usual range when none of them takes a white.
    /// </summary>
    public static (int Minimum, int Maximum) Kelvin(IEnumerable<Light> lights)
    {
        var ranges = lights.Where(TakesWhite).Select(Kelvin).ToList();
        return ranges.Count == 0 ? (DefaultMinimumKelvin, DefaultMaximumKelvin) : (ranges.Min(r => r.Minimum), ranges.Max(r => r.Maximum));
    }

    /// <summary>A white kept to what the light takes.</summary>
    public static int Clamp(Light light, int kelvin)
    {
        var (minimum, maximum) = Kelvin(light);
        return Math.Clamp(kelvin, minimum, maximum);
    }

    /// <summary>The light takes a white: a colour temperature of its own, or one made from colour.</summary>
    public static bool TakesWhite(Light light) => light.Supports(LightCapabilities.ColorTemperature) || light.Supports(LightCapabilities.Color);
}
