using System.Globalization;
using Notcho.Lighting;

namespace Notcho.Services;

/// <summary>
/// The Lights chip's settings: the paired Hue bridge's address (its key is a secret), Govee and Elgato on the network,
/// Logitech Litra on USB, and the lights the last search found, so keys work from launch without searching again.
/// </summary>
public sealed class LightsSettings : ChipSettings
{
    /// <summary>Backed up but never synced: addresses on this computer's network, and the bridge's key is only ever here.</summary>
    static readonly HashSet<string> NotSynced = [nameof(LightsHueBridge), nameof(LightsGoveeAddresses), nameof(LightsElgatoAddresses), nameof(LightsKnown)];

    public override IReadOnlySet<string> MachineKeys => NotSynced;

    /// <summary>Never backed up: what presentation mode has to put back, this computer's bookkeeping.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(LightsPresentRestore), nameof(LightsMusicRestore)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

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

    /// <summary>Whether Elgato lights (Key Light, Key Light Air, Light Strip) on this network are looked for and controlled.</summary>
    public bool LightsElgatoOn
    {
        get => this.Bool(nameof(this.LightsElgatoOn), true);
        set => this.Set(nameof(this.LightsElgatoOn), value);
    }

    /// <summary>Elgato lights' addresses to ask directly, for ones mDNS doesn't find (another subnet, multicast blocked).</summary>
    public IReadOnlyList<string> LightsElgatoAddresses
    {
        get => this.List(nameof(this.LightsElgatoAddresses)) ?? [];
        set => this.Set(nameof(this.LightsElgatoAddresses), value.ToArray());
    }

    /// <summary>Whether Logitech Litra lights plugged in over USB are looked for and controlled.</summary>
    public bool LightsLitraOn
    {
        get => this.Bool(nameof(this.LightsLitraOn), true);
        set => this.Set(nameof(this.LightsLitraOn), value);
    }

    /// <summary>
    /// The lights the last search found, each "provider|id|name|capabilities|model|room|address". Kept so the Deck's keys
    /// know their lights (and Govee and Elgato lights their addresses) before the next search.
    /// </summary>
    public IReadOnlyList<Light> LightsKnown
    {
        get => (this.List(nameof(this.LightsKnown)) ?? []).Select(Parse).OfType<Light>().ToList();
        set => this.Set(nameof(this.LightsKnown), value.Select(Format).ToArray());
    }

    // ---------------------------------------------------------------------------------------------
    // Presentation mode
    // ---------------------------------------------------------------------------------------------

    /// <summary>Presentation mode (its first mode) turns on <see cref="LightsPresentTarget"/>'s lights. Off until turned on.</summary>
    public bool LightsPresent
    {
        get => this.Bool(nameof(this.LightsPresent), false);
        set => this.Set(nameof(this.LightsPresent), value);
    }

    /// <summary>Which lights presentation mode turns on: every light, a room ("room:&lt;name&gt;") or one light's key.</summary>
    public string LightsPresentTarget
    {
        get => this.Text(nameof(this.LightsPresentTarget)) is { Length: > 0 } target ? target : LightsService.All;
        set => this.Set(nameof(this.LightsPresentTarget), value);
    }

    /// <summary>How bright presentation mode sets them, 0.01 to 1.</summary>
    public double LightsPresentBrightness
    {
        get => Math.Clamp(this.Double(nameof(this.LightsPresentBrightness), LightsPresentPlan.DefaultBrightness), LightsPresentPlan.MinimumBrightness, 1);
        set => this.Set(nameof(this.LightsPresentBrightness), Math.Clamp(value, LightsPresentPlan.MinimumBrightness, 1));
    }

    /// <summary>The white presentation mode sets them to, in kelvin.</summary>
    public double LightsPresentKelvin
    {
        get => Math.Clamp(this.Double(nameof(this.LightsPresentKelvin), LightsPresentPlan.DefaultKelvin), LightsPresentPlan.MinimumKelvin, LightsPresentPlan.MaximumKelvin);
        set => this.Set(nameof(this.LightsPresentKelvin), Math.Clamp(value, LightsPresentPlan.MinimumKelvin, LightsPresentPlan.MaximumKelvin));
    }

    /// <summary>
    /// The lights' presentation options for every mode but the first, "mode|setting|value" (see
    /// <see cref="PresentationOptionStore"/>); the first mode's are the four settings above.
    /// </summary>
    public string[] LightsPresentProfiles
    {
        get => this.List(nameof(this.LightsPresentProfiles)) ?? [];
        set => this.Set(nameof(this.LightsPresentProfiles), value);
    }

    /// <summary>
    /// What each light presentation mode changed was doing before, one line each (see <see cref="LightsPresentPlan"/>),
    /// written before the change: put back when it stops, or at the next launch after a quit mid-talk.
    /// </summary>
    public string[] LightsPresentRestore
    {
        get => this.List(nameof(this.LightsPresentRestore)) ?? [];
        set => this.Set(nameof(this.LightsPresentRestore), value, notify: false);
    }

    // ---------------------------------------------------------------------------------------------
    // Following the music
    // ---------------------------------------------------------------------------------------------

    /// <summary>Which lights follow the music: every light, a room ("room:&lt;name&gt;") or one light's key.</summary>
    public string LightsMusicTarget
    {
        get => this.Text(nameof(this.LightsMusicTarget)) is { Length: > 0 } target ? target : LightsService.All;
        set => this.Set(nameof(this.LightsMusicTarget), value);
    }

    /// <summary>How hard they follow it, 0.2 (gentle, never far from bright) to 1 (near dark between beats).</summary>
    public double LightsMusicIntensity
    {
        get => Math.Clamp(this.Double(nameof(this.LightsMusicIntensity), LightsMusicPlan.DefaultIntensity), LightsMusicPlan.MinimumIntensity, 1);
        set => this.Set(nameof(this.LightsMusicIntensity), Math.Clamp(value, LightsMusicPlan.MinimumIntensity, 1));
    }

    /// <summary>
    /// What each light following the music was doing before, one line each (see <see cref="LightsPresentPlan"/>), written
    /// before it started: put back when it stops, or at the next launch after a quit while it was on.
    /// </summary>
    public string[] LightsMusicRestore
    {
        get => this.List(nameof(this.LightsMusicRestore)) ?? [];
        set => this.Set(nameof(this.LightsMusicRestore), value, notify: false);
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
