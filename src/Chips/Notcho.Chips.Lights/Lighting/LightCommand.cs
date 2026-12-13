namespace Notcho.Lighting;

/// <summary>
/// A change to apply to a light. Null members are left as they are, so a
/// command can be as small as "brightness to 20%". When both
/// <see cref="Color"/> and <see cref="ColorTemperatureKelvin"/> are set,
/// color wins.
/// </summary>
public sealed record LightCommand
{
    public bool? On { get; init; }

    /// <summary>0–1. Providers map 0 to their minimum "on" level; use <see cref="On"/> = false for dark.</summary>
    public double? Brightness { get; init; }

    public RgbColor? Color { get; init; }

    public int? ColorTemperatureKelvin { get; init; }

    /// <summary>
    /// How long the hardware should take to fade to this state. Zero (the
    /// default) is as instant as the hardware allows. Ignored by lights
    /// without <see cref="LightCapabilities.Transitions"/>.
    /// </summary>
    public TimeSpan Transition { get; init; }

    public static LightCommand Off(TimeSpan transition = default) =>
        new() { On = false, Transition = transition };

    public static LightCommand Rgb(RgbColor color, double brightness = 1, TimeSpan transition = default) =>
        new() { On = true, Color = color, Brightness = brightness, Transition = transition };

    public static LightCommand White(int kelvin = 6500, double brightness = 1, TimeSpan transition = default) =>
        new() { On = true, ColorTemperatureKelvin = kelvin, Brightness = brightness, Transition = transition };

    public static LightCommand Dim(double brightness, TimeSpan transition = default) =>
        new() { On = true, Brightness = brightness, Transition = transition };
}
