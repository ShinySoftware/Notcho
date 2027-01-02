namespace Notcho.Platform;

/// <summary>
/// The system's own screenshots' floating thumbnail (a Mac's, after ⌘⇧3 and the rest), which holds the file back for a few
/// seconds before it's saved: turned off, a shot lands at once, so the side's Landed shelf and its peek have it straight
/// away. It's the system's setting, read and written here, never a setting of Notcho's. A Mac's alone (<c>MacSystemScreenshots</c>):
/// Windows and Linux save a screenshot at once, with nothing holding it back (a Reason in AGENTS.md).
/// </summary>
public interface ISystemScreenshots
{
    /// <summary>The system shows its thumbnail after a screenshot (true until it's turned off).</summary>
    bool ShowsThumbnail { get; set; }
}
