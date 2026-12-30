namespace Notcho.Share.Server;

/// <summary>
/// Which file the media viewer (Notcho.Share.Viewer) shows, from the address's fragment: <c>#/f/&lt;path&gt;</c> for a file in the shared folder
/// (each part of the path escaped, as the page writes it), <c>#/s/&lt;id&gt;</c> for one in a shared set. In the
/// fragment, so the address is a link to that file and the browser's Back returns to the list, and so the server
/// never sees it: what's fetched is only ever the share's own routes. Compiled into the viewer and here, so it's tested
/// with the server.
/// </summary>
/// <param name="IsSet">A file of a shared set, found by its id, rather than one in the folder.</param>
/// <param name="Folder">The folder it's in, relative to the shared one ("" for the top, and always for a set).</param>
/// <param name="Key">The file's name in its folder, or its id in a set.</param>
public sealed record ShareViewerRoute(bool IsSet, string Folder, string Key)
{
    /// <summary>The route in an address's fragment (with or without its <c>#</c>), or null when it names no file.</summary>
    public static ShareViewerRoute? Parse(string? fragment)
    {
        var value = (fragment ?? "").TrimStart('#');
        if (value.StartsWith("/s/", StringComparison.Ordinal))
        {
            var id = Uri.UnescapeDataString(value[3..]);
            return id.Length == 0 ? null : new ShareViewerRoute(true, "", id);
        }
        if (!value.StartsWith("/f/", StringComparison.Ordinal))
            return null;
        var parts = value[3..].Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToList();
        // Nothing that walks out of the folder: the server refuses such a path anyway, this just doesn't ask.
        if (parts.Count == 0 || parts.Any(p => p is "." or ".." || p.Contains('/') || p.Contains('\\')))
            return null;
        return new ShareViewerRoute(false, String.Join('/', parts.Take(parts.Count - 1)), parts[^1]);
    }

    /// <summary>The route to <paramref name="entry"/>, a file beside this one.</summary>
    public ShareViewerRoute To(ShareEntry entry) => this with { Key = this.IsSet ? entry.Id ?? "" : entry.Name };

    /// <summary>The fragment this route is written as, <c>#</c> included.</summary>
    public string Fragment => this.IsSet
        ? "#/s/" + Uri.EscapeDataString(this.Key)
        : "#/f/" + Escape(Join(this.Folder, this.Key));

    /// <summary>The listing to read: the folder's, or the set's (which has no path).</summary>
    public string ListUrl => this.IsSet ? "/_/api/list" : "/_/api/list?path=" + Uri.EscapeDataString(this.Folder);

    /// <summary>The page's list to go back to, open on the file's folder.</summary>
    public string BackUrl => this.IsSet || this.Folder.Length == 0 ? "/" : "/#/" + Escape(this.Folder);

    /// <summary>
    /// Where <paramref name="entry"/>'s bytes come from: the page's own download routes, ranged, so a video seeks
    /// without fetching what's before.
    /// </summary>
    public string FileUrl(ShareEntry entry) => this.IsSet
        ? "/_/get?id=" + Uri.EscapeDataString(entry.Id ?? "")
        : "/_/dl?path=" + Uri.EscapeDataString(Join(this.Folder, entry.Name));

    /// <summary>
    /// A small picture of <paramref name="entry"/> fitting <paramref name="size"/> pixels, for a video's poster: only
    /// where the listing says there's one (the photo library's), else null.
    /// </summary>
    public string? ThumbnailUrl(ShareEntry entry, int size) => entry.Thumbnail && !this.IsSet
        ? "/_/thumb?path=" + Uri.EscapeDataString(Join(this.Folder, entry.Name)) + "&size=" + size.ToString(System.Globalization.CultureInfo.InvariantCulture)
        : null;

    /// <summary>What the viewer pages through: the listing's media files, in its order. Folders and other files aren't.</summary>
    public static IReadOnlyList<ShareEntry> Media(ShareListing listing)
        => listing.Entries.Where(e => !e.IsFolder && e.Kind is ShareMedia.Image or ShareMedia.Video or ShareMedia.Audio).ToList();

    /// <summary>Where this route's file is among <paramref name="media"/>, or -1 when it isn't (gone, or not media).</summary>
    public int IndexIn(IReadOnlyList<ShareEntry> media)
    {
        for (var i = 0; i < media.Count; i++)
        {
            var key = this.IsSet ? media[i].Id : media[i].Name;
            if (String.Equals(key, this.Key, StringComparison.Ordinal))
                return i;
        }
        return -1;
    }

    static string Join(string folder, string name) => folder.Length == 0 ? name : folder + "/" + name;

    static string Escape(string path) => String.Join('/', path.Split('/').Select(Uri.EscapeDataString));
}
