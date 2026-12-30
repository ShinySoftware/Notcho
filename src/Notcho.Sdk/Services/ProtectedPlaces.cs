namespace Notcho.Services;

/// <summary>How something came to be offered for deleting, which decides how far <see cref="ProtectedPlaces"/> lets it go.</summary>
public enum ProtectedUse
{
    /// <summary>
    /// Found by one of Notcho's own rules (a cache, build output, temp, an app's leftovers) and offered as part of a row or
    /// taken by an automatic clean: never in the person's own folders, unless it's inside a folder they chose for it.
    /// </summary>
    Found,

    /// <summary>
    /// Picked by the person, item by item (a large file, an installer, a duplicate, a folder on the map): may be in their own
    /// folders, as they chose it, but never in the system's places or among their secrets.
    /// </summary>
    Picked,

    /// <summary>
    /// A file the system makes again by itself wherever it's wanted, found by its name (Finder's <c>.DS_Store</c>): it may
    /// go from the person's own folders as a picked file may, as nothing of theirs is in it, but never from the system's
    /// places or among their secrets.
    /// </summary>
    Remade
}

/// <summary>Why a place may not be deleted. <see cref="None"/> is the only answer that lets it go.</summary>
public enum ProtectedReason
{
    /// <summary>Not protected: it may go.</summary>
    None,

    /// <summary>The system's own: <c>/System</c>, <c>/bin</c>, <c>/usr</c>, Windows' folder and the like, or the root of a drive.</summary>
    System,

    /// <summary>Keys, credentials and settings that can't be made again: <c>.ssh</c>, <c>.gnupg</c>, a kube config, an <c>.env</c> file.</summary>
    Secret,

    /// <summary>A file an app keeps its whole state in, such as Docker's disk image, gone with everything in it.</summary>
    Store,

    /// <summary>The fonts' and icons' caches, which the system rebuilds slowly and badly when they're pulled from under it.</summary>
    SystemCache,

    /// <summary>A project's own history or an editor's settings for it: <c>.git</c>, <c>.idea</c>, <c>.vscode</c>, <c>.vs</c>.</summary>
    ProjectState,

    /// <summary>The person's own folders (Documents, Desktop, Downloads, Movies, Music, Pictures), for what a rule found.</summary>
    UserFolder,

    /// <summary>The home folder itself, or a folder that holds it: deleting it would take everything.</summary>
    Home,

    /// <summary>Notcho's own folder.</summary>
    Notcho
}

/// <summary>
/// The places nothing Notcho cleans may ever delete, whichever feature asks: Disk space's rows and automatic cleans, the
/// uninstaller's leftovers, large files, duplicates and the disk map all ask here before anything goes. A path is refused
/// when it is a protected place, is inside one, or holds one (deleting a folder takes what's in it). Plain string work on
/// full paths, the same on every head, so it's tested without touching the disk; the folders it names are given to it,
/// so tests can pretend to be any system.
/// </summary>
/// <remarks>
/// This sits on top of each feature's own rules (links never followed, the person's ignored folders, what's measured again
/// before it's deleted), never in place of them: it's the last word, and it only ever says no.
/// </remarks>
public sealed class ProtectedPlaces
{
    /// <summary>Folders and files, by name, that are never deleted wherever they are, nor any folder holding one.</summary>
    static readonly (string Name, ProtectedReason Reason)[] Names =
    [
        (".ssh", ProtectedReason.Secret),
        (".gnupg", ProtectedReason.Secret),
        (".kube", ProtectedReason.Secret),
        ("kubeconfig", ProtectedReason.Secret),
        (".aws", ProtectedReason.Secret),
        (".azure", ProtectedReason.Secret),
        (".docker", ProtectedReason.Secret),
        (".password-store", ProtectedReason.Secret),
        (".netrc", ProtectedReason.Secret),
        (".npmrc", ProtectedReason.Secret),
        (".pypirc", ProtectedReason.Secret),
        ("Keychains", ProtectedReason.Secret),
        ("Docker.raw", ProtectedReason.Store),
        ("Docker.qcow2", ProtectedReason.Store),
        ("ext4.vhdx", ProtectedReason.Store),
        (".git", ProtectedReason.ProjectState),
        (".idea", ProtectedReason.ProjectState),
        (".vscode", ProtectedReason.ProjectState),
        (".vs", ProtectedReason.ProjectState),
        (".fleet", ProtectedReason.ProjectState)
    ];

    /// <summary>Name beginnings that are never deleted: the fonts' and icons' caches.</summary>
    /// <summary>
    /// Editors' folders for a project. Inside something a tool makes again (build output, a package cache) they're the
    /// tool's copy, shipped in a package, not the person's settings, so they don't keep it from going.
    /// </summary>
    static readonly string[] EditorFolders = [".idea", ".vscode", ".vs", ".fleet"];

    static readonly (string Prefix, ProtectedReason Reason)[] Prefixes =
    [
        ("com.apple.iconservices", ProtectedReason.SystemCache),
        ("com.apple.FontRegistry", ProtectedReason.SystemCache),
        ("com.apple.fontd", ProtectedReason.SystemCache),
        ("FontCache", ProtectedReason.SystemCache),
        ("IconCache", ProtectedReason.SystemCache),
        ("iconcache_", ProtectedReason.SystemCache),
        ("fontconfig", ProtectedReason.SystemCache)
    ];

    readonly DevOsKind os;
    readonly string home;
    readonly IReadOnlyList<string> systemRoots;
    readonly IReadOnlyList<string> userFolders;
    readonly IReadOnlyList<string> notchoFolders;
    readonly StringComparison comparison;

    /// <summary>The protected places of the system this runs on.</summary>
    public static ProtectedPlaces Here { get; } = ForThisComputer();

    /// <param name="os">Which system's names to use.</param>
    /// <param name="home">The home folder.</param>
    /// <param name="systemRoots">The system's own folders, refused whole (with what's in them) whatever asks.</param>
    /// <param name="userFolders">The person's own folders: refused for what a rule found, allowed for what they picked.</param>
    /// <param name="notchoFolders">Notcho's own folders.</param>
    public ProtectedPlaces(DevOsKind os, string home, IEnumerable<string> systemRoots, IEnumerable<string> userFolders, IEnumerable<string> notchoFolders)
    {
        this.os = os;
        this.comparison = os == DevOsKind.Linux ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        this.home = Clean(home);
        this.systemRoots = systemRoots.Where(r => r.Length > 0).Select(Clean).ToList();
        this.userFolders = userFolders.Where(f => f.Length > 0).Select(Clean).ToList();
        this.notchoFolders = notchoFolders.Where(f => f.Length > 0).Select(Clean).ToList();
    }

    /// <summary>
    /// Why <paramref name="path"/> may not be deleted, or <see cref="ProtectedReason.None"/> when it may.
    /// <paramref name="chosen"/> are folders the person chose for this very purpose (Disk space's project folders): what a
    /// rule found inside one of them isn't refused for being in their own folders.
    /// </summary>
    public ProtectedReason Why(string path, ProtectedUse use, IEnumerable<string>? chosen = null)
    {
        if (String.IsNullOrWhiteSpace(path))
            return ProtectedReason.System;
        var full = Clean(path);
        if (IsDriveRoot(full))
            return ProtectedReason.System;

        var byName = this.ByName(full);
        if (byName != ProtectedReason.None)
            return byName;
        // The home folder before the system's: it holds some of them (the Keychains), and "it's your home" is the truer no.
        if (this.IsSameOrInside(this.home, full))
            return ProtectedReason.Home;
        if (this.systemRoots.Any(r => this.IsSameOrInside(full, r) || this.IsInside(r, full)))
            return ProtectedReason.System;
        if (this.notchoFolders.Any(n => this.IsSameOrInside(full, n) || this.IsInside(n, full)))
            return ProtectedReason.Notcho;
        // A person's own folder itself, or one holding it, is never deleted, even picked: only what's inside it.
        if (this.userFolders.Any(u => this.IsSameOrInside(u, full)))
            return ProtectedReason.UserFolder;
        if (use == ProtectedUse.Found && this.InUserFolder(full) && !(chosen ?? []).Any(c => this.IsSameOrInside(full, Clean(c))))
            return ProtectedReason.UserFolder;
        return ProtectedReason.None;
    }

    /// <summary>Whether <paramref name="path"/> may be deleted.</summary>
    public bool Allows(string path, ProtectedUse use, IEnumerable<string>? chosen = null) => this.Why(path, use, chosen) == ProtectedReason.None;

    /// <summary>
    /// Whether a folder about to be deleted whole holds a protected name anywhere below it: a project's build folder that
    /// somehow holds a <c>.git</c>, a cache that holds a key. Walks the folder without following links, so call it on what's
    /// about to go, not on everything a scan sees.
    /// </summary>
    /// <param name="remade">
    /// The folder is something its tool makes again (a project's build output, a cache): an editor's folder inside it is
    /// a package's own copy and doesn't count. A <c>.git</c> and secrets always do.
    /// </param>
    public bool HoldsProtected(string folder, bool remade = false)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            ReturnSpecialDirectories = false
        };
        try
        {
            return Directory.Exists(folder)
                && Directory.EnumerateFileSystemEntries(folder, "*", options).Select(Path.GetFileName)
                    .Where(n => !(remade && EditorFolders.Any(f => String.Equals(f, n, this.comparison))))
                    .Any(n => this.NameReason(n!) != ProtectedReason.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Can't tell what's in it: say it does, so it isn't deleted blind.
            return true;
        }
    }

    ProtectedReason ByName(string full)
    {
        var parts = full.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        return parts.Select(this.NameReason).FirstOrDefault(r => r != ProtectedReason.None);
    }

    ProtectedReason NameReason(string name)
    {
        var exact = Names.FirstOrDefault(n => String.Equals(n.Name, name, this.comparison)).Reason;
        if (exact != ProtectedReason.None)
            return exact;
        // .env and .env.local, .env.production: never .envrc's neighbours like .environment folders of a tool.
        if (String.Equals(name, ".env", this.comparison) || name.StartsWith(".env.", this.comparison))
            return ProtectedReason.Secret;
        return Prefixes.FirstOrDefault(p => name.StartsWith(p.Prefix, this.comparison)).Reason;
    }

    bool InUserFolder(string full) => this.userFolders.Any(u => this.IsInside(full, u));

    bool IsSameOrInside(string path, string folder) => String.Equals(path, folder, this.comparison) || this.IsInside(path, folder);

    bool IsInside(string path, string folder)
    {
        var withSeparator = folder.EndsWith('/') || folder.EndsWith('\\') ? folder : folder + (this.os == DevOsKind.Windows ? "\\" : "/");
        return path.Length > withSeparator.Length && path.StartsWith(withSeparator, this.comparison);
    }

    static bool IsDriveRoot(string full) => full is "/" || (full.Length <= 3 && full.Length >= 2 && full[1] == ':');

    /// <summary>A path without a trailing separator (but a root keeps its own), with Windows' separators as they were given.</summary>
    static string Clean(string path)
    {
        var trimmed = path.Trim();
        var stripped = trimmed.TrimEnd('/', '\\');
        if (stripped.Length == 0)
            return "/";
        return stripped.Length == 2 && stripped[1] == ':' ? stripped + "\\" : stripped;
    }

    static ProtectedPlaces ForThisComputer()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var notcho = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Notcho"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Notcho")
        };
        if (OperatingSystem.IsWindows())
        {
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            return new ProtectedPlaces(DevOsKind.Windows, home,
                [windows, Path.Combine(Path.GetPathRoot(windows) ?? "C:\\", "Recovery"), Path.Combine(Path.GetPathRoot(windows) ?? "C:\\", "System Volume Information"), Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData) is { Length: > 0 } data ? Path.Combine(data, "Microsoft") : ""],
                UserFolders(home, "Documents", "Desktop", "Downloads", "Videos", "Music", "Pictures", "OneDrive"),
                notcho);
        }
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst())
        {
            return new ProtectedPlaces(DevOsKind.MacOS, home,
                ["/System", "/bin", "/sbin", "/usr/bin", "/usr/sbin", "/usr/lib", "/usr/libexec", "/usr/share", "/private/etc", "/private/var/db", "/private/var/root", "/Library/Apple", "/Library/Keychains", Path.Combine(home, "Library", "Keychains"), Path.Combine(home, "Library", "Mobile Documents")],
                UserFolders(home, "Documents", "Desktop", "Downloads", "Movies", "Music", "Pictures"),
                notcho);
        }
        return new ProtectedPlaces(DevOsKind.Linux, home,
            ["/bin", "/sbin", "/boot", "/etc", "/lib", "/lib64", "/usr/bin", "/usr/sbin", "/usr/lib", "/usr/share", "/proc", "/sys", "/dev", "/run", "/root", "/var/lib"],
            UserFolders(home, "Documents", "Desktop", "Downloads", "Videos", "Music", "Pictures"),
            notcho);
    }

    static IEnumerable<string> UserFolders(string home, params string[] names) => names.Select(n => Path.Combine(home, n));
}

/// <summary>Which system's protected places to use: the SDK's own, so it needs nothing of a chip's.</summary>
public enum DevOsKind { MacOS, Windows, Linux }
