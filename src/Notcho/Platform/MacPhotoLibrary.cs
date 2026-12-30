using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using AVFoundation;
using CoreGraphics;
using Foundation;
using ImageIO;
using Microsoft.Extensions.Logging;
using Photos;
using Shiny;
using UniformTypeIdentifiers;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// The Mac's photo library through PhotoKit, read only, for Share's Photos source. Access is asked for only by
/// <see cref="RequestAccessAsync"/>; nothing here asks on its own, and without access every read is empty.
/// </summary>
/// <remarks>
/// <para>
/// What a browser is sent is written to a file first, in a folder of the user's own temporary space: PhotoKit hands
/// out whole images and movie files rather than ranges, a video player asks for many ranges of one file, and an item
/// that lives only in iCloud is downloaded once rather than for each. Each copy is named by the item, when it last
/// changed and how it's sent, so an edit makes a new one; copies not used for a few hours are deleted.
/// </para>
/// <para>
/// A photo as a browser shows it is the library's current version (edits included) as PhotoKit hands its data over: a
/// JPEG, PNG or GIF as it is, anything else (HEIC, RAW) written again as a JPEG with its metadata and orientation. The
/// original is the photo's own resource as it was imported. A video is its own movie file, the edited one when it has
/// been edited; only when the library keeps no rendered file of it is it exported (passthrough, into a QuickTime movie).
/// </para>
/// </remarks>
[Singleton]
sealed class MacPhotoLibrary : IPhotoLibrary
{
    /// <summary>How long an unused copy is kept before it's deleted.</summary>
    static readonly TimeSpan CopyLife = TimeSpan.FromHours(6);

    /// <summary>How long an album's fetch is reused while it's paged through, before the library is asked again.</summary>
    static readonly TimeSpan FetchLife = TimeSpan.FromSeconds(30);

    static readonly HashSet<string> SentAsTheyAre = new(StringComparer.OrdinalIgnoreCase) { "public.jpeg", "public.png", "com.compuserve.gif" };

    readonly ILogger logger;
    readonly string copies = Path.Combine(Path.GetTempPath(), "Notcho Share Photos");
    readonly ConcurrentDictionary<string, Lazy<Task<string?>>> writing = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<string, (DateTimeOffset At, PHFetchResult Result)> fetches = new(StringComparer.Ordinal);
    DateTimeOffset pruned;

    public MacPhotoLibrary(ILogger<MacPhotoLibrary> logger) => this.logger = logger;

    public bool IsSupported => true;

    public PhotoAccess Access => Map(PHPhotoLibrary.GetAuthorizationStatus(PHAccessLevel.ReadWrite));

    public async Task<PhotoAccess> RequestAccessAsync()
        => Map(await PHPhotoLibrary.RequestAuthorizationAsync(PHAccessLevel.ReadWrite));

    static PhotoAccess Map(PHAuthorizationStatus status) => status switch
    {
        PHAuthorizationStatus.NotDetermined => PhotoAccess.NotDetermined,
        PHAuthorizationStatus.Denied => PhotoAccess.Denied,
        PHAuthorizationStatus.Restricted => PhotoAccess.Restricted,
        PHAuthorizationStatus.Authorized => PhotoAccess.Authorized,
        // The only other the system gives is some of the library, picked by the person.
        _ => PhotoAccess.Limited
    };

    bool MayRead => this.Access is PhotoAccess.Authorized or PhotoAccess.Limited;

    // ---------------------------------------------------------------------------------------------
    // Albums and what's in them
    // ---------------------------------------------------------------------------------------------

    public Task<IReadOnlyList<PhotoAlbum>> GetAlbumsAsync(CancellationToken cancellationToken = default)
    {
        if (!this.MayRead)
            return Task.FromResult<IReadOnlyList<PhotoAlbum>>([]);
        return Task.Run<IReadOnlyList<PhotoAlbum>>(() =>
        {
            var albums = new List<PhotoAlbum>();
            AddSmart(albums, PHAssetCollectionSubtype.SmartAlbumUserLibrary, PhotoAlbumKind.AllPhotos, keepEmpty: true);
            AddSmart(albums, PHAssetCollectionSubtype.SmartAlbumFavorites, PhotoAlbumKind.Favorites);
            var own = PHAssetCollection.FetchAssetCollections(PHAssetCollectionType.Album, PHAssetCollectionSubtype.AlbumRegular, null);
            var mine = Enumerable.Range(0, (int)own.Count)
                .Select(i => own[i] as PHAssetCollection)
                .OfType<PHAssetCollection>()
                .Select(c => new PhotoAlbum(c.LocalIdentifier, c.LocalizedTitle ?? "", (int)Fetch(c).Count, PhotoAlbumKind.Album))
                .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase);
            albums.AddRange(mine);
            cancellationToken.ThrowIfCancellationRequested();
            AddSmart(albums, PHAssetCollectionSubtype.SmartAlbumVideos, PhotoAlbumKind.Videos);
            AddSmart(albums, PHAssetCollectionSubtype.SmartAlbumScreenshots, PhotoAlbumKind.Screenshots);
            AddSmart(albums, PHAssetCollectionSubtype.SmartAlbumRecentlyAdded, PhotoAlbumKind.RecentlyAdded);
            return albums;
        }, cancellationToken);
    }

    /// <summary>One of the system's albums, by its kind; left out when the library has none, or it's empty and needn't show.</summary>
    static void AddSmart(List<PhotoAlbum> albums, PHAssetCollectionSubtype subtype, PhotoAlbumKind kind, bool keepEmpty = false)
    {
        var found = PHAssetCollection.FetchAssetCollections(PHAssetCollectionType.SmartAlbum, subtype, null);
        if (found.FirstObject is not PHAssetCollection collection)
            return;
        var count = (int)Fetch(collection).Count;
        if (count > 0 || keepEmpty)
            albums.Add(new PhotoAlbum(collection.LocalIdentifier, collection.LocalizedTitle ?? "", count, kind));
    }

    /// <summary>An album's photos and videos (never its audio), newest first.</summary>
    static PHFetchResult Fetch(PHAssetCollection collection)
    {
        using var options = new PHFetchOptions
        {
            Predicate = NSPredicate.FromFormat($"mediaType == {(long)PHAssetMediaType.Image} OR mediaType == {(long)PHAssetMediaType.Video}"),
            SortDescriptors = [new NSSortDescriptor("creationDate", false)]
        };
        return PHAsset.FetchAssets(collection, options);
    }

    public Task<IReadOnlyList<PhotoItem>> GetItemsAsync(string albumId, int skip, int take, CancellationToken cancellationToken = default)
    {
        if (!this.MayRead || skip < 0 || take <= 0)
            return Task.FromResult<IReadOnlyList<PhotoItem>>([]);
        return Task.Run<IReadOnlyList<PhotoItem>>(() =>
        {
            var result = this.AlbumFetch(albumId, skip == 0);
            if (result == null)
                return [];
            var end = Math.Min((long)result.Count, (long)skip + take);
            var items = new List<PhotoItem>();
            for (var i = (long)skip; i < end; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (result[(nint)i] is PHAsset asset)
                    items.Add(Item(asset));
            }
            return items;
        }, cancellationToken);
    }

    /// <summary>The album's fetch, reused while it's paged through; read afresh for its first page, or once it's old.</summary>
    PHFetchResult? AlbumFetch(string albumId, bool afresh)
    {
        var now = DateTimeOffset.UtcNow;
        if (!afresh && this.fetches.TryGetValue(albumId, out var kept) && now - kept.At < FetchLife)
            return kept.Result;
        var found = PHAssetCollection.FetchAssetCollections([albumId], null);
        if (found.FirstObject is not PHAssetCollection collection)
            return null;
        var result = Fetch(collection);
        this.fetches[albumId] = (now, result);
        return result;
    }

    static PhotoItem Item(PHAsset asset)
    {
        var isVideo = asset.MediaType == PHAssetMediaType.Video;
        var original = Resource(PHAssetResource.GetAssetResources(asset), isVideo, edited: false);
        var name = original == null ? null : FileNameOf(original);
        if (String.IsNullOrEmpty(name))
            name = (isVideo ? "Video" : "Photo") + (isVideo ? ".mov" : ".jpg");
        // Its size is only told without reading it from macOS 27; before, it isn't known.
        long? size = OperatingSystem.IsMacOSVersionAtLeast(27) && original?.DataSize is { } bytes ? (long)bytes : null;
        return new PhotoItem(
            asset.LocalIdentifier,
            name,
            isVideo,
            asset.CreationDate is { } created ? Date(created) : null,
            (int)asset.PixelWidth,
            (int)asset.PixelHeight,
            TimeSpan.FromSeconds(isVideo ? asset.Duration : 0),
            size);
    }

    /// <summary>
    /// The resource that is the item: a photo's or a video's as it was taken, or, <paramref name="edited"/>, the rendered
    /// edit where there is one.
    /// </summary>
    static PHAssetResource? Resource(PHAssetResource[] resources, bool isVideo, bool edited)
    {
        PHAssetResourceType[] wanted = (isVideo, edited) switch
        {
            (true, true) => [PHAssetResourceType.FullSizeVideo, PHAssetResourceType.Video],
            (true, false) => [PHAssetResourceType.Video],
            (false, true) => [PHAssetResourceType.FullSizePhoto, PHAssetResourceType.Photo],
            (false, false) => [PHAssetResourceType.Photo, PHAssetResourceType.AlternatePhoto]
        };
        return wanted.Select(type => resources.FirstOrDefault(r => r.ResourceType == type)).FirstOrDefault(r => r != null);
    }

    /// <summary>The name a resource was taken or imported under, by whichever the running macOS has.</summary>
    static string? FileNameOf(PHAssetResource resource)
        => OperatingSystem.IsMacOSVersionAtLeast(27) ? resource.Filename : resource.OriginalFilename;

    /// <summary>A resource's kind, by whichever the running macOS has.</summary>
    static UTType? TypeOf(PHAssetResource resource)
        => OperatingSystem.IsMacOSVersionAtLeast(26) ? resource.ContentType : UTType.CreateFromIdentifier(resource.UniformTypeIdentifier);

    static PHAsset? Asset(string itemId)
    {
        var found = PHAsset.FetchAssetsUsingLocalIdentifiers([itemId], null);
        return found.FirstObject as PHAsset;
    }

    static DateTimeOffset Date(NSDate date) => DateTimeOffset.FromUnixTimeMilliseconds((long)(date.SecondsSince1970 * 1000));

    // ---------------------------------------------------------------------------------------------
    // Thumbnails
    // ---------------------------------------------------------------------------------------------

    public async Task<byte[]?> GetThumbnailAsync(string itemId, int size, CancellationToken cancellationToken = default)
    {
        if (!this.MayRead || Asset(itemId) is not { } asset)
            return null;
        var done = new TaskCompletionSource<CGImage?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var options = new PHImageRequestOptions
        {
            DeliveryMode = PHImageRequestOptionsDeliveryMode.HighQualityFormat,
            ResizeMode = PHImageRequestOptionsResizeMode.Fast,
            NetworkAccessAllowed = true,
            Version = PHImageRequestOptionsVersion.Current
        };
        var request = PHImageManager.DefaultManager.RequestImageForAsset(asset, new CGSize(size, size), PHImageContentMode.AspectFill, options, (image, _) =>
            done.TrySetResult(image?.CGImage));
        using var cancel = cancellationToken.Register(() =>
        {
            PHImageManager.DefaultManager.CancelImageRequest(request);
            done.TrySetCanceled(cancellationToken);
        });
        using var picture = await done.Task;
        return picture == null ? null : Jpeg(picture, 0.8f);
    }

    static byte[]? Jpeg(CGImage image, float quality)
    {
        using var data = new NSMutableData();
        using var destination = CGImageDestination.Create(data, "public.jpeg", 1);
        if (destination == null)
            return null;
        destination.AddImage(image, new CGImageDestinationOptions { LossyCompressionQuality = quality });
        return destination.Close() ? data.ToArray() : null;
    }

    // ---------------------------------------------------------------------------------------------
    // The whole item
    // ---------------------------------------------------------------------------------------------

    public async Task<PhotoContent?> OpenAsync(string itemId, bool original, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        if (!this.MayRead || Asset(itemId) is not { } asset)
            return null;
        var isVideo = asset.MediaType == PHAssetMediaType.Video;
        var modified = asset.ModificationDate is { } changed ? Date(changed) : DateTimeOffset.UnixEpoch;
        var variant = isVideo ? (original ? "video-original" : "video") : original ? "photo-original" : "photo";
        var key = Key(itemId, modified, variant);

        this.Prune();
        // One copy written at a time for each item and way, however many ranges a player asks for meanwhile. It's written
        // to the end even when the request that started it goes (a player drops ranges all the time): the next one has it.
        var copy = this.writing.GetOrAdd(key, k => new Lazy<Task<string?>>(() => this.WriteAsync(asset, isVideo, original, k, progress, CancellationToken.None)));
        string? path;
        try
        {
            path = await copy.Value.WaitAsync(cancellationToken);
        }
        finally
        {
            if (copy.Value.IsCompleted)
                this.writing.TryRemove(key, out _);
        }
        if (path == null || !File.Exists(path))
            return null;
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920, FileOptions.Asynchronous);
        return new PhotoContent(stream, Path.GetFileName(path), ContentTypeOf(Path.GetExtension(path)), modified);
    }

    /// <summary>The copy's path once it's written (already there, it's used as it is); null when the library had nothing to give.</summary>
    async Task<string?> WriteAsync(PHAsset asset, bool isVideo, bool original, string key, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(this.copies);
        var existing = Directory.EnumerateFiles(this.copies, key + ".*").FirstOrDefault();
        if (existing != null)
            return existing;

        if (!isVideo && !original)
            return await this.WritePhotoAsync(asset, key, progress, cancellationToken);

        var resource = Resource(PHAssetResource.GetAssetResources(asset), isVideo, edited: !original);
        if (resource != null)
            return await this.WriteResourceAsync(resource, key, progress, cancellationToken);
        return isVideo ? await this.ExportVideoAsync(asset, key, cancellationToken) : null;
    }

    /// <summary>A photo as browsers show it: the current version's data as it is when it's JPEG, PNG or GIF, else as a JPEG.</summary>
    async Task<string?> WritePhotoAsync(PHAsset asset, string key, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var done = new TaskCompletionSource<(NSData? Data, string? Type)>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var options = new PHImageRequestOptions
        {
            DeliveryMode = PHImageRequestOptionsDeliveryMode.HighQualityFormat,
            NetworkAccessAllowed = true,
            Version = PHImageRequestOptionsVersion.Current,
            ProgressHandler = (double fraction, NSError? _, out bool stop, NSDictionary? _) =>
            {
                stop = cancellationToken.IsCancellationRequested;
                progress?.Report(fraction);
            }
        };
        var request = PHImageManager.DefaultManager.RequestImageDataAndOrientation(asset, options, (data, type, _, _) => done.TrySetResult((data, type)));
        using var cancel = cancellationToken.Register(() =>
        {
            PHImageManager.DefaultManager.CancelImageRequest(request);
            done.TrySetCanceled(cancellationToken);
        });
        var (data, type) = await done.Task;
        if (data == null)
            return null;
        using (data)
        {
            if (type != null && SentAsTheyAre.Contains(type))
            {
                var extension = UTType.CreateFromIdentifier(type)?.PreferredFilenameExtension ?? "jpg";
                return Commit(key, extension, temporary => File.WriteAllBytes(temporary, data.ToArray()));
            }
            return Commit(key, "jpg", temporary => WriteJpeg(data, temporary));
        }
    }

    /// <summary>Writes an image's data again as a JPEG, keeping its metadata (its orientation among it).</summary>
    static void WriteJpeg(NSData data, string path)
    {
        using var source = CGImageSource.FromData(data) ?? throw new IOException("The photo's data couldn't be read.");
        using var url = NSUrl.FromFilename(path);
        using var destination = CGImageDestination.Create(url, "public.jpeg", 1) ?? throw new IOException("A JPEG couldn't be written.");
        destination.AddImage(source, 0, new CGImageDestinationOptions { LossyCompressionQuality = 0.9f });
        if (!destination.Close())
            throw new IOException("A JPEG couldn't be written.");
    }

    /// <summary>A resource's file as it is, fetched from iCloud when it's only there.</summary>
    async Task<string?> WriteResourceAsync(PHAssetResource resource, string key, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var extension = Path.GetExtension(FileNameOf(resource) ?? "").TrimStart('.');
        if (extension.Length == 0)
            extension = TypeOf(resource)?.PreferredFilenameExtension ?? "dat";
        using var options = new PHAssetResourceRequestOptions
        {
            NetworkAccessAllowed = true,
            ProgressHandler = fraction => progress?.Report(fraction)
        };
        var temporary = Path.Combine(this.copies, $"{key}.{Guid.NewGuid():N}.part");
        using var url = NSUrl.FromFilename(temporary);
        try
        {
            await PHAssetResourceManager.DefaultManager.WriteDataAsync(resource, url, options).WaitAsync(cancellationToken);
            return Commit(key, extension, path => File.Move(temporary, path));
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>A video the library keeps only as its edits: exported, unchanged where it can be, into a QuickTime movie.</summary>
    async Task<string?> ExportVideoAsync(PHAsset asset, string key, CancellationToken cancellationToken)
    {
        var made = new TaskCompletionSource<AVAssetExportSession?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var options = new PHVideoRequestOptions { NetworkAccessAllowed = true, Version = PHVideoRequestOptionsVersion.Current };
        PHImageManager.DefaultManager.RequestExportSession(asset, options, AVAssetExportSessionPreset.Passthrough.GetConstant()!, (session, _) => made.TrySetResult(session));
        using var session = await made.Task.WaitAsync(cancellationToken);
        if (session == null)
            return null;
        var temporary = Path.Combine(this.copies, $"{key}.{Guid.NewGuid():N}.mov");
        session.OutputUrl = NSUrl.FromFilename(temporary);
        session.OutputFileType = "com.apple.quicktime-movie";
        var exported = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.ExportAsynchronously(() => exported.TrySetResult());
        using var cancel = cancellationToken.Register(session.CancelExport);
        try
        {
            await exported.Task.WaitAsync(cancellationToken);
            if (session.Status != AVAssetExportSessionStatus.Completed)
            {
                this.logger.LogWarning("A video couldn't be exported from the photo library: {Error}", session.Error?.LocalizedDescription);
                return null;
            }
            return Commit(key, "mov", path => File.Move(temporary, path));
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>
    /// Writes a copy through <paramref name="write"/> to a temporary name beside where it goes, then moves it there, so a
    /// copy half written is never sent.
    /// </summary>
    string Commit(string key, string extension, Action<string> write)
    {
        var path = Path.Combine(this.copies, $"{key}.{extension.ToLowerInvariant()}");
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            write(temporary);
            File.Move(temporary, path, overwrite: true);
            return path;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Copies unused for <see cref="CopyLife"/> go, looked over at most every ten minutes.</summary>
    void Prune()
    {
        var now = DateTimeOffset.UtcNow;
        if (now - this.pruned < TimeSpan.FromMinutes(10) || !Directory.Exists(this.copies))
            return;
        this.pruned = now;
        var stale = new DirectoryInfo(this.copies).EnumerateFiles().Where(f => now - f.LastWriteTimeUtc > CopyLife).ToList();
        foreach (var file in stale)
        {
            try
            {
                file.Delete();
            }
            catch (IOException ex)
            {
                this.logger.LogDebug(ex, "An old copy of a photo couldn't be deleted");
            }
        }
    }

    /// <summary>A copy's name: the item, when it last changed and how it's sent, hashed, so nothing of the library shows in it.</summary>
    static string Key(string itemId, DateTimeOffset modified, string variant)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{itemId}|{modified.UtcTicks}|{variant}"));
        return Convert.ToHexString(hash, 0, 16).ToLowerInvariant();
    }

    static string ContentTypeOf(string extension)
        => UTType.CreateFromExtension(extension.TrimStart('.'))?.PreferredMimeType ?? "application/octet-stream";
}
