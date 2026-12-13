namespace Notcho.Lighting;

[Flags]
public enum LightCapabilities
{
    None = 0,
    OnOff = 1,
    Brightness = 2,
    Color = 4,
    ColorTemperature = 8,

    /// <summary>The hardware can fade between states itself (e.g. Hue's transitiontime).</summary>
    Transitions = 16
}

/// <summary>
/// A controllable light, as reported by its provider.
/// </summary>
/// <param name="ProviderId">The owning provider, e.g. "hue" or "govee".</param>
/// <param name="Id">Unique within the provider.</param>
/// <param name="Name">Human-friendly name.</param>
/// <param name="Capabilities">What the light can do; providers ignore command members a light can't honour.</param>
/// <param name="Model">Vendor model / SKU, if known.</param>
/// <param name="Room">Room or zone the vendor app placed the light in, if known.</param>
/// <param name="Address">
/// Network address hint for providers that talk to lights directly (Govee LAN).
/// Hub-based providers (Hue) leave it null.
/// </param>
public sealed record Light(
    string ProviderId,
    string Id,
    string Name,
    LightCapabilities Capabilities,
    string? Model = null,
    string? Room = null,
    string? Address = null)
{
    /// <summary>Globally unique key across providers — use this for persistence and lookups.</summary>
    public string Key => $"{ProviderId}:{Id}";

    public bool Supports(LightCapabilities capability) => (Capabilities & capability) == capability;
}
