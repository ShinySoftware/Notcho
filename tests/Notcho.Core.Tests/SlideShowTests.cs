using System.IO.Compression;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Shiny.Controls.Office.Presentation;
using SkiaSharp;

namespace Notcho.Core.Tests;

/// <summary>
/// The Presentation chip's slide show without a screen: the checks before a deck is rendered (macros, ZIP bombs, damage),
/// the recent decks, the keys, where the windows go, the show itself over a small generated deck and a fake clock, and
/// the pictures of its slides.
/// </summary>
public class SlideShowTests : IDisposable
{
    readonly List<string> made = [];

    string Deck(params TestSlide[] slides)
    {
        var path = TestDecks.Write(slides);
        this.made.Add(path);
        return path;
    }

    /// <summary>A file of our own, in a folder of its own.</summary>
    string File(string name, byte[] content)
    {
        var folder = Path.Combine(Path.GetTempPath(), "notcho-decks", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        System.IO.File.WriteAllBytes(path, content);
        this.made.Add(path);
        return path;
    }

    public void Dispose()
    {
        foreach (var folder in this.made.Select(Path.GetDirectoryName).OfType<string>().Where(Directory.Exists))
            Directory.Delete(folder, recursive: true);
    }

    static readonly TestSlide[] ThreeSlides = [new("One", "First notes"), new("Two", "Second notes", Clicks: 2), new("Three")];

    // ---------------------------------------------------------------------------------------------
    // Checks before rendering
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void AGeneratedDeckPasses() => Assert.Equal(DeckRefusal.None, DeckChecks.Check(this.Deck(ThreeSlides)));

    [Fact]
    public void ASlideshowFilePasses()
    {
        var pptx = this.Deck(ThreeSlides);
        var ppsx = Path.ChangeExtension(pptx, ".ppsx");
        System.IO.File.Move(pptx, ppsx);
        this.made.Add(ppsx);
        TestDecks.ReplaceInContentTypes(ppsx, "presentationml.presentation.main+xml", "presentationml.slideshow.main+xml");
        Assert.Equal(DeckRefusal.None, DeckChecks.Check(ppsx));
    }

    [Theory]
    [InlineData(".pptm")]
    [InlineData(".ppsm")]
    [InlineData(".potm")]
    public void MacroEnabledNamesAreRefused(string extension)
    {
        var path = Path.ChangeExtension(this.Deck(ThreeSlides), extension);
        Assert.Equal(DeckRefusal.Macros, DeckChecks.Check(path));
        Assert.True(DeckChecks.IsMacroName(path));
        Assert.False(DeckChecks.IsDeckName(path));
    }

    [Fact]
    public void AMacroEnabledDeckRenamedPptxIsRefused()
    {
        var path = this.Deck(ThreeSlides);
        TestDecks.ReplaceInContentTypes(path, "application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml", "application/vnd.ms-powerpoint.presentation.macroEnabled.main+xml");
        Assert.Equal(DeckRefusal.Macros, DeckChecks.Check(path));
    }

    [Theory]
    [InlineData("ppt/vbaProject.bin")]
    [InlineData("ppt/activeX/activeX1.xml")]
    public void AVbaProjectOrActiveXPartIsRefused(string entry)
    {
        var path = this.Deck(ThreeSlides);
        TestDecks.AddEntry(path, entry, [1, 2, 3, 4]);
        Assert.Equal(DeckRefusal.Macros, DeckChecks.Check(path));
    }

    [Fact]
    public void NotAZipIsDamaged() => Assert.Equal(DeckRefusal.Damaged, DeckChecks.Check(this.File("plain.pptx", "not a deck at all"u8.ToArray())));

    [Fact]
    public void ATruncatedDeckIsDamaged()
    {
        var whole = System.IO.File.ReadAllBytes(this.Deck(ThreeSlides));
        Assert.Equal(DeckRefusal.Damaged, DeckChecks.Check(this.File("cut.pptx", whole[..(whole.Length / 2)])));
    }

    [Fact]
    public void AZipWithoutAPresentationIsDamaged()
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var writer = new StreamWriter(zip.CreateEntry("[Content_Types].xml").Open());
            writer.Write("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"xml\" ContentType=\"application/xml\"/></Types>");
        }
        Assert.Equal(DeckRefusal.Damaged, DeckChecks.Check(this.File("empty.pptx", buffer.ToArray())));
    }

    [Fact]
    public void AnEntrySqueezedTooHardIsAZipBomb()
    {
        var path = this.Deck(ThreeSlides);
        // 8 MB of zeros packs to a few kilobytes: far past what any picture or XML in a deck does.
        TestDecks.AddEntry(path, "ppt/media/zeros.bin", new byte[8 * 1024 * 1024]);
        Assert.Equal(DeckRefusal.ZipBomb, DeckChecks.Check(path));
    }

    [Fact]
    public void TooManyEntriesIsAZipBomb()
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var i in Enumerable.Range(0, DeckChecks.MaxEntries + 1))
                zip.CreateEntry($"e{i}");
        }
        Assert.Equal(DeckRefusal.ZipBomb, DeckChecks.Check(this.File("many.pptx", buffer.ToArray())));
    }

    [Fact]
    public void TooBigAndMissingAndOtherKindsAreRefused()
    {
        var path = this.Deck(ThreeSlides);
        Assert.Equal(DeckRefusal.TooBig, DeckChecks.Check(path, maxBytes: 100));
        Assert.Equal(DeckRefusal.Missing, DeckChecks.Check(Path.Combine(Path.GetDirectoryName(path)!, "gone.pptx")));
        Assert.Equal(DeckRefusal.NotADeck, DeckChecks.Check(this.File("talk.key", [1])));
    }

    [Fact]
    public async Task TheRendererOpensAMacroDeckSoTheCheckMustBeNotchos()
    {
        // Shiny's reader doesn't refuse it: what the checks above stand in front of.
        var path = this.Deck(ThreeSlides);
        TestDecks.AddEntry(path, "ppt/vbaProject.bin", [1, 2, 3, 4]);
        var deck = await SlideDeck.OpenAsync(path);
        Assert.Equal(3, deck.Slides.Count);
    }

    // ---------------------------------------------------------------------------------------------
    // Recent decks
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void RecentsAreNewestFirstOnceEachAndAtMostFive()
    {
        string[] recents = [];
        foreach (var name in new[] { "a", "b", "c", "d", "e", "f" })
            recents = RecentDecks.Add(recents, $"/decks/{name}.pptx");
        Assert.Equal(["/decks/f.pptx", "/decks/e.pptx", "/decks/d.pptx", "/decks/c.pptx", "/decks/b.pptx"], recents);

        recents = RecentDecks.Add(recents, "/Decks/C.pptx");
        Assert.Equal("/Decks/C.pptx", recents[0]);
        Assert.Equal(RecentDecks.Max, recents.Length);
        Assert.Single(recents, p => p.Equals("/decks/c.pptx", StringComparison.OrdinalIgnoreCase));

        Assert.DoesNotContain("/decks/e.pptx", RecentDecks.Remove(recents, "/decks/e.pptx"));
    }

    [Fact]
    public void RecentsLeaveOutFilesThatAreGone()
    {
        string[] recents = ["/decks/here.pptx", "/decks/gone.pptx", "", "/decks/also.pptx"];
        Assert.Equal(["/decks/here.pptx", "/decks/also.pptx"], RecentDecks.Existing(recents, p => !p.Contains("gone")));
    }

    // ---------------------------------------------------------------------------------------------
    // Keys and placement
    // ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Right", ShowCommand.Next)]
    [InlineData("Space", ShowCommand.Next)]
    [InlineData("PageDown", ShowCommand.Next)]
    [InlineData("Return", ShowCommand.Next)]
    [InlineData("Left", ShowCommand.Previous)]
    [InlineData("PageUp", ShowCommand.Previous)]
    [InlineData("Home", ShowCommand.First)]
    [InlineData("End", ShowCommand.Last)]
    [InlineData("b", ShowCommand.Black)]
    [InlineData("w", ShowCommand.White)]
    [InlineData("Escape", ShowCommand.End)]
    [InlineData("q", ShowCommand.None)]
    public void KeysDoWhatPowerPointsDo(string key, ShowCommand expected)
        => Assert.Equal(expected, new ShowKeys().Press(key).Command);

    [Fact]
    public void ANumberThenReturnGoesToThatSlide()
    {
        var keys = new ShowKeys();
        Assert.True(keys.Press("1").Used);
        Assert.Equal(ShowCommand.None, keys.Press("2").Command);
        Assert.Equal("12", keys.Typed);
        Assert.Equal((ShowCommand.GoTo, 12, true), keys.Press("Return"));
        Assert.Equal("", keys.Typed);

        // Backspace takes a digit back, and any other key forgets the number.
        keys.Press("4");
        keys.Press("2");
        keys.Press("Backspace");
        Assert.Equal((ShowCommand.GoTo, 4, true), keys.Press("Return"));
        keys.Press("7");
        Assert.Equal(ShowCommand.Next, keys.Press("Right").Command);
        Assert.Equal("", keys.Typed);
    }

    static ShowDisplay Display(string id, bool builtIn) => new(id, id, builtIn, new Rect(0, 0, 1440, 900));

    [Fact]
    public void TheSlidesGoOnTheExternalDisplayAndThePresenterOnTheLaptop()
    {
        var laptop = Display("laptop", true);
        var projector = Display("projector", false);
        Assert.Equal((projector, laptop), ShowPlacement.Place([laptop, projector], (string?)null));
        // Picked by hand, and remembered while it's connected.
        Assert.Equal((laptop, projector), ShowPlacement.Place([laptop, projector], "laptop"));
        Assert.Equal((projector, laptop), ShowPlacement.Place([laptop, projector], "unplugged"));
        // One display: the slides alone.
        Assert.Equal((laptop, (ShowDisplay?)null), ShowPlacement.Place([laptop], "projector"));
    }

    static ShowScreens Screens(string presenter = "", params string[] slides) => new(slides, presenter);

    /// <summary>The slides' display ids joined with commas, and the presenter's: compared as text, as a tuple's arrays aren't.</summary>
    static (string Slides, string? Presenter) Ids(ShowLayout layout) => (String.Join(",", layout.Slides.Select(d => d.Id)), layout.Presenter?.Id);

    [Fact]
    public void NothingChosenIsWhatTheShowAlwaysDid()
    {
        var laptop = Display("laptop", true);
        var projector = Display("projector", false);
        Assert.Equal(("projector", "laptop"), Ids(ShowPlacement.Place([laptop, projector], ShowScreens.Automatic)));
        Assert.Equal(("laptop", null), Ids(ShowPlacement.Place([laptop], ShowScreens.Automatic)));
        // Two external displays and no laptop: the first external one, the presenter window on the other.
        Assert.Equal(("a", "b"), Ids(ShowPlacement.Place([Display("a", false), Display("b", false)], ShowScreens.Automatic)));
    }

    [Fact]
    public void TheSlidesPlayOnEveryDisplayChosenTheFirstChosenFirst()
    {
        var laptop = Display("laptop", true);
        var projector = Display("projector", false);
        var monitor = Display("monitor", false);
        IReadOnlyList<ShowDisplay> all = [laptop, projector, monitor];

        var layout = ShowPlacement.Place(all, Screens("", "monitor", "projector"));
        Assert.Equal(("monitor,projector", "laptop"), Ids(layout));
        // What follows the show (Draw from the phone) follows the first chosen.
        Assert.Equal("monitor", layout.Main.Id);
        // Every display showing slides: no presenter window.
        Assert.Equal(("laptop,projector,monitor", null), Ids(ShowPlacement.Place(all, Screens("", "laptop", "projector", "monitor"))));
        // Named twice, shown once.
        Assert.Equal(("projector", "laptop"), Ids(ShowPlacement.Place(all, Screens("", "projector", "projector"))));
    }

    [Fact]
    public void ThePresenterWindowGoesWhereItIsToldOrNowhere()
    {
        var laptop = Display("laptop", true);
        var projector = Display("projector", false);
        var monitor = Display("monitor", false);
        IReadOnlyList<ShowDisplay> all = [laptop, projector, monitor];

        Assert.Equal(("projector", "monitor"), Ids(ShowPlacement.Place(all, Screens("monitor", "projector"))));
        Assert.Equal(("projector", null), Ids(ShowPlacement.Place(all, Screens(ShowScreens.NoPresenter, "projector"))));
        Assert.Equal(("projector", null), Ids(ShowPlacement.Place(all, Screens(ShowScreens.NoPresenter))));
        // The slides picked automatically keep off the presenter's chosen display: here the laptop gets the slides.
        Assert.Equal(("laptop", "projector"), Ids(ShowPlacement.Place([laptop, projector], Screens("projector"))));
        // A display chosen for both shows the slides; the presenter window goes where it can.
        Assert.Equal(("projector", "laptop"), Ids(ShowPlacement.Place(all, Screens("projector", "projector"))));
    }

    [Fact]
    public void AChoiceUnpluggedFallsBackToAutomaticForThatRoleAlone()
    {
        var laptop = Display("laptop", true);
        var projector = Display("projector", false);
        var monitor = Display("monitor", false);

        // The slides' displays gone: picked again; the presenter's choice still holds.
        Assert.Equal(("projector", "monitor"), Ids(ShowPlacement.Place([laptop, projector, monitor], Screens("monitor", "tv"))));
        // One of two slides displays gone: the other alone.
        Assert.Equal(("monitor", "laptop"), Ids(ShowPlacement.Place([laptop, monitor], Screens("", "projector", "monitor"))));
        // The presenter's display gone: automatic for it.
        Assert.Equal(("projector", "laptop"), Ids(ShowPlacement.Place([laptop, projector], Screens("monitor", "projector"))));
        // Down to one display, whatever was chosen: the slides alone, never nothing.
        Assert.Equal(("laptop", null), Ids(ShowPlacement.Place([laptop], Screens("laptop", "projector"))));
        Assert.Equal(("laptop", null), Ids(ShowPlacement.Place([laptop], Screens("laptop"))));
        Assert.Throws<ArgumentException>(() => ShowPlacement.Place([], ShowScreens.Automatic));
    }

    [Fact]
    public void ADisplayShowsTheSlidesOrThePresenterWindowNotBoth()
    {
        var screens = ShowScreens.Automatic.ToggleSlides("projector").ToggleSlides("monitor");
        Assert.Equal(["projector", "monitor"], screens.Slides);
        // Made the presenter's: off the slides.
        screens = screens.WithPresenter("monitor");
        Assert.Equal(["projector"], screens.Slides);
        Assert.Equal("monitor", screens.Presenter);
        // Back on the slides: the presenter window back to automatic.
        screens = screens.ToggleSlides("monitor");
        Assert.Equal(["projector", "monitor"], screens.Slides);
        Assert.True(screens.PresenterAutomatic);
        // All taken off: automatic again.
        screens = screens.ToggleSlides("projector").ToggleSlides("monitor");
        Assert.True(screens.SlidesAutomatic);
        Assert.True(screens.WithPresenter(ShowScreens.NoPresenter).PresenterNone);
        Assert.True(screens.WithSlidesOn("tv", on: false).SameAs(screens));
        Assert.Equal(["tv"], screens.WithSlidesOn("tv", on: true).Slides);
    }

    [Fact]
    public void TheScreensAreKeptAndTheOneDisplayFromBeforeIsRead()
    {
        var settings = new DesktopSettings();
        settings.Bind(new DrawTests.MemorySettings());
        Assert.True(settings.SlideShowScreens.SameAs(ShowScreens.Automatic));

        // Someone who chose one display before there could be several: it's the slides' display.
        settings.SlideShowDisplay = "projector";
        Assert.Equal(["projector"], settings.SlideShowScreens.Slides);

        settings.SlideShowScreens = new ShowScreens(["monitor", "projector"], "laptop");
        Assert.Equal(["monitor", "projector"], settings.SlideShowDisplays);
        // The older setting keeps the main one, for a Notcho from before.
        Assert.Equal("monitor", settings.SlideShowDisplay);
        Assert.Equal("laptop", settings.SlideShowPresenterDisplay);
        Assert.True(settings.SlideShowScreens.SameAs(new ShowScreens(["monitor", "projector"], "laptop")));

        // Back to automatic: neither setting brings the old display back.
        settings.SlideShowScreens = ShowScreens.Automatic;
        Assert.Equal("", settings.SlideShowDisplay);
        Assert.True(settings.SlideShowScreens.SlidesAutomatic);

        // The displays are this computer's: backed up, never synced.
        Assert.Contains(nameof(DesktopSettings.SlideShowDisplays), settings.MachineKeys);
        Assert.Contains(nameof(DesktopSettings.SlideShowPresenterDisplay), settings.MachineKeys);
    }

    // ---------------------------------------------------------------------------------------------
    // The show, over a generated deck and a fake clock
    // ---------------------------------------------------------------------------------------------

    sealed class FakeClock
    {
        public TimeSpan Now { get; set; }
        public TimeSpan Read() => this.Now;
    }

    async Task<(SlideShowSession Session, FakeClock Clock)> StartAsync(params TestSlide[] slides)
    {
        var deck = await SlideDeck.OpenAsync(this.Deck(slides));
        var clock = new FakeClock();
        return (new SlideShowSession(deck, "deck-id", "Test deck", 0, clock.Read), clock);
    }

    [Fact]
    public async Task NextStepsThroughClicksThenSlides()
    {
        var (show, _) = await this.StartAsync(ThreeSlides);
        var changes = 0;
        show.Changed += (_, _) => changes++;

        var state = show.State();
        Assert.Equal((0, 1, 3, 0), (state.Slide, state.Position, state.Count, state.Click));
        Assert.Equal("First notes", state.Notes);
        Assert.Equal("One", state.SlideTitle);
        Assert.Equal((null, 1, "Two"), (state.Previous, state.Next, state.NextTitle));

        show.Next();
        Assert.Equal((1, 0), (show.State().Slide, show.State().Click));
        show.Next();
        show.Next();
        Assert.Equal((1, 2), (show.State().Slide, show.State().Click));
        show.Next();
        Assert.Equal((2, 0), (show.State().Slide, show.State().Click));
        Assert.Null(show.State().Next);
        Assert.Equal(4, changes);

        // Back from the third slide lands on the second with every click played.
        show.Previous();
        Assert.Equal((1, 2), (show.State().Slide, show.State().Click));
    }

    [Fact]
    public async Task HiddenSlidesAreSkippedAndNotCounted()
    {
        var (show, _) = await this.StartAsync(new("One"), new("Backup", Hidden: true), new("Three"));
        Assert.Equal(2, show.State().Count);
        Assert.Equal(2, show.State().Next);
        show.Next();
        Assert.Equal((2, 2), (show.State().Slide, show.State().Position));
    }

    [Fact]
    public async Task BlackAndWhiteToggleAndNextComesBackToTheSlide()
    {
        var (show, _) = await this.StartAsync(ThreeSlides);
        show.ToggleScreen(ShowScreen.Black);
        Assert.Equal(ShowScreen.Black, show.State().Screen);
        show.ToggleScreen(ShowScreen.White);
        Assert.Equal(ShowScreen.White, show.State().Screen);
        show.ToggleScreen(ShowScreen.White);
        Assert.Equal(ShowScreen.Slide, show.State().Screen);

        show.SetScreen(ShowScreen.Black);
        show.Next();
        Assert.Equal((ShowScreen.Slide, 0), (show.State().Screen, show.State().Slide));
    }

    [Fact]
    public async Task PastTheEndScreenTheShowEndsOnce()
    {
        var (show, _) = await this.StartAsync(new("One"), new("Two"));
        var ended = 0;
        show.Ended += (_, _) => ended++;
        show.Next();
        show.Next();
        Assert.True(show.State().AtEnd);
        Assert.Equal(0, ended);
        show.Next();
        Assert.Equal(1, ended);
        Assert.True(show.IsEnded);
        show.End();
        Assert.Equal(1, ended);
    }

    [Fact]
    public async Task KeysDriveTheShow()
    {
        var (show, _) = await this.StartAsync(new("One"), new("Two"), new("Three"), new("Four"));
        Assert.True(show.Key("3"));
        Assert.Equal("3", show.Typed);
        show.Key("Return");
        Assert.Equal(2, show.State().Slide);
        show.Key("Home");
        Assert.Equal(0, show.State().Slide);
        show.Key("End");
        Assert.Equal(3, show.State().Slide);
        show.Key("b");
        Assert.Equal(ShowScreen.Black, show.State().Screen);
        Assert.False(show.Key("q"));

        var ended = false;
        show.Ended += (_, _) => ended = true;
        show.Key("Escape");
        Assert.True(ended);
    }

    [Fact]
    public async Task TheTimerPausesAndResets()
    {
        var (show, clock) = await this.StartAsync(ThreeSlides);
        clock.Now = TimeSpan.FromMinutes(3);
        Assert.Equal(TimeSpan.FromMinutes(3), show.State().Elapsed);

        show.PauseTimer(true);
        clock.Now = TimeSpan.FromMinutes(5);
        Assert.Equal(TimeSpan.FromMinutes(3), show.State().Elapsed);
        Assert.True(show.State().TimerPaused);

        show.PauseTimer(false);
        clock.Now = TimeSpan.FromMinutes(6);
        Assert.Equal(TimeSpan.FromMinutes(4), show.State().Elapsed);

        show.ResetTimer();
        Assert.Equal(TimeSpan.Zero, show.State().Elapsed);
        clock.Now = TimeSpan.FromMinutes(7);
        Assert.Equal(TimeSpan.FromMinutes(1), show.State().Elapsed);
    }

    [Fact]
    public async Task TheSlideTimerStartsAgainOnEachSlideAndPausesWithTheShow()
    {
        var (show, clock) = await this.StartAsync(ThreeSlides);
        clock.Now = TimeSpan.FromMinutes(2);
        Assert.Equal(TimeSpan.FromMinutes(2), show.State().SlideElapsed);

        // A new slide starts its own; the talk's carries on.
        show.Next();
        Assert.Equal(1, show.State().Slide);
        Assert.Equal(TimeSpan.Zero, show.State().SlideElapsed);
        clock.Now = TimeSpan.FromMinutes(3);
        Assert.Equal(TimeSpan.FromMinutes(1), show.State().SlideElapsed);
        Assert.Equal(TimeSpan.FromMinutes(3), show.State().Elapsed);

        // A click on the same slide doesn't.
        show.Next();
        Assert.Equal(1, show.State().Slide);
        Assert.Equal(TimeSpan.FromMinutes(1), show.State().SlideElapsed);

        // Paused, it stands still with the talk's; reset, only the talk's goes back to nought.
        show.PauseTimer(true);
        clock.Now = TimeSpan.FromMinutes(9);
        Assert.Equal(TimeSpan.FromMinutes(1), show.State().SlideElapsed);
        show.PauseTimer(false);
        show.ResetTimer();
        Assert.Equal(TimeSpan.Zero, show.State().Elapsed);
        Assert.Equal(TimeSpan.FromMinutes(1), show.State().SlideElapsed);
    }

    // ---------------------------------------------------------------------------------------------
    // Pictures
    // ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(1, 160)]
    [InlineData(160, 160)]
    [InlineData(200, 240)]
    [InlineData(480, 480)]
    [InlineData(600, 960)]
    [InlineData(2000, 960)]
    public void WidthsSnapToFour(int asked, int snapped) => Assert.Equal(snapped, SlideThumbnails.Snap(asked));

    [Fact]
    public async Task ThumbnailsRenderOffscreenAtTheirWidthAndAreKept()
    {
        var deck = await SlideDeck.OpenAsync(this.Deck(ThreeSlides));
        using var thumbnails = new SlideThumbnails(deck);

        var png = await thumbnails.GetAsync(0, 240);
        Assert.NotNull(png);
        using (var bitmap = SKBitmap.Decode(png))
            Assert.Equal((240, 135), (bitmap.Width, bitmap.Height));
        Assert.Same(png, thumbnails.Cached(0, 200));

        var webp = await thumbnails.GetAsync(1, 160, ThumbnailFormat.Webp);
        Assert.Equal("WEBP"u8.ToArray(), webp![8..12]);
        Assert.Null(await thumbnails.GetAsync(7, 160));

        thumbnails.Dispose();
        Assert.Null(thumbnails.Cached(0, 240));
    }

    [Fact]
    public void ADeckIdChangesWithTheFile()
    {
        var path = this.Deck(ThreeSlides);
        var before = PresenterShowService.DeckId(path);
        Assert.Equal(before, PresenterShowService.DeckId(path));
        System.IO.File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-5));
        Assert.NotEqual(before, PresenterShowService.DeckId(path));
    }
}
