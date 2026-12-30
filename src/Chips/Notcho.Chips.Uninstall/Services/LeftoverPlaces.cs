namespace Notcho.Services;

/// <summary>What kind of folder a leftover was found in, which decides how its name is matched to an app.</summary>
public enum PlaceKind
{
    /// <summary><c>Library/Application Support</c>: folders by bundle id or by the app's name.</summary>
    AppSupport,
    /// <summary><c>Library/Caches</c>: folders by bundle id or by the app's name.</summary>
    Caches,
    /// <summary><c>Library/Preferences</c>: <c>&lt;bundle id&gt;.plist</c>.</summary>
    Preferences,
    /// <summary><c>~/Library/Containers</c>: a sandboxed app's whole home, by bundle id.</summary>
    Containers,
    /// <summary><c>~/Library/Group Containers</c>: shared by an app and its helpers, <c>&lt;team&gt;.&lt;id&gt;</c> or <c>group.&lt;id&gt;</c>.</summary>
    GroupContainers,
    /// <summary><c>~/Library/Saved Application State</c>: <c>&lt;bundle id&gt;.savedState</c>.</summary>
    SavedState,
    /// <summary><c>~/Library/HTTPStorages</c>: by bundle id.</summary>
    HttpStorages,
    /// <summary><c>~/Library/WebKit</c>: by bundle id.</summary>
    WebKit,
    /// <summary><c>~/Library/Logs</c>: by bundle id, or by the app's name.</summary>
    Logs,
    /// <summary><c>~/Library/Cookies</c>: <c>&lt;bundle id&gt;.binarycookies</c>.</summary>
    Cookies,
    /// <summary><c>Library/LaunchAgents</c>: <c>&lt;bundle id&gt;.plist</c>, or a helper's id from the same vendor.</summary>
    LaunchAgents,
    /// <summary><c>/Library/LaunchDaemons</c>: as launch agents; root's own.</summary>
    LaunchDaemons,
    /// <summary><c>/Library/PrivilegedHelperTools</c>: a helper's executable by its id; root's own.</summary>
    HelperTools,
    /// <summary>Windows' <c>%APPDATA%</c>, <c>%LOCALAPPDATA%</c> or <c>%PROGRAMDATA%</c>: by name, or by publisher then name.</summary>
    WindowsData
}

/// <summary>A folder whose entries may be an app's leftovers.</summary>
/// <param name="Shared">For every user rather than the person's own (<c>/Library</c>, <c>%PROGRAMDATA%</c>).</param>
/// <param name="NeedsAdmin">Owned by the system's administrator, so only an administrator may move what's in it.</param>
public sealed record LeftoverPlace(string Folder, PlaceKind Kind, bool Shared = false, bool NeedsAdmin = false);

/// <summary>
/// Where each system keeps what an app leaves behind, as folders given to <see cref="LeftoverRules"/>: plain paths built
/// from the home folder (and the shared library), so tests point them at a pretend library in a temporary folder.
/// </summary>
public static class LeftoverPlaces
{
    /// <summary>A Mac's: the person's library and the one shared by every user.</summary>
    public static IReadOnlyList<LeftoverPlace> Mac(string home, string sharedLibrary = "/Library")
    {
        var library = Path.Combine(home, "Library");
        return
        [
            new(Path.Combine(library, "Application Support"), PlaceKind.AppSupport),
            new(Path.Combine(library, "Caches"), PlaceKind.Caches),
            new(Path.Combine(library, "Preferences"), PlaceKind.Preferences),
            new(Path.Combine(library, "Containers"), PlaceKind.Containers),
            new(Path.Combine(library, "Group Containers"), PlaceKind.GroupContainers),
            new(Path.Combine(library, "Saved Application State"), PlaceKind.SavedState),
            new(Path.Combine(library, "HTTPStorages"), PlaceKind.HttpStorages),
            new(Path.Combine(library, "WebKit"), PlaceKind.WebKit),
            new(Path.Combine(library, "Logs"), PlaceKind.Logs),
            new(Path.Combine(library, "Cookies"), PlaceKind.Cookies),
            new(Path.Combine(library, "LaunchAgents"), PlaceKind.LaunchAgents),
            new(Path.Combine(sharedLibrary, "Application Support"), PlaceKind.AppSupport, Shared: true),
            new(Path.Combine(sharedLibrary, "Caches"), PlaceKind.Caches, Shared: true),
            new(Path.Combine(sharedLibrary, "Preferences"), PlaceKind.Preferences, Shared: true),
            new(Path.Combine(sharedLibrary, "LaunchAgents"), PlaceKind.LaunchAgents, Shared: true, NeedsAdmin: true),
            new(Path.Combine(sharedLibrary, "LaunchDaemons"), PlaceKind.LaunchDaemons, Shared: true, NeedsAdmin: true),
            new(Path.Combine(sharedLibrary, "PrivilegedHelperTools"), PlaceKind.HelperTools, Shared: true, NeedsAdmin: true)
        ];
    }

    /// <summary>Windows': the roaming and local app data, and the data shared by every user.</summary>
    public static IReadOnlyList<LeftoverPlace> Windows(string roaming, string local, string programData) =>
    [
        new(roaming, PlaceKind.WindowsData),
        new(local, PlaceKind.WindowsData),
        new(programData, PlaceKind.WindowsData, Shared: true)
    ];

    /// <summary>This computer's, or none where there's no uninstaller.</summary>
    public static IReadOnlyList<LeftoverPlace> Here()
    {
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst())
            return Mac(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        if (OperatingSystem.IsWindows())
        {
            return Windows(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
        }
        return [];
    }
}
