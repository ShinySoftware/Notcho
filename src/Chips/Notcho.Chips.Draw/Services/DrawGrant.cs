namespace Notcho.Services;

/// <summary>
/// A paired phone drawing on the screen and pointing with the laser from the Deck's Draw page. On for a new phone: it only
/// draws what Draw's tools draw, and never touches the mouse or keyboard.
/// </summary>
sealed class DrawGrant(DrawService draw, DrawGrantLocalized l) : IWebGrant
{
    /// <summary>Stored with each phone's grants: never renamed.</summary>
    public const string GrantId = "draw";

    public string Id => GrantId;
    public string Name => l.Name;
    public string Description => l.Description;
    public string Symbol => "scribble.variable";
    public bool AllowedAtFirst => true;
    public bool IsAvailable => draw.IsSupported;
}
