using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Notcho.Share.Server;
using SkiaSharp;

namespace Notcho.Core.Tests;

/// <summary>
/// The page's grid: thumbnails of the folder's pictures (and a set's) made on the computer, only for what the listing
/// offered them for and by the same rules as a download, turned upright, a 304 for a browser's copy still good, and a
/// video's first frame read by the browser without burying the activity.
/// </summary>
public sealed class ShareThumbnailsTests : IAsyncLifetime
{
    readonly string root = Path.Combine(Path.GetTempPath(), "notcho-share-thumbs-" + Guid.NewGuid().ToString("N"));
    readonly string folder;
    ShareServer? server;
    HttpClient? client;

    public ShareThumbnailsTests()
    {
        this.folder = Path.Combine(this.root, "Folder");
        Directory.CreateDirectory(Path.Combine(this.folder, "Album"));
        WritePicture(Path.Combine(this.folder, "Album", "wide.jpg"), 400, 200, SKEncodedImageFormat.Jpeg);
        WritePicture(Path.Combine(this.folder, "Album", "clear.png"), 300, 300, SKEncodedImageFormat.Png, see: true);
        File.WriteAllText(Path.Combine(this.folder, "Album", "broken.jpg"), "not a picture");
        File.WriteAllText(Path.Combine(this.folder, "notes.txt"), "words");
        File.WriteAllBytes(Path.Combine(this.folder, "clip.mp4"), new byte[4096]);
        WritePicture(Path.Combine(this.folder, ".hidden.jpg"), 100, 100, SKEncodedImageFormat.Jpeg);
        WritePicture(Path.Combine(this.root, "outside.jpg"), 100, 100, SKEncodedImageFormat.Jpeg);
    }

    static void WritePicture(string path, int width, int height, SKEncodedImageFormat format, bool see = false)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, see ? SKAlphaType.Premul : SKAlphaType.Opaque));
        bitmap.Erase(see ? new SKColor(255, 0, 0, 100) : SKColors.OrangeRed);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        File.WriteAllBytes(path, data.ToArray());
    }

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        this.client?.Dispose();
        if (this.server != null)
            await this.server.DisposeAsync();
        Directory.Delete(this.root, recursive: true);
    }

    async Task<HttpClient> StartAsync(ShareFileSet? files = null)
    {
        this.server = new ShareServer(new ShareServerOptions
        {
            Port = 0,
            Address = IPAddress.Loopback,
            Folder = this.folder,
            Files = files,
            UploadsDirectory = Path.Combine(this.root, "uploads")
        });
        await this.server.StartAsync(TestContext.Current.CancellationToken);
        this.client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{this.server.Port}/") };
        return this.client;
    }

    static async Task<Dictionary<string, bool>> ThumbnailsListedAsync(HttpClient client, string path)
    {
        var listing = await client.GetFromJsonAsync<JsonElement>("/_/api/list?path=" + Uri.EscapeDataString(path), TestContext.Current.CancellationToken);
        return listing.GetProperty("entries").EnumerateArray()
            .ToDictionary(e => e.GetProperty("name").GetString()!, e => e.GetProperty("thumbnail").GetBoolean());
    }

    [Fact]
    public async Task TheListingOffersThumbnailsOnlyForPicturesItCanRead()
    {
        var client = await this.StartAsync();

        var top = await ThumbnailsListedAsync(client, "");
        Assert.False(top["notes.txt"]);
        Assert.False(top["clip.mp4"]);
        Assert.False(top["Album"]);

        var album = await ThumbnailsListedAsync(client, "Album");
        Assert.True(album["wide.jpg"]);
        Assert.True(album["clear.png"]);
    }

    [Fact]
    public async Task AThumbnailCoversTheSquareAskedFor()
    {
        var client = await this.StartAsync();
        var ct = TestContext.Current.CancellationToken;

        using var wide = await client.GetAsync("/_/thumb?size=64&path=" + Uri.EscapeDataString("Album/wide.jpg"), ct);
        Assert.Equal(HttpStatusCode.OK, wide.StatusCode);
        Assert.Equal("image/jpeg", wide.Content.Headers.ContentType?.MediaType);
        using (var bitmap = SKBitmap.Decode(await wide.Content.ReadAsByteArrayAsync(ct)))
        {
            Assert.Equal(128, bitmap.Width);
            Assert.Equal(64, bitmap.Height);
        }

        // See-through stays see-through, as a PNG.
        using var clear = await client.GetAsync("/_/thumb?size=64&path=" + Uri.EscapeDataString("Album/clear.png"), ct);
        Assert.Equal("image/png", clear.Content.Headers.ContentType?.MediaType);

        // Never bigger than the picture itself.
        using var big = await client.GetAsync("/_/thumb?size=1024&path=" + Uri.EscapeDataString("Album/wide.jpg"), ct);
        using (var bitmap = SKBitmap.Decode(await big.Content.ReadAsByteArrayAsync(ct)))
            Assert.Equal(400, bitmap.Width);
    }

    [Fact]
    public async Task ABrowsersCopyStillGoodIsNotMadeAgain()
    {
        var client = await this.StartAsync();
        var ct = TestContext.Current.CancellationToken;
        var url = "/_/thumb?size=64&path=" + Uri.EscapeDataString("Album/wide.jpg");

        using var first = await client.GetAsync(url, ct);
        var etag = first.Headers.ETag;
        Assert.NotNull(etag);

        using var again = new HttpRequestMessage(HttpMethod.Get, url);
        again.Headers.IfNoneMatch.Add(etag);
        using var answer = await client.SendAsync(again, ct);
        Assert.Equal(HttpStatusCode.NotModified, answer.StatusCode);
    }

    [Theory]
    [InlineData("notes.txt")]
    [InlineData("clip.mp4")]
    [InlineData(".hidden.jpg")]
    [InlineData("../outside.jpg")]
    [InlineData("Album/broken.jpg")]
    [InlineData("Album/missing.jpg")]
    public async Task NothingElseHasOne(string path)
    {
        var client = await this.StartAsync();

        using var answer = await client.GetAsync("/_/thumb?path=" + Uri.EscapeDataString(path), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode);
    }

    [Fact]
    public async Task ASetsPictureIsReachedByItsIdAndTheFolderNotAtAll()
    {
        var set = new ShareFileSet([Path.Combine(this.folder, "Album", "wide.jpg"), Path.Combine(this.folder, "notes.txt")]);
        var client = await this.StartAsync(set);
        var ct = TestContext.Current.CancellationToken;
        var listing = await client.GetFromJsonAsync<JsonElement>("/_/api/list", ct);
        var entries = listing.GetProperty("entries").EnumerateArray().ToDictionary(e => e.GetProperty("name").GetString()!);
        Assert.True(entries["wide.jpg"].GetProperty("thumbnail").GetBoolean());
        Assert.False(entries["notes.txt"].GetProperty("thumbnail").GetBoolean());

        using var byId = await client.GetAsync("/_/thumb?size=64&id=" + entries["wide.jpg"].GetProperty("id").GetString(), ct);
        Assert.Equal(HttpStatusCode.OK, byId.StatusCode);

        using var byPath = await client.GetAsync("/_/thumb?path=" + Uri.EscapeDataString("Album/wide.jpg"), ct);
        Assert.Equal(HttpStatusCode.NotFound, byPath.StatusCode);
    }

    [Fact]
    public async Task AVideosFirstFrameIsKeptOutOfTheActivityAndNothingElseIs()
    {
        var client = await this.StartAsync();
        var ct = TestContext.Current.CancellationToken;

        using (var frame = await client.GetAsync("/_/dl?preview=1&path=clip.mp4", ct))
            Assert.Equal(HttpStatusCode.OK, frame.StatusCode);
        Assert.DoesNotContain(this.server!.Activity.Requests, r => r.Kind == ShareRequestKind.Downloaded);

        using (var text = await client.GetAsync("/_/dl?preview=1&path=notes.txt", ct))
            Assert.Equal(HttpStatusCode.OK, text.StatusCode);
        Assert.Contains(this.server.Activity.Requests, r => r.Kind == ShareRequestKind.Downloaded && r.Detail.Contains("notes.txt"));
    }

    [Theory]
    [InlineData(SKEncodedOrigin.TopLeft, 0, 0, 0, 0)]
    [InlineData(SKEncodedOrigin.TopRight, 0, 0, 40, 0)]
    [InlineData(SKEncodedOrigin.BottomRight, 0, 0, 40, 20)]
    [InlineData(SKEncodedOrigin.BottomLeft, 0, 0, 0, 20)]
    [InlineData(SKEncodedOrigin.LeftTop, 40, 0, 0, 40)]
    [InlineData(SKEncodedOrigin.RightTop, 0, 0, 20, 0)]
    [InlineData(SKEncodedOrigin.RightBottom, 0, 0, 20, 40)]
    [InlineData(SKEncodedOrigin.LeftBottom, 0, 0, 0, 40)]
    public void APhotoStoredSidewaysIsTurnedUpright(SKEncodedOrigin origin, float x, float y, float uprightX, float uprightY)
    {
        // A picture stored 40 by 20: where its corner lands once it's turned as the camera saw it.
        var matrix = ShareThumbnails.OriginMatrix(origin, 40, 20);

        var point = matrix.MapPoint(x, y);

        Assert.Equal(uprightX, point.X, 3);
        Assert.Equal(uprightY, point.Y, 3);
    }
}
