using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Notcho.Services;

/// <summary>
/// The clipboard history's images, as files in a folder of their own rather than in the settings: each
/// as a PNG, named by its content hash, with a small PNG beside it for its card. Thumbnails read are kept
/// in memory, so building the tab again doesn't go back to the disk.
/// </summary>
/// <remarks>
/// Safe to call from any thread. <see cref="ClipboardService"/> calls it off the main thread, one call
/// at a time.
/// </remarks>
public sealed class ClipboardImageStore(string folder)
{
    const string ImageExtension = ".png";
    const string ThumbnailExtension = ".thumb.png";

    readonly ConcurrentDictionary<string, byte[]> thumbnails = new();

    public string Folder => folder;

    /// <summary>The name an image is kept under: a hash of its bytes, so the same image copied twice is one file.</summary>
    public static string Hash(byte[] png) => Convert.ToHexStringLower(SHA256.HashData(png))[..32];

    public string ImagePath(string hash) => Path.Combine(folder, hash + ImageExtension);

    public string ThumbnailPath(string hash) => Path.Combine(folder, hash + ThumbnailExtension);

    /// <summary>Writes an image and its thumbnail, unless it's already there.</summary>
    public void Save(string hash, byte[] png, byte[] thumbnail)
    {
        this.thumbnails[hash] = thumbnail;
        Directory.CreateDirectory(folder);
        if (!File.Exists(this.ImagePath(hash)))
            Write(this.ImagePath(hash), png);
        if (!File.Exists(this.ThumbnailPath(hash)))
            Write(this.ThumbnailPath(hash), thumbnail);
    }

    public bool Has(string hash) => File.Exists(this.ImagePath(hash));

    /// <summary>The image, or null when its file has gone.</summary>
    public byte[]? Image(string hash)
    {
        try
        {
            return File.ReadAllBytes(this.ImagePath(hash));
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The card-sized copy, from memory once it's been read once; null when its file has gone.</summary>
    public byte[]? Thumbnail(string hash)
    {
        if (this.thumbnails.TryGetValue(hash, out var cached))
            return cached;

        try
        {
            var bytes = File.ReadAllBytes(this.ThumbnailPath(hash));
            this.thumbnails[hash] = bytes;
            return bytes;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Only the thumbnails already in memory: never reads the disk, so it's fine on the main thread.</summary>
    public byte[]? CachedThumbnail(string hash) => this.thumbnails.GetValueOrDefault(hash);

    public void Delete(string hash)
    {
        this.thumbnails.TryRemove(hash, out _);
        TryDelete(this.ImagePath(hash));
        TryDelete(this.ThumbnailPath(hash));
    }

    /// <summary>
    /// Deletes every file in the folder that isn't one of <paramref name="keep"/>'s: what an entry that
    /// fell off the history left behind when the app quit before its files went, a write cut short, and
    /// anything else.
    /// </summary>
    /// <returns>How many files were deleted.</returns>
    public int Prune(IEnumerable<string> keep)
    {
        if (!Directory.Exists(folder))
            return 0;

        var kept = keep.ToHashSet();
        var stale = Directory.EnumerateFiles(folder)
            .Where(f => !kept.Contains(HashOf(f)) || f.EndsWith(".tmp", StringComparison.Ordinal))
            .ToList();
        foreach (var file in stale)
            TryDelete(file);
        foreach (var hash in this.thumbnails.Keys.Where(h => !kept.Contains(h)).ToList())
            this.thumbnails.TryRemove(hash, out _);
        return stale.Count;
    }

    /// <summary>The disk the images and thumbnails take.</summary>
    public long Size() => Directory.Exists(folder)
        ? Directory.EnumerateFiles(folder).Sum(f => new FileInfo(f).Length)
        : 0;

    /// <summary>The hash a file in the folder is named by: its name up to the first dot.</summary>
    static string HashOf(string file)
    {
        var name = Path.GetFileName(file);
        var dot = name.IndexOf('.');
        return dot < 0 ? name : name[..dot];
    }

    /// <summary>Written beside and moved into place, so a crash never leaves half an image under its name.</summary>
    static void Write(string path, byte[] bytes)
    {
        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, bytes);
        File.Move(temporary, path, overwrite: true);
    }

    static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // In use for the moment: the next prune takes it.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
