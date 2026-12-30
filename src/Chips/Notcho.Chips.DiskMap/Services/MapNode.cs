namespace Notcho.Services;

/// <summary>The kinds of file the map sums apart, by extension (and on a Mac, whatever is inside an app). Stored nowhere.</summary>
public enum MapKind { Videos, Audio, Photos, Apps, Documents, Archives }

/// <summary>Which kind a file is, by its extension: the rules the category chips sum by, the same on every head.</summary>
public static class MapKinds
{
    /// <summary>How many kinds there are, for a node's sums.</summary>
    public const int Count = 6;

    /// <summary>Every kind, in the order the chips show them.</summary>
    public static readonly IReadOnlyList<MapKind> All = [MapKind.Videos, MapKind.Audio, MapKind.Photos, MapKind.Apps, MapKind.Documents, MapKind.Archives];

    static readonly Dictionary<string, MapKind> ByExtension = Build();

    /// <summary>The kind of a file by its name, or null for one of none of them.</summary>
    public static MapKind? Of(string name)
    {
        var extension = Path.GetExtension(name);
        return extension.Length > 1 && ByExtension.TryGetValue(extension[1..], out var kind) ? kind : null;
    }

    /// <summary>
    /// A folder that is an app as a whole (a Mac's <c>.app</c> bundle): everything inside it counts as the app, whatever
    /// its own extension, so an app's pictures aren't photos.
    /// </summary>
    public static bool IsApp(string folderName) => folderName.EndsWith(".app", StringComparison.OrdinalIgnoreCase);

    static Dictionary<string, MapKind> Build()
    {
        var map = new Dictionary<string, MapKind>(StringComparer.OrdinalIgnoreCase);
        void Add(MapKind kind, params string[] extensions)
        {
            foreach (var extension in extensions)
                map[extension] = kind;
        }
        Add(MapKind.Videos, "mp4", "m4v", "mov", "mkv", "avi", "wmv", "webm", "mpg", "mpeg", "3gp", "mts", "m2ts", "flv", "vob");
        Add(MapKind.Audio, "mp3", "m4a", "m4b", "aac", "wav", "aif", "aiff", "flac", "ogg", "opus", "wma", "caf", "mid", "midi", "alac");
        Add(MapKind.Photos, "jpg", "jpeg", "png", "heic", "heif", "gif", "tif", "tiff", "bmp", "webp", "raw", "dng", "cr2", "cr3", "nef", "arw", "raf", "orf", "rw2", "psd", "avif");
        Add(MapKind.Apps, "exe", "msi", "msix", "appx", "dmg", "pkg", "appimage", "deb", "rpm", "apk", "ipa", "flatpak", "snap");
        Add(MapKind.Documents, "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "pages", "numbers", "key", "odt", "ods", "odp", "rtf", "txt", "md", "epub", "csv");
        Add(MapKind.Archives, "zip", "tar", "gz", "tgz", "bz2", "xz", "zst", "7z", "rar", "iso", "cab", "lz", "lzma");
        return map;
    }
}

/// <summary>
/// A folder or a file on the map, with what it holds: its allocated bytes, how many files, how many folders under it
/// couldn't be read, and its bytes of each <see cref="MapKind"/>. A folder keeps its children biggest first, its smaller
/// files gathered into one <see cref="IsRest"/> node so a folder of a hundred thousand files costs no more than its
/// biggest. Kept in memory only, never stored.
/// </summary>
public sealed class MapNode
{
    /// <summary>The most files a folder keeps one by one; the rest are one node.</summary>
    public const int KeptFiles = 64;

    static readonly IReadOnlyList<MapNode> None = [];

    readonly string? rootPath;
    List<MapNode>? children;
    long[]? kinds;

    MapNode(string name, MapNode? parent, bool isFolder, string? rootPath = null)
    {
        this.Name = name;
        this.Parent = parent;
        this.IsFolder = isFolder;
        this.rootPath = rootPath;
    }

    /// <summary>The top of a map: the folder or disk scanned, by its full path.</summary>
    public static MapNode Root(string path) => new(System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } name ? name : path, null, true, path);

    /// <summary>A folder inside <paramref name="parent"/>, to be filled.</summary>
    public static MapNode Folder(string name, MapNode parent) => new(name, parent, true);

    /// <summary>A file of <paramref name="bytes"/>, of a kind or none.</summary>
    public static MapNode File(string name, MapNode parent, long bytes, MapKind? kind)
    {
        var node = new MapNode(name, parent, false) { Bytes = bytes, Items = 1, Kind = kind };
        if (kind is { } k)
        {
            node.kinds = new long[MapKinds.Count];
            node.kinds[(int)k] = bytes;
        }
        return node;
    }

    /// <summary>Its own name: a file's or a folder's, the root's last part.</summary>
    public string Name { get; }

    /// <summary>The folder it's in; null for the root.</summary>
    public MapNode? Parent { get; private set; }

    public bool IsFolder { get; }

    /// <summary>A folder's smaller files, together: <see cref="Items"/> of them. Never moved to the Trash as one.</summary>
    public bool IsRest { get; private init; }

    /// <summary>A file's own kind, or null.</summary>
    public MapKind? Kind { get; private init; }

    /// <summary>The bytes allocated to it and everything in it.</summary>
    public long Bytes { get; private set; }

    /// <summary>How many files it is or holds.</summary>
    public long Items { get; private set; }

    /// <summary>How many folders, itself and under it, couldn't be read: counted, never guessed at.</summary>
    public int Unreadable { get; private set; }

    /// <summary>This folder itself couldn't be read (the system keeps it behind a permission).</summary>
    public bool CantRead { get; private set; }

    /// <summary>What it holds, biggest first, the smaller files last; none for a file.</summary>
    public IReadOnlyList<MapNode> Children => this.children ?? None;

    /// <summary>Its full path; a folder's smaller files are their folder's.</summary>
    public string Path => this.rootPath ?? (this.IsRest ? this.Parent!.Path : System.IO.Path.Join(this.Parent!.Path, this.Name));

    /// <summary>Its bytes of one kind.</summary>
    public long BytesOf(MapKind kind) => this.kinds?[(int)kind] ?? 0;

    /// <summary>Its bytes, or of one kind when a filter is on.</summary>
    public long BytesOf(MapKind? kind) => kind is { } k ? this.BytesOf(k) : this.Bytes;

    /// <summary>Marks a folder that couldn't be read: it counts as one, with nothing in it.</summary>
    public void MarkUnreadable()
    {
        this.CantRead = true;
        this.Unreadable = 1;
    }

    /// <summary>
    /// Puts a folder's children in place once they're all filled: the folders and the <see cref="KeptFiles"/> biggest
    /// files, then one node for the rest of the files, and its sums from all of them. Called once per folder, by the one
    /// thread that filled it.
    /// </summary>
    public void Settle(IEnumerable<MapNode> folders, IEnumerable<MapNode> files)
    {
        var all = folders.Concat(files).ToList();
        this.Bytes = all.Sum(c => c.Bytes);
        this.Items = all.Sum(c => c.Items);
        this.Unreadable += all.Sum(c => c.Unreadable);
        foreach (var child in all.Where(c => c.kinds != null))
            this.AddKinds(child.kinds!, 1);

        var byBytes = files.OrderByDescending(f => f.Bytes).ToList();
        var kept = folders.Concat(byBytes.Take(KeptFiles)).OrderByDescending(c => c.Bytes).ToList();
        var rest = byBytes.Skip(KeptFiles).ToList();
        if (rest.Count > 0)
        {
            var together = new MapNode("", this, false) { IsRest = true, Bytes = rest.Sum(f => f.Bytes), Items = rest.Count };
            foreach (var file in rest.Where(f => f.kinds != null))
                together.AddKinds(file.kinds!, 1);
            kept.Add(together);
        }
        this.children = kept.Count == 0 ? null : kept;
    }

    /// <summary>
    /// Takes a node off the map, once it's gone from the disk: out of its folder, and its bytes, files, unreadable folders
    /// and kinds out of every folder above it. The root and a folder's smaller files together are never taken off.
    /// </summary>
    public bool Remove()
    {
        if (this.Parent is not { } parent || this.IsRest || parent.children == null || !parent.children.Remove(this))
            return false;
        for (var folder = parent; folder != null; folder = folder.Parent)
        {
            folder.Bytes -= this.Bytes;
            folder.Items -= this.Items;
            folder.Unreadable -= this.Unreadable;
            if (this.kinds != null)
                folder.AddKinds(this.kinds, -1);
        }
        this.Parent = null;
        return true;
    }

    void AddKinds(long[] other, int sign)
    {
        this.kinds ??= new long[MapKinds.Count];
        for (var i = 0; i < MapKinds.Count; i++)
            this.kinds[i] += sign * other[i];
    }
}
