namespace Notcho.Lighting;

/// <summary>What a light is currently showing, normalised across providers.</summary>
public sealed record LightState(
    bool On,
    double Brightness,
    RgbColor? Color = null,
    int? ColorTemperatureKelvin = null,
    bool Reachable = true);

/// <summary>
/// A light's state captured before an effect so it can be put back afterwards.
/// </summary>
/// <param name="Light">The light that was captured.</param>
/// <param name="State">The normalised view, for display and effects.</param>
/// <param name="ProviderData">
/// Whatever the provider needs to restore the light <em>exactly</em> (e.g. Hue's
/// native color mode and xy/ct values, which don't round-trip through RGB).
/// Plain strings so snapshots can be persisted and restored after a crash.
/// </param>
/// <param name="CapturedAt">When the snapshot was taken.</param>
public sealed record LightSnapshot(
    Light Light,
    LightState State,
    Dictionary<string, string>? ProviderData,
    DateTimeOffset CapturedAt);
