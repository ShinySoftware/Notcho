using System.Buffers;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// A file found in more than one place: where it is, its size and when it was last written as the scan saw it (checked
/// again before it's moved to the Trash), and which stored data it is.
/// </summary>
/// <param name="Space">
/// The stored data the name points at: the same for hard links to one file and for full clones, so trashing one of them
/// frees nothing while another stays. Its path where the head can't tell.
/// </param>
/// <param name="Elsewhere">The same data also has a name the scan didn't see (another hard link or clone), so trashing every one found still frees nothing.</param>
/// <param name="Shared">The file shares its space with another in its group, or with one elsewhere: it frees nothing on its own.</param>
public sealed record DuplicateFile(string Path, long Size, DateTime Modified, string Space, bool Elsewhere = false, bool Shared = false);

/// <summary>Files with the same contents: two or more, each <see cref="Size"/> bytes.</summary>
/// <param name="Id">What tells the group apart from the others in its scan (its contents' hash, or its one shared space).</param>
public sealed record DuplicateGroup(string Id, long Size, IReadOnlyList<DuplicateFile> Files);

/// <summary>What a scan found, kept in memory only: never written anywhere.</summary>
/// <param name="Looked">How many files were big enough to be compared.</param>
/// <param name="DetectsClones">Whether clones could be told from copies on this computer.</param>
public sealed record DuplicateScan(IReadOnlyList<DuplicateGroup> Groups, int Looked, DateTimeOffset At, bool DetectsClones);

/// <summary>Where a scan is: finding files, comparing their beginnings, or reading them whole.</summary>
public enum DuplicateStage
{
    Looking,
    Comparing,
    Hashing
}

/// <summary>How far a scan has got: files found while <see cref="DuplicateStage.Looking"/>, files or bytes done of how many after.</summary>
public sealed record DuplicateProgress(DuplicateStage Stage, long Done, long Of);

/// <summary>
/// Finds files with the same contents in the folders given, in three stages, each only on what the last left: files of
/// the same size; then the same first 4 KB; then the same SHA-256 of the whole file. Never follows a link, and passes
/// over hidden files and folders, app bundles and other packages, <c>node_modules</c>, and every protected place. A
/// name's stored data is read through the head's <see cref="IFileIdentities"/>, so hard links and clones are hashed once
/// and marked as sharing their space. Runs on the threads it's given (several files read at once), stops on its token,
/// and keeps nothing.
/// </summary>
public sealed class DuplicateFinder
{
    /// <summary>How much of each file the second stage compares.</summary>
    public const int PrefixBytes = 4096;

    /// <summary>Folders by name that are never looked in: what a tool keeps, made again whenever it's needed.</summary>
    static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase) { "node_modules", "$RECYCLE.BIN", "System Volume Information" };

    /// <summary>
    /// Folder extensions that are one item to the person (an app, a library, a project, a document made of files): never
    /// opened, as what's inside belongs to the whole. Any other folder with an extension and its own <c>Contents/Info.plist</c>
    /// is taken for a package too.
    /// </summary>
    static readonly HashSet<string> PackageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".app", ".appex", ".bundle", ".framework", ".plugin", ".kext", ".xpc", ".prefPane", ".qlgenerator", ".mdimporter",
        ".saver", ".wdgt", ".photoslibrary", ".photolibrary", ".migratedphotolibrary", ".aplibrary", ".musiclibrary",
        ".tvlibrary", ".imovielibrary", ".theater", ".fcpbundle", ".fcpxbundle", ".logicx", ".band", ".dvdproj", ".rtfd",
        ".pages", ".numbers", ".key", ".xcodeproj", ".xcworkspace", ".xcarchive", ".playground", ".dSYM", ".pkg", ".mpkg",
        ".sparsebundle", ".mlmodelc", ".scptd", ".workflow", ".lrlibrary", ".lrdata", ".cocatalog", ".dtBase2", ".abbu"
    };

    readonly ProtectedPlaces places;
    readonly IFileIdentities? identities;
    readonly int threads;

    /// <param name="places">The places nothing is offered from.</param>
    /// <param name="identities">Reads each file's stored data, or null to take every file as holding its own.</param>
    /// <param name="threads">How many files are read at once.</param>
    public DuplicateFinder(ProtectedPlaces places, IFileIdentities? identities, int threads = 0)
    {
        this.places = places;
        this.identities = identities;
        this.threads = threads > 0 ? threads : Math.Clamp(Environment.ProcessorCount, 2, 4);
    }

    /// <summary>Finds the groups of identical files of at least <paramref name="minimumSize"/> bytes under <paramref name="folders"/>.</summary>
    /// <exception cref="OperationCanceledException">When <paramref name="ct"/> stops it.</exception>
    public DuplicateScan Find(IReadOnlyList<string> folders, long minimumSize, DateTimeOffset at, Action<DuplicateProgress>? progress, CancellationToken ct)
    {
        var files = this.Walk(folders, Math.Max(1, minimumSize), progress, ct);
        var groups = this.Match(files, progress, ct);
        return new DuplicateScan(groups, files.Count, at, this.identities?.DetectsClones == true);
    }

    /// <summary>A file that's big enough, as found.</summary>
    sealed record Found(string Path, long Size, DateTime Modified);

    /// <summary>
    /// Every file under the folders that's at least <paramref name="minimumSize"/> bytes, once each (folders inside others
    /// given are walked once), without following a link or opening a package.
    /// </summary>
    List<Found> Walk(IReadOnlyList<string> folders, long minimumSize, Action<DuplicateProgress>? progress, CancellationToken ct)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = true,
            ReturnSpecialDirectories = false,
            // Links (and Windows' junctions) are never followed, nor even listed; hidden and system items are passed over.
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System
        };
        var seen = new HashSet<string>(OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        var found = new List<Found>();
        var pending = new Stack<string>(folders.Select(Full).OfType<string>().Where(IsPlainFolder).Distinct());
        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var folder = pending.Pop();
            if (seen.Add(folder))
            {
                foreach (var entry in List(folder, options))
                {
                    if (entry is DirectoryInfo directory && this.IsWalked(directory))
                        pending.Push(directory.FullName);
                    else if (entry is FileInfo file && this.IsCompared(file, minimumSize))
                        found.Add(new Found(file.FullName, file.Length, file.LastWriteTimeUtc));
                }
                progress?.Invoke(new DuplicateProgress(DuplicateStage.Looking, found.Count, 0));
            }
        }
        return found;
    }

    static IReadOnlyList<FileSystemInfo> List(string folder, EnumerationOptions options)
    {
        try
        {
            var directory = new DirectoryInfo(folder);
            return directory.EnumerateFileSystemInfos("*", options).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return [];
        }
    }

    /// <summary>A picked folder that's there and isn't a link itself.</summary>
    static bool IsPlainFolder(string path)
    {
        var info = new DirectoryInfo(path);
        return info.Exists && (info.Attributes & FileAttributes.ReparsePoint) == 0;
    }

    static string? Full(string path)
    {
        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>Whether a folder is looked in: not hidden, not a tool's, not a package, not protected.</summary>
    bool IsWalked(DirectoryInfo directory)
    {
        var name = directory.Name;
        if (name.StartsWith('.') || SkippedFolders.Contains(name) || IsPackage(directory))
            return false;
        // The person's own folders and the home folder may be walked (only what's in them is offered); the rest of what's
        // protected (the system's, secrets, Notcho's own) isn't even looked in.
        var why = this.places.Why(directory.FullName, ProtectedUse.Picked);
        return why is ProtectedReason.None or ProtectedReason.UserFolder or ProtectedReason.Home;
    }

    /// <summary>Whether a folder is a package: one item to the person, such as an app or a photo library.</summary>
    public static bool IsPackage(DirectoryInfo directory)
    {
        var extension = directory.Extension;
        if (extension.Length < 2)
            return false;
        return PackageExtensions.Contains(extension) || File.Exists(Path.Combine(directory.FullName, "Contents", "Info.plist"));
    }

    bool IsCompared(FileInfo file, long minimumSize)
        => !file.Name.StartsWith('.') && file.Length >= minimumSize && this.places.Why(file.FullName, ProtectedUse.Picked) == ProtectedReason.None;

    /// <summary>The stored data a name points at, with every name found for it.</summary>
    sealed record Space(string Key, long Size, IReadOnlyList<DuplicateFile> Files);

    /// <summary>The three stages, on the files found: the groups that came through, biggest saving first.</summary>
    IReadOnlyList<DuplicateGroup> Match(IReadOnlyList<Found> files, Action<DuplicateProgress>? progress, CancellationToken ct)
    {
        // Stage one: only files of a size shared with another are read at all.
        var sameSize = files.GroupBy(f => f.Size).Where(g => g.Count() > 1).SelectMany(g => g).ToList();
        var spaces = this.Spaces(sameSize, ct);
        var bySize = spaces.GroupBy(s => s.Size).ToList();

        // Stage two: the first 4 KB of one name for each space, where its size has more than one space.
        var toCompare = bySize.Where(g => g.Count() > 1).SelectMany(g => g).ToList();
        var prefixes = this.HashAll(toCompare, s => Prefix(s.Files[0].Path), DuplicateStage.Comparing, _ => 1, progress, ct);

        // Stage three: the whole of each file whose size and beginning are still shared, unless the beginning was all of it.
        var toHash = toCompare
            .Where(s => prefixes.ContainsKey(s.Key) && s.Size > PrefixBytes)
            .GroupBy(s => (s.Size, prefixes[s.Key]))
            .Where(g => g.Count() > 1)
            .SelectMany(g => g)
            .ToList();
        var hashes = this.HashAll(toHash, s => Whole(s.Files[0].Path, s.Size, ct), DuplicateStage.Hashing, s => s.Size, progress, ct);

        var spacesOfSize = bySize.ToDictionary(g => g.Key, g => g.Count());
        var groups = spaces
            .Select(s => (Space: s, Content: ContentOf(s, spacesOfSize[s.Size], prefixes, hashes)))
            .Where(s => s.Content != null)
            .GroupBy(s => s.Content!)
            .Select(g => new DuplicateGroup(g.Key, g.First().Space.Size, g.SelectMany(s => s.Space.Files).ToList()))
            .Where(g => g.Files.Count > 1)
            .ToList();
        return groups
            .OrderByDescending(g => DuplicateRules.Saving(g, DuplicateKeep.Oldest))
            .ThenByDescending(g => g.Size)
            .ThenBy(g => g.Files[0].Path, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// What a space's contents are known as, after the stages it went through: alone at its size, it's its own (a group
    /// only if it has more than one name); else its beginning, or its whole hash; null when it was read and turned out
    /// unlike the rest, or couldn't be read.
    /// </summary>
    static string? ContentOf(Space space, int spacesOfItsSize, IReadOnlyDictionary<string, string> prefixes, IReadOnlyDictionary<string, string> hashes)
    {
        if (spacesOfItsSize == 1)
            return "only:" + space.Key;
        if (!prefixes.TryGetValue(space.Key, out var prefix))
            return null;
        if (space.Size <= PrefixBytes)
            return $"{space.Size}:{prefix}";
        return hashes.TryGetValue(space.Key, out var hash) ? $"{space.Size}:{hash}" : "only:" + space.Key;
    }

    /// <summary>
    /// Each file's stored data, names that share it gathered together: whether something else (unseen) holds it too,
    /// from its hard link count and clone count against the names found.
    /// </summary>
    List<Space> Spaces(IReadOnlyList<Found> files, CancellationToken ct)
    {
        var identified = files
            .AsParallel()
            .WithCancellation(ct)
            .WithDegreeOfParallelism(this.threads)
            .Select(f => (File: f, Id: this.identities?.Read(f.Path)))
            .ToList();
        return identified
            .GroupBy(f => KeyOf(f.File.Path, f.Id))
            .Select(g =>
            {
                var names = g.ToList();
                var known = names.Where(n => n.Id != null).Select(n => n.Id!.Value).ToList();
                var nodes = known.GroupBy(n => n.Node).ToList();
                var elsewhere = nodes.Any(n => n.First().Links > n.Count()) || known.Any(k => k.StreamShares > nodes.Count);
                var shared = elsewhere || names.Count > 1;
                return new Space(g.Key, names[0].File.Size, names
                    .Select(n => new DuplicateFile(n.File.Path, n.File.Size, n.File.Modified, g.Key, elsewhere, shared))
                    .ToList());
            })
            .ToList();
    }

    /// <summary>The stored data's key: the volume and clone id where there is one, else the volume and inode, else the path.</summary>
    static string KeyOf(string path, FileIdentity? id) => id switch
    {
        { Stream: > 0 } i => $"s:{i.Device}:{i.Stream}",
        { } i => $"n:{i.Device}:{i.Node}",
        _ => "p:" + path
    };

    /// <summary>
    /// Hashes one name of each space, several at once; a file that can't be read is left out of the answer, so it's
    /// never offered.
    /// </summary>
    Dictionary<string, string> HashAll(IReadOnlyList<Space> spaces, Func<Space, string> hash, DuplicateStage stage, Func<Space, long> weight, Action<DuplicateProgress>? progress, CancellationToken ct)
    {
        var results = new ConcurrentDictionary<string, string>();
        if (spaces.Count == 0)
            return [];
        var of = spaces.Sum(weight);
        long done = 0;
        progress?.Invoke(new DuplicateProgress(stage, 0, of));
        var options = new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = this.threads };
        Parallel.ForEach(spaces, options, space =>
        {
            var value = TryHash(() => hash(space));
            if (value != null)
                results[space.Key] = value;
            progress?.Invoke(new DuplicateProgress(stage, Interlocked.Add(ref done, weight(space)), of));
        });
        return new Dictionary<string, string>(results);
    }

    static string? TryHash(Func<string> hash)
    {
        try
        {
            return hash();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The SHA-256 of a file's first <see cref="PrefixBytes"/>.</summary>
    static string Prefix(string path)
    {
        Span<byte> buffer = stackalloc byte[PrefixBytes];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.None);
        var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        return Convert.ToHexString(SHA256.HashData(buffer[..read]));
    }

    /// <summary>
    /// The SHA-256 of a whole file, read a megabyte at a time and stopping on <paramref name="ct"/>. A file whose length
    /// isn't what it was when found has changed under the scan: it's left out.
    /// </summary>
    static string Whole(string path, long size, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(1 << 20);
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                sha.AppendData(buffer, 0, read);
                total += read;
            }
            if (total != size)
                throw new IOException("The file changed while it was read.");
            return Convert.ToHexString(sha.GetHashAndReset());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
