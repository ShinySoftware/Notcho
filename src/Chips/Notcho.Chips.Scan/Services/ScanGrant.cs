namespace Notcho.Services;

/// <summary>
/// A paired phone sending pictures from the Deck's Scan page: into the File Tray, or to a feature that takes them (the
/// Assistant). On for a new phone, since a scan only ever adds a picture (and its text) for the person to use, never reads
/// anything from the computer or acts on it; turned off phone by phone in Settings ▸ Paired Devices.
/// </summary>
sealed class ScanGrant(ScanGrantLocalized l) : IWebGrant
{
    /// <summary>Stored with each phone's grants: never renamed.</summary>
    public const string GrantId = "scan";

    public string Id => GrantId;
    public string Name => l.Name;
    public string Description => l.Description;
    public string Symbol => "doc.viewfinder";
    public bool AllowedAtFirst => true;
}
