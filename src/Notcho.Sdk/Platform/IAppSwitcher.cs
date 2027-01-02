namespace Notcho.Platform;

/// <summary>
/// Back to the app that was in front before this one (<c>snap.lastapp</c>), as a quick ⌘Tab would, without posting
/// a key: the head keeps which apps came to the front, Notcho never one of them.
/// </summary>
public interface IAppSwitcher
{
    /// <summary>The head can bring another app forward when asked.</summary>
    bool IsSupported { get; }

    /// <summary>Brings the app in front before this one forward again; false when there's none or the system refused.</summary>
    bool SwitchBack();
}
