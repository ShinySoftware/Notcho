using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Notcho.Share.Server;

namespace Notcho.Core.Tests;

/// <summary>
/// The share's media viewer: which files open in it (one rule, carried in the listing), the addresses it reads them by
/// (only the page's own routes), and its own files, served only behind the share's sign-in.
/// </summary>
public sealed class ShareViewerTests : IAsyncDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "notcho-share-viewer-" + Guid.NewGuid().ToString("N"));
    readonly string folder;
    ShareServer? server;
    HttpClient? client;

    public ShareViewerTests()
    {
        this.folder = Path.Combine(this.root, "Holiday");
        Directory.CreateDirectory(Path.Combine(this.folder, "Day 1"));
        foreach (var name in new[] { "beach.jpg", "clip.mp4", "notes.txt", "song.mp3", "phone.HEIC", "sunset.png", "Day 1/pier.webp" })
            File.WriteAllText(Path.Combine(this.folder, name), name);
        File.WriteAllText(Path.Combine(this.root, "outside.txt"), "outside");
    }

    public async ValueTask DisposeAsync()
    {
        this.client?.Dispose();
        if (this.server != null)
            await this.server.DisposeAsync();
        Directory.Delete(this.root, recursive: true);
    }

    async Task<HttpClient> StartAsync(string? code = null, ShareFileSet? files = null)
    {
        this.server = new ShareServer(new ShareServerOptions
        {
            Port = 0,
            Address = IPAddress.Loopback,
            Folder = this.folder,
            Files = files,
            UploadsDirectory = Path.Combine(this.root, "uploads")
        });
        this.server.SetAccessCode(code);
        await this.server.StartAsync(TestContext.Current.CancellationToken);
        Assert.Equal(ShareServerStatus.Running, this.server.Status);
        // No cookie container of its own: a test signs in by carrying the cookie it was given.
        this.client = new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{this.server.Port}/")
        };
        return this.client;
    }

    // ---------------------------------------------------------------------------------------------
    // Which files are media
    // ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("a.jpg", ShareMedia.Image)]
    [InlineData("a.JPEG", ShareMedia.Image)]
    [InlineData("a.png", ShareMedia.Image)]
    [InlineData("a.gif", ShareMedia.Image)]
    [InlineData("a.webp", ShareMedia.Image)]
    [InlineData("a.avif", ShareMedia.Image)]
    [InlineData("a.bmp", ShareMedia.Image)]
    [InlineData("logo.svg", ShareMedia.Image)]
    [InlineData("a.mp4", ShareMedia.Video)]
    [InlineData("a.m4v", ShareMedia.Video)]
    [InlineData("a.MOV", ShareMedia.Video)]
    [InlineData("a.webm", ShareMedia.Video)]
    [InlineData("a.mp3", ShareMedia.Audio)]
    [InlineData("a.m4a", ShareMedia.Audio)]
    [InlineData("a.aac", ShareMedia.Audio)]
    [InlineData("a.wav", ShareMedia.Audio)]
    [InlineData("a.ogg", ShareMedia.Audio)]
    [InlineData("a.oga", ShareMedia.Audio)]
    [InlineData("a.flac", ShareMedia.Audio)]
    [InlineData("a.opus", ShareMedia.Audio)]
    public void WhatABrowserShowsIsMedia(string name, string kind) => Assert.Equal(kind, ShareMedia.KindOf(name));

    [Theory]
    [InlineData("photo.heic")]
    [InlineData("photo.tiff")]
    [InlineData("film.mkv")]
    [InlineData("film.avi")]
    [InlineData("notes.txt")]
    [InlineData("page.html")]
    [InlineData("jpg")]
    [InlineData("README")]
    [InlineData("archive.jpg.zip")]
    public void WhatItCantShowOnlyDownloads(string name) => Assert.Null(ShareMedia.KindOf(name));

    [Fact]
    public async Task TheListingSaysWhichFilesOpenInTheViewer()
    {
        var client = await this.StartAsync();
        var listing = await client.GetFromJsonAsync<JsonElement>("/_/api/list", TestContext.Current.CancellationToken);

        Assert.Equal(ShareViewer.IsAvailable, listing.GetProperty("canView").GetBoolean());
        var kinds = listing.GetProperty("entries").EnumerateArray()
            .ToDictionary(e => e.GetProperty("name").GetString()!, e => e.GetProperty("kind").ValueKind == JsonValueKind.Null ? null : e.GetProperty("kind").GetString());
        Assert.Equal(ShareMedia.Image, kinds["beach.jpg"]);
        Assert.Equal(ShareMedia.Video, kinds["clip.mp4"]);
        Assert.Equal(ShareMedia.Audio, kinds["song.mp3"]);
        Assert.Null(kinds["notes.txt"]);
        Assert.Null(kinds["phone.HEIC"]);
        // A folder is never media, whatever it's called.
        Assert.Null(kinds["Day 1"]);
    }

    [Fact]
    public async Task ASetsListingSaysSoToo()
    {
        var set = new ShareFileSet([Path.Combine(this.folder, "beach.jpg"), Path.Combine(this.folder, "notes.txt")]);
        var client = await this.StartAsync(files: set);
        var listing = await client.GetFromJsonAsync<JsonElement>("/_/api/list", TestContext.Current.CancellationToken);

        var entries = listing.GetProperty("entries").EnumerateArray().ToList();
        Assert.Equal(ShareMedia.Image, entries.Single(e => e.GetProperty("name").GetString() == "beach.jpg").GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Null, entries.Single(e => e.GetProperty("name").GetString() == "notes.txt").GetProperty("kind").ValueKind);
    }

    // ---------------------------------------------------------------------------------------------
    // The viewer's addresses
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void AFileInTheFolderIsNamedByItsEscapedPath()
    {
        var route = ShareViewerRoute.Parse("#/f/Day%201/pier%20%26%20sea.webp")!;

        Assert.False(route.IsSet);
        Assert.Equal("Day 1", route.Folder);
        Assert.Equal("pier & sea.webp", route.Key);
        Assert.Equal("#/f/Day%201/pier%20%26%20sea.webp", route.Fragment);
        Assert.Equal("/_/api/list?path=Day%201", route.ListUrl);
        Assert.Equal("/#/Day%201", route.BackUrl);
        var entry = new ShareEntry("pier & sea.webp", false, 1, DateTimeOffset.UnixEpoch, Kind: ShareMedia.Image);
        Assert.Equal("/_/dl?path=Day%201%2Fpier%20%26%20sea.webp", route.FileUrl(entry));
    }

    [Fact]
    public void AFileAtTheTopGoesBackToTheTop()
    {
        var route = ShareViewerRoute.Parse("/f/beach.jpg")!;

        Assert.Equal("", route.Folder);
        Assert.Equal("beach.jpg", route.Key);
        Assert.Equal("/_/api/list?path=", route.ListUrl);
        Assert.Equal("/", route.BackUrl);
    }

    [Fact]
    public void AFileInASetIsNamedByItsIdAlone()
    {
        var route = ShareViewerRoute.Parse("#/s/Ab-c_9")!;

        Assert.True(route.IsSet);
        Assert.Equal("Ab-c_9", route.Key);
        Assert.Equal("/_/api/list", route.ListUrl);
        Assert.Equal("/", route.BackUrl);
        var entry = new ShareEntry("beach.jpg", false, 1, DateTimeOffset.UnixEpoch, "Ab-c_9", ShareMedia.Image);
        Assert.Equal("/_/get?id=Ab-c_9", route.FileUrl(entry));
    }

    [Fact]
    public void APhotoOfTheLibraryIsNamedByItsPathAndHasAThumbnail()
    {
        // The photo library's albums are folders and its photos files: the same #/f/ address and the same download route.
        var route = ShareViewerRoute.Parse("#/f/Holiday/IMG_0002.jpg")!;
        var photo = new ShareEntry("IMG_0002.jpg", false, -1, DateTimeOffset.UnixEpoch, Kind: ShareMedia.Image, Thumbnail: true, Original: "IMG_0002.HEIC");

        Assert.Equal("/_/dl?path=Holiday%2FIMG_0002.jpg", route.FileUrl(photo));
        Assert.Equal("/_/thumb?path=Holiday%2FIMG_0002.jpg&size=1024", route.ThumbnailUrl(photo, 1024));
        // A folder's file has no thumbnail to ask for, nor a set's.
        var file = new ShareEntry("beach.jpg", false, 1, DateTimeOffset.UnixEpoch, Kind: ShareMedia.Image);
        Assert.Null(route.ThumbnailUrl(file, 1024));
        Assert.Null(ShareViewerRoute.Parse("#/s/abc")!.ThumbnailUrl(photo with { Id = "abc" }, 1024));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#")]
    [InlineData("#/")]
    [InlineData("#/beach.jpg")]
    [InlineData("#/f/")]
    [InlineData("#/s/")]
    [InlineData("#/f/../outside.txt")]
    [InlineData("#/f/Day%201/..%2F..%2Foutside.txt")]
    [InlineData("#/f/%2E%2E/outside.txt")]
    [InlineData("#/f/a%5C..%5Coutside.txt")]
    public void AnythingElseNamesNoFile(string? fragment) => Assert.Null(ShareViewerRoute.Parse(fragment));

    [Fact]
    public void PreviousAndNextGoThroughTheFoldersMediaOnly()
    {
        var listing = new ShareListing("", "Holiday", false, false,
        [
            new ShareEntry("Day 1", true, 0, DateTimeOffset.UnixEpoch),
            new ShareEntry("beach.jpg", false, 1, DateTimeOffset.UnixEpoch, Kind: ShareMedia.Image),
            new ShareEntry("notes.txt", false, 1, DateTimeOffset.UnixEpoch),
            new ShareEntry("clip.mp4", false, 1, DateTimeOffset.UnixEpoch, Kind: ShareMedia.Video),
            new ShareEntry("song.mp3", false, 1, DateTimeOffset.UnixEpoch, Kind: ShareMedia.Audio),
            // A kind the viewer doesn't know (a newer server's) isn't shown.
            new ShareEntry("model.usdz", false, 1, DateTimeOffset.UnixEpoch, Kind: "model")
        ]);

        var media = ShareViewerRoute.Media(listing);
        Assert.Equal(["beach.jpg", "clip.mp4", "song.mp3"], media.Select(m => m.Name));

        var route = ShareViewerRoute.Parse("#/f/clip.mp4")!;
        Assert.Equal(1, route.IndexIn(media));
        var next = route.To(media[2]);
        Assert.Equal("#/f/song.mp3", next.Fragment);
        Assert.Equal(-1, ShareViewerRoute.Parse("#/f/notes.txt")!.IndexIn(media));
        Assert.Equal(-1, ShareViewerRoute.Parse("#/f/gone.jpg")!.IndexIn(media));
    }

    [Fact]
    public void ASetPagesByIds()
    {
        var listing = new ShareListing("", "Shared files", false, false,
        [
            new ShareEntry("a.jpg", false, 1, DateTimeOffset.UnixEpoch, "one", ShareMedia.Image),
            new ShareEntry("a.jpg", false, 1, DateTimeOffset.UnixEpoch, "two", ShareMedia.Image)
        ], IsSet: true);

        var media = ShareViewerRoute.Media(listing);
        var route = ShareViewerRoute.Parse("#/s/two")!;
        // Two files of the same name from different folders: the id tells them apart.
        Assert.Equal(1, route.IndexIn(media));
        Assert.Equal("#/s/one", route.To(media[0]).Fragment);
    }

    // ---------------------------------------------------------------------------------------------
    // Serving the viewer
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task TheViewerIsServedWithItsStringsAndAPolicyThatLetsItStart()
    {
        Assert.True(ShareViewer.IsAvailable, "The viewer isn't in this build (SkipShareViewer?)");
        var client = await this.StartAsync();
        var ct = TestContext.Current.CancellationToken;

        using var request = new HttpRequestMessage(HttpMethod.Get, "/_/view/");
        request.Headers.AcceptLanguage.ParseAdd("fr-FR");
        using var page = await client.SendAsync(request, ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync(ct);
        Assert.Contains("<base href=\"/_/view/\">", html);
        Assert.Contains("_framework/blazor.webassembly.js", html);
        // The visitor's language, as the folder page has it, and no placeholder left.
        Assert.Contains("<html lang=\"fr\">", html);
        Assert.Contains("\"ViewerBack\":\"Retour ", html);
        Assert.DoesNotContain("{{", html);
        var policy = String.Join(";", page.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("'wasm-unsafe-eval'", policy);
        Assert.Contains("frame-ancestors 'none'", policy);
        Assert.DoesNotContain("'unsafe-eval'", policy.Replace("'wasm-unsafe-eval'", ""));

        using var boot = await client.GetAsync("/_/view/_framework/blazor.webassembly.js", ct);
        Assert.Equal(HttpStatusCode.OK, boot.StatusCode);
        using var styles = await client.GetAsync("/_/view/css/viewer.css", ct);
        Assert.Equal(HttpStatusCode.OK, styles.StatusCode);
        using var missing = await client.GetAsync("/_/view/_framework/nothing.wasm", ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        // The folder page's own policy is unchanged: no WebAssembly there.
        using var list = await client.GetAsync("/", ct);
        Assert.DoesNotContain("wasm-unsafe-eval", String.Join(";", list.Headers.GetValues("Content-Security-Policy")));
    }

    [Fact]
    public async Task WithACodeNothingOfTheViewersIsServedBeforeSigningIn()
    {
        var client = await this.StartAsync(code: "K7QM-3XPA");
        var ct = TestContext.Current.CancellationToken;

        // Its page asks for the code (and comes back to it after), its files and the media are refused.
        using var page = await client.GetAsync("/_/view/", ct);
        var entry = await page.Content.ReadAsStringAsync(ct);
        Assert.Contains("id=\"code\"", entry);
        Assert.DoesNotContain("blazor.webassembly.js", entry);
        foreach (var path in new[] { "/_/view/_framework/blazor.webassembly.js", "/_/view/css/viewer.css", "/_/view/js/viewer.js", "/_/dl?path=beach.jpg", "/_/api/list" })
        {
            using var refused = await client.GetAsync(path, ct);
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        }

        using var enter = new HttpRequestMessage(HttpMethod.Post, "/_/enter")
        {
            Content = new StringContent("{\"code\":\"k7qm3xpa\"}", Encoding.UTF8, "application/json")
        };
        enter.Headers.Add(ShareServer.RequestHeader, "1");
        using var entered = await client.SendAsync(enter, ct);
        Assert.Equal(HttpStatusCode.NoContent, entered.StatusCode);
        var cookie = entered.Headers.GetValues("Set-Cookie").Single().Split(';')[0];

        foreach (var path in new[] { "/_/view/", "/_/view/_framework/blazor.webassembly.js", "/_/view/css/viewer.css" })
        {
            using var signedIn = new HttpRequestMessage(HttpMethod.Get, path);
            signedIn.Headers.Add("Cookie", cookie);
            using var served = await client.SendAsync(signedIn, ct);
            Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        }
    }

    [Fact]
    public async Task TheViewersFilesReachNothingOfTheFolder()
    {
        var client = await this.StartAsync();
        var ct = TestContext.Current.CancellationToken;

        foreach (var path in new[] { "/_/view/beach.jpg", "/_/view/%2e%2e/%2e%2e/outside.txt", "/_/view/..%2F..%2Fbeach.jpg", "/_/view/_framework/%2e%2e/%2e%2e/%2e%2e/notes.txt" })
        {
            using var response = await client.GetAsync(path, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
            Assert.DoesNotContain("outside", body);
            Assert.DoesNotContain("notes.txt", body);
        }

        // Nothing is written through it either.
        using var post = new HttpRequestMessage(HttpMethod.Post, "/_/view/css/viewer.css") { Content = new StringContent("x") };
        post.Headers.Add(ShareServer.RequestHeader, "1");
        using var posted = await client.SendAsync(post, ct);
        Assert.NotEqual(HttpStatusCode.OK, posted.StatusCode);
    }

    [Fact]
    public async Task AVideoSeeksThroughARangedRequest()
    {
        File.WriteAllBytes(Path.Combine(this.folder, "clip.mp4"), Enumerable.Range(0, 4096).Select(i => (byte)i).ToArray());
        var client = await this.StartAsync();
        var ct = TestContext.Current.CancellationToken;

        using var request = new HttpRequestMessage(HttpMethod.Get, "/_/dl?path=clip.mp4");
        request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(1000, null);
        using var response = await client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
        Assert.Equal("video/mp4", response.Content.Headers.ContentType?.MediaType);
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        Assert.Equal(3096, bytes.Length);
        Assert.Equal((byte)(1000 % 256), bytes[0]);
    }
}
