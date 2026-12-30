using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Share.Server;

namespace Notcho.Core.Tests;

/// <summary>
/// Sharing the photo library in place of the folder: its albums listed as folders and their photos and videos as files
/// (each with its kind and a thumbnail), only the albums picked, every way of writing refused whatever the folder allows,
/// a photo as a JPEG or as its original, and the access code in front of all of it. Through a fake library, as the
/// Mac's is handed to the server (<see cref="PhotoLibrarySource"/>).
/// </summary>
public sealed class SharePhotosTests : IAsyncDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "notcho-share-photos-" + Guid.NewGuid().ToString("N"));
    readonly string folder;
    readonly FakePhotoLibrary library = new();
    ShareServer? server;
    HttpClient? client;

    public SharePhotosTests()
    {
        this.folder = Path.Combine(this.root, "Folder");
        Directory.CreateDirectory(this.folder);
        File.WriteAllText(Path.Combine(this.folder, "secret.txt"), "the folder's");
    }

    public async ValueTask DisposeAsync()
    {
        this.client?.Dispose();
        if (this.server != null)
            await this.server.DisposeAsync();
        Directory.Delete(this.root, recursive: true);
    }

    async Task<HttpClient> StartAsync(SharePhotos? photos = null, string? code = null)
    {
        this.server = new ShareServer(new ShareServerOptions
        {
            Port = 0,
            Address = IPAddress.Loopback,
            Folder = this.folder,
            // The folder allows writing: none of it may reach the photos.
            AllowWrite = true,
            Photos = photos ?? this.Photos(),
            UploadsDirectory = Path.Combine(this.root, "uploads")
        });
        this.server.SetAccessCode(code);
        await this.server.StartAsync(TestContext.Current.CancellationToken);
        Assert.Equal(ShareServerStatus.Running, this.server.Status);
        this.client = new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{this.server.Port}/")
        };
        return this.client;
    }

    SharePhotos Photos() => new(new PhotoLibrarySource(this.library)) { Name = "Photos" };

    static async Task<JsonElement> ListAsync(HttpClient client, string path = "")
        => await client.GetFromJsonAsync<JsonElement>("/_/api/list?path=" + Uri.EscapeDataString(path), TestContext.Current.CancellationToken);

    static List<JsonElement> Entries(JsonElement listing) => listing.GetProperty("entries").EnumerateArray().ToList();

    static string? Text(JsonElement entry, string property)
        => entry.GetProperty(property).ValueKind == JsonValueKind.Null ? null : entry.GetProperty(property).GetString();

    // ---------------------------------------------------------------------------------------------
    // Listing
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task TheAlbumsAreFoldersAndTheirPhotosFiles()
    {
        var client = await this.StartAsync();

        var top = await ListAsync(client);
        Assert.True(top.GetProperty("isPhotos").GetBoolean());
        Assert.False(top.GetProperty("canWrite").GetBoolean());
        Assert.False(top.GetProperty("isSet").GetBoolean());
        Assert.Equal("Photos", top.GetProperty("share").GetString());
        var albums = Entries(top);
        Assert.Equal(["All Photos", "Holiday", "Holiday (2)", "Screenshots"], albums.Select(a => a.GetProperty("name").GetString()));
        Assert.All(albums, a => Assert.True(a.GetProperty("isFolder").GetBoolean()));
        Assert.Equal(3, albums[1].GetProperty("count").GetInt32());

        var holiday = Entries(await ListAsync(client, "Holiday"));
        Assert.Equal(["IMG_0002.jpg", "clip.MOV", "beach.png"], holiday.Select(e => e.GetProperty("name").GetString()));
        // A HEIC is sent as a JPEG, so the viewer shows it, and offers its original by name.
        Assert.Equal(ShareMedia.Image, Text(holiday[0], "kind"));
        Assert.Equal("IMG_0002.HEIC", Text(holiday[0], "original"));
        Assert.Equal(ShareMedia.Video, Text(holiday[1], "kind"));
        Assert.Null(Text(holiday[1], "original"));
        Assert.Null(Text(holiday[2], "original"));
        Assert.All(holiday, e => Assert.True(e.GetProperty("thumbnail").GetBoolean()));
        // A size the library didn't know without reading the photo isn't made up.
        Assert.Equal(-1, holiday[0].GetProperty("size").GetInt64());
        Assert.Equal(2048, holiday[2].GetProperty("size").GetInt64());
    }

    [Fact]
    public async Task OnlyThePickedAlbumsAreListedOrReached()
    {
        var photos = this.Photos();
        photos.Albums = new HashSet<string> { "album-holiday" };
        var client = await this.StartAsync(photos);
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(["Holiday"], Entries(await ListAsync(client)).Select(a => a.GetProperty("name").GetString()));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/_/api/list?path=Screenshots", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/_/dl?path=" + Uri.EscapeDataString("Screenshots/shot.png"), ct)).StatusCode);

        // Picking applies at once, while the share is up.
        photos.Albums = null;
        Assert.Equal(4, Entries(await ListAsync(client)).Count);
    }

    [Fact]
    public void ItemsOfTheSameNameAreToldApartByTheirOwnId()
    {
        IReadOnlyList<SharePhotoItem> items =
        [
            new("one", "IMG_0001.HEIC", false, null, null),
            new("two", "IMG_0001.HEIC", false, null, null),
            new("three", "IMG_0003.JPG", false, null, null),
            new("four", "../.hidden/name.jpg", false, null, null)
        ];

        var named = SharePhotos.NameFiles(items);

        Assert.Equal(4, named.Select(f => f.Name).Distinct().Count());
        Assert.Matches(@"^IMG_0001 \([0-9a-f]{6}\)\.jpg$", named[0].Name);
        Assert.Matches(@"^IMG_0001 \([0-9a-f]{6}\)\.HEIC$", named[0].Original!);
        Assert.Equal("IMG_0003.JPG", named[2].Name);
        Assert.Null(named[2].Original);
        // Nothing a path would read as a folder, or as hidden.
        Assert.DoesNotContain('/', named[3].Name);
        Assert.False(named[3].Name.StartsWith('.'));
        // The same, however the album changes around them.
        var again = SharePhotos.NameFiles([items[1], new("five", "other.jpg", false, null, null), items[0]]);
        Assert.Equal(named[1].Name, again[0].Name);
        Assert.Equal(named[0].Name, again[2].Name);
    }

    // ---------------------------------------------------------------------------------------------
    // Reading
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task APhotoDownloadsAsAJpegOrAsItsOriginal()
    {
        var client = await this.StartAsync();
        var ct = TestContext.Current.CancellationToken;
        var path = Uri.EscapeDataString("Holiday/IMG_0002.jpg");

        using var shown = await client.GetAsync("/_/dl?path=" + path, ct);
        Assert.Equal(HttpStatusCode.OK, shown.StatusCode);
        Assert.Equal("image/jpeg", shown.Content.Headers.ContentType?.MediaType);
        Assert.Equal("shown:photo-2", await shown.Content.ReadAsStringAsync(ct));
        Assert.Contains("IMG_0002.jpg", shown.Content.Headers.ContentDisposition?.ToString());

        using var original = await client.GetAsync("/_/dl?original=1&path=" + path, ct);
        Assert.Equal("image/heic", original.Content.Headers.ContentType?.MediaType);
        Assert.Equal("original:photo-2", await original.Content.ReadAsStringAsync(ct));
        Assert.Contains("IMG_0002.HEIC", original.Content.Headers.ContentDisposition?.ToString());

        // Ranged, as a file is, so a video seeks and a download resumes.
        using var request = new HttpRequestMessage(HttpMethod.Get, "/_/dl?path=" + Uri.EscapeDataString("Holiday/clip.MOV"));
        request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(6, null);
        using var ranged = await client.SendAsync(request, ct);
        Assert.Equal(HttpStatusCode.PartialContent, ranged.StatusCode);
        Assert.Equal("video-1", await ranged.Content.ReadAsStringAsync(ct));

        // Every item read is let go of once it's sent (just after the response, so given a moment).
        for (var i = 0; i < 40 && this.library.Opened.Any(o => !o.Disposed); i++)
            await Task.Delay(50, ct);
        Assert.All(this.library.Opened, stream => Assert.True(stream.Disposed));
    }

    [Fact]
    public async Task AThumbnailIsAJpegOfWhatWasListed()
    {
        var client = await this.StartAsync();
        var ct = TestContext.Current.CancellationToken;

        using var thumb = await client.GetAsync("/_/thumb?size=96&path=" + Uri.EscapeDataString("Holiday/beach.png"), ct);
        Assert.Equal(HttpStatusCode.OK, thumb.StatusCode);
        Assert.Equal("image/jpeg", thumb.Content.Headers.ContentType?.MediaType);
        Assert.Equal("thumb:photo-3:96", Encoding.UTF8.GetString(await thumb.Content.ReadAsByteArrayAsync(ct)));

        // Held to a size worth drawing.
        using var huge = await client.GetAsync("/_/thumb?size=99999&path=" + Uri.EscapeDataString("Holiday/beach.png"), ct);
        Assert.Equal("thumb:photo-3:1024", await huge.Content.ReadAsStringAsync(ct));

        using var missing = await client.GetAsync("/_/thumb?path=" + Uri.EscapeDataString("Holiday/nope.jpg"), ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task NothingButWhatWasListedCanBeReached()
    {
        var client = await this.StartAsync();
        var ct = TestContext.Current.CancellationToken;

        foreach (var path in new[] { "photo-2", "Holiday", "Holiday/photo-2", "Holiday/../Screenshots/shot.png", "../secret.txt", "secret.txt", "Holiday/IMG_0002.HEIC", "Holiday/x/IMG_0002.jpg", "" })
        {
            using var response = await client.GetAsync("/_/dl?path=" + Uri.EscapeDataString(path), ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.DoesNotContain("the folder's", await response.Content.ReadAsStringAsync(ct));
        }
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/_/api/list?path=" + Uri.EscapeDataString("Holiday/IMG_0002.jpg"), ct)).StatusCode);
        // A set's ways in are shut too.
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/_/zip", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/_/get?id=photo-2", ct)).StatusCode);
    }

    [Fact]
    public async Task NothingIsWrittenWhateverTheFolderAllows()
    {
        var client = await this.StartAsync();
        var ct = TestContext.Current.CancellationToken;

        var upload = new HttpRequestMessage(HttpMethod.Post, "/_/tus");
        upload.Headers.Add(ShareServer.RequestHeader, "1");
        upload.Headers.Add("Tus-Resumable", "1.0.0");
        upload.Headers.Add("Upload-Length", "4");
        upload.Headers.Add("Upload-Metadata", "filename " + Convert.ToBase64String(Encoding.UTF8.GetBytes("new.jpg")) + ",dir " + Convert.ToBase64String(Encoding.UTF8.GetBytes("Holiday")));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(upload, ct)).StatusCode);

        var made = new HttpRequestMessage(HttpMethod.Post, "/_/api/folder") { Content = JsonContent.Create(new { path = "", name = "New" }) };
        made.Headers.Add(ShareServer.RequestHeader, "1");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(made, ct)).StatusCode);

        var delete = new HttpRequestMessage(HttpMethod.Post, "/_/api/delete") { Content = JsonContent.Create(new { path = "Holiday/IMG_0002.jpg" }) };
        delete.Headers.Add(ShareServer.RequestHeader, "1");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(delete, ct)).StatusCode);

        Assert.True(File.Exists(Path.Combine(this.folder, "secret.txt")));
        Assert.Empty(Directory.GetDirectories(this.folder));
    }

    [Fact]
    public async Task TheCodeIsAskedForFirst()
    {
        var client = await this.StartAsync(code: "K7QM-3XPA");
        var ct = TestContext.Current.CancellationToken;
        var file = Uri.EscapeDataString("Holiday/IMG_0002.jpg");

        foreach (var path in new[] { "/_/api/list", "/_/api/list?path=Holiday", "/_/dl?path=" + file, "/_/thumb?path=" + file })
        {
            using var refused = await client.GetAsync(path, ct);
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        }
        Assert.Empty(this.library.Opened);

        using var enter = new HttpRequestMessage(HttpMethod.Post, "/_/enter") { Content = new StringContent("{\"code\":\"k7qm3xpa\"}", Encoding.UTF8, "application/json") };
        enter.Headers.Add(ShareServer.RequestHeader, "1");
        using var entered = await client.SendAsync(enter, ct);
        var cookie = entered.Headers.GetValues("Set-Cookie").Single().Split(';')[0];

        using var signedIn = new HttpRequestMessage(HttpMethod.Get, "/_/dl?path=" + file);
        signedIn.Headers.Add("Cookie", cookie);
        using var served = await client.SendAsync(signedIn, ct);
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal("shown:photo-2", await served.Content.ReadAsStringAsync(ct));
    }

    [Fact]
    public async Task ThePageSaysPhotos()
    {
        var client = await this.StartAsync();
        var ct = TestContext.Current.CancellationToken;

        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.AcceptLanguage.ParseAdd("en");
        var html = await (await client.SendAsync(request, ct)).Content.ReadAsStringAsync(ct);
        Assert.Contains("<title>Shared photos</title>", html);
        Assert.Contains("<h1 id=\"share\">Shared photos</h1>", html);
    }

    [Fact]
    public async Task WithoutThePhotosSharedThereAreNoThumbnails()
    {
        this.server = new ShareServer(new ShareServerOptions { Port = 0, Address = IPAddress.Loopback, Folder = this.folder, UploadsDirectory = Path.Combine(this.root, "uploads") });
        await this.server.StartAsync(TestContext.Current.CancellationToken);
        this.client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{this.server.Port}/") };

        using var response = await this.client.GetAsync("/_/thumb?path=secret.txt", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False((await ListAsync(this.client)).GetProperty("isPhotos").GetBoolean());
    }

    /// <summary>A library of three albums, two sharing a name, with a HEIC, a video and a PNG in the first.</summary>
    sealed class FakePhotoLibrary : IPhotoLibrary
    {
        static readonly DateTimeOffset Day = new(2026, 7, 14, 10, 0, 0, TimeSpan.Zero);

        readonly Dictionary<string, PhotoItem[]> items = new()
        {
            ["album-all"] = [],
            ["album-holiday"] =
            [
                new("photo-2", "IMG_0002.HEIC", false, Day, 4032, 3024, TimeSpan.Zero, null),
                new("video-1", "clip.MOV", true, Day.AddHours(-1), 1920, 1080, TimeSpan.FromSeconds(12), 13),
                new("photo-3", "beach.png", false, Day.AddHours(-2), 800, 600, TimeSpan.Zero, 2048)
            ],
            ["album-other"] = [],
            ["album-shots"] = [new("shot-1", "shot.png", false, Day, 100, 100, TimeSpan.Zero, 10)]
        };

        /// <summary>Every stream handed out, to see that each was let go of.</summary>
        public List<WatchedStream> Opened { get; } = [];

        public bool IsSupported => true;

        public PhotoAccess Access => PhotoAccess.Authorized;

        public Task<PhotoAccess> RequestAccessAsync() => Task.FromResult(PhotoAccess.Authorized);

        public Task<IReadOnlyList<PhotoAlbum>> GetAlbumsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<PhotoAlbum>>(
            [
                new("album-all", "All Photos", 4, PhotoAlbumKind.AllPhotos),
                new("album-holiday", "Holiday", 3, PhotoAlbumKind.Album),
                new("album-other", "Holiday", 0, PhotoAlbumKind.Album),
                new("album-shots", "Screenshots", 1, PhotoAlbumKind.Screenshots)
            ]);

        public Task<IReadOnlyList<PhotoItem>> GetItemsAsync(string albumId, int skip, int take, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<PhotoItem>>(this.items.TryGetValue(albumId, out var all) ? all.Skip(skip).Take(take).ToList() : []);

        public Task<byte[]?> GetThumbnailAsync(string itemId, int size, CancellationToken cancellationToken = default)
            => Task.FromResult<byte[]?>(Encoding.UTF8.GetBytes($"thumb:{itemId}:{size}"));

        public Task<PhotoContent?> OpenAsync(string itemId, bool original, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
        {
            var isVideo = itemId.StartsWith("video", StringComparison.Ordinal);
            var stream = new WatchedStream(Encoding.UTF8.GetBytes(isVideo ? $"video:{itemId}" : $"{(original ? "original" : "shown")}:{itemId}"));
            this.Opened.Add(stream);
            var type = isVideo ? "video/quicktime" : original ? "image/heic" : "image/jpeg";
            return Task.FromResult<PhotoContent?>(new PhotoContent(stream, "x", type, Day));
        }
    }

    sealed class WatchedStream(byte[] bytes) : MemoryStream(bytes)
    {
        public bool Disposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            this.Disposed = true;
            base.Dispose(disposing);
        }
    }
}
