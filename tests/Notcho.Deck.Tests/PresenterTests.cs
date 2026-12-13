using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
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

/// <summary>A phone following the show with no server: what the module pushed to it, in order.</summary>
sealed class MemoryFollower(string deviceId = "phone-1", string id = "connection-1") : IPresenterFollower
{
    readonly List<object> sent = [];

    public string Id => id;

    public string DeviceId => deviceId;

    public Task StageAsync(PresenterStage stage) => this.Add(stage);

    public Task RecentsAsync(PresenterRecents recents) => this.Add(recents);

    public Task ScreenAsync(PresenterScreenView screen) => this.Add(screen);

    public Task UploadAsync(PresenterUploadView upload) => this.Add(upload);

    Task Add(object pushed)
    {
        lock (this.sent)
            this.sent.Add(pushed);
        return Task.CompletedTask;
    }

    /// <summary>Everything pushed, in order.</summary>
    public IReadOnlyList<object> Sent
    {
        get
        {
            lock (this.sent)
                return this.sent.ToList();
        }
    }

    public IReadOnlyList<T> Of<T>() => this.Sent.OfType<T>().ToList();
}

public sealed class PresenterModuleTests : IDisposable
{
    readonly FakePresenter presenter = new();
    readonly PresenterModule module;
    readonly MemoryFollower phone = new("phone-1");

    public PresenterModuleTests() => this.module = new PresenterModule(this.presenter, NullLogger.Instance);

    public void Dispose() => this.module.Leave(this.phone.Id);

    async Task JoinAsync()
    {
        this.module.Join(this.phone);
        await WaitFor(() => this.phone.Sent.Count == 3);
    }

    void Command(PresenterAction action, int slide = 0, string? recent = null, bool on = false, string? display = null)
        => this.module.Do(new PresenterCommand(action, slide, recent, on, display));

    static Task WaitFor(Func<bool> condition) => TestPairing.WaitFor(condition);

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
    public async Task APhoneGetsTheStageTheRecentsAndTheScreenOnJoining()
    {
        this.presenter.State = this.presenter.State with { Loaded = new PresenterDeckView("d1", "Talk", 6, 0, false, ["SmartArt"]) };
        await this.JoinAsync();

        Assert.Equal([typeof(PresenterStage), typeof(PresenterRecents), typeof(PresenterScreenView)], this.phone.Sent.Select(p => p.GetType()));
        var stage = this.phone.Of<PresenterStage>().Single();
        Assert.Null(stage.Show);
        Assert.Equal("Talk", stage.Loaded?.Title);
        Assert.Equal(["SmartArt"], stage.Loaded?.Warnings);
        Assert.False(stage.NotesOff);
        var recents = this.phone.Of<PresenterRecents>().Single();
        Assert.Equal("aa", Assert.Single(recents.Items).Id);
        // Uploads are off until the Presentation tab turns them on; the limit is 250 MB.
        Assert.False(recents.Uploads);
        Assert.Equal(250L * 1024 * 1024, recents.MaxUpload);
        Assert.Equal(["1", "2"], this.phone.Of<PresenterScreenView>().Single().Displays.Select(d => d.Id));
        Assert.Equal(1, this.module.Followers);
    }

    [Fact]
    public async Task AShowStartingAndEndingIsSentAsTheStageAlone()
    {
        await this.JoinAsync();
        this.presenter.Change(this.presenter.State with { Show = FakePresenter.Showing });

        await WaitFor(() => this.phone.Of<PresenterStage>().Count == 2);
        var show = this.phone.Of<PresenterStage>()[1].Show!;
        Assert.Equal((2, 3, 5, 6), (show.Slide, show.Pos, show.Count, show.Total));
        Assert.Equal("Say hello", show.Notes);
        Assert.Equal("Next one", show.NextTitle);
        Assert.Equal(61_000, show.ElapsedMs);
        Assert.Equal([0, 1, 2, 3, 5], show.Order);
        // Only what changed went out: the recents and the screen are as the phone has them.
        Assert.Equal(4, this.phone.Sent.Count);

        this.presenter.Change(this.presenter.State with { Show = null });
        await WaitFor(() => this.phone.Of<PresenterStage>().Count == 3);
        Assert.Null(this.phone.Of<PresenterStage>()[2].Show);
        Assert.Equal(5, this.phone.Sent.Count);
    }

    [Fact]
    public async Task NotesOffLeavesTheNotesOutAndSaysSo()
    {
        this.presenter.NotesOnPhones = false;
        this.presenter.State = this.presenter.State with { Show = FakePresenter.Showing };
        await this.JoinAsync();

        var stage = this.phone.Of<PresenterStage>().Single();
        Assert.True(stage.NotesOff);
        Assert.Null(stage.Show!.Notes);
        Assert.Equal("Hello", stage.Show.SlideTitle);
    }

    [Theory]
    [InlineData(PresenterAction.Next)]
    [InlineData(PresenterAction.Previous)]
    [InlineData(PresenterAction.Black)]
    [InlineData(PresenterAction.White)]
    [InlineData(PresenterAction.Normal)]
    [InlineData(PresenterAction.Start)]
    [InlineData(PresenterAction.End)]
    [InlineData(PresenterAction.Pause)]
    [InlineData(PresenterAction.Resume)]
    [InlineData(PresenterAction.Reset)]
    public void EachCommandReachesTheShow(PresenterAction action)
    {
        this.presenter.State = this.presenter.State with { Show = FakePresenter.Showing };
        this.Command(action);
        Assert.Equal(action, Assert.Single(this.presenter.Commands).Action);
    }

    [Fact]
    public void GoToIsKeptToTheDeckAndOnlyDuringAShow()
    {
        // No show: nothing to go to.
        this.Command(PresenterAction.GoTo, slide: 2);
        Assert.Empty(this.presenter.Commands);
        this.presenter.State = this.presenter.State with { Show = FakePresenter.Showing };
        this.Command(PresenterAction.GoTo, slide: 4);
        this.Command(PresenterAction.GoTo, slide: 99);
        // Not a command: a negative slide.
        this.Command(PresenterAction.GoTo, slide: -1);
        this.Command(PresenterAction.Next);

        Assert.Equal([(PresenterAction.GoTo, 4), (PresenterAction.GoTo, 5), (PresenterAction.Next, 0)], this.presenter.Commands.Select(c => (c.Action, c.Slide)));
    }

    [Fact]
    public void ARecentDeckOrADisplayMustBeOneTheComputerListed()
    {
        this.Command(PresenterAction.OpenRecent, recent: "bb");
        this.Command(PresenterAction.OpenRecent, recent: "../etc");
        this.Command(PresenterAction.Display, display: "9");
        this.Command(PresenterAction.OpenRecent, recent: "aa");
        this.Command(PresenterAction.Display, display: "2");
        this.Command(PresenterAction.Display, display: "");
        this.Command(PresenterAction.FullScreen, on: false);

        var got = this.presenter.Commands;
        Assert.Equal([PresenterAction.OpenRecent, PresenterAction.Display, PresenterAction.Display, PresenterAction.FullScreen], got.Select(c => c.Action));
        Assert.Equal("aa", got[0].Recent);
        Assert.Equal("2", got[1].Display);
        Assert.Equal("", got[2].Display);
        Assert.False(got[3].On);
    }

    [Fact]
    public void TheScreensMustBeOnesTheComputerListed()
    {
        this.Command(PresenterAction.Slides, display: "9", on: true);
        this.Command(PresenterAction.Slides, display: "2", on: true);
        this.Command(PresenterAction.Slides, display: "");
        this.Command(PresenterAction.Presenter, display: "9");
        this.Command(PresenterAction.Presenter, display: "1");
        this.Command(PresenterAction.Presenter, display: PresenterScreenChoices.None);
        this.Command(PresenterAction.Presenter, display: PresenterScreenChoices.Automatic);

        var got = this.presenter.Commands;
        Assert.Equal([(PresenterAction.Slides, "2", true), (PresenterAction.Slides, "", false), (PresenterAction.Presenter, "1", false),
            (PresenterAction.Presenter, "none", false), (PresenterAction.Presenter, "", false)], got.Select(c => (c.Action, c.Display, c.On)));
    }

    [Fact]
    public void CloseIsRefusedDuringAShow()
    {
        this.presenter.State = this.presenter.State with { Show = FakePresenter.Showing };
        this.Command(PresenterAction.Close);
        Assert.Empty(this.presenter.Commands);
        this.presenter.State = this.presenter.State with { Show = null };
        this.Command(PresenterAction.Close);
        Assert.Equal(PresenterAction.Close, Assert.Single(this.presenter.Commands).Action);
    }

    [Fact]
    public async Task TheScreenChangingIsSentAlone()
    {
        await this.JoinAsync();
        this.presenter.Change(this.presenter.State with { Screen = FakePresenter.TwoDisplays with { FullScreen = false, Display = "2" } });

        await WaitFor(() => this.phone.Of<PresenterScreenView>().Count == 2);
        Assert.Equal(4, this.phone.Sent.Count);
        var screen = this.phone.Of<PresenterScreenView>()[1];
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
        var other = new MemoryFollower("phone-2", "connection-2");
        this.module.Join(other);
        await this.JoinAsync();

        await this.module.UploadedAsync(new DeckUpload("phone-1", "up1", "Talk.pptx", "/x/a.pptx", 10), CancellationToken.None);
        await this.module.LastUpload;

        await WaitFor(() => this.phone.Of<PresenterUploadView>().Count == 2);
        Assert.Equal([PresenterUploadStates.Checking, PresenterUploadStates.Opened], this.phone.Of<PresenterUploadView>().Select(u => u.State));
        Assert.All(this.phone.Of<PresenterUploadView>(), u => Assert.Equal("up1", u.Id));
        Assert.Equal(["/x/a.pptx"], this.presenter.Uploaded);
        Assert.Empty(other.Of<PresenterUploadView>());
        this.module.Leave(other.Id);
    }

    [Fact]
    public async Task ARefusedUploadSaysWhy()
    {
        this.presenter.Opens = _ => PresenterReasons.Macros;
        await this.JoinAsync();

        await this.module.UploadedAsync(new DeckUpload("phone-1", "up2", "Talk.pptm", "/x/b.pptm", 10), CancellationToken.None);
        await this.module.LastUpload;

        await WaitFor(() => this.phone.Of<PresenterUploadView>().Count == 2);
        var refused = this.phone.Of<PresenterUploadView>()[1];
        Assert.Equal(PresenterUploadStates.Refused, refused.State);
        Assert.Equal(PresenterReasons.Macros, refused.Reason);
    }

    [Fact]
    public async Task APhoneThatLeavesIsForgotten()
    {
        await this.JoinAsync();
        this.module.Leave(this.phone.Id);
        Assert.Equal(0, this.module.Followers);
        this.presenter.Change(this.presenter.State with { Show = FakePresenter.Showing });
        await Task.Delay(50);
        Assert.Equal(3, this.phone.Sent.Count);
    }
}

/// <summary>The commands as they come off the wire, checked for shape before the computer's state is asked.</summary>
public sealed class PresenterWireTests
{
    [Fact]
    public void CommandsAreCheckedForShape()
    {
        Assert.Equal(new PresenterCommand(PresenterAction.Next), new PresenterCommand(PresenterAction.Next, Slide: 3, Recent: "aa").Checked());
        Assert.Null(new PresenterCommand((PresenterAction)99).Checked());
        Assert.Null(new PresenterCommand(PresenterAction.GoTo, Slide: -1).Checked());
        Assert.Null(new PresenterCommand(PresenterAction.OpenRecent).Checked());
        Assert.Null(new PresenterCommand(PresenterAction.OpenRecent, Recent: "Talk.pptx").Checked());
        Assert.Null(new PresenterCommand(PresenterAction.Display).Checked());
        Assert.Null(new PresenterCommand(PresenterAction.Display, Display: new string('x', 300)).Checked());
        Assert.Equal("ab12", new PresenterCommand(PresenterAction.OpenRecent, Recent: "ab12").Checked()?.Recent);
        Assert.True(new PresenterCommand(PresenterAction.FullScreen, On: true).Checked()?.On);
        Assert.Null(new PresenterCommand(PresenterAction.Slides).Checked());
        Assert.Null(new PresenterCommand(PresenterAction.Presenter, Display: new string('x', 300)).Checked());
        Assert.Equal(new PresenterCommand(PresenterAction.Slides, Display: "2", On: true), new PresenterCommand(PresenterAction.Slides, Slide: 4, Display: "2", On: true).Checked());
        // Only a display: whatever else came is dropped.
        Assert.Equal(new PresenterCommand(PresenterAction.Presenter, Display: "none"), new PresenterCommand(PresenterAction.Presenter, Display: "none", On: true).Checked());
        Assert.Equal(new PresenterCommand(PresenterAction.Invite, On: true), new PresenterCommand(PresenterAction.Invite, Display: "2", On: true).Checked());
    }

    [Fact]
    public void AComputerAndAPhoneFromBeforeStillReadEachOther()
    {
        // What a computer from before sent: no Slides, no sizes. A new phone reads it as such (and shows the old choice).
        var old = System.Text.Json.JsonSerializer.Deserialize("{\"fullScreen\":true,\"display\":\"2\",\"displays\":[{\"id\":\"2\",\"name\":\"Projector\",\"builtIn\":false}]}", PresenterJson.Default.PresenterScreenView)!;
        Assert.Null(old.Slides);
        Assert.Null(old.Presenter);
        Assert.Equal(0, old.Displays[0].Width);

        // What a new computer sends: the old fields still there for a phone from before, the new ones beside them.
        var view = new PresenterScreenView(true, "2", [new("1", "Built-in", true, 1512, 982), new("2", "Projector", false, 1920, 1080)], ["2", "1"], "none", ["2", "1"], null);
        var json = System.Text.Json.JsonSerializer.Serialize(view, PresenterJson.Default.PresenterScreenView);
        Assert.Contains("\"display\":\"2\"", json);
        var back = System.Text.Json.JsonSerializer.Deserialize(json, PresenterJson.Default.PresenterScreenView)!;
        Assert.Equal(["2", "1"], back.Slides);
        Assert.Equal("none", back.Presenter);
        Assert.Equal(1920, back.Displays[1].Width);
        Assert.Null(back.PresenterShowing);
        // No invite screen said: a computer without one (or from before), and the phone shows no switch for it.
        Assert.Null(back.Invite);
        Assert.True(System.Text.Json.JsonSerializer.Deserialize(System.Text.Json.JsonSerializer.Serialize(view with { Invite = false }, PresenterJson.Default.PresenterScreenView), PresenterJson.Default.PresenterScreenView)!.Invite is false);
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
    public void TheLineFollowsTheHubAndSaysWhenAShowStartsAndEnds()
    {
        var link = new PresenterLink(null!);
        var started = 0;
        var ended = 0;
        link.ShowStarted += () => started++;
        link.ShowEnded += () => ended++;

        link.OnStage(new PresenterStage(null, new PresenterDeckView("d1", "Talk", 6, 0, false, []), false, PresenterReasons.Macros));
        link.OnRecents(new PresenterRecents([new("aa", "Talk", 6, false, true)], true, 10));
        Assert.Equal("Talk", link.Loaded?.Title);
        Assert.Equal(PresenterReasons.Macros, link.Problem);
        Assert.True(link.UploadsOn);
        Assert.Equal(0, started);

        link.OnStage(new PresenterStage(FakePresenter.Showing, null, false, null));
        link.OnStage(new PresenterStage(FakePresenter.Showing with { Slide = 3 }, null, false, null));
        Assert.Equal(1, started);
        Assert.Equal(3, link.Show?.Slide);
        // The timer runs on from what came, unless it's paused.
        Assert.True(link.Elapsed(link.ShowAt + TimeSpan.FromSeconds(5)) >= TimeSpan.FromSeconds(66));

        link.OnStage(new PresenterStage(null, null, false, null));
        Assert.Equal(1, ended);
        Assert.Null(link.Show);
    }

    [Fact]
    public void UploadNewsThatBeatsTheLastAnswerIsKept()
    {
        var link = new PresenterLink(null!);
        link.OnUpload(new("u1", PresenterUploadStates.Refused, PresenterReasons.Macros));
        Assert.Equal("", link.UploadState);
        link.OnUploadSent("u1");
        Assert.Equal(PresenterUploadStates.Refused, link.UploadState);
        Assert.Equal(PresenterReasons.Macros, link.UploadReason);
    }
}

/// <summary>A module that takes uploads, for the server's tus endpoint: its switch, its folder, and what it was handed.</summary>
sealed class FakeUploads : IDeckSocketModule, IDeckUploads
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
/// The presenter module through the real server and Notcho's real slide show service (with no windows): the hub, the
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
    public async Task APhonesHubHearsItsUploadAndTheCard()
    {
        this.shows.UploadsFromPhones = true;
        var (token, _) = await this.PairAsync();
        await using var phone = HubPhone<IPresenterHub>.For(PresenterRoutes.Module, this.server);
        var stages = new List<PresenterStage>();
        var uploads = new List<PresenterUploadView>();
        phone.Hub.StageChanged += stage =>
        {
            lock (stages)
                stages.Add(stage);
        };
        phone.Hub.UploadChanged += upload =>
        {
            lock (uploads)
                uploads.Add(upload);
        };
        await phone.ConnectAsync(this.server, token);
        await phone.Hub.Join();
        await TestPairing.WaitFor(() => Count(stages) == 1);
        Assert.Null(stages[0].Show);

        await this.UploadAsync(token, "Talk.pptm", [1, 2, 3]);
        await TestPairing.WaitFor(() => Snapshot(uploads).Any(u => u.State == PresenterUploadStates.Refused));
        Assert.Equal(PresenterReasons.Macros, Snapshot(uploads).Single(u => u.State == PresenterUploadStates.Refused).Reason);
    }

    [Fact]
    public async Task APhoneDrivesTheShowThroughTheHub()
    {
        var path = this.Deck(new TestSlide("One"), new TestSlide("Two"), new TestSlide("Three"));
        Assert.True(await this.shows.OpenAsync(path));
        var (token, deviceId) = await this.PairAsync();
        await using var phone = HubPhone<IPresenterHub>.For(PresenterRoutes.Module, this.server);
        var recents = new List<PresenterRecents>();
        phone.Hub.RecentsChanged += r =>
        {
            lock (recents)
                recents.Add(r);
        };
        await phone.ConnectAsync(this.server, token);
        await phone.Hub.Join();
        await TestPairing.WaitFor(() => Count(recents) == 1);
        Assert.Equal(PresenterShowService.RecentId(path), Assert.Single(recents[0].Items).Id);

        // Closing the open deck from the phone (no show runs): the stage goes back to nothing loaded.
        await phone.Hub.Do(new PresenterCommand(PresenterAction.Close));
        await TestPairing.WaitFor(() => this.shows.Loaded == null);

        this.server.Revoke(deviceId);
        Assert.Equal(DeckHubs.Unpaired, (await phone.EndedAsync()).Message);
        await TestPairing.WaitFor(() => this.module.Followers == 0);
    }

    static int Count<T>(List<T> list)
    {
        lock (list)
            return list.Count;
    }

    static List<T> Snapshot<T>(List<T> list)
    {
        lock (list)
            return list.ToList();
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

    [Fact]
    public void TheScreensAreWhatThePhoneSeesAndSets()
    {
        var presenter = new DeckPresenter(this.shows, new Inline(), new DeckPresenterLocalized(Strings.For<DeckPresenter>()));
        var screen = presenter.Snapshot().Screen;
        Assert.Equal([], screen.Slides);
        Assert.Equal("", screen.Presenter);
        // Automatic worked out: one display, the slides alone on it.
        Assert.Equal(["1"], screen.Showing);
        Assert.Null(screen.PresenterShowing);
        Assert.Equal((1440, 900), (screen.Displays[0].Width, screen.Displays[0].Height));

        presenter.Do(new PresenterCommand(PresenterAction.Slides, Display: "1", On: true));
        Assert.Equal(["1"], presenter.Snapshot().Screen.Slides);
        Assert.Equal("1", presenter.Snapshot().Screen.Display);
        // Said twice, it stays on: the phone says which, not "toggle".
        presenter.Do(new PresenterCommand(PresenterAction.Slides, Display: "1", On: true));
        Assert.Equal(["1"], presenter.Snapshot().Screen.Slides);

        presenter.Do(new PresenterCommand(PresenterAction.Presenter, Display: PresenterScreenChoices.None));
        Assert.Equal("none", presenter.Snapshot().Screen.Presenter);
        presenter.Do(new PresenterCommand(PresenterAction.Slides, Display: ""));
        Assert.Equal([], presenter.Snapshot().Screen.Slides);
        Assert.Equal("none", presenter.Snapshot().Screen.Presenter);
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
