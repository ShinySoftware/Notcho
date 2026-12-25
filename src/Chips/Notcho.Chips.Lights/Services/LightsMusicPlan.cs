using Notcho.Lighting;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// What the lights do with the music, kept apart from the lights and the sound so it can be tested: every light pulses
/// with the low end (a white-only light, a Key Light or a Litra, only that), and the colour lights take the artwork's
/// colours, moving on to the next at each beat, neighbours a colour apart so a room is never one flat wash.
/// </summary>
public static class LightsMusicPlan
{
    public const double DefaultIntensity = 0.7;
    public const double MinimumIntensity = 0.2;

    /// <summary>
    /// Colours for when there's no artwork, or it's grey all over: the notch's own red, violet, teal and orange.
    /// </summary>
    public static readonly IReadOnlyList<RgbColor> Fallback = [new(255, 45, 85), new(88, 86, 214), new(0, 199, 190), new(255, 149, 0)];

    /// <summary>A brightness is sent in steps of this, so a light isn't sent a change it can't show.</summary>
    const double BrightnessStep = 0.04;

    /// <summary>How long a light that fades by itself (Hue) takes to reach each step: smooth, yet still on the beat.</summary>
    public static readonly TimeSpan Fade = TimeSpan.FromMilliseconds(150);

    /// <summary>The artwork's colours for the lights, or <see cref="Fallback"/> without any.</summary>
    public static IReadOnlyList<RgbColor> Palette(IReadOnlyList<ScreenColour> artwork)
        => artwork.Count == 0 ? Fallback : artwork.Select(c => new RgbColor(c.Red, c.Green, c.Blue)).ToList();

    /// <summary>
    /// The dimmest the lights go at <paramref name="intensity"/> (0.2 to 1): gentle keeps them up and moving a little,
    /// full lets them drop near dark between beats.
    /// </summary>
    public static double Floor(double intensity) => 0.08 + 0.5 * (1 - Math.Clamp(intensity, MinimumIntensity, 1));

    /// <summary>
    /// What light number <paramref name="index"/> (of the target's lights, in order) is sent for a frame: on, at a
    /// brightness from the low end and the overall level, and (a colour light) the palette's colour for this beat.
    /// Quiet, it rests at the floor in the colour it had.
    /// </summary>
    public static LightCommand For(Light light, int index, SoundFrame frame, IReadOnlyList<RgbColor> palette, double intensity)
    {
        var floor = Floor(intensity);
        var energy = frame.IsSounding ? Math.Max(frame.Bass, frame.Level * 0.6) : 0;
        var brightness = Math.Clamp(floor + (1 - floor) * energy, 0.02, 1);
        brightness = Math.Round(brightness / BrightnessStep) * BrightnessStep;
        var fade = light.Supports(LightCapabilities.Transitions) ? Fade : TimeSpan.Zero;
        if (!light.Supports(LightCapabilities.Color) || palette.Count == 0)
            return LightCommand.Dim(Math.Max(brightness, 0.02), fade);
        var colour = palette[(int)((frame.Beats + index) % palette.Count)];
        return LightCommand.Rgb(colour, Math.Max(brightness, 0.02), fade);
    }

    /// <summary>
    /// How long a light waits between commands, by what it is: Hue's bridge paces itself as well, Elgato's lights answer
    /// over HTTP more slowly, Govee's and a Litra take them as fast as this.
    /// </summary>
    public static TimeSpan Spacing(Light light) => light.ProviderId switch
    {
        Notcho.Lighting.Elgato.ElgatoLightProvider.ProviderId => TimeSpan.FromMilliseconds(200),
        _ => TimeSpan.FromMilliseconds(100)
    };
}
