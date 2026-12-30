using System.Globalization;
using System.Xml;

namespace Notcho.Services;

/// <summary>
/// Finding the person's own files that Disk space offers to put in the Trash (<see cref="TidyGroup.YourFiles"/>): large
/// files not opened for a while, installers, phones' backups and their software updates; and, on the same walk of the home
/// folder, the folders' view settings (<c>.DS_Store</c>, <c>Thumbs.db</c>). Plain file work, the same on every head, with
/// the system's protected places given to it, so tests can pretend to be any system.
/// </summary>
/// <remarks>
/// Never follows a link, never looks inside a hidden folder, an app's or a library's bundle, the system's own folder of
/// app data (<c>~/Library</c>, <c>AppData</c>) or any folder <see cref="ProtectedPlaces"/> refuses, and never offers a
/// file it refuses. What it finds is only ever picked by the person, item by item.
/// </remarks>
public static class YourFiles
{
    /// <summary>How deep under the home folder large files are looked for.</summary>
    public const int MaxDepth = 20;

    /// <summary>How deep under Downloads and the Desktop installers and software updates are looked for.</summary>
    public const int InstallerDepth = 3;

    /// <summary>An installer smaller than this is left out: it frees too little to be worth a look.</summary>
    public const long InstallerMinBytes = 5 * 1000 * 1000;

    /// <summary>The sizes a large file can be set to start at, in megabytes; the middle one to start with.</summary>
    public static readonly IReadOnlyList<int> SizeChoices = [50, 100, 500];

    /// <summary>How long a large file can be set to have gone unopened, in months; the middle one to start with.</summary>
    public static readonly IReadOnlyList<int> MonthChoices = [3, 6, 12];

    /// <summary>The folders' view settings each system leaves in every folder it shows, made again when it's next opened.</summary>
    public static readonly IReadOnlyList<string> LitterNames = [".DS_Store", "Thumbs.db"];

    /// <summary>
    /// Folders that are an app's or a library's whole (a Mac shows them as one file): what's inside belongs to the app, and
    /// a file taken out of one breaks it (a photo library's originals).
    /// </summary>
    static readonly string[] BundleExtensions =
    [
        ".app", ".photoslibrary", ".photolibrary", ".migratedphotolibrary", ".aplibrary", ".musiclibrary", ".tvlibrary",
        ".imovielibrary", ".theater", ".fcpbundle", ".logicx", ".band", ".bundle", ".framework", ".plugin", ".kext",
        ".xcarchive", ".lrdata", ".vmwarevm", ".pvm", ".utm", ".sparsebundle"
    ];

    /// <summary>Library folders named without an extension that are bundles all the same.</summary>
    static readonly string[] BundleNames = ["Photo Booth Library"];

    /// <summary>Folders never looked inside for large files: other tools' own, which a large file in is part of.</summary>
    static readonly string[] NotSearched = ["node_modules", "Pods", "DerivedData"];

    /// <summary>Windows' cloud placeholders (OneDrive's files not on this computer): their size isn't on the disk.</summary>
    const FileAttributes CloudOnly = FileAttributes.Offline | (FileAttributes)0x40000 | (FileAttributes)0x400000;

    static readonly EnumerationOptions Entries = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false
    };

    /// <summary>
    /// When a file was last used: the latest of when it was last opened (where the file system keeps it), written and
    /// made, so a file read lately, or copied here lately, counts as used.
    /// </summary>
    public static DateTime LastUsed(FileSystemInfo entry)
    {
        var write = entry.LastWriteTimeUtc;
        var access = entry.LastAccessTimeUtc;
        var made = entry.CreationTimeUtc;
        var latest = access > write ? access : write;
        return made > latest ? made : latest;
    }

    /// <summary>
    /// A file big enough to offer, its times read again from the file itself on Windows: a folder's listing gives them from
    /// the folder's own entry, which NTFS brings up to date lazily, so a file opened lately could still look unused there.
    /// Only the few files over the size are read again, never every file walked.
    /// </summary>
    static FileInfo Fresh(FileInfo file)
    {
        if (OperatingSystem.IsWindows())
            file.Refresh();
        return file;
    }

    /// <summary>Whether a file is an installer on <paramref name="os"/>: a disk image or package, and on Windows an MSI or a setup program.</summary>
    public static bool IsInstaller(string name, DevOs os)
    {
        var extension = Path.GetExtension(name);
        if (extension.Equals(".dmg", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".pkg", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".iso", StringComparison.OrdinalIgnoreCase))
            return true;
        if (os != DevOs.Windows)
            return false;
        if (extension.Equals(".msi", StringComparison.OrdinalIgnoreCase))
            return true;
        var stem = Path.GetFileNameWithoutExtension(name);
        return extension.Equals(".exe", StringComparison.OrdinalIgnoreCase)
            && (stem.Contains("setup", StringComparison.OrdinalIgnoreCase) || stem.Contains("install", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Whether a file is a phone's software update (firmware), which the computer downloads again when it's needed.</summary>
    public static bool IsFirmware(string name) => Path.GetExtension(name).Equals(".ipsw", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a folder is never walked into: hidden, a link, a bundle, or a tool's own.</summary>
    static bool Skips(DirectoryInfo dir)
        => dir.Name.StartsWith('.')
            || !DevSpace.IsReal(dir)
            || BundleExtensions.Any(e => dir.Name.EndsWith(e, StringComparison.OrdinalIgnoreCase))
            || BundleNames.Any(n => dir.Name.Equals(n, StringComparison.OrdinalIgnoreCase))
            || NotSearched.Any(n => dir.Name.Equals(n, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Whether a folder is walked into: not skipped, not spared, and not a place <paramref name="places"/> refuses for its
    /// own sake. The home folder and the person's own folders are walked, as what's inside them may be picked.
    /// </summary>
    static bool Walks(DirectoryInfo dir, ProtectedPlaces places, IReadOnlyCollection<string> spare)
    {
        if (Skips(dir) || spare.Any(s => DevSpace.Holds(s, dir.FullName)))
            return false;
        var why = places.Why(dir.FullName, ProtectedUse.Picked);
        return why is ProtectedReason.None or ProtectedReason.UserFolder or ProtectedReason.Home;
    }

    /// <summary>A real file that's on this disk: not a link, and not a cloud placeholder.</summary>
    static bool IsLocalFile(FileInfo file) => file.LinkTarget == null && (file.Attributes & CloudOnly) == 0;

    /// <summary>What one walk of the home folder found: large files not used lately, and the folders' view settings.</summary>
    public sealed record HomeFinds(IReadOnlyList<FoundFile> Large, IReadOnlyList<FoundFile> Litter);

    /// <summary>
    /// Walks the home folder once (and the project folders outside it), for what <see cref="DevSpace.LargeFilesId"/> and
    /// <see cref="DevSpace.DsStoreId"/> offer: files under the home folder of at least <paramref name="minBytes"/> not used since
    /// <paramref name="unusedSince"/>, which may be in the person's own folders as they're picked; and the view settings
    /// files, which Finder makes again by itself and so may go from the person's own folders too
    /// (<see cref="ProtectedUse.Remade"/>), never from a protected place. Hidden folders, bundles, the system's app data folder (<paramref name="appData"/>:
    /// <c>~/Library</c>, <c>AppData</c>) and protected places are never walked.
    /// </summary>
    /// <param name="chosen">The project folders, where what a rule finds may go even inside the person's own folders.</param>
    /// <param name="large">Whether to look for large files at all.</param>
    /// <param name="litter">Whether to look for the view settings files at all.</param>
    public static HomeFinds WalkHome(string home, IReadOnlyList<string> chosen, string? appData, long minBytes, DateTime unusedSince, bool large, bool litter,
        ProtectedPlaces places, IReadOnlyCollection<string> spare, CancellationToken ct)
    {
        var bigs = new List<FoundFile>();
        var views = new List<FoundFile>();
        var roots = new List<string> { home };
        roots.AddRange(chosen.Where(c => !DevSpace.Holds(home, c)));
        var folders = new Stack<(DirectoryInfo Dir, int Depth)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var root in roots.Where(Directory.Exists).Where(r => !spare.Any(s => DevSpace.Holds(s, r))))
            folders.Push((new DirectoryInfo(root), 0));

        while (folders.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (dir, depth) = folders.Pop();
            if (seen.Add(dir.FullName))
            {
                var entries = DevSpace.Children(dir);
                foreach (var file in entries.OfType<FileInfo>().Where(IsLocalFile))
                {
                    if (large && file.Length >= minBytes && DevSpace.Holds(home, file.FullName) && LastUsed(Fresh(file)) < unusedSince && places.Allows(file.FullName, ProtectedUse.Picked))
                        bigs.Add(new FoundFile(file.FullName, file.Name, file.Length, LastUsed(file)));
                    else if (litter && IsLitter(file.Name) && places.Allows(file.FullName, ProtectedUse.Remade))
                        views.Add(new FoundFile(file.FullName, file.Name, file.Length, file.LastWriteTimeUtc));
                }
                if (depth < MaxDepth)
                {
                    var next = entries.OfType<DirectoryInfo>()
                        .Where(d => appData == null || !DevSpace.Holds(appData, d.FullName))
                        .Where(d => Walks(d, places, spare));
                    foreach (var child in next)
                        folders.Push((child, depth + 1));
                }
            }
        }
        return new HomeFinds(bigs.OrderByDescending(f => f.Bytes).ToList(), views);
    }

    static bool IsLitter(string name)
        => name.Equals(".DS_Store", StringComparison.Ordinal) || name.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The files under <paramref name="folders"/> (down to <see cref="InstallerDepth"/>) that <paramref name="matches"/>, of at
    /// least <paramref name="minBytes"/>, that <paramref name="places"/> lets the person pick: installers, software updates.
    /// Biggest first.
    /// </summary>
    public static IReadOnlyList<FoundFile> FilesIn(IEnumerable<string> folders, Func<string, bool> matches, long minBytes, ProtectedPlaces places, IReadOnlyCollection<string> spare, CancellationToken ct)
    {
        var found = new List<FoundFile>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var stack = new Stack<(DirectoryInfo Dir, int Depth)>();
        foreach (var folder in folders.SelectMany(DevSpace.Expand).Where(Directory.Exists).Where(f => !spare.Any(s => DevSpace.Holds(s, f))))
            stack.Push((new DirectoryInfo(folder), 0));
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (dir, depth) = stack.Pop();
            if (seen.Add(dir.FullName))
            {
                var entries = DevSpace.Children(dir);
                var files = entries.OfType<FileInfo>()
                    .Where(IsLocalFile)
                    .Where(f => matches(f.Name) && f.Length >= minBytes)
                    .Where(f => places.Allows(f.FullName, ProtectedUse.Picked));
                found.AddRange(files.Select(f => new FoundFile(f.FullName, f.Name, f.Length, LastUsed(f))));
                if (depth < InstallerDepth)
                {
                    foreach (var child in entries.OfType<DirectoryInfo>().Where(d => Walks(d, places, spare)))
                        stack.Push((child, depth + 1));
                }
            }
        }
        return found
            .DistinctBy(f => f.Path)
            .OrderByDescending(f => f.Bytes)
            .ToList();
    }

    /// <summary>
    /// Each device's backup in the backup folders <paramref name="roots"/> (a folder per device), named by the device from its
    /// <c>Info.plist</c> and dated by its last backup, measured; and whether a folder is there but can't be read (the Mac's,
    /// without Full Disk Access), so the row can say so.
    /// </summary>
    public static (IReadOnlyList<FoundFile> Backups, bool Blocked) PhoneBackups(IEnumerable<string> roots, ProtectedPlaces places, IReadOnlyCollection<string> spare, CancellationToken ct)
    {
        var there = roots.Where(Directory.Exists).ToList();
        var blocked = there.Any(r => !DevSpace.CanList(r));
        var backups = there
            .SelectMany(r => DevSpace.Children(new DirectoryInfo(r)).OfType<DirectoryInfo>())
            .Where(DevSpace.IsReal)
            .Where(d => !d.Name.StartsWith('.'))
            .Where(d => !DevSpace.Touches(d.FullName, spare))
            .Where(d => places.Allows(d.FullName, ProtectedUse.Picked))
            .Select(d =>
            {
                ct.ThrowIfCancellationRequested();
                var (name, last) = ReadBackupInfo(Path.Combine(d.FullName, "Info.plist"));
                var (bytes, newest) = DevSpace.Measure(d.FullName, ct);
                return new FoundFile(d.FullName, name ?? d.Name, bytes, last ?? (newest > DateTime.MinValue ? newest : d.LastWriteTimeUtc));
            })
            .Where(b => b.Bytes > 0)
            .OrderByDescending(b => b.LastUsed)
            .ToList();
        return (backups, blocked);
    }

    /// <summary>
    /// A backup's device name and when it was last backed up, from its <c>Info.plist</c> (an XML property list); nulls where
    /// it can't be read (a binary one, or none).
    /// </summary>
    public static (string? Name, DateTime? LastBackup) ReadBackupInfo(string plist)
    {
        try
        {
            if (!File.Exists(plist))
                return (null, null);
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = 4_000_000 };
            using var reader = XmlReader.Create(plist, settings);
            string? name = null;
            DateTime? last = null;
            string? key = null;
            reader.Read();
            while (!reader.EOF)
            {
                // The top dictionary's keys and their values; anything else (a nested dictionary, an array) is passed over whole.
                var element = reader.NodeType == XmlNodeType.Element && reader.Depth == 2 ? reader.Name : null;
                if (element is "key" or "string" or "date")
                {
                    var text = reader.ReadElementContentAsString();
                    if (element == "key")
                        key = text;
                    else if (key == "Device Name" && element == "string" && text.Length > 0)
                        name = text;
                    else if (key == "Last Backup Date" && element == "date" && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var date))
                        last = date;
                }
                else if (element != null)
                {
                    key = null;
                    reader.Skip();
                }
                else
                {
                    reader.Read();
                }
            }
            return (name, last);
        }
        catch (Exception e) when (e is XmlException or IOException or UnauthorizedAccessException)
        {
            return (null, null);
        }
    }

    /// <summary>
    /// The scan's rows of the person's files with nothing in two of them: what <see cref="DevSpace.InstallersId"/> and
    /// <see cref="DevSpace.PhoneFirmwareId"/> list is left out of <see cref="DevSpace.LargeFilesId"/>, which would otherwise
    /// list a big disk image twice.
    /// </summary>
    public static IReadOnlyList<ItemUse> WithoutRepeats(IReadOnlyList<ItemUse> items)
    {
        var elsewhere = items
            .Where(u => u.Item.Id is DevSpace.InstallersId or DevSpace.PhoneFirmwareId)
            .SelectMany(u => u.Files ?? [])
            .Select(f => f.Path)
            .ToHashSet(StringComparer.Ordinal);
        return items.Select(u => u.Item.Id == DevSpace.LargeFilesId && u.Files is { } files ? Of(u.Item, files.Where(f => !elsewhere.Contains(f.Path)).ToList(), u.Blocked, u.Where) : u).ToList();
    }

    /// <summary>A row of the person's files as measured: each one a target, the bytes they come to.</summary>
    public static ItemUse Of(TidyItem item, IReadOnlyList<FoundFile> files, bool blocked = false, string? where = null)
        => new(item, files.Select(f => f.Path).ToList(), files.Sum(f => f.Bytes), blocked, files, where);
}

/// <summary>Docker's build cache: where its command is, and what <c>docker system df</c> says the cache could free.</summary>
public static class DockerCli
{
    /// <summary>
    /// The <c>docker</c> command: on the path, or where Docker Desktop and the package managers put it (an app started from
    /// the Dock or Start doesn't have the terminal's path). Null where there's none.
    /// </summary>
    public static string? Find(DevOs os, string home, Func<string, string?> env)
    {
        var separator = os == DevOs.Windows ? ';' : ':';
        var name = os == DevOs.Windows ? "docker.exe" : "docker";
        var onPath = (env("PATH") ?? "").Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        IEnumerable<string> usual = os switch
        {
            DevOs.MacOS => ["/usr/local/bin", "/opt/homebrew/bin", Path.Combine(home, ".docker", "bin"), "/Applications/Docker.app/Contents/Resources/bin"],
            DevOs.Windows => env("ProgramFiles") is { Length: > 0 } programs ? [Path.Combine(programs, "Docker", "Docker", "resources", "bin")] : [],
            _ => ["/usr/bin", "/usr/local/bin", "/snap/bin"]
        };
        return onPath.Concat(usual).Select(dir => Path.Combine(dir, name)).FirstOrDefault(File.Exists);
    }

    /// <summary>
    /// The build cache's reclaimable bytes from <c>docker system df --format "{{.Type}}|{{.Reclaimable}}"</c>, or null when
    /// the answer has no build cache line it can read.
    /// </summary>
    public static long? BuildCacheBytes(string output)
    {
        var line = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(l => l.StartsWith("Build Cache|", StringComparison.OrdinalIgnoreCase));
        return line == null ? null : Size(line["Build Cache|".Length..]);
    }

    /// <summary>What <c>docker builder prune</c> says it freed (its <c>Total:</c> line), or null without one.</summary>
    public static long? Reclaimed(string output)
    {
        var line = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault(l => l.StartsWith("Total:", StringComparison.OrdinalIgnoreCase) || l.StartsWith("Total reclaimed space:", StringComparison.OrdinalIgnoreCase));
        return line == null ? null : Size(line[(line.IndexOf(':') + 1)..]);
    }

    /// <summary>
    /// A size as Docker writes it (<c>1.234GB</c>, <c>512kB</c>, <c>0B</c>, maybe followed by a share in brackets), in
    /// bytes: its units are decimal, a kilobyte a thousand bytes. Null when it isn't one.
    /// </summary>
    public static long? Size(string text)
    {
        var trimmed = text.Trim();
        var bracket = trimmed.IndexOf('(');
        var size = (bracket >= 0 ? trimmed[..bracket] : trimmed).Trim();
        var digits = size.TakeWhile(c => Char.IsDigit(c) || c == '.').Count();
        if (digits == 0 || !Double.TryParse(size[..digits], NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            return null;
        double? scale = size[digits..].Trim().ToUpperInvariant() switch
        {
            "B" or "" => 1,
            "KB" => 1e3,
            "MB" => 1e6,
            "GB" => 1e9,
            "TB" => 1e12,
            "PB" => 1e15,
            _ => null
        };
        return scale is { } s ? (long)Math.Round(number * s) : null;
    }
}

/// <summary>Time Machine's local snapshots: how many there are, from <c>tmutil listlocalsnapshots /</c>.</summary>
public static class TimeMachineSnapshots
{
    /// <summary>The snapshots' names in what <c>tmutil listlocalsnapshots /</c> printed: Time Machine's only, never the system's own.</summary>
    public static IReadOnlyList<string> Read(string output) => output
        .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Where(l => l.StartsWith("com.apple.TimeMachine.", StringComparison.Ordinal))
        .ToList();

    /// <summary>
    /// What <c>tmutil thinlocalsnapshots</c> is asked to free, in bytes: more than any disk holds, so every snapshot that
    /// can go does, at the most urgent level (4).
    /// </summary>
    public const string PurgeBytes = "999999999999999";
}
