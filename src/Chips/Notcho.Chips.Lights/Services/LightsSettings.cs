using System.Globalization;
using Notcho.Lighting;

namespace Notcho.Services;

/// <summary>
/// The Lights chip's settings: the paired Hue bridge's address (its key is a secret), Govee on the network, and the lights
/// the last search found, so keys work from launch without searching again.
/// </summary>
public sealed class LightsSettings : ChipSettings
{
    /// <summary>The paired Hue bridge's address; null when none is paired. Its key is in <see cref="Secrets"/>.</summary>
    public string? LightsHueBridge
    {
        get => this.Text(nameof(this.LightsHueBridge)) is { Length: > 0 } bridge ? bridge : null;
        set => this.Set(nameof(this.LightsHueBridge), value ?? "");
    }

    /// <summary>Whether Govee lights on this network are looked for and controlled (LAN Control, no account needed).</summary>
    public bool LightsGoveeOn
    {
        get => this.Bool(nameof(this.LightsGoveeOn), true);
        set => this.Set(nameof(this.LightsGoveeOn), value);
    }

    /// <summary>Govee lights' addresses to ask directly, for ones a search of the network doesn't find.</summary>
    public IReadOnlyList<string> LightsGoveeAddresses
    {
        get => this.List(nameof(this.LightsGoveeAddresses)) ?? [];
        set => this.Set(nameof(this.LightsGoveeAddresses), value.ToArray());
    }

    /// <summary>
    /// The lights the last search found, each "provider|id|name|capabilities|model|room|address". Kept so the Deck's keys
    /// know their lights (and Govee lights their addresses) before the next search.
    /// </summary>
    public IReadOnlyList<Light> LightsKnown
    {
        get => (this.List(nameof(this.LightsKnown)) ?? []).Select(Parse).OfType<Light>().ToList();
        set => this.Set(nameof(this.LightsKnown), value.Select(Format).ToArray());
    }

    internal static string Format(Light light) => String.Join('|',
        light.ProviderId,
        Clean(light.Id),
        Clean(light.Name),
        ((int)light.Capabilities).ToString(CultureInfo.InvariantCulture),
        Clean(light.Model ?? ""),
        Clean(light.Room ?? ""),
        Clean(light.Address ?? ""));

    /// <summary>A stored light, or null for a line that can't be read (left out rather than failing the chip).</summary>
    internal static Light? Parse(string stored)
    {
        var parts = stored.Split('|');
        if (parts.Length != 7 || parts[0].Length == 0 || parts[1].Length == 0)
            return null;
        var capabilities = Int32.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var c) ? (LightCapabilities)c : LightCapabilities.OnOff;
        return new Light(parts[0], parts[1], parts[2], capabilities, NullIfEmpty(parts[4]), NullIfEmpty(parts[5]), NullIfEmpty(parts[6]));
    }

    static string Clean(string text) => text.Replace('|', ' ');
}
