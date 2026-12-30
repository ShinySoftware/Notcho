namespace Notcho.Share.Server;

// What the share's page and its media viewer both read: a listing, and which files open in the viewer. The viewer
// (Notcho.Share.Viewer, Blazor WebAssembly) compiles this file too, so the two can't disagree; nothing in it may
// reach for anything the browser doesn't have.

/// <summary>A file or folder in a listing.</summary>
/// <param name="Id">In a set of files, what the page asks for it by (<see cref="ShareFileSet"/>); null in a folder.</param>
/// <param name="Size">A file's size in bytes, or -1 where it isn't known without reading it (a photo in the library).</param>
/// <param name="Kind">
/// What the viewer shows it as (<see cref="ShareMedia.Image"/>, <see cref="ShareMedia.Video"/> or
/// <see cref="ShareMedia.Audio"/>), or null for a file that only downloads, and for every folder.
/// </param>
/// <param name="Count">How many items an album of the photo library holds; null for every other folder, and for files.</param>
/// <param name="Thumbnail">A small picture of it is at <c>/_/thumb</c> (a photo or a video of the library).</param>
/// <param name="Original">
/// The original's name, where the file is sent as something else unless the original is asked for (a HEIC photo sent as
/// a JPEG); null otherwise.
/// </param>
public sealed record ShareEntry(string Name, bool IsFolder, long Size, DateTimeOffset Modified, string? Id = null, string? Kind = null, int? Count = null, bool Thumbnail = false, string? Original = null);

/// <summary>A folder's listing, with what the page may do there.</summary>
/// <param name="Path">The folder, relative to the shared one ("" for the top).</param>
/// <param name="Share">The shared folder's own name, for the page's title.</param>
/// <param name="CanWrite">Uploading, making folders and deleting are allowed.</param>
/// <param name="HasCode">An access code is on, so the page offers to sign out.</param>
/// <param name="IsSet">A set of files rather than a folder: no folders to go into, each downloaded by its id, and all of them as one zip.</param>
/// <param name="CanView">The media viewer is in this build, so the page opens pictures, videos and sound in it.</param>
/// <param name="IsPhotos">
/// The photo library rather than a folder: its albums are the folders and their photos and videos the files, always
/// read only, each with a thumbnail.
/// </param>
public sealed record ShareListing(string Path, string Share, bool CanWrite, bool HasCode, IReadOnlyList<ShareEntry> Entries, bool IsSet = false, bool CanView = false, bool IsPhotos = false);

/// <summary>
/// Which files open in the share's viewer, by extension: only what every current browser shows on its own, so a
/// file the browser can't play (HEIC, MKV) stays a download rather than opening to an error. The one place this is
/// decided: the listing carries each file's kind, and the page and the viewer go by that.
/// </summary>
public static class ShareMedia
{
    public const string Image = "image";
    public const string Video = "video";
    public const string Audio = "audio";

    // SVG is shown only through an image element, which runs none of its script; it's never put in the page itself.
    static readonly HashSet<string> Images = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".gif", ".webp", ".avif", ".bmp", ".svg" };
    static readonly HashSet<string> Videos = new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".m4v", ".mov", ".webm" };
    static readonly HashSet<string> Sounds = new(StringComparer.OrdinalIgnoreCase) { ".mp3", ".m4a", ".aac", ".wav", ".ogg", ".oga", ".flac", ".opus" };

    /// <summary>The kind a file of this name is shown as, or null when it only downloads.</summary>
    public static string? KindOf(string name)
    {
        var extension = System.IO.Path.GetExtension(name);
        if (Images.Contains(extension))
            return Image;
        if (Videos.Contains(extension))
            return Video;
        return Sounds.Contains(extension) ? Audio : null;
    }
}
