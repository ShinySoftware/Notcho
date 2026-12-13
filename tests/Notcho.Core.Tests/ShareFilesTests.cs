using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Notcho.Services;
using Notcho.Share.Server;

namespace Notcho.Core.Tests;

/// <summary>
/// Sharing a set of files (the tray's) in place of the folder: each file reached only by the id the listing gives it,
/// never a path; what's gone just isn't there; nothing written; all of them as one streamed zip.
/// </summary>
public sealed class ShareFilesTests : IAsyncLifetime
{
    readonly string root = Path.Combine(Path.GetTempPath(), "notcho-share-files-" + Guid.NewGuid().ToString("N"));
    readonly string folder;
    readonly string picked;
    ShareServer? server;
    HttpClient? client;

    public ShareFilesTests()
    {
        // The shared folder, with something in it that a set must never reach, and the files picked from elsewhere.
        this.folder = Path.Combine(this.root, "Folder");
        this.picked = Path.Combine(this.root, "Picked");
        Directory.CreateDirectory(this.folder);
        Directory.CreateDirectory(this.picked);
        File.WriteAllText(Path.Combine(this.folder, "secret.txt"), "the folder's");
        File.WriteAllText(Path.Combine(this.root, "outside.txt"), "outside");
        File.WriteAllText(this.Picked("one.txt"), "first file");
        File.WriteAllText(this.Picked("two.txt"), "second file");
    }

    string Picked(string name) => Path.Combine(this.picked, name);

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        this.client?.Dispose();
        if (this.server != null)
            await this.server.DisposeAsync();
        Directory.Delete(this.root, recursive: true);
    }

    async Task<HttpClient> StartAsync(ShareFileSet? files)
    {
        this.server = new ShareServer(new ShareServerOptions
        {
            Port = 0,
            Address = IPAddress.Loopback,
            Folder = this.folder,
            AllowWrite = true,
            Files = files,
            UploadsDirectory = Path.Combine(this.root, "uploads")
        });
        await this.server.StartAsync(TestContext.Current.CancellationToken);
        Assert.Equal(ShareServerStatus.Running, this.server.Status);
        this.client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{this.server.Port}/") };
        return this.client;
    }

    static async Task<JsonElement> ListAsync(HttpClient client)
    {
        var listing = await client.GetFromJsonAsync<JsonElement>("/_/api/list", TestContext.Current.CancellationToken);
        return listing;
    }

    // ---------------------------------------------------------------------------------------------
    // The set
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void OnlyWhatsThereGoesInOnceEachUnderItsOwnId()
    {
        var set = new ShareFileSet([this.Picked("one.txt"), this.Picked("one.txt"), this.Picked("missing.txt"), this.Picked("two.txt")]);

        Assert.Equal([this.Picked("one.txt"), this.Picked("two.txt")], set.Paths);
        var ids = set.Items.Select(i => i.Id).ToList();
        Assert.Equal(2, ids.Distinct().Count());
        Assert.All(ids, id => Assert.DoesNotContain("one", id));
        Assert.False(set.Add([this.Picked("one.txt")]));
    }

    [Fact]
    public void AnIdFindsItsFileAndNothingElseDoes()
    {
        var set = new ShareFileSet([this.Picked("one.txt")]);
        var id = set.Items.Single().Id;

        Assert.Equal(this.Picked("one.txt"), set.Find(id)?.Path);
        // Never a path, a name, or anything a browser might try.
        foreach (var other in new[] { null, "", "one.txt", this.Picked("one.txt"), "../outside.txt", "..", id.ToUpperInvariant() + "x", id + "/" })
            Assert.Null(set.Find(other));
    }

    [Fact]
    public void AFileTakenOffOrGoneIsNoLongerFound()
    {
        var set = new ShareFileSet([this.Picked("one.txt"), this.Picked("two.txt")]);
        var one = set.Items[0];
        var two = set.Items[1];

        Assert.True(set.Remove(this.Picked("one.txt")));
        Assert.Null(set.Find(one.Id));

        File.Delete(this.Picked("two.txt"));
        Assert.Null(set.Find(two.Id));
        Assert.Empty(set.List());
        Assert.True(set.Prune());
        Assert.Equal(0, set.Count);
    }

    [Fact]
    public void ReplacingKeepsTheIdsOfWhatStays()
    {
        File.WriteAllText(this.Picked("three.txt"), "third");
        var set = new ShareFileSet([this.Picked("one.txt"), this.Picked("two.txt")]);
        var two = set.Items[1].Id;

        set.Replace([this.Picked("two.txt"), this.Picked("three.txt")]);

        Assert.Equal([this.Picked("two.txt"), this.Picked("three.txt")], set.Paths);
        Assert.Equal(two, set.Items[0].Id);
    }

    [Fact]
    public void AZipNamesEachFileOnceAndTakesAFoldersFilesButNotItsHiddenOnes()
    {
        var other = Path.Combine(this.root, "Other");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, "one.txt"), "another first");
        var album = Path.Combine(this.picked, "Album");
        Directory.CreateDirectory(Path.Combine(album, "Inside"));
        File.WriteAllText(Path.Combine(album, "a.jpg"), "a");
        File.WriteAllText(Path.Combine(album, "Inside", "b.txt"), "b");
        File.WriteAllText(Path.Combine(album, ".hidden"), "never");
        var set = new ShareFileSet([this.Picked("one.txt"), Path.Combine(other, "one.txt"), album]);

        var names = ShareZip.Entries(set.Items).Select(e => e.Name).ToList();

        Assert.Equal(["one.txt", "one (2).txt", "Album/a.jpg", "Album/Inside/b.txt"], names);
    }

    // ---------------------------------------------------------------------------------------------
    // Served
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task ThePageListsTheSetAndDownloadsEachByItsId()
    {
        var set = new ShareFileSet([this.Picked("one.txt"), this.Picked("two.txt")]);
        var client = await this.StartAsync(set);
        var ct = TestContext.Current.CancellationToken;

        var listing = await ListAsync(client);
        Assert.True(listing.GetProperty("isSet").GetBoolean());
        Assert.False(listing.GetProperty("canWrite").GetBoolean());
        var entries = listing.GetProperty("entries").EnumerateArray().ToList();
        Assert.Equal(["one.txt", "two.txt"], entries.Select(e => e.GetProperty("name").GetString()));

        var id = entries[1].GetProperty("id").GetString();
        Assert.Equal("second file", await client.GetStringAsync($"/_/get?id={id}", ct));
    }

    [Fact]
    public async Task NothingOutsideTheSetCanBeReached()
    {
        var set = new ShareFileSet([this.Picked("one.txt")]);
        var client = await this.StartAsync(set);
        var ct = TestContext.Current.CancellationToken;

        foreach (var url in new[]
        {
            "/_/get?id=../outside.txt", "/_/get?id=" + Uri.EscapeDataString(this.Picked("two.txt")), "/_/get?id=", "/_/get",
            // The folder's own ways in are shut while a set is shared.
            "/_/dl?path=secret.txt", "/_/dl?path=../outside.txt"
        })
        {
            var response = await client.GetAsync(url, ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.DoesNotContain("the folder's", await response.Content.ReadAsStringAsync(ct));
        }

        // Nothing written: no uploads, folders or deletes, though the folder allows them.
        var upload = new HttpRequestMessage(HttpMethod.Post, "/_/tus");
        upload.Headers.Add(ShareServer.RequestHeader, "1");
        upload.Headers.Add("Tus-Resumable", "1.0.0");
        upload.Headers.Add("Upload-Length", "4");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(upload, ct)).StatusCode);
        var delete = new HttpRequestMessage(HttpMethod.Post, "/_/api/delete") { Content = JsonContent.Create(new { path = "secret.txt" }) };
        delete.Headers.Add(ShareServer.RequestHeader, "1");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(delete, ct)).StatusCode);
        Assert.True(File.Exists(Path.Combine(this.folder, "secret.txt")));
    }

    [Fact]
    public async Task AFileMovedWhileSharedJustLeavesTheList()
    {
        var set = new ShareFileSet([this.Picked("one.txt"), this.Picked("two.txt")]);
        var client = await this.StartAsync(set);
        var ct = TestContext.Current.CancellationToken;
        var id = (await ListAsync(client)).GetProperty("entries")[0].GetProperty("id").GetString();

        File.Move(this.Picked("one.txt"), Path.Combine(this.root, "moved.txt"));

        var entries = (await ListAsync(client)).GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("name").GetString()).ToList();
        Assert.Equal(["two.txt"], entries);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/_/get?id={id}", ct)).StatusCode);
    }

    [Fact]
    public async Task DownloadAllIsOneZipOfEveryFile()
    {
        var album = Path.Combine(this.picked, "Album");
        Directory.CreateDirectory(album);
        File.WriteAllText(Path.Combine(album, "a.txt"), "in the album");
        var set = new ShareFileSet([this.Picked("one.txt"), this.Picked("two.txt"), album]);
        var client = await this.StartAsync(set);
        var ct = TestContext.Current.CancellationToken;

        var response = await client.GetAsync("/_/zip", HttpCompletionOption.ResponseHeadersRead, ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/zip", response.Content.Headers.ContentType?.MediaType);
        // Streamed as it's written: chunked, with no length up front.
        Assert.True(response.Headers.TransferEncodingChunked);
        await using var zip = new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync(ct)));
        Assert.Equal(["one.txt", "two.txt", "Album/a.txt"], zip.Entries.Select(e => e.FullName));
        using var reader = new StreamReader(zip.GetEntry("Album/a.txt")!.Open());
        Assert.Equal("in the album", await reader.ReadToEndAsync(ct));

        // A folder alone, as a zip of what's in it.
        var albumId = set.Items[2].Id;
        var folderZip = await client.GetAsync($"/_/get?id={albumId}", ct);
        Assert.Contains("Album.zip", folderZip.Content.Headers.ContentDisposition?.ToString());
        await using var single = new ZipArchive(new MemoryStream(await folderZip.Content.ReadAsByteArrayAsync(ct)));
        Assert.Equal(["Album/a.txt"], single.Entries.Select(e => e.FullName));
    }

    [Fact]
    public async Task GoingBackToTheFolderSharesItAgain()
    {
        var set = new ShareFileSet([this.Picked("one.txt")]);
        var options = new ShareServerOptions
        {
            Port = 0,
            Address = IPAddress.Loopback,
            Folder = this.folder,
            Files = set,
            UploadsDirectory = Path.Combine(this.root, "uploads")
        };
        this.server = new ShareServer(options);
        var ct = TestContext.Current.CancellationToken;
        await this.server.StartAsync(ct);
        this.client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{this.server.Port}/") };

        Assert.Equal(HttpStatusCode.NotFound, (await this.client.GetAsync("/_/dl?path=secret.txt", ct)).StatusCode);
        options.Files = null;
        Assert.Equal("the folder's", await this.client.GetStringAsync("/_/dl?path=secret.txt", ct));
        Assert.Equal(HttpStatusCode.NotFound, (await this.client.GetAsync($"/_/get?id={set.Items[0].Id}", ct)).StatusCode);
        Assert.False((await ListAsync(this.client)).GetProperty("isSet").GetBoolean());
    }

    // ---------------------------------------------------------------------------------------------
    // Picking in the tray
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void TheTrayTakesThePickedFilesInItsOwnOrder()
    {
        IReadOnlyList<string> tray = ["/a", "/b", "/c", "/d"];
        var selection = new TraySelection();

        // Not selecting: every file.
        Assert.Equal(tray, selection.Targets(tray));

        selection.Start();
        Assert.Empty(selection.Targets(tray));
        selection.Toggle("/c");
        selection.Toggle("/a");
        Assert.Equal(["/a", "/c"], selection.Targets(tray));
        selection.Toggle("/c");
        Assert.Equal(["/a"], selection.Targets(tray));

        // A file gone from the tray since isn't taken.
        Assert.Empty(selection.Of(["/b", "/c"]));

        selection.SelectAll(tray);
        Assert.Equal(tray, selection.Of(tray));
        selection.SelectNone();
        Assert.Empty(selection.Of(tray));
        Assert.True(selection.IsSelecting);

        selection.Toggle("/b");
        selection.Stop();
        Assert.False(selection.IsSelecting);
        Assert.Equal(tray, selection.Targets(tray));
        Assert.False(selection.IsSelected("/b"));
    }
}
