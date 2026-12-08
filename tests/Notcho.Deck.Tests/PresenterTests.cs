using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Notcho.Deck.Modules;
using Notcho.Deck.Pages.Prompter;
using Notcho.Deck.Server;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Graphics;
using Notcho.Chips;
using Notcho.Core.Tests;
using Notcho.Services;

namespace Notcho.Deck.Tests;

/// <summary>Notcho's slide show as the presenter module sees it: a state the tests set, the commands it got, its pictures and uploads.</summary>
sealed class FakePresenter : IDeckPresenter
{
    readonly List<PresenterCommand> commands = [];
    readonly List<(string Deck, int Slide, int Width)> asked = [];

    public static readonly PresenterScreenView TwoDisplays = new(true, "", [new("1", "Built-in Retina Display", true), new("2", "Projector", false)]);

    public static readonly PresenterShowView Showing = new("d1", "Talk", 2, 3, 5, 6, 1, PresenterScreens.Slide, "Say hello", "Hello", 1, 3, "Next one", [0, 1, 2, 3, 5], 61_000, false, false);

    public PresenterState State { get; set; } = new(null, null, null, [new("aa", "Talk", 6, false, false)], TwoDisplays);

    public string PageName => "Prompter (slides)";

    public bool CanPresent { get; set; } = true;

    public bool NotesOnPhones { get; set; } = true;

    public bool UploadsFromPhones { get; set; }

    public string UploadFolder { get; set; } = Path.Combine(Path.GetTempPath(), "notcho-presenter-tests", Guid.NewGuid().ToString("N"));

    /// <summary>What opening an upload says: null when it opened, else why not.</summary>
    public Func<string, string?> Opens { get; set; } = _ => null;

    public List<string> Uploaded { get; } = [];

    public IReadOnlyList<PresenterCommand> Commands
    {
        get
        {
            lock (this.commands)
                return this.commands.ToList();
        }
    }

    public IReadOnlyList<(string Deck, int Slide, int Width)> Asked
    {
        get
        {
            lock (this.asked)
                return this.asked.ToList();
        }
    }

    public PresenterState Snapshot() => this.State;

    public Task<byte[]?> SlidePictureAsync(string deck, int slide, int width, CancellationToken ct)
    {
        lock (this.asked)
            this.asked.Add((deck, slide, width));
        return Task.FromResult(deck == "d1" ? Webp : null);
    }

    public Task<byte[]?> RecentPictureAsync(string recent, CancellationToken ct) => Task.FromResult(recent == "aa" ? Png : null);

    public void Do(PresenterCommand command)
    {
        lock (this.commands)
            this.commands.Add(command);
    }

    public Task<string?> OpenUploadAsync(string path)
    {
        lock (this.Uploaded)
            this.Uploaded.Add(path);
        return Task.FromResult(this.Opens(path));
    }

    public event EventHandler? Changed;

    public void Change(PresenterState state)
    {
        this.State = state;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Raise() => this.Changed?.Invoke(this, EventArgs.Empty);

    public static readonly byte[] Webp = [.. "RIFF"u8, 0, 0, 0, 0, .. "WEBPVP8 "u8, 1, 2, 3];

    public static readonly byte[] Png = [0x89, .. "PNG"u8, 13, 10, 26, 10, 0, 0, 0, 0, 1];
}

public sealed class PresenterModuleTests : IAsyncDisposable
{
    readonly FakePresenter presenter = new();
    readonly PresenterModule module;
    readonly MemoryPeer peer = new("phone-1");
    readonly CancellationTokenSource closed = new();
    Task? run;

    public PresenterModuleTests() => this.module = new PresenterModule(this.presenter, NullLogger.Instance);

    public async ValueTask DisposeAsync()
    {
        this.peer.Leave();
        this.closed.Cancel();
        if (this.run != null)
            await this.run;
        this.closed.Dispose();
    }

    IReadOnlyList<PresenterFrame> Sent => this.peer.SentAs(PresenterJson.Default.PresenterFrame);

    IReadOnlyList<PresenterFrame> Of(string kind) => this.Sent.Where(f => f.T == kind).ToList();

    async Task ConnectAsync()
    {
        this.run = this.module.RunAsync(this.peer, this.closed.Token);
        await WaitFor(() => this.Sent.Count == 3);
    }

    void Command(string command, int? slide = null, string? recent = null, bool? on = null, string? display = null)
        => this.peer.SendAs(new PresenterDo(PresenterMessages.Do, command, slide, recent, on, display), PresenterJson.Default.PresenterDo);

    static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
            await Task.Delay(10);
        Assert.True(condition());
    }

    [Fact]
    public void ItIsThePresenterShownWhereAShowCanRun()
    {
        Assert.Equal("presenter", this.module.Id);
        Assert.Equal(PresenterRoutes.Module, this.module.Id);
        Assert.Equal("Prompter (slides)", this.module.Info.Name);
        Assert.True(this.module.IsShown);
        this.presenter.CanPresent = false;
        Assert.False(this.module.IsShown);
    }

    [Fact]
    public async Task APhoneGetsIdleTheRecentsAndTheScreenOnConnecting()
    {
        this.presenter.State = this.presenter.State with { Loaded = new PresenterDeckView("d1", "Talk", 6, 0, false, ["SmartArt"]) };
        await this.ConnectAsync();

        Assert.Equal([PresenterMessages.Idle, PresenterMessages.Recents, PresenterMessages.Screen], this.Sent.Select(f => f.T));
        var idle = this.Sent[0];
        Assert.Equal("Talk", idle.Loaded?.Title);
        Assert.Equal(["SmartArt"], idle.Loaded?.Warnings);
        Assert.False(idle.NotesOff);
        var recents = this.Sent[1];
        Assert.Equal("aa", Assert.Single(recents.Items!).Id);
        // Uploads are off until the Presentation tab turns them on; the limit is 250 MB.
        Assert.False(recents.Uploads);
        Assert.Equal(250L * 1024 * 1024, recents.MaxUpload);
        Assert.Equal(["1", "2"], this.Sent[2].Screen!.Displays.Select(d => d.Id));
        Assert.Equal(1, this.module.Followers);
    }

    [Fact]
    public async Task AShowStartingAndEndingIsSentAsShowThenIdle()
    {
        await this.ConnectAsync();
        this.presenter.Change(this.presenter.State with { Show = FakePresenter.Showing });

        await WaitFor(() => this.Of(PresenterMessages.Show).Count == 1);
        var show = this.Of(PresenterMessages.Show)[0].Show!;
        Assert.Equal((2, 3, 5, 6), (show.Slide, show.Pos, show.Count, show.Total));
        Assert.Equal("Say hello", show.Notes);
        Assert.Equal("Next one", show.NextTitle);
        Assert.Equal(61_000, show.ElapsedMs);
        Assert.Equal([0, 1, 2, 3, 5], show.Order);
        // Only what changed went out: the recents and the screen are as the phone has them.
        Assert.Equal(4, this.Sent.Count);

        this.presenter.Change(this.presenter.State with { Show = null });
        await WaitFor(() => this.Of(PresenterMessages.Idle).Count == 2);
        Assert.Equal(5, this.Sent.Count);
    }

    [Fact]
    public async Task NotesOffLeavesTheNotesOutAndSaysSo()
    {
        this.presenter.NotesOnPhones = false;
        this.presenter.State = this.presenter.State with { Show = FakePresenter.Showing };
        await this.ConnectAsync();

        var show = this.Of(PresenterMessages.Show).Single();
        Assert.True(show.NotesOff);
        Assert.Null(show.Show!.Notes);
        Assert.Equal("Hello", show.Show.SlideTitle);
    }

    [Theory]
    [InlineData(PresenterCommands.Next, PresenterAction.Next)]
    [InlineData(PresenterCommands.Previous, PresenterAction.Previous)]
    [InlineData(PresenterCommands.Black, PresenterAction.Black)]
    [InlineData(PresenterCommands.White, PresenterAction.White)]
    [InlineData(PresenterCommands.Normal, PresenterAction.Normal)]
    [InlineData(PresenterCommands.Start, PresenterAction.Start)]
    [InlineData(PresenterCommands.End, PresenterAction.End)]
    [InlineData(PresenterCommands.Pause, PresenterAction.Pause)]
    [InlineData(PresenterCommands.Resume, PresenterAction.Resume)]
    [InlineData(PresenterCommands.Reset, PresenterAction.Reset)]
    public async Task EachCommandReachesTheShow(string command, PresenterAction expected)
    {
        this.presenter.State = this.presenter.State with { Show = FakePresenter.Showing };
        await this.ConnectAsync();
        this.Command(command);
        await WaitFor(() => this.presenter.Commands.Count == 1);
        Assert.Equal(expected, this.presenter.Commands.Single().Action);
    }

    [Fact]
    public async Task GoToIsKeptToTheDeckAndOnlyDuringAShow()
    {
        await this.ConnectAsync();
        // No show: nothing to go to.
        this.Command(PresenterCommands.GoTo, slide: 2);
        await Task.Delay(50);
        Assert.Empty(this.presenter.Commands);
        this.presenter.State = this.presenter.State with { Show = FakePresenter.Showing };
        this.Command(PresenterCommands.GoTo, slide: 4);
        this.Command(PresenterCommands.GoTo, slide: 99);
        // Not commands: a negative slide, and a go to with none.
        this.Command(PresenterCommands.GoTo, slide: -1);
        this.Command(PresenterCommands.GoTo);
        this.Command(PresenterCommands.Next);

        await WaitFor(() => this.presenter.Commands.Count == 3);
        await Task.Delay(30);
        Assert.Equal([(PresenterAction.GoTo, 4), (PresenterAction.GoTo, 5), (PresenterAction.Next, 0)], this.presenter.Commands.Select(c => (c.Action, c.Slide)));
    }

    [Fact]
    public async Task ARecentDeckOrADisplayMustBeOneTheComputerListed()
    {
        await this.ConnectAsync();
        this.Command(PresenterCommands.OpenRecent, recent: "bb");
        this.Command(PresenterCommands.OpenRecent, recent: "../etc");
        this.Command(PresenterCommands.Display, display: "9");
        this.Command(PresenterCommands.OpenRecent, recent: "aa");
        this.Command(PresenterCommands.Display, display: "2");
        this.Command(PresenterCommands.Display, display: "");
        this.Command(PresenterCommands.FullScreen, on: false);

        await WaitFor(() => this.presenter.Commands.Count == 4);
        await Task.Delay(30);
        var got = this.presenter.Commands;
        Assert.Equal([PresenterAction.OpenRecent, PresenterAction.Display, PresenterAction.Display, PresenterAction.FullScreen], got.Select(c => c.Action));
        Assert.Equal("aa", got[0].Recent);
        Assert.Equal("2", got[1].Display);
        Assert.Equal("", got[2].Display);
        Assert.False(got[3].On);
    }

    [Fact]
    public async Task CloseIsRefusedDuringAShow()
    {
        this.presenter.State = this.presenter.State with { Show = FakePresenter.Showing };
        await this.ConnectAsync();
        this.Command(PresenterCommands.Close);
        await Task.Delay(50);
        Assert.Empty(this.presenter.Commands);
        this.presenter.State = this.presenter.State with { Show = null };
        this.Command(PresenterCommands.Close);

        await WaitFor(() => this.presenter.Commands.Count == 1);
        await Task.Delay(30);
        Assert.Equal(PresenterAction.Close, this.presenter.Commands.Single().Action);
    }

    [Fact]
    public async Task TheScreenChangingIsSentAlone()
    {
        await this.ConnectAsync();
        this.presenter.Change(this.presenter.State with { Screen = FakePresenter.TwoDisplays with { FullScreen = false, Display = "2" } });

        await WaitFor(() => this.Of(PresenterMessages.Screen).Count == 2);
        Assert.Equal(4, this.Sent.Count);
        var screen = this.Of(PresenterMessages.Screen)[1].Screen!;
        Assert.False(screen.FullScreen);
        Assert.Equal("2", screen.Display);
    }

    [Fact]
    public async Task PicturesAreTheOpenDecksAtThreeWidthsAndNoneWithNotesOff()
    {
        var slide = await this.module.GetAsync("phone-1", PresenterFiles.Slide("d1", 2, 200), CancellationToken.None);
        Assert.Equal("image/webp", slide?.ContentType);
        Assert.Equal(FakePresenter.Webp, slide!.Content.ToArray());
        // Snapped up to the next width there is, or the widest.
        await this.module.GetAsync("phone-1", PresenterFiles.Slide("d1", 0, 1000), CancellationToken.None);
        Assert.Equal([("d1", 2, 240), ("d1", 0, 480)], this.presenter.Asked);

        var recent = await this.module.GetAsync("phone-1", PresenterFiles.Recent("aa"), CancellationToken.None);
        Assert.Equal("image/png", recent?.ContentType);

        // Another deck's, or anything that isn't a picture's name.
        Assert.Null(await this.module.GetAsync("phone-1", PresenterFiles.Slide("ee", 0, 160), CancellationToken.None));
        Assert.Null(await this.module.GetAsync("phone-1", "notes.txt", CancellationToken.None));
        Assert.Null(await this.module.GetAsync("phone-1", "d1-0.webp", CancellationToken.None));

        this.presenter.NotesOnPhones = false;
        Assert.Null(await this.module.GetAsync("phone-1", PresenterFiles.Slide("d1", 2, 240), CancellationToken.None));
        Assert.Null(await this.module.GetAsync("phone-1", PresenterFiles.Recent("aa"), CancellationToken.None));
    }

    [Fact]
    public void UploadsAreTakenOnlyWithTheSwitchOn()
    {
        Assert.Equal(250L * 1024 * 1024, this.module.MaxUploadBytes);
        Assert.False(this.module.AcceptsUploads("phone-1"));
        this.presenter.UploadsFromPhones = true;
        Assert.True(this.module.AcceptsUploads("phone-1"));
        this.presenter.CanPresent = false;
        Assert.False(this.module.AcceptsUploads("phone-1"));
    }

    [Fact]
    public async Task AnUploadIsCheckedThenOpenedAndOnlyItsPhoneHears()
    {
        var other = new MemoryPeer("phone-2");
        using var otherClosed = new CancellationTokenSource();
        var otherRun = this.module.RunAsync(other, otherClosed.Token);
        await this.ConnectAsync();

        await this.module.UploadedAsync(new DeckUpload("phone-1", "up1", "Talk.pptx", "/x/a.pptx", 10), CancellationToken.None);
        await this.module.LastUpload;

        await WaitFor(() => this.Of(PresenterMessages.Upload).Count == 2);
        Assert.Equal([PresenterUploadStates.Checking, PresenterUploadStates.Opened], this.Of(PresenterMessages.Upload).Select(f => f.Upload!.State));
        Assert.All(this.Of(PresenterMessages.Upload), f => Assert.Equal("up1", f.Upload!.Id));
        Assert.Equal(["/x/a.pptx"], this.presenter.Uploaded);
        Assert.DoesNotContain(other.SentAs(PresenterJson.Default.PresenterFrame), f => f.T == PresenterMessages.Upload);

        other.Leave();
        otherClosed.Cancel();
        await otherRun;
    }

    [Fact]
    public async Task ARefusedUploadSaysWhy()
    {
        this.presenter.Opens = _ => PresenterReasons.Macros;
        await this.ConnectAsync();

        await this.module.UploadedAsync(new DeckUpload("phone-1", "up2", "Talk.pptm", "/x/b.pptm", 10), CancellationToken.None);
        await this.module.LastUpload;

        await WaitFor(() => this.Of(PresenterMessages.Upload).Count == 2);
        var refused = this.Of(PresenterMessages.Upload)[1].Upload!;
        Assert.Equal(PresenterUploadStates.Refused, refused.State);
        Assert.Equal(PresenterReasons.Macros, refused.Reason);
    }

    [Fact]
    public async Task APhoneThatLeavesIsForgotten()
    {
        await this.ConnectAsync();
        this.peer.Leave();
        await this.run!;
        Assert.Equal(0, this.module.Followers);
        this.presenter.Change(this.presenter.State with { Show = FakePresenter.Showing });
        Assert.Equal(3, this.Sent.Count);
    }
}

/// <summary>The command frames read off the wire, before the computer's state is asked.</summary>
public sealed class PresenterWireTests
{
    [Fact]
    public void CommandsAreReadAndCheckedForShape()
    {
        Assert.Equal(PresenterAction.Next, PresenterCommand.From(new PresenterDo("do", "next"))?.Action);
        Assert.Null(PresenterCommand.From(new PresenterDo("show", "next")));
        Assert.Null(PresenterCommand.From(new PresenterDo("do", "explode")));
        Assert.Null(PresenterCommand.From(new PresenterDo("do", "goto")));
        Assert.Null(PresenterCommand.From(new PresenterDo("do", "fullScreen")));
        Assert.Null(PresenterCommand.From(new PresenterDo("do", "openRecent", Recent: "Talk.pptx")));
        Assert.Null(PresenterCommand.From(new PresenterDo("do", "display", Display: new string('x', 300))));
        Assert.Equal("ab12", PresenterCommand.From(new PresenterDo("do", "openRecent", Recent: "ab12"))?.Recent);
    }

    [Fact]
    public void PictureNamesReadBack()
    {
        Assert.Equal(("ab", 3, 240), PresenterFiles.ParseSlide(PresenterFiles.Slide("ab", 3, 240)));
        Assert.Equal("ab", PresenterFiles.ParseRecent(PresenterFiles.Recent("ab")));
        Assert.Null(PresenterFiles.ParseSlide("ab-3-240.png"));
        Assert.Null(PresenterFiles.ParseSlide("AB-3-240.webp"));
        Assert.Null(PresenterFiles.ParseSlide("ab--3-240.webp"));
        Assert.Null(PresenterFiles.ParseRecent("recent-ab-480.webp"));
    }
}

/// <summary>The phone's Prompter page: which mode shows as shows start and end, and the presenter line's state, with no browser.</summary>
public sealed class SlidesModeTests
{
    static readonly IReadOnlyList<PrompterPage.Mode> Both = [PrompterPage.Mode.Script, PrompterPage.Mode.Slides];

    [Fact]
    public void ItTurnsToSlidesForAShowAndBackAfter()
    {
        var chooser = new ModeChooser();
        Assert.Equal(PrompterPage.Mode.Script, chooser.Current(Both));
        chooser.ShowStarted();
        Assert.Equal(PrompterPage.Mode.Slides, chooser.Current(Both));
        chooser.ShowEnded();
        Assert.Equal(PrompterPage.Mode.Script, chooser.Current(Both));
    }

    [Fact]
    public void SlidesPickedDuringTheShowStays()
    {
        var chooser = new ModeChooser();
        chooser.ShowStarted();
        chooser.Pick(PrompterPage.Mode.Script);
        chooser.Pick(PrompterPage.Mode.Slides);
        chooser.ShowEnded();
        Assert.Equal(PrompterPage.Mode.Slides, chooser.Current(Both));

        // The next show starts afresh: it's left again when that one ends.
        chooser.ShowStarted();
        chooser.ShowEnded();
        Assert.Equal(PrompterPage.Mode.Script, chooser.Current(Both));
    }

    [Fact]
    public void OnlyAModeTheComputerShowsCanShow()
    {
        var chooser = new ModeChooser();
        chooser.ShowStarted();
        Assert.Equal(PrompterPage.Mode.Script, chooser.Current([PrompterPage.Mode.Script]));
        Assert.Equal(PrompterPage.Mode.Slides, chooser.Current([PrompterPage.Mode.Slides]));
    }

    [Fact]
    public void TheLineFollowsTheFramesAndSaysWhenAShowStartsAndEnds()
    {
        var link = new PresenterLink(null!);
        var started = 0;
        var ended = 0;
        link.ShowStarted += () => started++;
        link.ShowEnded += () => ended++;

        link.Apply(new PresenterFrame(PresenterMessages.Idle, Loaded: new PresenterDeckView("d1", "Talk", 6, 0, false, []), Problem: PresenterReasons.Macros));
        link.Apply(new PresenterFrame(PresenterMessages.Recents, Items: [new("aa", "Talk", 6, false, true)], Uploads: true, MaxUpload: 10));
        Assert.Equal("Talk", link.Loaded?.Title);
        Assert.Equal(PresenterReasons.Macros, link.Problem);
        Assert.True(link.UploadsOn);
        Assert.Equal(0, started);

        link.Apply(new PresenterFrame(PresenterMessages.Show, Show: FakePresenter.Showing));
        link.Apply(new PresenterFrame(PresenterMessages.Show, Show: FakePresenter.Showing with { Slide = 3 }));
        Assert.Equal(1, started);
        Assert.Equal(3, link.Show?.Slide);
        // The timer runs on from what came, unless it's paused.
        Assert.True(link.Elapsed(link.ShowAt + TimeSpan.FromSeconds(5)) >= TimeSpan.FromSeconds(66));

        link.Apply(new PresenterFrame(PresenterMessages.Idle));
        Assert.Equal(1, ended);
        Assert.Null(link.Show);
    }

    [Fact]
    public void UploadNewsThatBeatsTheLastAnswerIsKept()
    {
        var link = new PresenterLink(null!);
        link.Apply(new PresenterFrame(PresenterMessages.Upload, Upload: new("u1", PresenterUploadStates.Refused, PresenterReasons.Macros)));
        Assert.Equal("", link.UploadState);
        link.OnUploadSent("u1");
        Assert.Equal(PresenterUploadStates.Refused, link.UploadState);
        Assert.Equal(PresenterReasons.Macros, link.UploadReason);
    }
}

/// <summary>A module that takes uploads, for the server's tus endpoint: its switch, its folder, and what it was handed.</summary>
sealed class FakeUploads : IDeckPageModule, IDeckUploads
{
    public string Id => "uploader";

    public DeckPageInfo Info => new("Uploader", "square.and.arrow.up");

    public bool IsShown => true;

    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public DeckSocketOptions Socket { get; } = new();

    public Task RunAsync(IDeckPeer peer, CancellationToken closed) => Task.Delay(Timeout.Infinite, closed);

    public long MaxUploadBytes { get; set; } = 1000;

    public string UploadFolder { get; } = Path.Combine(Path.GetTempPath(), "notcho-upload-tests", Guid.NewGuid().ToString("N"));

    public bool Accepts { get; set; } = true;

    public List<DeckUpload> Uploads { get; } = [];

    public bool AcceptsUploads(string deviceId) => this.Accepts;

    public Task UploadedAsync(DeckUpload upload, CancellationToken ct)
    {
        lock (this.Uploads)
            this.Uploads.Add(upload);
        return Task.CompletedTask;
    }
}

/// <summary>The Deck server's uploads for modules (tus), through a real server on loopback.</summary>
public sealed class ModuleUploadTests : IAsyncLifetime
{
    readonly FakeHost host = new();
    readonly FakeUploads module = new();
    readonly MemoryDeviceStore store = new();
    readonly FakeTimeProvider time = new(DateTimeOffset.Parse("2026-12-08T12:00:00Z"));
    DeckServer server = null!;
    HttpClient http = null!;

    string Endpoint => DeckRoutes.Uploads(this.module.Id);

    string Partial => Path.Combine(this.module.UploadFolder, ".partial");

    public async ValueTask InitializeAsync()
    {
        this.server = new DeckServer(this.host, this.store, new DeckServerOptions
        {
            Port = 0,
            Address = IPAddress.Loopback,
            ComputerName = "Test",
            Time = this.time,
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
        if (Directory.Exists(this.module.UploadFolder))
            Directory.Delete(this.module.UploadFolder, recursive: true);
    }

    async Task<(string Token, string DeviceId)> PairAsync(string name = "Phone")
    {
        var response = await this.http.PostAsJsonAsync(DeckRoutes.Pair, new PairRequest(this.server.Pairing.Code!, name), DeckJson.Default.PairRequest);
        response.EnsureSuccessStatusCode();
        var paired = (await response.Content.ReadFromJsonAsync(DeckJson.Default.PairResponse))!;
        return (paired.Token, paired.DeviceId);
    }

    HttpRequestMessage Tus(HttpMethod method, string path, string? token)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add("Tus-Resumable", "1.0.0");
        if (token != null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    async Task<HttpResponseMessage> CreateAsync(string? token, long length, string name = "Talk.pptx")
    {
        var request = this.Tus(HttpMethod.Post, this.Endpoint, token);
        request.Headers.Add("Upload-Length", length.ToString());
        request.Headers.Add("Upload-Metadata", "filename " + Convert.ToBase64String(Encoding.UTF8.GetBytes(name)));
        request.Content = new ByteArrayContent([]);
        return await this.http.SendAsync(request);
    }

    async Task<string> CreatedAsync(string token, long length, string name = "Talk.pptx")
    {
        var response = await this.CreateAsync(token, length, name);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return new Uri(this.http.BaseAddress!, response.Headers.Location!).AbsolutePath;
    }

    async Task<HttpResponseMessage> PatchAsync(string url, string? token, long offset, byte[] bytes)
    {
        var request = this.Tus(HttpMethod.Patch, url, token);
        request.Headers.Add("Upload-Offset", offset.ToString());
        request.Content = new ByteArrayContent(bytes);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/offset+octet-stream");
        return await this.http.SendAsync(request);
    }

    async Task<HttpResponseMessage> HeadAsync(string url, string? token) => await this.http.SendAsync(this.Tus(HttpMethod.Head, url, token));

    static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
            await Task.Delay(20);
        Assert.True(condition());
    }

    [Fact]
    public async Task EveryRequestNeedsAToken()
    {
        var (token, _) = await this.PairAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await this.CreateAsync(null, 10)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await this.CreateAsync("not-a-token", 10)).StatusCode);

        var url = await this.CreatedAsync(token, 10);
        Assert.Equal(HttpStatusCode.Unauthorized, (await this.PatchAsync(url, null, 0, new byte[10])).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await this.HeadAsync(url, "nope")).StatusCode);
        Assert.Empty(this.module.Uploads);
    }

    [Fact]
    public async Task AWholeUploadLandsInTheModulesFolderUnderANameMadeHere()
    {
        var (token, deviceId) = await this.PairAsync();
        var url = await this.CreatedAsync(token, 10, "../../Talk.PPTX");
        var response = await this.PatchAsync(url, token, 0, Encoding.ASCII.GetBytes("0123456789"));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        var upload = Assert.Single(this.module.Uploads);
        Assert.Equal(deviceId, upload.DeviceId);
        Assert.Equal(url.Split('/')[^1], upload.Id);
        Assert.Equal("../../Talk.PPTX", upload.FileName);
        Assert.Equal(10, upload.Length);
        // The phone's name is never part of the path: a GUID, with its extension when it's a plain one.
        Assert.Equal(Path.GetFullPath(this.module.UploadFolder), Path.GetDirectoryName(upload.Path));
        Assert.Matches("^[0-9a-f]{32}\\.pptx$", Path.GetFileName(upload.Path));
        Assert.Equal("0123456789", await File.ReadAllTextAsync(upload.Path));
        // Its leftovers went.
        Assert.Empty(Directory.EnumerateFiles(this.Partial));
    }

    [Fact]
    public async Task OverTheLimitIsRefusedWhenCreated()
    {
        var (token, _) = await this.PairAsync();
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await this.CreateAsync(token, this.module.MaxUploadBytes + 1)).StatusCode);
    }

    [Fact]
    public async Task MoreThanItSaidIsNotTaken()
    {
        var (token, _) = await this.PairAsync();
        var url = await this.CreatedAsync(token, 10);
        var response = await this.PatchAsync(url, token, 0, new byte[20]);
        Assert.False(response.IsSuccessStatusCode);
        Assert.Empty(this.module.Uploads);
    }

    [Fact]
    public async Task OffInTheModuleIsRefused()
    {
        var (token, _) = await this.PairAsync();
        this.module.Accepts = false;
        Assert.Equal(HttpStatusCode.Forbidden, (await this.CreateAsync(token, 10)).StatusCode);
        Assert.False(Directory.Exists(this.Partial) && Directory.EnumerateFiles(this.Partial).Any());
    }

    [Fact]
    public async Task AnotherPhonesUploadIsntThere()
    {
        var (token, _) = await this.PairAsync("One");
        var (other, _) = await this.PairAsync("Two");
        var url = await this.CreatedAsync(token, 10);

        Assert.Equal(HttpStatusCode.NotFound, (await this.HeadAsync(url, other)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await this.PatchAsync(url, other, 0, new byte[10])).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await this.HeadAsync(url, token)).StatusCode);
    }

    [Fact]
    public async Task ItResumesFromWhatTheComputerHas()
    {
        var (token, _) = await this.PairAsync();
        var url = await this.CreatedAsync(token, 10);
        Assert.Equal(HttpStatusCode.NoContent, (await this.PatchAsync(url, token, 0, Encoding.ASCII.GetBytes("01234"))).StatusCode);

        // The phone locked: it asks how far it got and carries on from there.
        var head = await this.HeadAsync(url, token);
        Assert.Equal("5", head.Headers.GetValues("Upload-Offset").Single());
        Assert.Empty(this.module.Uploads);
        Assert.Equal(HttpStatusCode.NoContent, (await this.PatchAsync(url, token, 5, Encoding.ASCII.GetBytes("56789"))).StatusCode);
        Assert.Equal("0123456789", await File.ReadAllTextAsync(Assert.Single(this.module.Uploads).Path));
    }

    [Fact]
    public async Task AnUnfinishedUploadGoesAfterAnHour()
    {
        var (token, _) = await this.PairAsync();
        var url = await this.CreatedAsync(token, 10);
        await this.PatchAsync(url, token, 0, new byte[4]);
        Assert.NotEmpty(Directory.EnumerateFiles(this.Partial));

        this.time.Advance(TimeSpan.FromMinutes(59));
        await this.server.RemoveExpiredUploadsAsync();
        Assert.NotEmpty(Directory.EnumerateFiles(this.Partial));

        this.time.Advance(TimeSpan.FromMinutes(2));
        await this.server.RemoveExpiredUploadsAsync();
        Assert.Empty(Directory.EnumerateFiles(this.Partial));
        Assert.Equal(HttpStatusCode.NotFound, (await this.HeadAsync(url, token)).StatusCode);
    }

    [Fact]
    public async Task ARevokedPhonesUploadsAreDeleted()
    {
        var (token, deviceId) = await this.PairAsync("One");
        var (keep, _) = await this.PairAsync("Two");
        var url = await this.CreatedAsync(token, 10);
        await this.PatchAsync(url, token, 0, new byte[4]);
        var kept = await this.CreatedAsync(keep, 10);

        this.server.Revoke(deviceId);
        await WaitFor(() => Directory.EnumerateFiles(this.Partial, "*.info").Count() == 1);
        Assert.Equal(HttpStatusCode.OK, (await this.HeadAsync(kept, keep)).StatusCode);
    }

    [Fact]
    public async Task AHiddenModuleTakesNothing()
    {
        var (token, _) = await this.PairAsync();
        this.server.Options.HiddenPages = [this.module.Id];
        this.server.RefreshPages();
        Assert.Equal(HttpStatusCode.NotFound, (await this.CreateAsync(token, 10)).StatusCode);
    }

    [Theory]
    [InlineData("Talk.pptx", ".pptx")]
    [InlineData("Talk.PPSX", ".ppsx")]
    [InlineData("../evil/Talk.pptm", ".pptm")]
    [InlineData("Talk", "")]
    [InlineData("Talk.p p", "")]
    [InlineData("Talk.toolong", "")]
    [InlineData("a\\b.pptx", ".pptx")]
    public void OnlyAPlainExtensionIsKept(string name, string expected) => Assert.Equal(expected, DeckServer.SafeExtension(name));
}

/// <summary>
/// The presenter module through the real server and Notcho's real slide show service (with no windows): the socket, the
/// pictures behind the token, and decks uploaded from a phone checked before they're opened.
/// </summary>
public sealed class PresenterServerTests : IAsyncLifetime
{
    readonly FakeHost host = new();
    readonly MemoryDeviceStore store = new();
    readonly DesktopSettings settings = new();
    readonly string folder = Path.Combine(Path.GetTempPath(), "notcho-presenter-tests", Guid.NewGuid().ToString("N"));
    readonly List<string> decks = [];
    readonly PresenterShowService shows;
    readonly PresenterModule module;
    DeckServer server = null!;
    HttpClient http = null!;
    string origin = "";

    public PresenterServerTests()
    {
        this.settings.Bind(new MemorySettings());
        this.shows = new PresenterShowService(new Inline(), this.settings, new NoDialogs(), NullLogger<PresenterShowService>.Instance,
            new PresenterShowServiceLocalized(Strings.For<PresenterShowService>()), new Notcho.Views.PresenterPageLocalized(Strings.For<Notcho.Views.PresenterPage>()), new NoWindows())
        {
            UploadFolder = Path.Combine(this.folder, "Uploads")
        };
        var presenter = new DeckPresenter(this.shows, new Inline(), new DeckPresenterLocalized(Strings.For<DeckPresenter>()));
        this.module = new PresenterModule(presenter, NullLogger<PresenterModule>.Instance);
    }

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
        this.origin = $"http://127.0.0.1:{this.server.Port}";
        this.http = new HttpClient { BaseAddress = new Uri(this.origin + "/") };
    }

    public async ValueTask DisposeAsync()
    {
        this.http.Dispose();
        await this.server.DisposeAsync();
        this.shows.Close();
        foreach (var path in this.decks.Select(Path.GetDirectoryName).OfType<string>().Append(this.folder).Where(Directory.Exists))
            Directory.Delete(path, recursive: true);
    }

    string Deck(params TestSlide[] slides)
    {
        var path = Notcho.Core.Tests.TestDecks.Write(slides);
        this.decks.Add(path);
        return path;
    }

    async Task<(string Token, string DeviceId)> PairAsync()
    {
        var response = await this.http.PostAsJsonAsync(DeckRoutes.Pair, new PairRequest(this.server.Pairing.Code!, "Phone"), DeckJson.Default.PairRequest);
        response.EnsureSuccessStatusCode();
        var paired = (await response.Content.ReadFromJsonAsync(DeckJson.Default.PairResponse))!;
        return (paired.Token, paired.DeviceId);
    }

    /// <summary>A whole file sent through tus in one piece; the status of its last request.</summary>
    async Task<HttpStatusCode> UploadAsync(string token, string name, byte[] bytes)
    {
        var create = new HttpRequestMessage(HttpMethod.Post, PresenterRoutes.Uploads);
        create.Headers.Add("Tus-Resumable", "1.0.0");
        create.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        create.Headers.Add("Upload-Length", bytes.Length.ToString());
        create.Headers.Add("Upload-Metadata", "filename " + Convert.ToBase64String(Encoding.UTF8.GetBytes(name)));
        create.Content = new ByteArrayContent([]);
        var created = await this.http.SendAsync(create);
        if (created.StatusCode != HttpStatusCode.Created)
            return created.StatusCode;

        var patch = new HttpRequestMessage(HttpMethod.Patch, created.Headers.Location);
        patch.Headers.Add("Tus-Resumable", "1.0.0");
        patch.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        patch.Headers.Add("Upload-Offset", "0");
        patch.Content = new ByteArrayContent(bytes);
        patch.Content.Headers.ContentType = new MediaTypeHeaderValue("application/offset+octet-stream");
        var response = await this.http.SendAsync(patch);
        await this.module.LastUpload;
        return response.StatusCode;
    }

    IEnumerable<string> PhoneDecks => Directory.Exists(this.shows.UploadFolder) ? Directory.EnumerateFiles(this.shows.UploadFolder) : [];

    [Fact]
    public async Task PicturesNeedTheTokenAndStayPrivate()
    {
        var path = this.Deck(new TestSlide("One", "Notes"), new TestSlide("Two"));
        Assert.True(await this.shows.OpenAsync(path));
        var (token, _) = await this.PairAsync();
        var name = PresenterFiles.Slide(this.shows.Loaded!.DeckId, 1, 160);

        Assert.Equal(HttpStatusCode.Unauthorized, (await this.http.GetAsync(DeckRoutes.File(PresenterRoutes.Module, name))).StatusCode);

        var request = new HttpRequestMessage(HttpMethod.Get, DeckRoutes.File(PresenterRoutes.Module, name));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await this.http.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(response.Content.Headers.ContentType?.MediaType, new[] { "image/webp", "image/png" });
        Assert.Contains("private", response.Headers.CacheControl?.ToString());
        Assert.NotEmpty(await response.Content.ReadAsByteArrayAsync());

        // The notes switch off: no pictures either.
        this.shows.NotesOnPhones = false;
        var off = new HttpRequestMessage(HttpMethod.Get, DeckRoutes.File(PresenterRoutes.Module, name));
        off.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.NotFound, (await this.http.SendAsync(off)).StatusCode);
    }

    [Fact]
    public async Task UploadsAreOffUntilTurnedOn()
    {
        var (token, _) = await this.PairAsync();
        Assert.False(this.settings.PresenterPhoneUploads);
        Assert.Equal(HttpStatusCode.Forbidden, await this.UploadAsync(token, "Talk.pptx", File.ReadAllBytes(this.Deck(new TestSlide("One")))));
        Assert.Empty(this.PhoneDecks);
    }

    [Fact]
    public async Task AnUploadedDeckOpensItsCardAndDoesntStart()
    {
        this.shows.UploadsFromPhones = true;
        var (token, _) = await this.PairAsync();
        var opened = 0;
        this.shows.OpenedFromPhone += (_, _) => opened++;

        Assert.Equal(HttpStatusCode.NoContent, await this.UploadAsync(token, "My talk.pptx", File.ReadAllBytes(this.Deck(new TestSlide("One"), new TestSlide("Two")))));

        var loaded = this.shows.Loaded;
        Assert.NotNull(loaded);
        Assert.Equal(2, loaded.Count);
        Assert.True(this.shows.IsFromPhone(loaded.Path));
        Assert.Null(this.shows.Session);
        Assert.Equal(1, opened);
        Assert.Equal(loaded.Path, this.shows.Recents[0]);
    }

    [Theory]
    [InlineData("Talk.pptm")]
    [InlineData("Talk.ppsm")]
    [InlineData("Notes.txt")]
    public async Task ANameThatIsntADeckIsRefusedAndDeleted(string name)
    {
        this.shows.UploadsFromPhones = true;
        var (token, _) = await this.PairAsync();
        await this.UploadAsync(token, name, File.ReadAllBytes(this.Deck(new TestSlide("One"))));

        Assert.Null(this.shows.Loaded);
        Assert.Empty(this.PhoneDecks);
        Assert.NotNull(this.shows.ProblemCode);
    }

    [Fact]
    public async Task AMacroDeckRenamedPptxIsRefusedByWhatsInIt()
    {
        this.shows.UploadsFromPhones = true;
        var (token, _) = await this.PairAsync();
        var path = this.Deck(new TestSlide("One"));
        Notcho.Core.Tests.TestDecks.AddEntry(path, "ppt/vbaProject.bin", [1, 2, 3]);

        await this.UploadAsync(token, "Talk.pptx", File.ReadAllBytes(path));

        Assert.Null(this.shows.Loaded);
        Assert.Equal(PresenterReasons.Macros, this.shows.ProblemCode);
        Assert.Empty(this.PhoneDecks);
    }

    [Fact]
    public async Task ATruncatedDeckIsRefusedAndDeleted()
    {
        this.shows.UploadsFromPhones = true;
        var (token, _) = await this.PairAsync();
        var bytes = File.ReadAllBytes(this.Deck(new TestSlide("One")));

        await this.UploadAsync(token, "Talk.pptx", bytes[..(bytes.Length / 2)]);

        Assert.Null(this.shows.Loaded);
        Assert.Equal(PresenterReasons.Damaged, this.shows.ProblemCode);
        Assert.Empty(this.PhoneDecks);
    }

    [Fact]
    public async Task APhonesSocketHearsItsUploadAndTheCard()
    {
        this.shows.UploadsFromPhones = true;
        var (token, _) = await this.PairAsync();
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Origin", this.origin);
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{this.server.Port}{PresenterRoutes.Socket}"), TestContext.Current.CancellationToken);
        await socket.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new SocketAuth(DeckSockets.Auth, token), DeckJson.Default.SocketAuth)), WebSocketMessageType.Text, true, CancellationToken.None);
        var first = await ReceiveAsync(socket);
        Assert.Equal(PresenterMessages.Idle, first?.T);

        await this.UploadAsync(token, "Talk.pptm", [1, 2, 3]);
        var frames = new List<PresenterFrame>();
        for (var i = 0; i < 10 && !frames.Any(f => f.Upload?.State == PresenterUploadStates.Refused); i++)
            frames.Add((await ReceiveAsync(socket))!);
        var refused = frames.Single(f => f.Upload?.State == PresenterUploadStates.Refused).Upload!;
        Assert.Equal(PresenterReasons.Macros, refused.Reason);
    }

    /// <summary>A deck as a phone's upload lands: a copy in the upload folder under a GUID.</summary>
    string PhoneDeck(params TestSlide[] slides)
    {
        Directory.CreateDirectory(this.shows.UploadFolder);
        var path = Path.Combine(this.shows.UploadFolder, Guid.NewGuid().ToString("N") + ".pptx");
        File.Copy(this.Deck(slides), path);
        return path;
    }

    [Fact]
    public void NotesAreOnUploadsOffAndFullScreenOnUntilChanged()
    {
        Assert.True(this.shows.NotesOnPhones);
        Assert.False(this.shows.UploadsFromPhones);
        Assert.True(this.shows.FullScreen);
        // What lets a phone in is never restored from a backup.
        Assert.Contains(nameof(DesktopSettings.PresenterNotesOnPhones), this.settings.LocalKeys);
        Assert.Contains(nameof(DesktopSettings.PresenterPhoneUploads), this.settings.LocalKeys);
    }

    [Fact]
    public async Task APhoneDeckGoesWhenItLeavesTheRecents()
    {
        this.shows.UploadsFromPhones = true;
        var first = this.PhoneDeck(new TestSlide("One"));
        Assert.Null(await this.shows.OpenFromPhoneAsync(first));
        Assert.Equal(new PresenterShowServiceLocalized(Strings.For<PresenterShowService>()).FromPhone, this.shows.Loaded!.Title);
        for (var i = 0; i < RecentDecks.Max; i++)
            Assert.Null(await this.shows.OpenFromPhoneAsync(this.PhoneDeck(new TestSlide("More"))));

        Assert.DoesNotContain(first, this.shows.Recents);
        Assert.False(File.Exists(first));
        Assert.Equal(RecentDecks.Max, this.PhoneDecks.Count());
    }

    [Fact]
    public async Task TurningUploadsOffDeletesEveryPhoneDeck()
    {
        this.shows.UploadsFromPhones = true;
        var own = this.Deck(new TestSlide("Mine"));
        Assert.True(await this.shows.OpenAsync(own));
        var phone = this.PhoneDeck(new TestSlide("One"));
        Assert.Null(await this.shows.OpenFromPhoneAsync(phone));
        Assert.True(this.shows.HasPhoneDecks);

        this.shows.UploadsFromPhones = false;

        Assert.Null(this.shows.Loaded);
        Assert.False(File.Exists(phone));
        Assert.Equal([own], this.shows.Recents);
        Assert.True(File.Exists(own));
        Assert.False(this.shows.HasPhoneDecks);
    }

    [Fact]
    public async Task ForgettingAPhoneDeckDeletesItButNeverTheUsersOwn()
    {
        this.shows.UploadsFromPhones = true;
        var phone = this.PhoneDeck(new TestSlide("One"));
        Assert.Null(await this.shows.OpenFromPhoneAsync(phone));
        var own = this.Deck(new TestSlide("Mine"));
        Assert.True(await this.shows.OpenAsync(own));

        this.shows.Forget(phone);
        this.shows.Forget(own);
        Assert.False(File.Exists(phone));
        Assert.True(File.Exists(own));
    }

    [Fact]
    public void StrayFilesInTheUploadFolderArePruned()
    {
        var stray = this.PhoneDeck(new TestSlide("Left behind"));
        this.shows.PrunePhoneDecks();
        Assert.False(File.Exists(stray));
    }

    [Fact]
    public async Task ARecentDecksPictureTellsItsCount()
    {
        var a = this.Deck(new TestSlide("One"), new TestSlide("Two"), new TestSlide("Three"));
        Assert.True(await this.shows.OpenAsync(a));
        Assert.True(await this.shows.OpenAsync(this.Deck(new TestSlide("Other"))));
        var told = 0;
        this.shows.RecentsChanged += (_, _) => told++;
        Assert.Equal(0, this.shows.KnownCount(a));

        Assert.NotNull(await this.shows.RecentPictureAsync(a));
        Assert.Equal(3, this.shows.KnownCount(a));
        Assert.Equal(1, told);
        // Kept for the session: asked again, not read again.
        Assert.NotNull(await this.shows.RecentPictureAsync(a));
        Assert.Equal(1, told);
        Assert.Equal(16, PresenterShowService.RecentId(a).Length);
    }

    [Fact]
    public void FullScreenAndTheDisplayAreWhatThePhoneSees()
    {
        var presenter = new DeckPresenter(this.shows, new Inline(), new DeckPresenterLocalized(Strings.For<DeckPresenter>()));
        this.shows.FullScreen = false;
        this.shows.DisplayId = "1";
        var screen = presenter.Snapshot().Screen;
        Assert.False(screen.FullScreen);
        Assert.Equal("1", screen.Display);
        Assert.Equal("Built-in", Assert.Single(screen.Displays).Name);

        // A display picked once and gone since shows as automatic.
        this.shows.DisplayId = "7";
        Assert.Equal("", presenter.Snapshot().Screen.Display);
    }

    static async Task<PresenterFrame?> ReceiveAsync(ClientWebSocket socket)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var buffer = new byte[64 * 1024];
        var result = await socket.ReceiveAsync(buffer, timeout.Token);
        return result.MessageType == WebSocketMessageType.Close ? null : JsonSerializer.Deserialize(Encoding.UTF8.GetString(buffer, 0, result.Count), PresenterJson.Default.PresenterFrame);
    }

    sealed class MemorySettings : IChipSettingsBackend
    {
        readonly Dictionary<string, System.Text.Json.Nodes.JsonNode?> values = [];

        public System.Text.Json.Nodes.JsonNode? Get(string key) => this.values.TryGetValue(key, out var value) ? value?.DeepClone() : null;

        public void Set(string key, System.Text.Json.Nodes.JsonNode? value) => this.values[key] = value;

        public void Note(string key, SettingKind kind) { }
    }

    sealed class Inline : IDispatcher
    {
        public bool IsDispatchRequired => false;

        public bool Dispatch(Action action)
        {
            action();
            return true;
        }

        public bool DispatchDelayed(TimeSpan delay, Action action) => true;

        public IDispatcherTimer CreateTimer() => throw new NotSupportedException();
    }

    sealed class NoDialogs : Notcho.Platform.IFileDialogs
    {
        public Task<string?> SaveAsync(string title, string suggestedName) => Task.FromResult<string?>(null);

        public Task<string?> OpenAsync(string title) => Task.FromResult<string?>(null);

        public Task<string?> PickAnyAsync(string title) => Task.FromResult<string?>(null);

        public Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(null);
    }

    /// <summary>A head that can present, with one display and no windows ever opened (nothing here starts a show).</summary>
    sealed class NoWindows : Notcho.Platform.IShowWindows
    {
        public IReadOnlyList<Notcho.Platform.ShowDisplay> Displays { get; } = [new("1", "Built-in", true, new Rect(0, 0, 1440, 900))];

        public event EventHandler? DisplaysChanged
        {
            add { }
            remove { }
        }

        public void Configure(Window window, Notcho.Platform.ShowWindowRole role) { }

        public void FullScreen(Window window, string displayId) { }

        public void Windowed(Window window, string? displayId, Size size) { }

        public void Present(Window window) { }

        public IDisposable BeginShow(Func<string, bool> key) => new Nothing();

        sealed class Nothing : IDisposable
        {
            public void Dispose() { }
        }
    }
}
