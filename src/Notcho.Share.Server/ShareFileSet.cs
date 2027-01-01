using System.IO.Compression;
using System.Security.Cryptography;

namespace Notcho.Share.Server;

/// <summary>A file (or folder) in a <see cref="ShareFileSet"/>, under the id the page asks for it by.</summary>
/// <param name="Id">Random, made when it was added: the only thing a browser names it by, never its path.</param>
/// <param name="Path">Where it is on this computer, served from there: nothing is copied.</param>
public sealed record ShareSetItem(string Id, string Path)
{
    /// <summary>Its own name, as the page and a download show it.</summary>
    public string Name => System.IO.Path.GetFileName(this.Path.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));

    /// <summary>A folder, downloaded as a zip of what's in it.</summary>
    public bool IsFolder => Directory.Exists(this.Path);

    /// <summary>Still where it was: moved or deleted, it's left off the page and asking for it is a 404.</summary>
    public bool Exists => File.Exists(this.Path) || Directory.Exists(this.Path);
}

/// <summary>
/// A chosen set of files shared in place of a folder (the tray's, or picked on the Share tab): served from where they are,
/// read only, each asked for by a random id so nothing but these files can be reached, whatever a browser sends. Safe to
/// change while the share is up, from any thread; what changes shows on the next request.
/// </summary>
public sealed class ShareFileSet
{
    static readonly StringComparer PathComparer = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    readonly Lock gate = new();
    readonly List<ShareSetItem> items = [];

    public ShareFileSet()
    {
    }

    public ShareFileSet(IEnumerable<string> paths) => this.Add(paths);

    /// <summary>The set changed: added to, taken from, or emptied. Raised on the thread that changed it.</summary>
    public event EventHandler? Changed;

    /// <summary>Everything in the set, in the order added, whether or not it's still there.</summary>
    public IReadOnlyList<ShareSetItem> Items
    {
        get
        {
            lock (this.gate)
                return this.items.ToList();
        }
    }

    /// <summary>The paths in the set, in the order added, for keeping in settings.</summary>
    public IReadOnlyList<string> Paths => this.Items.Select(i => i.Path).ToList();

    public int Count
    {
        get
        {
            lock (this.gate)
                return this.items.Count;
        }
    }

    /// <summary>Adds what's there and isn't in the set already. True when anything was added.</summary>
    public bool Add(IEnumerable<string> paths)
    {
        var added = false;
        lock (this.gate)
        {
            var wanted = paths
                .Where(p => !String.IsNullOrWhiteSpace(p))
                .Select(p => System.IO.Path.GetFullPath(p))
                .Where(p => File.Exists(p) || Directory.Exists(p))
                .Distinct(PathComparer)
                .Where(p => !this.items.Any(i => PathComparer.Equals(i.Path, p)))
                .ToList();
            foreach (var path in wanted)
                this.items.Add(new ShareSetItem(NewId(), path));
            added = wanted.Count > 0;
        }
        if (added)
            this.Changed?.Invoke(this, EventArgs.Empty);
        return added;
    }

    /// <summary>Puts these in place of everything in the set. Anything in both keeps its id, so a link to it goes on working.</summary>
    public void Replace(IEnumerable<string> paths)
    {
        var wanted = paths
            .Where(p => !String.IsNullOrWhiteSpace(p))
            .Select(p => System.IO.Path.GetFullPath(p))
            .Where(p => File.Exists(p) || Directory.Exists(p))
            .Distinct(PathComparer)
            .ToList();
        lock (this.gate)
        {
            var kept = this.items.ToDictionary(i => i.Path, PathComparer);
            this.items.Clear();
            this.items.AddRange(wanted.Select(p => kept.TryGetValue(p, out var item) ? item : new ShareSetItem(NewId(), p)));
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Takes one off the set. True when it was in it.</summary>
    public bool Remove(string path)
    {
        var full = System.IO.Path.GetFullPath(path);
        int removed;
        lock (this.gate)
            removed = this.items.RemoveAll(i => PathComparer.Equals(i.Path, full));
        if (removed > 0)
            this.Changed?.Invoke(this, EventArgs.Empty);
        return removed > 0;
    }

    public void Clear()
    {
        lock (this.gate)
            this.items.Clear();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Drops what's been moved or deleted since it was added. True when anything went.</summary>
    public bool Prune()
    {
        int removed;
        lock (this.gate)
            removed = this.items.RemoveAll(i => !i.Exists);
        if (removed > 0)
            this.Changed?.Invoke(this, EventArgs.Empty);
        return removed > 0;
    }

    /// <summary>
    /// The item with this id while it's still there; null for an id that was never given out, one taken off the set, or
    /// one whose file has gone. The id is only ever looked up, never turned into a path.
    /// </summary>
    public ShareSetItem? Find(string? id)
    {
        if (String.IsNullOrEmpty(id))
            return null;
        ShareSetItem? found;
        lock (this.gate)
            found = this.items.FirstOrDefault(i => String.Equals(i.Id, id, StringComparison.Ordinal));
        return found is { Exists: true } ? found : null;
    }

    /// <summary>What the page lists: what's still there, in the order added. A file moved or deleted just isn't in it.</summary>
    public IReadOnlyList<ShareEntry> List()
        => this.Items.Select(Entry).OfType<ShareEntry>().ToList();

    /// <summary>What's still there, for a zip of everything.</summary>
    public IReadOnlyList<ShareSetItem> Present() => this.Items.Where(i => i.Exists).ToList();

    static ShareEntry? Entry(ShareSetItem item)
    {
        if (File.Exists(item.Path))
        {
            var file = new FileInfo(item.Path);
            return new ShareEntry(item.Name, false, file.Length, file.LastWriteTimeUtc, item.Id, ShareMedia.KindOf(item.Name), Thumbnail: ShareThumbnails.CanMake(item.Name));
        }
        if (Directory.Exists(item.Path))
            return new ShareEntry(item.Name, true, 0, Directory.GetLastWriteTimeUtc(item.Path), item.Id);
        return null;
    }

    /// <summary>72 random bits, URL safe: not guessable, and short enough for a link.</summary>
    static string NewId() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(9)).Replace('+', '-').Replace('/', '_');
}

/// <summary>A file going into a zip: its name there ("Photos/beach.jpg") and where it is.</summary>
public sealed record ShareZipEntry(string Name, string Path, long Size);

/// <summary>
/// Several files as one zip, streamed to the browser as it's written: nothing is built in memory or on disk first, so a
/// set of large files starts downloading at once. A folder goes in with what's in it, leaving out what the folder share
/// would hide (dotfiles, what the system marks hidden) and every link (a link could lead anywhere, or round in circles).
/// </summary>
public static class ShareZip
{
    /// <summary>Kinds already compressed: stored as they are, which is faster than squeezing them for nothing.</summary>
    static readonly HashSet<string> Compressed = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".gif", ".webp", ".heic", ".heif", ".avif",
        ".mp4", ".mov", ".m4v", ".webm", ".mkv", ".avi",
        ".mp3", ".m4a", ".aac", ".ogg", ".opus", ".flac",
        ".zip", ".gz", ".tgz", ".7z", ".rar", ".bz2", ".xz", ".dmg", ".pkg",
        ".docx", ".xlsx", ".pptx", ".key", ".pages", ".numbers", ".pdf"
    };

    /// <summary>
    /// What goes in a zip of <paramref name="items"/>: each file under its own name, each folder's files under the
    /// folder's name. Names are made unique ("report (2).pdf") when two in the set share one.
    /// </summary>
    public static IReadOnlyList<ShareZipEntry> Entries(IEnumerable<ShareSetItem> items)
    {
        var entries = new List<ShareZipEntry>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items.Where(i => i.Exists))
        {
            var name = Unique(taken, item.Name);
            if (item.IsFolder)
                AddFolder(entries, item.Path, name);
            else
                entries.Add(new ShareZipEntry(name, item.Path, new FileInfo(item.Path).Length));
        }
        return entries;
    }

    /// <summary>
    /// Writes the zip to <paramref name="output"/> as it reads each file, asynchronously throughout (a response body
    /// needn't allow writing synchronously). A file that's gone by the time its turn comes is left out.
    /// <paramref name="reading"/> wraps each file as it's read, to count the bytes for progress.
    /// </summary>
    public static async Task WriteAsync(Stream output, IReadOnlyList<ShareZipEntry> entries, Func<Stream, Stream>? reading = null, CancellationToken cancellationToken = default)
    {
        await using var zip = await ZipArchive.CreateAsync(output, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, cancellationToken);
        foreach (var entry in entries)
        {
            var source = Open(entry.Path);
            if (source != null)
            {
                await using var read = reading == null ? source : reading(source);
                var zipped = zip.CreateEntry(entry.Name, Compressed.Contains(Path.GetExtension(entry.Name)) ? CompressionLevel.NoCompression : CompressionLevel.Fastest);
                zipped.LastWriteTime = ZipTime(File.GetLastWriteTime(entry.Path));
                await using var target = await zipped.OpenAsync(cancellationToken);
                await read.CopyToAsync(target, 81920, cancellationToken);
            }
        }
    }

    /// <summary>The file, opened to read; null when it's gone or can't be read now.</summary>
    static FileStream? Open(string path)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    /// <summary>Every file under <paramref name="folder"/>, under <paramref name="name"/>/…, not following links.</summary>
    static void AddFolder(List<ShareZipEntry> entries, string folder, string name)
    {
        var top = Path.GetFullPath(folder);
        var pending = new Stack<(DirectoryInfo Directory, string Name)>();
        pending.Push((new DirectoryInfo(top), name));
        while (pending.Count > 0)
        {
            var (directory, prefix) = pending.Pop();
            var children = Children(directory)
                .Where(i => !SharePaths.IsHidden(i) && i.LinkTarget == null)
                .OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (var file in children.OfType<FileInfo>())
                entries.Add(new ShareZipEntry($"{prefix}/{file.Name}", file.FullName, file.Length));
            foreach (var child in children.OfType<DirectoryInfo>().Reverse())
                pending.Push((child, $"{prefix}/{child.Name}"));
        }
    }

    /// <summary>What's in a folder; nothing when it can't be read (gone, or not allowed).</summary>
    static IReadOnlyList<FileSystemInfo> Children(DirectoryInfo directory)
    {
        try
        {
            return directory.EnumerateFileSystemInfos().ToList();
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or UnauthorizedAccessException or IOException)
        {
            return [];
        }
    }

    static string Unique(HashSet<string> taken, string name)
    {
        var stem = Path.GetFileNameWithoutExtension(name);
        var extension = Path.GetExtension(name);
        var candidate = name;
        for (var n = 2; !taken.Add(candidate); n++)
            candidate = $"{stem} ({n}){extension}";
        return candidate;
    }

    /// <summary>A zip can only date a file from 1980 to 2107.</summary>
    static DateTimeOffset ZipTime(DateTime time)
    {
        var earliest = new DateTime(1980, 1, 2);
        var latest = new DateTime(2107, 12, 30);
        return time < earliest ? earliest : time > latest ? latest : time;
    }
}
