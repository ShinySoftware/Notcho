namespace Notcho.Services;

/// <summary>
/// A paired phone setting the lights from the Deck's Lights page: on or off, brightness, colour, white and scenes. On for a
/// new phone, since it only changes the lights, never the computer; turned off phone by phone in Settings ▸ Paired Devices.
/// </summary>
sealed class LightsGrant(LightsService lights, LightsGrantLocalized l) : IWebGrant
{
    /// <summary>Stored with each phone's grants: never renamed.</summary>
    public const string GrantId = "lights";

    public string Id => GrantId;
    public string Name => l.Name;
    public string Description => l.Description;
    public string Symbol => "lightbulb.fill";
    public bool AllowedAtFirst => true;
    public bool IsAvailable => lights.HasSetup;
}
