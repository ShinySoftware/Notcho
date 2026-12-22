using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Deck.Modules;
using Notcho.Deck.Pages.Scan;
using Notcho.Deck.Server;
using Notcho.Deck.Web;
using Notcho.Services;
using Shiny.UniversalHubs;

namespace Notcho.Deck.Tests;

/// <summary>The computer's side of a scan as the module sees it: who's waiting, the places, and where each picture went.</summary>
sealed class FakeScanDesk : IScanDesk
{
    readonly List<(string How, string Path)> taken = [];

    public bool ReadsText { get; set; } = true;

    public string? PhotoFor { get; private set; }

    public List<ScanPlace> PlaceList { get; } = [new ScanPlace("assistant", "Assistant")];

    public IReadOnlyList<ScanPlace> Places => this.PlaceList;

    /// <summary>The text found in a picture going to the tray.</summary>
    public bool FindsText { get; set; } = true;

    public string Kept { get; } = Path.Combine(Path.GetTempPath(), "notcho-scan-tests", Guid.NewGuid().ToString("N"));

    public int Declined { get; private set; }

    public event EventHandler? Changed;

    public IReadOnlyList<(string How, string Path)> Taken
    {
        get
        {
            lock (this.taken)
                return this.taken.ToList();
        }
    }

    /// <summary>A photo asked for (the Assistant's), or the ask gone.</summary>
    public void Ask(string? who)
    {
        this.PhotoFor = who;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public Task<string> KeepAsync(string uploaded, string extension)
    {
        Directory.CreateDirectory(this.Kept);
        var path = ScanFiles.PathFor(this.Kept, DateTime.Now, extension);
        File.Move(uploaded, path);
        return Task.FromResult(path);
    }

    public Task<string?> DeliverAsync(string path)
    {
        var who = this.PhotoFor;
        if (who == null)
            return Task.FromResult<string?>(null);
        this.PhotoFor = null;
        this.Add("asked", path);
        return Task.FromResult<string?>(who);
    }

    public Task<bool> OfferAsync(string placeId, string path)
    {
        if (this.PlaceList.All(p => p.Id != placeId))
            return Task.FromResult(false);
        this.Add(placeId, path);
        return Task.FromResult(true);
    }

    public Task<bool> TrayAsync(string path)
    {
        this.Add("tray", path);
        return Task.FromResult(this.FindsText);
    }

    public void Decline()
    {
        this.Declined++;
        this.Ask(null);
    }

    void Add(string how, string path)
    {
        lock (this.taken)
            this.taken.Add((how, path));
    }
}

/// <summary>A phone on the Scan page with no server: what the module pushed to it, in order.</summary>
sealed class ScanListener(string id = "connection-1", string deviceId = "phone-1") : IScanListener
{
    readonly List<object> sent = [];

    public string Id => id;

    public string DeviceId => deviceId;

    public Task ChangedAsync(ScanView view) => this.Add(view);

    public Task ScannedAsync(ScanNews news) => this.Add(news);

    public IReadOnlyList<T> Of<T>()
    {
        lock (this.sent)
            return this.sent.OfType<T>().ToList();
    }

    Task Add(object message)
    {
        lock (this.sent)
            this.sent.Add(message);
        return Task.CompletedTask;
    }
}

/// <summary>The first bytes of each kind of picture a phone sends, and of things that aren't.</summary>
static class ScanBytes
{
    public static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1];
    public static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D];
    public static readonly byte[] Webp = [.. "RIFF"u8, 0x24, 0, 0, 0, .. "WEBPVP8 "u8];
    public static readonly byte[] Heic = [0, 0, 0, 0x18, .. "ftypheic"u8, 0, 0, 0, 0];
    public static readonly byte[] Movie = [0, 0, 0, 0x18, .. "ftypisom"u8, 0, 0, 0, 0];
    public static readonly byte[] Text = "Hello, computer"u8.ToArray();
}

public sealed class ScanFilesTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "notcho-scan-files", Guid.NewGuid().ToString("N"));

    public ScanFilesTests() => Directory.CreateDirectory(this.folder);

    public void Dispose() => Directory.Delete(this.folder, true);

    [Fact]
    public void APictureIsKnownByItsFirstBytesNeverItsName()
    {
        Assert.Equal(".jpg", ScanFiles.ExtensionOf(ScanBytes.Jpeg));
        Assert.Equal(".png", ScanFiles.ExtensionOf(ScanBytes.Png));
        Assert.Equal(".webp", ScanFiles.ExtensionOf(ScanBytes.Webp));
        Assert.Equal(".heic", ScanFiles.ExtensionOf(ScanBytes.Heic));
        Assert.Null(ScanFiles.ExtensionOf(ScanBytes.Movie));
        Assert.Null(ScanFiles.ExtensionOf(ScanBytes.Text));
        Assert.Null(ScanFiles.ExtensionOf([]));

        var named = Path.Combine(this.folder, "page.jpg");
        File.WriteAllBytes(named, ScanBytes.Text);
        Assert.Null(ScanFiles.ExtensionOf(named));
        Assert.Null(ScanFiles.ExtensionOf(Path.Combine(this.folder, "missing.jpg")));
    }

    [Fact]
    public void TwoScansInOneSecondKeepBothAndTheirText()
    {
        var at = new DateTime(2026, 12, 18, 9, 30, 5);
        var first = ScanFiles.PathFor(this.folder, at, ".jpg");
        Assert.Equal("Scan 2026-12-18 09.30.05.jpg", Path.GetFileName(first));
        File.WriteAllBytes(first, ScanBytes.Jpeg);

        Assert.Equal("Scan 2026-12-18 09.30.05 2.png", Path.GetFileName(ScanFiles.PathFor(this.folder, at, ".png")));
        // The text kept beside a scan holds its name too, even once the picture has gone.
        File.Delete(first);
        File.WriteAllText(Path.ChangeExtension(first, ".txt"), "Minutes");
        Assert.Equal("Scan 2026-12-18 09.30.05 2.jpg", Path.GetFileName(ScanFiles.PathFor(this.folder, at, ".jpg")));
    }
}

public sealed class ScanModuleTests : IDisposable
{
    readonly FakeScanDesk desk = new();
    readonly ScanListener phone = new();
    readonly string uploads = Path.Combine(Path.GetTempPath(), "notcho-scan-uploads", Guid.NewGuid().ToString("N"));
    readonly ScanModule module;

    public ScanModuleTests() => this.module = new ScanModule(this.desk, "Scan", this.uploads, NullLogger.Instance);

    public void Dispose()
    {
        foreach (var folder in new[] { this.uploads, this.desk.Kept }.Where(Directory.Exists))
            Directory.Delete(folder, true);
    }

    async Task<IReadOnlyList<ScanNews>> UploadAsync(string id, byte[] bytes, string destination = ScanRoutes.Tray, string deviceId = "phone-1")
    {
        await this.module.ReceiveAsync(deviceId, id, destination, path => File.WriteAllBytesAsync(path, bytes));
        await this.module.LastScan;
        await TestPairing.WaitFor(() => this.phone.Of<ScanNews>().Count(n => n.Id == id) == 2);
        return this.phone.Of<ScanNews>().Where(n => n.Id == id).ToList();
    }

    [Fact]
    public void ThePageIsAlwaysOfferedBehindItsGrant()
    {
        Assert.Equal("scan", this.module.Id);
        Assert.True(this.module.IsShown);
        Assert.Equal("scan", this.module.Grant);
        Assert.Equal("doc.viewfinder", this.module.Info.Symbol);
        Assert.Equal(50L * 1024 * 1024, ScanModule.MaxUpload);
        Assert.Equal(this.uploads, this.module.UploadFolder);
        Assert.True(Directory.Exists(this.uploads));
    }

    [Fact]
    public void ADestinationIsKeptToWhatThereIs()
    {
        IReadOnlyList<ScanPlace> places = [new("assistant", "Assistant")];
        Assert.Equal(ScanRoutes.Tray, ScanModule.Checked(null, places));
        Assert.Equal(ScanRoutes.Tray, ScanModule.Checked("", places));
        Assert.Equal(ScanRoutes.Tray, ScanModule.Checked("tray", places));
        Assert.Equal(ScanRoutes.Asked, ScanModule.Checked("asked", places));
        Assert.Equal("assistant", ScanModule.Checked("assistant", places));
        Assert.Equal(ScanRoutes.Tray, ScanModule.Checked("assistant", []));
        Assert.Equal(ScanRoutes.Tray, ScanModule.Checked("../../etc", places));
        Assert.Equal(ScanRoutes.Tray, ScanModule.Checked(new string('a', ScanRoutes.MaxDestinationLength + 1), places));
    }

    [Fact]
    public async Task APhoneHearsWhatsOfferedAndWhenAPhotoIsAskedFor()
    {
        Assert.False(this.module.HasPhones);
        this.module.Join(this.phone);
        Assert.True(this.module.HasPhones);
        await TestPairing.WaitFor(() => this.phone.Of<ScanView>().Count == 1);
        var first = this.phone.Of<ScanView>()[0];
        Assert.True(first.ReadsText);
        Assert.Null(first.PhotoFor);
        Assert.Equal([new ScanPlace("assistant", "Assistant")], first.Places);

        this.desk.Ask("the Assistant");
        await TestPairing.WaitFor(() => this.phone.Of<ScanView>().Count == 2);
        Assert.Equal("the Assistant", this.phone.Of<ScanView>()[1].PhotoFor);

        this.module.Decline();
        Assert.Equal(1, this.desk.Declined);
        await TestPairing.WaitFor(() => this.phone.Of<ScanView>().Count == 3);
        Assert.Null(this.phone.Of<ScanView>()[2].PhotoFor);

        this.module.Leave(this.phone.Id);
        Assert.False(this.module.HasPhones);
    }

    [Fact]
    public async Task APictureGoesToTheTrayWithItsTextUnlessSaidOtherwise()
    {
        this.module.Join(this.phone);
        var news = await this.UploadAsync("up1", ScanBytes.Jpeg);

        Assert.Equal([ScanStates.Checking, ScanStates.Tray], news.Select(n => n.State));
        Assert.True(news[1].Text);
        var (how, path) = Assert.Single(this.desk.Taken);
        Assert.Equal("tray", how);
        // Kept as the picture it is, out of the upload folder.
        Assert.EndsWith(".jpg", path);
        Assert.True(File.Exists(path));
        Assert.Empty(Directory.EnumerateFiles(this.uploads));
    }

    [Fact]
    public async Task APictureGoesToThePhotoAskedForAndToTheTrayOnceNobodyIsWaiting()
    {
        this.module.Join(this.phone);
        this.desk.Ask("the Assistant");

        var news = await this.UploadAsync("up1", ScanBytes.Png, ScanRoutes.Asked);
        Assert.Equal(new ScanNews("up1", ScanStates.Delivered, "the Assistant"), news[1]);

        // The ask was answered: the next picture taken for it lands in the tray rather than nowhere.
        news = await this.UploadAsync("up2", ScanBytes.Jpeg, ScanRoutes.Asked);
        Assert.Equal(ScanStates.Tray, news[1].State);
        Assert.Equal(["asked", "tray"], this.desk.Taken.Select(t => t.How));
    }

    [Fact]
    public async Task APictureGoesToAPlaceWhileItsReady()
    {
        this.module.Join(this.phone);
        var news = await this.UploadAsync("up1", ScanBytes.Jpeg, "assistant");
        Assert.Equal(new ScanNews("up1", ScanStates.Sent, "assistant"), news[1]);

        // A place that went (the Assistant's service removed): the tray.
        this.desk.PlaceList.Clear();
        news = await this.UploadAsync("up2", ScanBytes.Jpeg, "assistant");
        Assert.Equal(ScanStates.Tray, news[1].State);

        // A place that was never there is the tray from the start.
        news = await this.UploadAsync("up3", ScanBytes.Jpeg, "elsewhere");
        Assert.Equal(ScanStates.Tray, news[1].State);
        Assert.Equal(["assistant", "tray", "tray"], this.desk.Taken.Select(t => t.How));
    }

    [Fact]
    public async Task WhatIsntAPictureIsRefusedAndDeleted()
    {
        this.module.Join(this.phone);
        var news = await this.UploadAsync("up1", ScanBytes.Movie);
        Assert.Equal(new ScanNews("up1", ScanStates.Refused), news[1]);
        Assert.Empty(this.desk.Taken);
        Assert.Empty(Directory.EnumerateFiles(this.uploads));
    }

    [Fact]
    public async Task APictureThatNeverAllCameIsNeverKeptOrHeardOf()
    {
        this.module.Join(this.phone);
        await TestPairing.WaitFor(() => this.phone.Of<ScanView>().Count == 1);
        await Assert.ThrowsAsync<IOException>(() => this.module.ReceiveAsync("phone-1", "up1", ScanRoutes.Tray, async path =>
        {
            await File.WriteAllBytesAsync(path, ScanBytes.Jpeg[..4]);
            throw new IOException("The link went");
        }));
        Assert.Empty(this.phone.Of<ScanNews>());
        Assert.Empty(this.desk.Taken);
        Assert.Empty(Directory.EnumerateFiles(this.uploads));
    }

    [Fact]
    public void APicturesNameIsOnlyEverAName()
    {
        Assert.True(ScanModule.IsId("shot-m4x2k-1"));
        Assert.False(ScanModule.IsId(null));
        Assert.False(ScanModule.IsId(""));
        Assert.False(ScanModule.IsId("../shot"));
        Assert.False(ScanModule.IsId("shot 1"));
        Assert.False(ScanModule.IsId(new string('a', ScanRoutes.MaxIdLength + 1)));
    }

    [Fact]
    public async Task OnlyThePhoneThatSentAPictureHearsOfItAndEachPhoneSaysWhereItsGo()
    {
        var other = new ScanListener("connection-2", "phone-2");
        this.module.Join(this.phone);
        this.module.Join(other);

        await this.UploadAsync("up1", ScanBytes.Jpeg);
        Assert.Equal("tray", this.desk.Taken[0].How);
        Assert.Empty(other.Of<ScanNews>());
    }

    [Fact]
    public void TheViewAndNewsGoOverTheWireWhole()
    {
        var view = new ScanView(true, "the Assistant", [new ScanPlace("assistant", "Assistant")], ScanModule.MaxUpload);
        var back = JsonSerializer.Deserialize(JsonSerializer.Serialize(view, ScanJson.Default.ScanView), ScanJson.Default.ScanView)!;
        Assert.Equal(view.PhotoFor, back.PhotoFor);
        Assert.Equal(view.Places, back.Places);
        Assert.Equal(view.MaxUpload, back.MaxUpload);

        var news = new ScanNews("up1", ScanStates.Tray, Text: true);
        Assert.Equal(news, JsonSerializer.Deserialize(JsonSerializer.Serialize(news, ScanJson.Default.ScanNews), ScanJson.Default.ScanNews));
    }
}

/// <summary>A phone on the Scan page through the real Deck server: the hub, its grant, and a picture sent on it as a file.</summary>
public sealed class ScanHubTests : IAsyncLifetime
{
    readonly FakeHost host = new();
    readonly FakeScanDesk desk = new();
    readonly MemoryDeviceStore store = new();
    readonly string uploads = Path.Combine(Path.GetTempPath(), "notcho-scan-hub", Guid.NewGuid().ToString("N"));
    readonly ScanModule module;
    DeckServer server = null!;
    HttpClient http = null!;

    public ScanHubTests() => this.module = new ScanModule(this.desk, "Scan", this.uploads, NullLogger.Instance);

    public async ValueTask InitializeAsync()
    {
        this.server = new DeckServer(this.host, this.store, new DeckServerOptions
        {
            Port = 0,
            Address = IPAddress.Loopback,
            ComputerName = "Test",
            PairAttemptsPerMinute = 50,
            Pages = [this.module]
        });
        await this.server.StartAsync();
        this.http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{this.server.Port}/") };
    }

    public async ValueTask DisposeAsync()
    {
        this.http.Dispose();
        await this.server.DisposeAsync();
        foreach (var folder in new[] { this.uploads, this.desk.Kept }.Where(Directory.Exists))
            Directory.Delete(folder, true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APairedPhoneSendsAPictureForThePhotoAskedFor(bool sse)
    {
        var (token, _) = await this.server.PairAsync(this.http);
        await using var phone = HubPhone<IScanHub>.For(ScanRoutes.Module, this.server, sse: sse);
        var views = new List<ScanView>();
        var news = new List<ScanNews>();
        phone.Hub.Changed += view =>
        {
            lock (views)
                views.Add(view);
        };
        phone.Hub.Scanned += scanned =>
        {
            lock (news)
                news.Add(scanned);
        };
        await phone.ConnectAsync(this.server, token);
        await phone.Hub.Join();
        await TestPairing.WaitFor(() => Count(views) == 1);

        this.desk.Ask("the Assistant");
        await TestPairing.WaitFor(() => Count(views) == 2);
        Assert.Equal("the Assistant", views[1].PhotoFor);

        await phone.Hub.Send(Picture(ScanBytes.Jpeg), "shot-1", ScanRoutes.Asked);
        await this.module.LastScan;
        await TestPairing.WaitFor(() => Count(news) == 2);
        Assert.Equal([ScanStates.Checking, ScanStates.Delivered], news.Select(n => n.State));
        Assert.All(news, n => Assert.Equal("shot-1", n.Id));
        Assert.Equal("asked", Assert.Single(this.desk.Taken).How);
    }

    [Fact]
    public async Task APictureTooBigOrBadlyNamedIsTurnedAwayBeforeItsSent()
    {
        var (token, _) = await this.server.PairAsync(this.http);
        await using var phone = HubPhone<IScanHub>.For(ScanRoutes.Module, this.server);
        await phone.ConnectAsync(this.server, token);

        // Said to be bigger than the computer takes: the hub refuses it on what it says, so none of it moves.
        var big = HubFile.FromStream(new MemoryStream(ScanBytes.Jpeg), "Scan", ScanModule.MaxUpload + 1, "image/jpeg");
        await Assert.ThrowsAnyAsync<HubException>(() => phone.Hub.Send(big, "shot-1", ScanRoutes.Tray));

        var badId = await Assert.ThrowsAnyAsync<HubException>(() => phone.Hub.Send(Picture(ScanBytes.Jpeg), "../shot", ScanRoutes.Tray));
        Assert.Equal(ScanRoutes.BadId, badId.Message);
        Assert.Empty(this.desk.Taken);
    }

    static HubFile Picture(byte[] bytes) => HubFile.FromStream(new MemoryStream(bytes), "Scan", bytes.Length, "image/jpeg");

    static int Count<T>(List<T> list)
    {
        lock (list)
            return list.Count;
    }
}

/// <summary>The phone app's Scan page, as its library registers it.</summary>
public sealed class ScanPageTests
{
    [Fact]
    public void ThePageIsScanOverItsModule()
    {
        var services = new ServiceCollection().AddLogging().AddLocalization();
        services.AddScanPage();
        var page = services.BuildServiceProvider().GetRequiredService<DeckPages>().All.Single();

        Assert.Equal("scan", page.Id);
        Assert.Equal(["scan"], page.Modules);
        Assert.Equal(typeof(ScanPad), page.Component);
        Assert.True(page.IsShown(["scan"]));
    }
}
