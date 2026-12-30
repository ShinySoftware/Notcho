namespace Notcho.Services;

/// <summary>Where a row is listed on the Tidy tab.</summary>
public enum TidyGroup { Projects, Xcode, Caches, System, YourFiles }

/// <summary>How an item's folders are cleaned.</summary>
public enum TidyHow
{
    /// <summary>The folders go, whole: a cache its tool makes again.</summary>
    Whole,
    /// <summary>
    /// What's in each folder goes, those entries untouched for <see cref="TidyItem.OlderThan"/>, and the folder stays: temp,
    /// the Trash, app caches.
    /// </summary>
    Contents,
    /// <summary>
    /// Measured from its folders, or asked of the tool that owns them, and cleaned by that tool (Xcode's unavailable
    /// simulators, Docker's build cache, Time Machine's local snapshots).
    /// </summary>
    Tool,
    /// <summary>
    /// What can't be made again (a large file, an installer, a phone's backup): listed item by item for the person to pick,
    /// never ticked to start with nor taken by an automatic clean, and only ever put in the Trash, never deleted for good.
    /// </summary>
    Trash
}

/// <summary>One of the person's own files (or a phone's backup folder) that a <see cref="TidyHow.Trash"/> row lists.</summary>
/// <param name="Name">What it's called on the row: the file's name, or the device a backup is of.</param>
/// <param name="LastUsed">When it was last opened (or written, where the file system doesn't keep that), or backed up.</param>
public sealed record FoundFile(string Path, string Name, long Bytes, DateTime LastUsed);

/// <summary>A kind of project whose build output can go: what marks one, and the folders beside it that are its output.</summary>
/// <param name="Id">Saved in the chosen rows: never renamed.</param>
/// <param name="Markers">A file or folder name (<c>package.json</c>), or an extension (<c>.csproj</c>), that marks a project.</param>
/// <param name="Outputs">The folders beside a marker that are build output.</param>
public sealed record ProjectKind(string Id, IReadOnlyList<string> Markers, IReadOnlyList<string> Outputs);

/// <summary>A project's build output, measured.</summary>
/// <param name="Kind">Its <see cref="ProjectKind.Id"/>.</param>
/// <param name="Project">The folder the marker is in.</param>
/// <param name="Paths">Its output folders, those there are.</param>
/// <param name="Bytes">What they hold.</param>
/// <param name="Newest">When the newest file in them was written: how recently the project was built.</param>
public sealed record BuildOutput(string Kind, string Project, IReadOnlyList<string> Paths, long Bytes, DateTime Newest);

/// <summary>Something outside projects that can be cleaned: a tool's cache, Xcode's leftovers, temp, the Trash.</summary>
/// <param name="Id">Saved in the chosen rows: never renamed.</param>
/// <param name="Paths">The folders it is, on this system; those not there are passed over.</param>
/// <param name="OlderThan">For <see cref="TidyHow.Contents"/>: only entries untouched this long go. Zero: all of them.</param>
/// <param name="Skip">For <see cref="TidyHow.Contents"/>: entries left, by full path or by name (another row's folder, a <c>desktop.ini</c>).</param>
public sealed record TidyItem(string Id, TidyGroup Group, IReadOnlyList<string> Paths, TidyHow How = TidyHow.Whole, TimeSpan OlderThan = default, IReadOnlyList<string>? Skip = null);

/// <summary>An item as measured: what a clean would delete, and the bytes it holds.</summary>
/// <param name="Targets">The folders (or, for <see cref="TidyHow.Contents"/>, the entries in them) a clean deletes.</param>
/// <param name="Blocked">A folder is there but can't be read (the Mac's Trash without Full Disk Access): its size isn't known.</param>
/// <param name="Files">For <see cref="TidyHow.Trash"/>: each thing found, for the person to pick from.</param>
/// <param name="Where">The first of its folders that's there, for the row's second line.</param>
public sealed record ItemUse(TidyItem Item, IReadOnlyList<string> Targets, long Bytes, bool Blocked, IReadOnlyList<FoundFile>? Files = null, string? Where = null);

/// <summary>What was deleted: the bytes freed, and the files that couldn't be (in use, or not ours to delete).</summary>
/// <param name="Files">The files deleted, links among them; folders aren't counted. 0 when it isn't known.</param>
/// <param name="Protected">
/// What was left because <see cref="ProtectedPlaces"/> refused it at the last moment: a folder that came to hold a
/// <c>.git</c> or an <c>.env</c>, a place that's protected.
/// </param>
public readonly record struct Freed(long Bytes, int Failed, int Files = 0, int Protected = 0)
{
    public static Freed operator +(Freed a, Freed b) => new(a.Bytes + b.Bytes, a.Failed + b.Failed, a.Files + b.Files, a.Protected + b.Protected);
}

/// <summary>Which system's folders to name.</summary>
public enum DevOs { MacOS, Windows, Linux }

/// <summary>
/// Finding, measuring and deleting what can be made again: projects' build output, developer tools' caches, Xcode's
/// leftovers, and the system's temp, Trash, crash reports and old caches. Plain file work, the same on every head.
/// </summary>
/// <remarks>
/// Never follows a link: a symbolic link or junction is neither searched, measured nor deleted through (only the link
/// itself goes, when it's inside what's being deleted). Build output is only build output beside its project's marker,
/// so a <c>bin</c> of scripts or a <c>build</c> folder of sources is left alone.
/// </remarks>
public static class DevSpace
{
    /// <summary>How deep under a chosen folder projects are looked for.</summary>
    public const int MaxDepth = 12;

    /// <summary>Temp files, app caches and logs untouched this long can go: what Windows' own Disk Cleanup leaves alone.</summary>
    public static readonly TimeSpan Untouched = TimeSpan.FromDays(7);

    /// <summary>The kinds of project, in the order the tab lists them.</summary>
    public static readonly IReadOnlyList<ProjectKind> AllKinds =
    [
        new("projects-dotnet", [".csproj", ".fsproj", ".vbproj"], ["bin", "obj"]),
        new("projects-node", ["package.json"], ["node_modules"]),
        new("projects-rust", ["Cargo.toml"], ["target"]),
        new("projects-gradle", ["build.gradle", "build.gradle.kts"], ["build", ".gradle"]),
        new("projects-xcode", [".xcodeproj"], ["build"])
    ];

    /// <summary>The kinds this system has: Xcode's only on a Mac.</summary>
    public static IReadOnlyList<ProjectKind> Kinds(DevOs os) => AllKinds.Where(k => os == DevOs.MacOS || k.Id != "projects-xcode").ToList();

    /// <summary>Folders never looked inside for projects: other tools' own, and what's already output.</summary>
    static readonly HashSet<string> NotSearched = new(StringComparer.OrdinalIgnoreCase) { "node_modules", "artifacts", "Pods", "DerivedData" };

    /// <summary>One folder's entries, as they are: hidden ones included, links not followed, unreadable ones passed over.</summary>
    static readonly EnumerationOptions Entries = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false
    };

    static StringComparer PathComparer => OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    /// <summary>The names people give the folder they keep their code in, under their home, Desktop or Documents.</summary>
    static readonly string[] UsualNames = ["dev", "Developer", "Projects", "source/repos", "src", "code", "repos", "git", "GitHub"];

    /// <summary>
    /// The folders people keep their code in, those there are, when none are chosen: the usual names under the user's
    /// home, and under each of <paramref name="places"/> (the Desktop and Documents, which on Windows may live in
    /// OneDrive rather than the home folder). Without <paramref name="places"/>, the home's own Desktop and Documents.
    /// </summary>
    public static IReadOnlyList<string> DefaultFolders(string home, IEnumerable<string>? places = null)
    {
        var bases = new List<string> { home };
        bases.AddRange((places ?? [Path.Combine(home, "Desktop"), Path.Combine(home, "Documents")])
            .Where(p => !string.IsNullOrEmpty(p)));
        return bases
            .SelectMany(place => UsualNames.Select(name => Path.Combine(place, name)))
            .Where(Directory.Exists)
            .Select(Path.GetFullPath)
            .Distinct(PathComparer)
            .ToList();
    }

    /// <summary>
    /// Every project's build output under <paramref name="roots"/>, of the <paramref name="kinds"/> given, measured.
    /// Projects are looked for down to <see cref="MaxDepth"/>, never inside a hidden folder, <c>node_modules</c> or a
    /// project's own output. <paramref name="spare"/> are folders never offered, nor searched, nor anything holding them: the
    /// running app's own, and those the person chose to ignore.
    /// </summary>
    /// <param name="allows">
    /// Whether a project's output may be offered (<see cref="ProtectedPlaces"/>' answer): a project with any output folder
    /// refused is left out whole, as one touching a spared folder is.
    /// </param>
    public static IReadOnlyList<BuildOutput> FindBuildOutput(IEnumerable<string> roots, IReadOnlyList<ProjectKind> kinds, IReadOnlyCollection<string> spare, CancellationToken ct, Func<string, bool>? allows = null)
    {
        var found = new List<(ProjectKind Kind, DirectoryInfo Project)>();
        var seen = new HashSet<string>(PathComparer);
        var folders = new Stack<(DirectoryInfo Dir, int Depth)>();
        foreach (var root in roots.Where(Directory.Exists).Where(r => !spare.Any(s => Holds(s, r))))
            folders.Push((new DirectoryInfo(root), 0));

        while (folders.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (dir, depth) = folders.Pop();
            if (seen.Add(dir.FullName))
            {
                var entries = Children(dir);
                var matched = kinds.Where(k => entries.Any(e => Marks(k, e))).ToList();
                found.AddRange(matched.Select(k => (k, dir)));
                if (depth < MaxDepth)
                {
                    var outputs = matched.SelectMany(k => k.Outputs).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var next = entries
                        .OfType<DirectoryInfo>()
                        .Where(IsReal)
                        .Where(d => !d.Name.StartsWith('.') && !NotSearched.Contains(d.Name) && !outputs.Contains(d.Name) && !IsMarker(d, kinds))
                        .Where(d => !spare.Any(s => Holds(s, d.FullName)));
                    foreach (var child in next)
                        folders.Push((child, depth + 1));
                }
            }
        }

        // Measuring is most of the time, and the disk keeps up with more than one at once.
        return found
            .AsParallel()
            .WithCancellation(ct)
            .Select(f => Output(f.Kind, f.Project, spare, allows, ct))
            .OfType<BuildOutput>()
            .ToList();
    }

    /// <summary>Whether an entry is one of a kind's markers: its name, or its extension.</summary>
    static bool Marks(ProjectKind kind, FileSystemInfo entry) => kind.Markers.Any(m => m.StartsWith('.')
        ? entry.Extension.Equals(m, StringComparison.OrdinalIgnoreCase)
        : entry.Name.Equals(m, StringComparison.OrdinalIgnoreCase));

    /// <summary>A marker that's a folder (an <c>.xcodeproj</c>) is a bundle, not somewhere projects are.</summary>
    static bool IsMarker(DirectoryInfo dir, IReadOnlyList<ProjectKind> kinds) => kinds.Any(k => Marks(k, dir));

    /// <summary>A real folder: not a symbolic link, junction or other reparse point.</summary>
    internal static bool IsReal(DirectoryInfo dir) => dir.LinkTarget == null && !dir.Attributes.HasFlag(FileAttributes.ReparsePoint);

    /// <summary>A project's output folders, measured; null when it has none, or one touches a folder in <paramref name="spare"/>.</summary>
    static BuildOutput? Output(ProjectKind kind, DirectoryInfo project, IReadOnlyCollection<string> spare, Func<string, bool>? allows, CancellationToken ct)
    {
        var paths = kind.Outputs
            .Select(name => new DirectoryInfo(Path.Combine(project.FullName, name)))
            .Where(d => d.Exists && IsReal(d))
            .Select(d => d.FullName)
            .ToList();
        if (paths.Count == 0 || paths.Any(p => Touches(p, spare)) || (allows != null && !paths.All(allows)))
            return null;

        long bytes = 0;
        var newest = DateTime.MinValue;
        foreach (var path in paths)
        {
            var (size, last) = Measure(path, ct);
            bytes += size;
            newest = last > newest ? last : newest;
        }
        return new BuildOutput(kind.Id, project.FullName, paths, bytes, newest);
    }

    /// <summary>
    /// Whether cleaning <paramref name="path"/> would reach one of <paramref name="spare"/>: it's one of them, inside one, or
    /// holds one (and would take it along).
    /// </summary>
    public static bool Touches(string path, IReadOnlyCollection<string> spare) => spare.Any(s => Holds(s, path) || Holds(path, s));

    /// <summary>Whether <paramref name="path"/> is <paramref name="folder"/> or inside it.</summary>
    public static bool Holds(string folder, string path)
    {
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var inner = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return inner.Equals(root, comparison) || inner.StartsWith(root + Path.DirectorySeparatorChar, comparison);
    }

    /// <summary>
    /// What an item would delete now, and its size: its folders for <see cref="TidyHow.Whole"/> and
    /// <see cref="TidyHow.Tool"/>; for <see cref="TidyHow.Contents"/>, the entries in them untouched long enough. Nothing
    /// that touches a folder in <paramref name="spare"/> (the ones the person ignores) is ever among them, nor anything
    /// <paramref name="allows"/> refuses (<see cref="ProtectedPlaces"/>). A path with a <c>*</c> in it stands for every
    /// folder that matches (<see cref="Expand"/>).
    /// </summary>
    public static ItemUse Measure(TidyItem item, DateTime now, CancellationToken ct, IReadOnlyCollection<string>? spare = null, Func<string, bool>? allows = null)
    {
        spare ??= [];
        allows ??= _ => true;
        var existing = item.Paths.SelectMany(Expand).Where(Directory.Exists).ToList();
        var where = existing.FirstOrDefault();
        var there = existing.Where(p => item.How == TidyHow.Contents || (!Touches(p, spare) && allows(p))).ToList();
        var blocked = there.Any(p => !CanList(p));
        if (item.How != TidyHow.Contents)
            return new ItemUse(item, there, there.Sum(p => Measure(p, ct).Bytes), blocked, Where: where);

        var skip = item.Skip ?? [];
        var targets = new List<string>();
        long bytes = 0;
        var entries = there
            .SelectMany(p => Children(new DirectoryInfo(p)))
            .Where(e => !skip.Any(s => s.Equals(e.Name, StringComparison.OrdinalIgnoreCase) || PathComparer.Equals(s, e.FullName)))
            .Where(e => !Touches(e.FullName, spare))
            .Where(e => allows(e.FullName))
            // What ages out (temp, caches, logs) never takes a hidden entry: the system's own (/tmp/.X11-unix) are.
            .Where(e => item.OlderThan <= TimeSpan.Zero || !e.Name.StartsWith('.'));
        foreach (var entry in entries)
        {
            ct.ThrowIfCancellationRequested();
            var (size, newest) = entry is DirectoryInfo dir && IsReal(dir) ? Measure(dir.FullName, ct) : (Size(entry), entry.LastWriteTimeUtc);
            var touched = entry.LastWriteTimeUtc > newest ? entry.LastWriteTimeUtc : newest;
            if (item.OlderThan <= TimeSpan.Zero || touched < now - item.OlderThan)
            {
                targets.Add(entry.FullName);
                bytes += size;
            }
        }
        return new ItemUse(item, targets, bytes, blocked, Where: where);
    }

    /// <summary>
    /// A path with <c>*</c> in some of its parts (<c>…/User Data/*/Cache</c>, <c>…/iTunes/* Software Updates</c>) as every
    /// real folder that matches, those there are; a path without one as itself. Links are never followed into.
    /// </summary>
    public static IReadOnlyList<string> Expand(string pattern)
    {
        if (!pattern.Contains('*'))
            return [pattern];
        var root = Path.GetPathRoot(pattern) ?? "";
        var parts = pattern[root.Length..].Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        IEnumerable<string> found = [root];
        foreach (var part in parts)
        {
            var name = part;
            found = name.Contains('*')
                ? found.SelectMany(dir => SubFolders(dir, name)).ToList()
                : found.Select(dir => Path.Combine(dir, name)).ToList();
        }
        return found.ToList();
    }

    static IReadOnlyList<string> SubFolders(string dir, string pattern)
    {
        try
        {
            return Directory.Exists(dir)
                ? new DirectoryInfo(dir).EnumerateDirectories(pattern, Entries).Where(IsReal).Select(d => d.FullName).ToList()
                : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    static long Size(FileSystemInfo entry) => entry is FileInfo { LinkTarget: null } file ? file.Length : 0;

    /// <summary>Whether a folder that's there can be read: false for one the system keeps behind a permission.</summary>
    internal static bool CanList(string path)
    {
        try
        {
            using var entries = Directory.EnumerateFileSystemEntries(path).GetEnumerator();
            entries.MoveNext();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>What a folder holds, in bytes, and when its newest file was written; links are counted, not followed.</summary>
    public static (long Bytes, DateTime Newest) Measure(string path, CancellationToken ct)
    {
        long bytes = 0;
        var newest = DateTime.MinValue;
        Walk(new DirectoryInfo(path), file =>
        {
            ct.ThrowIfCancellationRequested();
            bytes += file.Length;
            newest = file.LastWriteTimeUtc > newest ? file.LastWriteTimeUtc : newest;
        });
        return (bytes, newest);
    }

    /// <summary>Every real file under a folder, never through a link.</summary>
    static void Walk(DirectoryInfo dir, Action<FileInfo> file)
    {
        if (!dir.Exists)
            return;
        foreach (var entry in Children(dir))
        {
            if (entry is DirectoryInfo child && IsReal(child))
                Walk(child, file);
            else if (entry is FileInfo { LinkTarget: null } real)
                file(real);
        }
    }

    internal static IReadOnlyList<FileSystemInfo> Children(DirectoryInfo dir)
    {
        try
        {
            return dir.EnumerateFileSystemInfos("*", Entries).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// Deletes a file, or a folder and all it holds, for good. Read-only files and folders are made writable first (Git's
    /// objects, Go's module cache); a link inside is taken away, never what it points at; a file that can't be deleted (in
    /// use, or another user's) is counted and left.
    /// </summary>
    /// <param name="keepEmpty">
    /// Leaves files of no length: for temp, caches and logs, where a live socket or pipe (a tmux session's, an agent's)
    /// looks like one, as .NET can't tell them apart. They free nothing, so nothing's lost by leaving them.
    /// </param>
    /// <param name="ct">
    /// Stops part way (Tidy's Stop) without throwing: what's deleted stays deleted and is counted, and the folder is left
    /// with the rest in it.
    /// </param>
    public static Freed Delete(string path, CancellationToken ct, bool keepEmpty = false)
    {
        var dir = new DirectoryInfo(path);
        if (dir.Exists)
            return IsReal(dir) ? DeleteTree(dir, ct, keepEmpty) : Remove(dir, 0);
        var file = new FileInfo(path);
        if (!file.Exists && file.LinkTarget == null)
            return default;
        return keepEmpty && file.LinkTarget == null && file.Length == 0 ? default : Remove(file, Size(file));
    }

    static Freed DeleteTree(DirectoryInfo dir, CancellationToken ct, bool keepEmpty)
    {
        // A folder that can't be written can't have what's in it deleted either.
        Writable(dir);
        var freed = default(Freed);
        var entries = Children(dir)
            .Where(e => !(keepEmpty && e is FileInfo { LinkTarget: null, Length: 0 }))
            .TakeWhile(_ => !ct.IsCancellationRequested);
        foreach (var entry in entries)
            freed += entry is DirectoryInfo child && IsReal(child) ? DeleteTree(child, ct, keepEmpty) : Remove(entry, Size(entry));
        return ct.IsCancellationRequested ? freed : freed + Remove(dir, 0);
    }

    static void Writable(FileSystemInfo entry)
    {
        try
        {
            if (entry.Attributes.HasFlag(FileAttributes.ReadOnly))
                entry.Attributes &= ~FileAttributes.ReadOnly;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Deleting it will say so.
        }
    }

    /// <summary>
    /// One file, link or (now empty) folder. Only a file with something in it counts as left: a folder that stays only
    /// holds what was left already, or kept.
    /// </summary>
    static Freed Remove(FileSystemInfo entry, long bytes)
    {
        // Asked before it's gone: a link to a folder is one thing deleted, as a file is.
        var link = entry.LinkTarget != null;
        try
        {
            Writable(entry);
            entry.Delete();
            return new Freed(bytes, 0, entry is FileInfo || link ? 1 : 0);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new Freed(0, bytes > 0 ? 1 : 0);
        }
    }

    /// <summary>
    /// Everything outside projects that can be cleaned on <paramref name="os"/>, where each is kept there, honouring the
    /// variables that move them (<c>NUGET_PACKAGES</c>, <c>npm_config_cache</c>, <c>GRADLE_USER_HOME</c>, <c>CARGO_HOME</c>,
    /// <c>GOMODCACHE</c>, <c>GOCACHE</c>, <c>XDG_CACHE_HOME</c>). Nothing here is something only this computer had: caches
    /// download again, Xcode copies device support again, temp and app caches only go when untouched for a week. Xcode's
    /// archives aren't here, as they hold the symbols that read a release's crash reports.
    /// </summary>
    /// <param name="localAppData">Windows' <c>%LOCALAPPDATA%</c>.</param>
    /// <param name="temp">The user's temp folder.</param>
    /// <param name="recycleBins">Windows: this user's folder in each drive's <c>$Recycle.Bin</c>.</param>
    /// <param name="appData">Windows' <c>%APPDATA%</c> (roaming); its usual place under the home folder when not given.</param>
    /// <param name="downloads">The Downloads folder; the home folder's when not given.</param>
    /// <param name="desktop">The Desktop, which on Windows may be in OneDrive; the home folder's when not given.</param>
    /// <remarks>
    /// The rows of <see cref="TidyGroup.YourFiles"/> (<see cref="TidyHow.Trash"/>) are here too, and so are the rows whose
    /// targets a scan finds itself rather than from folders (<see cref="DsStoreId"/>, <see cref="DockerId"/>,
    /// <see cref="TimeMachineId"/>): their paths are where to look, or none.
    /// </remarks>
    public static IReadOnlyList<TidyItem> Items(DevOs os, string home, string localAppData, string temp, Func<string, string?> env, IReadOnlyList<string> recycleBins, string? appData = null, string? downloads = null, string? desktop = null)
    {
        string Var(string name, string fallback) => env(name) is { Length: > 0 } value ? value : fallback;
        var mac = os == DevOs.MacOS;
        var windows = os == DevOs.Windows;
        string PerOs(string onMac, string onWindows, string onLinux) => os switch { DevOs.MacOS => onMac, DevOs.Windows => onWindows, _ => onLinux };

        var library = Path.Combine(home, "Library");
        var macCaches = Path.Combine(library, "Caches");
        var developer = Path.Combine(library, "Developer");
        var xdgCache = Var("XDG_CACHE_HOME", Path.Combine(home, ".cache"));
        var xdgData = Var("XDG_DATA_HOME", Path.Combine(home, ".local", "share"));
        var nugetData = windows ? Path.Combine(localAppData, "NuGet") : Path.Combine(home, ".local", "share", "NuGet");
        var cargo = Var("CARGO_HOME", Path.Combine(home, ".cargo"));
        var gradle = Var("GRADLE_USER_HOME", Path.Combine(home, ".gradle"));
        var goPath = Var("GOPATH", Path.Combine(home, "go"));
        appData ??= Path.Combine(home, "AppData", "Roaming");
        downloads ??= Path.Combine(home, "Downloads");
        desktop ??= Path.Combine(home, "Desktop");

        var items = new List<TidyItem>();
        if (mac)
        {
            var xcode = Path.Combine(developer, "Xcode");
            items.Add(new("xcode-derived-data", TidyGroup.Xcode, [Path.Combine(xcode, "DerivedData")], TidyHow.Contents));
            items.Add(new("xcode-device-support", TidyGroup.Xcode,
                new[] { "iOS", "watchOS", "tvOS", "visionOS", "macOS" }.Select(p => Path.Combine(xcode, $"{p} DeviceSupport")).ToList(), TidyHow.Contents));
            items.Add(new("xcode-simulator-caches", TidyGroup.Xcode,
                [Path.Combine(developer, "CoreSimulator", "Caches"), Path.Combine(library, "Logs", "CoreSimulator")], TidyHow.Contents));
            items.Add(new("xcode-previews", TidyGroup.Xcode, [Path.Combine(xcode, "UserData", "Previews")], TidyHow.Contents));
            items.Add(new("xcode-unavailable-simulators", TidyGroup.Xcode, [], TidyHow.Tool));
        }

        items.AddRange(
        [
            new("nuget-packages", TidyGroup.Caches, [Var("NUGET_PACKAGES", Path.Combine(home, ".nuget", "packages"))]),
            new("nuget-downloads", TidyGroup.Caches,
                [Var("NUGET_HTTP_CACHE_PATH", Path.Combine(nugetData, "http-cache")), Path.Combine(nugetData, "v3-cache"), Path.Combine(nugetData, "plugins-cache")]),
            new("npm", TidyGroup.Caches, [Path.Combine(Var("npm_config_cache", windows ? Path.Combine(localAppData, "npm-cache") : Path.Combine(home, ".npm")), "_cacache")]),
            new("yarn", TidyGroup.Caches, [PerOs(Path.Combine(macCaches, "Yarn"), Path.Combine(localAppData, "Yarn", "Cache"), Path.Combine(xdgCache, "yarn"))]),
            new("pnpm", TidyGroup.Caches, [PerOs(Path.Combine(library, "pnpm", "store"), Path.Combine(localAppData, "pnpm", "store"), Path.Combine(xdgData, "pnpm", "store"))]),
            new("bun", TidyGroup.Caches, [Path.Combine(Var("BUN_INSTALL", Path.Combine(home, ".bun")), "install", "cache")]),
            new("pip", TidyGroup.Caches, [PerOs(Path.Combine(macCaches, "pip"), Path.Combine(localAppData, "pip", "Cache"), Path.Combine(xdgCache, "pip"))]),
            new("gradle", TidyGroup.Caches, [Path.Combine(gradle, "caches"), Path.Combine(gradle, "wrapper", "dists")]),
            new("maven", TidyGroup.Caches, [Path.Combine(home, ".m2", "repository")]),
            new("cargo", TidyGroup.Caches, [Path.Combine(cargo, "registry", "cache"), Path.Combine(cargo, "registry", "src")]),
            new("go-modules", TidyGroup.Caches, [Var("GOMODCACHE", Path.Combine(goPath, "pkg", "mod"))]),
            new("go-build", TidyGroup.Caches, [Var("GOCACHE", PerOs(Path.Combine(macCaches, "go-build"), Path.Combine(localAppData, "go-build"), Path.Combine(xdgCache, "go-build")))])
        ]);
        if (!windows)
            items.Add(new("homebrew", TidyGroup.Caches, [mac ? Path.Combine(macCaches, "Homebrew") : Path.Combine(xdgCache, "Homebrew")]));
        if (mac)
            items.Add(new("cocoapods", TidyGroup.Caches, [Path.Combine(macCaches, "CocoaPods")]));

        // Measured only where docker is, and cleaned by it: its images, containers and volumes are never touched.
        items.Add(new(DockerId, TidyGroup.Caches, [], TidyHow.Tool));

        // The VS Code family's caches, beside (never in) the settings and extensions kept in the same folder.
        var codeSupport = PerOs(Path.Combine(library, "Application Support"), appData, Var("XDG_CONFIG_HOME", Path.Combine(home, ".config")));
        items.Add(new("vscode-caches", TidyGroup.Caches,
            CodeEditors.SelectMany(editor => CodeCaches.Select(cache => Path.Combine(codeSupport, editor, cache))).ToList(), TidyHow.Contents, Untouched));
        items.Add(new("jetbrains-caches", TidyGroup.Caches,
            [PerOs(Path.Combine(macCaches, "JetBrains"), Path.Combine(localAppData, "JetBrains", "*", "caches"), Path.Combine(xdgCache, "JetBrains"))], TidyHow.Contents, Untouched));

        // Models are made again only by downloading gigabytes: never ticked to start with, and the row says so.
        items.Add(new(OllamaId, TidyGroup.Caches, [Var("OLLAMA_MODELS", Path.Combine(home, ".ollama", "models"))]));
        items.Add(new(HuggingFaceId, TidyGroup.Caches, [Var("HF_HUB_CACHE", Path.Combine(Var("HF_HOME", Path.Combine(xdgCache, "huggingface")), "hub"))]));

        // Browsers' caches only: never a profile, extensions, cookies or history.
        if (mac)
            items.Add(new("browser-safari", TidyGroup.Caches,
                [Path.Combine(macCaches, "com.apple.Safari"), Path.Combine(library, "Containers", "com.apple.Safari", "Data", "Library", "Caches")], TidyHow.Contents, Untouched));
        items.Add(Chromium("browser-chrome", PerOs(Path.Combine(macCaches, "Google", "Chrome"), Path.Combine(localAppData, "Google", "Chrome", "User Data"), Path.Combine(xdgCache, "google-chrome"))));
        items.Add(Chromium("browser-edge", PerOs(Path.Combine(macCaches, "Microsoft Edge"), Path.Combine(localAppData, "Microsoft", "Edge", "User Data"), Path.Combine(xdgCache, "microsoft-edge"))));
        items.Add(Chromium("browser-brave", PerOs(Path.Combine(macCaches, "BraveSoftware", "Brave-Browser"), Path.Combine(localAppData, "BraveSoftware", "Brave-Browser", "User Data"), Path.Combine(xdgCache, "BraveSoftware", "Brave-Browser"))));
        items.Add(new("browser-firefox", TidyGroup.Caches,
            [Path.Combine(PerOs(Path.Combine(macCaches, "Firefox", "Profiles"), Path.Combine(localAppData, "Mozilla", "Firefox", "Profiles"), Path.Combine(xdgCache, "mozilla", "firefox")), "*", "cache2", "entries")], TidyHow.Contents, Untouched));

        items.Add(new("temp", TidyGroup.System, [temp], TidyHow.Contents, Untouched));
        items.Add(new("trash", TidyGroup.System, os switch
        {
            DevOs.MacOS => [Path.Combine(home, ".Trash")],
            DevOs.Windows => recycleBins,
            _ => [Path.Combine(xdgData, "Trash", "files"), Path.Combine(xdgData, "Trash", "info")]
        }, TidyHow.Contents, Skip: ["desktop.ini", ".DS_Store"]));
        if (mac)
            items.Add(new("crash-reports", TidyGroup.System, [Path.Combine(library, "Logs", "DiagnosticReports")], TidyHow.Contents));
        if (windows)
        {
            var wer = Path.Combine(localAppData, "Microsoft", "Windows", "WER");
            items.Add(new("crash-reports", TidyGroup.System,
                [Path.Combine(localAppData, "CrashDumps"), Path.Combine(wer, "ReportArchive"), Path.Combine(wer, "ReportQueue")], TidyHow.Contents));
        }
        if (mac)
        {
            items.Add(new(TimeMachineId, TidyGroup.System, [], TidyHow.Tool));
            items.Add(new("mail-downloads", TidyGroup.System, [Path.Combine(library, "Containers", "com.apple.mail", "Data", "Library", "Mail Downloads")], TidyHow.Contents, Untouched));
        }
        items.Add(new(DsStoreId, TidyGroup.System, []));
        if (mac)
            items.Add(new("logs", TidyGroup.System, [Path.Combine(library, "Logs")], TidyHow.Contents, Untouched,
                [Path.Combine(library, "Logs", "DiagnosticReports"), Path.Combine(library, "Logs", "CoreSimulator")]));

        // The rest of the caches folder: every other row's folder in it is left to that row, so nothing is counted twice.
        if (!windows)
        {
            var caches = mac ? macCaches : xdgCache;
            var others = items.SelectMany(i => i.Paths).Where(p => Holds(caches, p) && !Holds(p, caches)).Select(p => FirstUnder(caches, p)).Distinct().ToList();
            items.Add(new("app-caches", TidyGroup.System, [caches], TidyHow.Contents, Untouched, others));
        }

        // What can't be made again, only ever put in the Trash: after the caches, so none of it is left to another row.
        items.Add(new(LargeFilesId, TidyGroup.YourFiles, [home], TidyHow.Trash));
        items.Add(new(InstallersId, TidyGroup.YourFiles, [downloads, desktop], TidyHow.Trash));
        if (mac)
            items.Add(new(PhoneBackupsId, TidyGroup.YourFiles, [Path.Combine(library, "Application Support", "MobileSync", "Backup")], TidyHow.Trash));
        if (windows)
            items.Add(new(PhoneBackupsId, TidyGroup.YourFiles, [Path.Combine(appData, "Apple Computer", "MobileSync", "Backup"), Path.Combine(home, "Apple", "MobileSync", "Backup")], TidyHow.Trash));
        items.Add(new(PhoneFirmwareId, TidyGroup.YourFiles, os switch
        {
            DevOs.MacOS => [Path.Combine(library, "iTunes", "* Software Updates"), downloads],
            DevOs.Windows => [Path.Combine(appData, "Apple Computer", "iTunes", "* Software Updates"), downloads],
            _ => [downloads]
        }, TidyHow.Trash));

        // A path named twice (NuGet's downloads, moved to where they already are) is measured and deleted once.
        var comparer = windows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        return items.Select(i => i with { Paths = i.Paths.Distinct(comparer).ToList() }).ToList();
    }

    /// <summary>Rows whose targets a scan finds or asks for itself, by id (stored: never renamed).</summary>
    public const string DockerId = "docker-build-cache";
    public const string TimeMachineId = "time-machine-snapshots";
    public const string DsStoreId = "ds-store";
    public const string OllamaId = "ollama-models";
    public const string HuggingFaceId = "huggingface-models";
    public const string LargeFilesId = "large-files";
    public const string InstallersId = "installers";
    public const string PhoneBackupsId = "phone-backups";
    public const string PhoneFirmwareId = "phone-firmware";

    /// <summary>The VS Code family, by the folder each keeps its own in.</summary>
    static readonly string[] CodeEditors = ["Code", "Code - Insiders", "VSCodium"];

    /// <summary>What in an editor's folder is cache: never <c>User</c> (its settings) or <c>extensions</c>.</summary>
    static readonly string[] CodeCaches = ["Cache", "CachedData", "CachedExtensionVSIXs", "Code Cache", "GPUCache", "logs"];

    /// <summary>
    /// A Chromium browser's caches in every profile under <paramref name="profiles"/>: the web cache and the compiled
    /// scripts, which are only ever cache, never the profile's other folders.
    /// </summary>
    static TidyItem Chromium(string id, string profiles) => new(id, TidyGroup.Caches,
        [Path.Combine(profiles, "*", "Cache", "Cache_Data"), Path.Combine(profiles, "*", "Code Cache", "js"), Path.Combine(profiles, "*", "Code Cache", "wasm")],
        TidyHow.Contents, Untouched);

    /// <summary>The entry directly inside <paramref name="root"/> that holds <paramref name="path"/>.</summary>
    static string FirstUnder(string root, string path)
    {
        var rest = Path.GetRelativePath(root, path);
        var first = rest.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
        return Path.Combine(root, first);
    }

    /// <summary>The system this is running on.</summary>
    public static DevOs ThisOs => OperatingSystem.IsWindows() ? DevOs.Windows : OperatingSystem.IsMacOS() ? DevOs.MacOS : DevOs.Linux;

    /// <summary>Everything outside projects, as this system keeps it.</summary>
    public static IReadOnlyList<TidyItem> Items() => Items(
        ThisOs,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Path.TrimEndingDirectorySeparator(Path.GetTempPath()),
        Environment.GetEnvironmentVariable,
        RecycleBins(),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));

    /// <summary>Windows: this user's folder in the Recycle Bin of each fixed drive. Empty anywhere else.</summary>
    static IReadOnlyList<string> RecycleBins()
    {
        if (!OperatingSystem.IsWindows())
            return [];
        var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
        if (sid == null)
            return [];
        return DriveInfo.GetDrives()
            .Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
            .Select(d => Path.Combine(d.RootDirectory.FullName, "$Recycle.Bin", sid))
            .ToList();
    }
}
