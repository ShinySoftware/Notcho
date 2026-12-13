namespace Notcho.Lighting;

/// <summary>
/// One vendor's lights (Hue, Govee, ...). Providers translate the neutral
/// <see cref="LightCommand"/> into their native protocol and are responsible for
/// their own rate limiting.
/// </summary>
public interface ILightProvider
{
    /// <summary>Stable id stamped into <see cref="Light.ProviderId"/>, e.g. "hue".</summary>
    string Id { get; }

    string DisplayName { get; }

    /// <summary>False until the provider has what it needs to talk to hardware (e.g. a paired Hue bridge).</summary>
    bool IsConfigured { get; }

    Task<IReadOnlyList<Light>> GetLightsAsync(CancellationToken ct = default);

    /// <summary>Applies a command. Members the light can't honour are ignored.</summary>
    Task SetAsync(Light light, LightCommand command, CancellationToken ct = default);

    /// <summary>
    /// Captures the light's current state so <see cref="RestoreAsync"/> can put it
    /// back exactly. Unreachable lights should still return a snapshot with
    /// <see cref="LightState.Reachable"/> = false rather than throw.
    /// </summary>
    Task<LightSnapshot> CaptureAsync(Light light, CancellationToken ct = default);

    /// <summary>
    /// Returns the light to a captured state. Should throw if the provider can
    /// tell the restore didn't take, so the manager can retry.
    /// </summary>
    Task RestoreAsync(LightSnapshot snapshot, CancellationToken ct = default);
}
