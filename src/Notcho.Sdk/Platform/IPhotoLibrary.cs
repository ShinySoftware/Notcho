namespace Notcho.Platform;

/// <summary>Whether Notcho may read the photo library, as the system has it.</summary>
public enum PhotoAccess
{
    /// <summary>Never asked: asking shows the system's prompt.</summary>
    NotDetermined,
    /// <summary>Turned down, in System Settings or at the prompt: only the person can change it, there.</summary>
    Denied,
    /// <summary>Not the person's to give (a managed computer).</summary>
    Restricted,
    /// <summary>Some of the library, picked by the person: what they picked is all that's listed.</summary>
    Limited,
    /// <summary>The whole library.</summary>
    Authorized
}

/// <summary>Which kind of album it is, so a feature can put the system's ones first and say what each is.</summary>
public enum PhotoAlbumKind
{
    /// <summary>Everything in the library.</summary>
    AllPhotos,
    Favorites,
    Videos,
    Screenshots,
    RecentlyAdded,
    /// <summary>One the person made.</summary>
    Album
}

/// <summary>An album in the photo library.</summary>
/// <param name="Id">The library's own identifier for it: only meaningful on this computer, so never synced.</param>
/// <param name="Name">Its name as the library shows it, in the computer's language for the system's own albums.</param>
/// <param name="Count">How many photos and videos are in it.</param>
public sealed record PhotoAlbum(string Id, string Name, int Count, PhotoAlbumKind Kind);

/// <summary>A photo or a video in the library.</summary>
/// <param name="Id">The library's own identifier for it, as <see cref="IPhotoLibrary.OpenAsync"/> takes it.</param>
/// <param name="FileName">The name it was imported or taken under ("IMG_0042.HEIC"), which isn't unique in a library.</param>
/// <param name="Taken">When it was taken, where the library knows.</param>
/// <param name="Duration">A video's length; zero for a photo.</param>
/// <param name="Size">The original's size in bytes, only where the library says so without reading it; else null.</param>
public sealed record PhotoItem(string Id, string FileName, bool IsVideo, DateTimeOffset? Taken, int Width, int Height, TimeSpan Duration, long? Size);

/// <summary>A photo or a video read out of the library, to be sent as it is.</summary>
/// <param name="Content">Seekable, with its length known, so it can be sent in ranges; the caller disposes of it.</param>
/// <param name="FileName">The name to send it under: a JPEG's ends in .jpg, an original keeps its own.</param>
/// <param name="ContentType">Its media type, as a browser goes by it ("image/jpeg", "video/quicktime").</param>
/// <param name="Modified">When it last changed in the library, for the browser's cache.</param>
public sealed record PhotoContent(Stream Content, string FileName, string ContentType, DateTimeOffset Modified);

/// <summary>
/// The computer's photo library, read only: its albums, what's in each, thumbnails, and each photo or video as a file a
/// browser can show. For Share's Photos source. One per head that has a system photo library a program may read: the
/// Mac's (PhotoKit). Windows has no such library that's public, and Linux none, so neither registers one and what uses it
/// isn't offered there.
/// </summary>
/// <remarks>
/// Access is asked for only by <see cref="RequestAccessAsync"/>, which a feature calls when the person picks something
/// that needs it, never at start. Every read is cancellable, and reads an item that lives only in iCloud by fetching it,
/// so a read can take a while; none of them is on the UI thread's account.
/// </remarks>
public interface IPhotoLibrary
{
    /// <summary>The head can read a photo library at all.</summary>
    bool IsSupported { get; }

    /// <summary>What the system says now: read each time, as it changes in System Settings.</summary>
    PhotoAccess Access { get; }

    /// <summary>Asks the system for access (its prompt, the first time), and says what it came to.</summary>
    Task<PhotoAccess> RequestAccessAsync();

    /// <summary>
    /// The albums worth sharing: All Photos, Favorites, the person's own albums by name, then the system's Videos,
    /// Screenshots and Recently Added. Empty without access.
    /// </summary>
    Task<IReadOnlyList<PhotoAlbum>> GetAlbumsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// A page of the album's photos and videos, newest first: <paramref name="take"/> of them from
    /// <paramref name="skip"/>. Empty past the end, or for an album that's gone.
    /// </summary>
    Task<IReadOnlyList<PhotoItem>> GetItemsAsync(string albumId, int skip, int take, CancellationToken cancellationToken = default);

    /// <summary>A JPEG of the item fitting a square of <paramref name="size"/> pixels, or null when it's gone or can't be drawn.</summary>
    Task<byte[]?> GetThumbnailAsync(string itemId, int size, CancellationToken cancellationToken = default);

    /// <summary>
    /// The whole item as a browser can show it, or null when it's gone. A photo is a JPEG of how it looks now (edits
    /// included; HEIC and other kinds turned into JPEG, one already JPEG, PNG or GIF sent as it is); with
    /// <paramref name="original"/>, the file as it was taken, whatever its kind. A video is its own movie file, exported
    /// when the library keeps only the edits to it. <paramref name="progress"/> hears 0 to 1 while an item in iCloud is
    /// fetched, where that's told.
    /// </summary>
    Task<PhotoContent?> OpenAsync(string itemId, bool original, IProgress<double>? progress = null, CancellationToken cancellationToken = default);
}
