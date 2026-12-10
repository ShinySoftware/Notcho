using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Notcho.Deck.Modules;
using Notcho.Deck.Pages.Music;
using Notcho.Deck.Server;
using Notcho.Deck.Web;
using Notcho.Services;

namespace Notcho.Deck.Tests;

/// <summary>The computer's player, as the music module sees it: a view the tests set, the commands it was given, and its event.</summary>
sealed class FakeMusic : IDeckMusic
{
    /// <summary>A PNG's first bytes: enough for a content type.</summary>
    public static readonly byte[] Png = [0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 1, 2, 3];

    readonly List<MusicCommand> commands = [];

    public MusicView View { get; set; } = new(true, "Music", "Song", "Artist", "Album", 30, 200, true, DeckMusic.Name(Png));

    public byte[]? Picture { get; set; } = Png;

    public string PageName => "Music";

    public IReadOnlyList<MusicCommand> Commands
    {
        get
        {
            lock (this.commands)
                return this.commands.ToList();
        }
    }

    public MusicView Snapshot() => this.View;

    public DeckFile? Artwork(string name)
        => this.Picture is { } bytes && DeckMusic.Name(bytes) == name ? new DeckFile(DeckMusic.ContentType(bytes), bytes) : null;

    public void Do(MusicCommand command)
    {
        lock (this.commands)
            this.commands.Add(command);
    }

    public event EventHandler? Changed;

    public void Change(MusicView view)
    {
        this.View = view;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>A phone on the Music page with no server: what the module pushed to it, in order.</summary>
sealed class MemoryListener(string id = "connection-1") : IMusicListener
{
    readonly List<MusicView> sent = [];

    public string Id => id;

    public Task ChangedAsync(MusicView view)
    {
        lock (this.sent)
            this.sent.Add(view);
        return Task.CompletedTask;
    }

    public IReadOnlyList<MusicView> Sent
    {
        get
        {
            lock (this.sent)
                return this.sent.ToList();
        }
    }
}

public sealed class MusicCommandTests
{
    [Fact]
    public void ASeekIsKeptWithinTheTrack()
    {
        Assert.Equal(new MusicCommand(MusicAction.Seek, 0), new MusicCommand(MusicAction.Seek, -5).Checked(200));
        Assert.Equal(new MusicCommand(MusicAction.Seek, 200), new MusicCommand(MusicAction.Seek, 500).Checked(200));
        Assert.Equal(new MusicCommand(MusicAction.Seek, 90.5), new MusicCommand(MusicAction.Seek, 90.5).Checked(200));
    }

    [Fact]
    public void AStreamOfUnknownLengthSeeksForward()
        => Assert.Equal(new MusicCommand(MusicAction.Seek, 500), new MusicCommand(MusicAction.Seek, 500).Checked(0));

    [Fact]
    public void NonsenseIsDropped()
    {
        Assert.Null(new MusicCommand(MusicAction.Seek, Double.NaN).Checked(200));
        Assert.Null(new MusicCommand(MusicAction.Seek, Double.PositiveInfinity).Checked(200));
        Assert.Null(new MusicCommand((MusicAction)42).Checked(200));
    }

    [Fact]
    public void OnlyASeekCarriesSeconds()
        => Assert.Equal(new MusicCommand(MusicAction.Next), new MusicCommand(MusicAction.Next, 12).Checked(200));
}

public sealed class DeckMusicTests
{
    [Fact]
    public void TheContentTypeComesFromTheBytes()
    {
        Assert.Equal("image/png", DeckMusic.ContentType(FakeMusic.Png));
        Assert.Equal("image/jpeg", DeckMusic.ContentType([0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.Equal("application/octet-stream", DeckMusic.ContentType([1, 2, 3, 4, 5]));
    }

    [Fact]
    public void EachPictureHasItsOwnName()
    {
        Assert.Equal(DeckMusic.Name(FakeMusic.Png), DeckMusic.Name([.. FakeMusic.Png]));
        Assert.NotEqual(DeckMusic.Name(FakeMusic.Png), DeckMusic.Name([0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.StartsWith("artwork-", DeckMusic.Name(FakeMusic.Png));
    }
}

public sealed class MusicModuleTests : IDisposable
{
    readonly FakeMusic music = new();
    readonly FakeTimeProvider time = new(DateTimeOffset.Parse("2026-12-10T12:00:00Z"));
    readonly MusicModule module;
    readonly MemoryListener listener = new();

    public MusicModuleTests() => this.module = new MusicModule(this.music, this.time, NullLogger.Instance);

    public void Dispose() => this.module.Leave(this.listener.Id);

    async Task JoinAsync()
    {
        this.module.Join(this.listener);
        await TestPairing.WaitFor(() => this.listener.Sent.Count == 1);
    }

    [Fact]
    public async Task APhoneGetsTheViewOnJoiningAndOnEveryChange()
    {
        await this.JoinAsync();
        Assert.Equal(this.music.View, this.listener.Sent[0]);

        var paused = this.music.View with { IsPlaying = false };
        this.music.Change(paused);
        await TestPairing.WaitFor(() => this.listener.Sent.Count == 2);
        Assert.Equal(paused, this.listener.Sent[1]);
    }

    [Fact]
    public async Task CommandsArePassedOnChecked()
    {
        await this.JoinAsync();
        this.module.Do(new MusicCommand(MusicAction.PlayPause));
        this.module.Do(new MusicCommand(MusicAction.Seek, 999));
        this.module.Do(new MusicCommand(MusicAction.Seek, Double.NaN));

        Assert.Equal([new MusicCommand(MusicAction.PlayPause), new MusicCommand(MusicAction.Seek, 200)], this.music.Commands);
    }

    [Fact]
    public async Task APositionMovingWithTheClockIsNotSentAgain()
    {
        await this.JoinAsync();
        // A change first, so the module knows what the phone was last told and when.
        this.music.Change(this.music.View with { Position = 30 });
        await TestPairing.WaitFor(() => this.listener.Sent.Count == 2);

        this.music.View = this.music.View with { Position = 35 };
        this.time.Advance(TimeSpan.FromSeconds(5));
        await Task.Delay(50);
        Assert.Equal(2, this.listener.Sent.Count);
    }

    [Fact]
    public async Task ASeekOnTheComputerIsSentAtTheNextCheck()
    {
        await this.JoinAsync();
        this.music.Change(this.music.View with { Position = 30 });
        await TestPairing.WaitFor(() => this.listener.Sent.Count == 2);

        // Moved a minute on, though only a second went by: a seek, which the player doesn't count as a change.
        this.music.View = this.music.View with { Position = 91 };
        this.time.Advance(MusicModule.CheckEvery);
        await TestPairing.WaitFor(() => this.listener.Sent.Count == 3);
        Assert.Equal(91, this.listener.Sent[2].Position);
    }

    [Fact]
    public void JumpsAreMeasuredAgainstThePlayingClock()
    {
        var playing = new MusicView(true, "Music", "Song", "Artist", "Album", 30, 200, true, null);
        Assert.False(MusicModule.Jumped(playing, playing with { Position = 40 }, TimeSpan.FromSeconds(10)));
        Assert.True(MusicModule.Jumped(playing, playing with { Position = 30 }, TimeSpan.FromSeconds(10)));
        // Paused, it stays put.
        var paused = playing with { IsPlaying = false };
        Assert.False(MusicModule.Jumped(paused, paused, TimeSpan.FromSeconds(10)));
        // At the end of the track, it waits there.
        Assert.False(MusicModule.Jumped(playing, playing with { Position = 200 }, TimeSpan.FromMinutes(10)));
        // Anything else that differs is sent, however the position looks.
        Assert.True(MusicModule.Jumped(playing, playing with { Title = "Another" }, TimeSpan.Zero));
    }

    [Fact]
    public async Task TheArtworkIsServedByItsNameOnly()
    {
        var file = await this.module.GetAsync("device", DeckMusic.Name(FakeMusic.Png), TestContext.Current.CancellationToken);
        Assert.NotNull(file);
        Assert.Equal("image/png", file.ContentType);
        Assert.Equal(FakeMusic.Png, file.Content.ToArray());

        Assert.Null(await this.module.GetAsync("device", "artwork-0000000000000000", TestContext.Current.CancellationToken));
        this.music.Picture = null;
        Assert.Null(await this.module.GetAsync("device", DeckMusic.Name(FakeMusic.Png), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task LeavingStopsThePushes()
    {
        await this.JoinAsync();
        Assert.Equal(1, this.module.Listeners);
        this.module.Leave(this.listener.Id);
        Assert.Equal(0, this.module.Listeners);

        this.music.Change(this.music.View with { Title = "After" });
        await Task.Delay(50);
        Assert.Single(this.listener.Sent);
    }
}

public sealed class MusicHubTests : IAsyncLifetime
{
    readonly FakeHost host = new();
    readonly FakeMusic music = new();
    readonly MusicModule module;
    readonly MemoryDeviceStore store = new();
    readonly FakeTimeProvider time = new(DateTimeOffset.Parse("2026-12-10T12:00:00Z"));
    DeckServer server = null!;
    HttpClient http = null!;

    public MusicHubTests() => this.module = new MusicModule(this.music, this.time, NullLogger.Instance);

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
    }

    [Fact]
    public async Task APairedPhoneSeesWhatsPlayingAndDrivesIt()
    {
        var (token, _) = await this.server.PairAsync(this.http);
        await using var phone = HubPhone<IMusicHub>.For(MusicRoutes.Module, this.server);
        var views = new List<MusicView>();
        phone.Hub.Changed += view =>
        {
            lock (views)
                views.Add(view);
        };
        await phone.ConnectAsync(this.server, token);
        await phone.Hub.Join();
        await TestPairing.WaitFor(() => Count(views) == 1);
        Assert.Equal(this.music.View, views[0]);

        await phone.Hub.Do(new MusicCommand(MusicAction.Seek, 120));
        await TestPairing.WaitFor(() => this.music.Commands.Count == 1);
        Assert.Equal(new MusicCommand(MusicAction.Seek, 120), this.music.Commands[0]);

        this.music.Change(this.music.View with { Title = "Next song" });
        await TestPairing.WaitFor(() => Count(views) == 2);
        Assert.Equal("Next song", views[1].Title);
    }

    [Fact]
    public async Task TheArtworkTakesTheToken()
    {
        var (token, _) = await this.server.PairAsync(this.http);
        var path = $"api/p/{MusicRoutes.Module}/f/{DeckMusic.Name(FakeMusic.Png)}";

        using (var anonymous = await this.http.GetAsync(path, TestContext.Current.CancellationToken))
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await this.http.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(FakeMusic.Png, await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
    }

    static int Count<T>(List<T> list)
    {
        lock (list)
            return list.Count;
    }
}

/// <summary>The phone app's Music page, as its library registers it.</summary>
public sealed class MusicPageTests
{
    [Fact]
    public void ThePageIsMusicOverItsModule()
    {
        var services = new ServiceCollection().AddLogging().AddLocalization();
        services.AddMusicPage();
        var page = services.BuildServiceProvider().GetRequiredService<DeckPages>().All.Single();

        Assert.Equal("music", page.Id);
        Assert.Equal(["music"], page.Modules);
        Assert.Equal(typeof(MusicPage), page.Component);
        Assert.True(page.IsShown(["music"]));
        Assert.False(page.IsShown(["teleprompter"]));
    }
}
