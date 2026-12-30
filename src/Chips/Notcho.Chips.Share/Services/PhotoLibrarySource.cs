using Notcho.Platform;
using Notcho.Share.Server;

namespace Notcho.Services;

/// <summary>
/// The head's photo library as the share's server reads it. The server knows no platform and no SDK (it's tested on its
/// own), so this hands each call straight on to <see cref="IPhotoLibrary"/>, the same in every way but the shape.
/// </summary>
public sealed class PhotoLibrarySource(IPhotoLibrary library) : ISharePhotoSource
{
    public async Task<IReadOnlyList<SharePhotoAlbum>> AlbumsAsync(CancellationToken cancellationToken)
        => (await library.GetAlbumsAsync(cancellationToken)).Select(a => new SharePhotoAlbum(a.Id, a.Name, a.Count)).ToList();

    public async Task<IReadOnlyList<SharePhotoItem>> ItemsAsync(string albumId, int skip, int take, CancellationToken cancellationToken)
        => (await library.GetItemsAsync(albumId, skip, take, cancellationToken)).Select(i => new SharePhotoItem(i.Id, i.FileName, i.IsVideo, i.Taken, i.Size)).ToList();

    public Task<byte[]?> ThumbnailAsync(string itemId, int size, CancellationToken cancellationToken)
        => library.GetThumbnailAsync(itemId, size, cancellationToken);

    public async Task<SharePhotoContent?> OpenAsync(string itemId, bool original, CancellationToken cancellationToken)
        => await library.OpenAsync(itemId, original, null, cancellationToken) is { } content
            ? new SharePhotoContent(content.Content, content.ContentType, content.Modified)
            : null;
}
