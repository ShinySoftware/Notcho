using System.Globalization;
using Notcho.Lighting;

namespace Notcho.Services;

/// <summary>A light presentation mode changed, and what it was doing before; null when that isn't known (a Litra never sent anything).</summary>
public sealed record LightPutBack(string Key, LightState? Was);

/// <summary>
/// Presentation mode's lights, kept apart from the lights themselves so they can be tested: what it sets them to, the
/// put-back record written before, and what putting each back sends.
/// </summary>
public static class LightsPresentPlan
{
    public const double DefaultBrightness = 0.8;
    public const double MinimumBrightness = 0.05;
    public const double DefaultKelvin = 4500;

    /// <summary>The whites offered: what every kind of light Notcho drives takes (a Litra's range; Hue and Elgato go further).</summary>
    public const double MinimumKelvin = 2700;
    public const double MaximumKelvin = 6500;

    /// <summary>What presentation mode sets its lights to: on, at a white and a brightness.</summary>
    public static LightCommand Present(double brightness, double kelvin)
        => LightCommand.White((int)Math.Round(Math.Clamp(kelvin, MinimumKelvin, MaximumKelvin)), Math.Clamp(brightness, MinimumBrightness, 1));

    /// <summary>
    /// What putting a light back sends: off when it was off, or when what it was doing isn't known (Notcho turned it on);
    /// otherwise on at its brightness, in its colour or its white.
    /// </summary>
    public static LightCommand PutBack(LightState? was) => was switch
    {
        null or { On: false } => LightCommand.Off(),
        { Color: { } color } state => LightCommand.Rgb(color, state.Brightness),
        { ColorTemperatureKelvin: { } kelvin } state => LightCommand.White(kelvin, state.Brightness),
        var state => LightCommand.Dim(state.Brightness)
    };

    /// <summary>
    /// A light's record: "key|?" when its state isn't known, "key|0" when it was off, "key|1|brightness|kelvin|colour"
    /// when on (kelvin and colour empty when it didn't say).
    /// </summary>
    public static string Record(LightPutBack putBack) => putBack.Was switch
    {
        null => $"{putBack.Key}|?",
        { On: false } => $"{putBack.Key}|0",
        var was => String.Join('|', putBack.Key, "1",
            was.Brightness.ToString("0.###", CultureInfo.InvariantCulture),
            was.ColorTemperatureKelvin?.ToString(CultureInfo.InvariantCulture) ?? "",
            was.Color is { } c ? $"{c.R:X2}{c.G:X2}{c.B:X2}" : "")
    };

    /// <summary>A record read back; null for a line that can't be read, which is left out.</summary>
    public static LightPutBack? Parse(string line)
    {
        var parts = line.Split('|');
        if (parts.Length < 2 || parts[0].Length == 0)
            return null;
        return parts[1] switch
        {
            "?" => new LightPutBack(parts[0], null),
            "0" => new LightPutBack(parts[0], new LightState(false, 1)),
            "1" when parts.Length == 5 && Double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var brightness) => new LightPutBack(parts[0], new LightState(
                true,
                brightness,
                RgbColor.TryFromHex(parts[4], out var color) ? color : null,
                Int32.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var kelvin) ? kelvin : null)),
            _ => null
        };
    }

    /// <summary>
    /// The records to keep once a run has captured its lights: one already there (from a run not put back yet) wins, as
    /// it holds what the light was doing before any of them.
    /// </summary>
    public static string[] Merge(IReadOnlyList<string> kept, IReadOnlyList<LightPutBack> captured)
    {
        var known = kept.Select(Parse).OfType<LightPutBack>().Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        return [.. kept, .. captured.Where(c => !known.Contains(c.Key)).Select(Record)];
    }
}
