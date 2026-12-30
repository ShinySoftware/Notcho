using System.Security.Cryptography;
using System.Text;

namespace Notcho.Share.Server;

/// <summary>An album of the photo library, as the share is given it.</summary>
/// <param name="Id">The library's own identifier: only ever looked up, never shown or sent to a browser.</param>
public sealed record SharePhotoAlbum(string Id, string Name, int Count);

/// <summary>A photo or a video of the library, as the share is given it.</summary>
/// <param name="FileName">The name it was taken or imported under, which several items may share.</param>
/// <param name="Size">The original's size, where the library knew it without reading the item; null otherwise.</param>
public sealed record SharePhotoItem(string Id, string FileName, bool IsVideo, DateTimeOffset? Taken, long? Size);

/// <summary>An item read out of the library: seekable, its length known, disposed of by whoever asked for it.</summary>
public sealed record SharePhotoContent(Stream Content, string ContentType, DateTimeOffset Modified);

/// <summary>
/// Where the share reads a photo library from. The server knows no platform: a head's library (the SDK's
/// <c>IPhotoLibrary</c>, PhotoKit on a Mac) is handed to it through this, and tests hand it a fake.
/// </summary>
public interface ISharePhotoSource
{
    /// <summary>Every album the library offers, in the order to show them.</summary>
    Task<IReadOnlyList<SharePhotoAlbum>> AlbumsAsync(CancellationToken cancellationToken);

    /// <summary>A page of an album's items, newest first; fewer than asked for at the end.</summary>
    Task<IReadOnlyList<SharePhotoItem>> ItemsAsync(string albumId, int skip, int take, CancellationToken cancellationToken);

    /// <summary>A JPEG fitting a square of <paramref name="size"/> pixels, or null when there's none.</summary>
    Task<byte[]?> ThumbnailAsync(string itemId, int size, CancellationToken cancellationToken);

    /// <summary>The item as a browser shows it (a photo as JPEG), or the file as it was taken; null when it's gone.</summary>
    Task<SharePhotoContent?> OpenAsync(string itemId, bool original, CancellationToken cancellationToken);
}

/// <summary>An album as the page shows it: a folder, under a name no other album in the share has.</summary>
public sealed record SharePhotoFolder(string Name, SharePhotoAlbum Album);

/// <summary>An item as the page shows it: a file, under a name no other item in its album has.</summary>
/// <param name="Name">What it's listed and sent as: a photo's ends in .jpg unless browsers show it as it is.</param>
/// <param name="Original">The original's name, when it's sent as something else (a HEIC as a JPEG); null when it isn't.</param>
public sealed record SharePhotoFile(string Name, string? Original, SharePhotoItem Item);

/// <summary>
/// The photo library shared in place of a folder: always read only, its albums as folders and their photos and videos
/// as files, so the page, its viewer and their <c>#/f/</c> addresses work on it as they do on a folder. Every name a
/// browser sends is looked up among the names given out, never turned into an identifier, so nothing but the picked
/// albums can be reached. Safe to change (<see cref="Albums"/>, <see cref="Name"/>) while the share is up, from any thread.
/// </summary>
/// <remarks>
/// A library can be large: an album is read once, its newest <see cref="MaxListed"/> items, and kept for a short while
/// (<see cref="Fresh"/> for a listing, longer for a download that names something already listed), so a page of
/// thumbnails doesn't read the library a hundred times.
/// </remarks>
public sealed class SharePhotos
{
    /// <summary>The most of an album that's listed: its newest. More would make a page no browser scrolls well.</summary>
    public const int MaxListed = 10_000;

    const int Page = 500;

    /// <summary>How long a listing is kept before the library's read again for the page.</summary>
    static readonly TimeSpan Fresh = TimeSpan.FromSeconds(15);

    /// <summary>How long a download or a thumbnail goes by the names already listed before reading the album again.</summary>
    static readonly TimeSpan Kept = TimeSpan.FromMinutes(10);

    static readonly HashSet<string> ShownAsTheyAre = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".gif" };

    readonly TimeProvider time;
    readonly SemaphoreSlim reading = new(1, 1);
    readonly Lock gate = new();
    readonly Dictionary<string, Listed> albums = new(StringComparer.Ordinal);
    (DateTimeOffset At, IReadOnlyList<SharePhotoAlbum> Albums)? all;
    IReadOnlySet<string>? picked;
    string name = "Photos";

    sealed record Listed(DateTimeOffset At, IReadOnlyList<SharePhotoFile> Files, Dictionary<string, SharePhotoFile> ByName);

    public SharePhotos(ISharePhotoSource source, TimeProvider? time = null)
    {
        this.Source = source;
        this.time = time ?? TimeProvider.System;
    }

    /// <summary>Where the photos come from.</summary>
    public ISharePhotoSource Source { get; }

    /// <summary>The share's name on the page: "Photos", or the one album's name when only one is shared.</summary>
    public string Name
    {
        get
        {
            lock (this.gate)
                return this.name;
        }
        set
        {
            lock (this.gate)
                this.name = value;
        }
    }

    /// <summary>The albums shared, by id; null for all of them. An id the library no longer has is just left out.</summary>
    public IReadOnlySet<string>? Albums
    {
        get
        {
            lock (this.gate)
                return this.picked;
        }
        set
        {
            lock (this.gate)
                this.picked = value == null ? null : new HashSet<string>(value, StringComparer.Ordinal);
        }
    }

    /// <summary>Forgets what was read, so the next request reads the library again.</summary>
    public void Refresh()
    {
        lock (this.gate)
        {
            this.all = null;
            this.albums.Clear();
        }
    }

    /// <summary>The shared albums as folders, each under a name of its own.</summary>
    public async Task<IReadOnlyList<SharePhotoFolder>> FoldersAsync(CancellationToken cancellationToken)
    {
        var now = this.time.GetUtcNow();
        IReadOnlyList<SharePhotoAlbum>? known;
        lock (this.gate)
            known = this.all is { } cached && now - cached.At < Fresh ? cached.Albums : null;
        if (known == null)
        {
            known = await this.Source.AlbumsAsync(cancellationToken);
            lock (this.gate)
                this.all = (now, known);
        }

        var shared = this.Albums;
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return known
            .Where(a => shared == null || shared.Contains(a.Id))
            .Select(a => new SharePhotoFolder(Unique(taken, SafeName(a.Name, "Album")), a))
            .ToList();
    }

    /// <summary>The shared album listed under <paramref name="folder"/>, or null when there's none.</summary>
    public async Task<SharePhotoFolder?> FolderAsync(string? folder, CancellationToken cancellationToken)
    {
        if (String.IsNullOrEmpty(folder))
            return null;
        var folders = await this.FoldersAsync(cancellationToken);
        return folders.FirstOrDefault(f => String.Equals(f.Name, folder, StringComparison.Ordinal));
    }

    /// <summary>An album's photos and videos as files, newest first, at most <see cref="MaxListed"/>.</summary>
    public async Task<IReadOnlyList<SharePhotoFile>> FilesAsync(SharePhotoFolder folder, CancellationToken cancellationToken)
        => (await this.ListAsync(folder.Album, Fresh, cancellationToken)).Files;

    /// <summary>
    /// The file a browser named, <c>Album/IMG_0042.jpg</c> as the listing gave it, or null when that isn't one: not a
    /// shared album, not a name in it, or a path of any other shape.
    /// </summary>
    public async Task<SharePhotoFile?> FindAsync(string? path, CancellationToken cancellationToken)
    {
        var parts = (path ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2)
            return null;
        var folder = await this.FolderAsync(parts[0], cancellationToken);
        if (folder == null)
            return null;
        var listed = await this.ListAsync(folder.Album, Kept, cancellationToken);
        if (listed.ByName.TryGetValue(parts[1], out var file))
            return file;
        // Not among what was listed a while ago: perhaps it's new since, so the album is read again once.
        listed = await this.ListAsync(folder.Album, TimeSpan.Zero, cancellationToken);
        return listed.ByName.GetValueOrDefault(parts[1]);
    }

    async Task<Listed> ListAsync(SharePhotoAlbum album, TimeSpan maxAge, CancellationToken cancellationToken)
    {
        if (this.Cached(album.Id, maxAge) is { } cached)
            return cached;
        // One read of the library at a time: a page asking for many thumbnails at once reads the album once.
        await this.reading.WaitAsync(cancellationToken);
        try
        {
            if (this.Cached(album.Id, maxAge) is { } readMeanwhile)
                return readMeanwhile;
            var items = new List<SharePhotoItem>();
            var page = Page;
            while (page == Page && items.Count < MaxListed)
            {
                var read = await this.Source.ItemsAsync(album.Id, items.Count, Math.Min(Page, MaxListed - items.Count), cancellationToken);
                items.AddRange(read);
                page = read.Count;
            }
            var files = NameFiles(items);
            var listed = new Listed(this.time.GetUtcNow(), files, files.ToDictionary(f => f.Name, StringComparer.Ordinal));
            lock (this.gate)
                this.albums[album.Id] = listed;
            return listed;
        }
        finally
        {
            this.reading.Release();
        }
    }

    Listed? Cached(string albumId, TimeSpan maxAge)
    {
        var now = this.time.GetUtcNow();
        lock (this.gate)
            return this.albums.TryGetValue(albumId, out var listed) && now - listed.At < maxAge ? listed : null;
    }

    /// <summary>
    /// Each item's name in its album: what browsers show, made safe, and told apart from another of the same name by a
    /// tag from its own id ("IMG_0042 (k3f9qa).jpg"), so a name stays the same however the album changes around it.
    /// </summary>
    public static IReadOnlyList<SharePhotoFile> NameFiles(IReadOnlyList<SharePhotoItem> items)
    {
        var named = items.Select(i => (Item: i, Safe: SafeName(i.FileName, i.IsVideo ? "Video" : "Photo"))).ToList();
        var shared = named
            .GroupBy(n => Served(n.Safe, n.Item.IsVideo), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return named.Select(n =>
        {
            var served = Served(n.Safe, n.Item.IsVideo);
            var own = shared.Contains(served) ? Tagged(n.Safe, n.Item.Id) : n.Safe;
            var name = Served(own, n.Item.IsVideo);
            return new SharePhotoFile(name, String.Equals(name, own, StringComparison.Ordinal) ? null : own, n.Item);
        }).ToList();
    }

    /// <summary>The name an item is sent under: a video's own, a photo's own when browsers show it, else the same as a .jpg.</summary>
    public static string Served(string fileName, bool isVideo)
        => isVideo || ShownAsTheyAre.Contains(Path.GetExtension(fileName)) ? fileName : Path.GetFileNameWithoutExtension(fileName) + ".jpg";

    static string Tagged(string fileName, string id)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(id));
        var tag = Convert.ToHexString(hash, 0, 3).ToLowerInvariant();
        return $"{Path.GetFileNameWithoutExtension(fileName)} ({tag}){Path.GetExtension(fileName)}";
    }

    /// <summary>A name with nothing in it that a path would read as a folder, hidden or a control: <paramref name="otherwise"/> when nothing's left.</summary>
    static string SafeName(string? value, string otherwise)
    {
        var cleaned = new string((value ?? "").Select(c => c is '/' or '\\' or ':' || Char.IsControl(c) ? '-' : c).ToArray()).Trim().TrimStart('.').Trim();
        return cleaned.Length == 0 ? otherwise : cleaned;
    }

    static string Unique(HashSet<string> taken, string name)
    {
        var candidate = name;
        for (var n = 2; !taken.Add(candidate); n++)
            candidate = $"{name} ({n})";
        return candidate;
    }
}
