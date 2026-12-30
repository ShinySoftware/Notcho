using Notcho.Chips;
using Notcho.Services.Deck;

namespace Notcho.Deck.Tests;

/// <summary>
/// The slide keys with Notcho's own slide show: driving it while it runs, starting the open deck, and pressing keystrokes
/// (false here) otherwise, as they always did for PowerPoint and Keynote.
/// </summary>
public class SlideKeysTests
{
    sealed class FakeShows : ISlideShows
    {
        public PresenterShow? Current { get; set; }
        public OpenDeck? Open { get; set; }
        public List<string> Calls { get; } = [];

        public void Start(int? slide = null, bool? windowed = null) => this.Calls.Add("start");
        public void End() => this.Calls.Add("end");
        public void Next() => this.Calls.Add("next");
        public void Previous() => this.Calls.Add("previous");
        public void GoTo(int slide) => this.Calls.Add($"goto {slide}");
        public void SetScreen(ShowScreen screen) => this.Calls.Add($"screen {screen}");
        public void PauseTimer(bool paused) => this.Calls.Add($"pause {paused}");
        public void ResetTimer() => this.Calls.Add("reset");
        public event EventHandler? Changed { add { } remove { } }
    }

    static PresenterShow Show(ShowScreen screen = ShowScreen.Slide)
        => new("deck", "Talk", 3, 4, 12, 0, screen, null, null, 2, 4, null, TimeSpan.Zero, false);

    [Theory]
    [InlineData("slides.next")]
    [InlineData("slides.previous")]
    [InlineData("slides.black")]
    [InlineData("slides.white")]
    [InlineData("slides.end")]
    [InlineData("slides.start")]
    public void WithoutAShowEveryKeyPressesItsKeystrokes(string id)
    {
        var shows = new FakeShows();
        Assert.False(SlideKeys.Drive(shows, id));
        Assert.False(SlideKeys.Drive(null, id));
        Assert.Empty(shows.Calls);
    }

    [Fact]
    public void WithAShowTheKeysDriveIt()
    {
        var shows = new FakeShows { Current = Show(), Open = new OpenDeck("deck", "Talk", 12) };
        foreach (var id in new[] { "slides.next", "slides.previous", "slides.black", "slides.end" })
            Assert.True(SlideKeys.Drive(shows, id));
        Assert.Equal(["next", "previous", "screen Black", "end"], shows.Calls);
        Assert.False(SlideKeys.Drive(shows, "keys.press"));
    }

    [Fact]
    public void BlackTogglesBackToTheSlide()
    {
        var shows = new FakeShows { Current = Show(ShowScreen.Black) };
        SlideKeys.Drive(shows, "slides.black");
        Assert.Equal(["screen Slide"], shows.Calls);
    }

    [Fact]
    public void StartStartsTheOpenDeckAndNothingWhileItRuns()
    {
        var shows = new FakeShows { Open = new OpenDeck("deck", "Talk", 12) };
        Assert.True(SlideKeys.Drive(shows, "slides.start"));
        Assert.Equal(["start"], shows.Calls);

        shows.Current = Show();
        Assert.True(SlideKeys.Drive(shows, "slides.start"));
        Assert.Single(shows.Calls);
    }

    [Fact]
    public void NextShowsWhereTheShowIs()
    {
        var shows = new FakeShows();
        Assert.Null(SlideKeys.Label(shows, "slides.next"));
        Assert.False(SlideKeys.CanDrive(shows));
        shows.Open = new OpenDeck("deck", "Talk", 12);
        Assert.True(SlideKeys.CanDrive(shows));
        shows.Current = Show();
        Assert.Equal("4 / 12", SlideKeys.Label(shows, "slides.next"));
        Assert.Null(SlideKeys.Label(shows, "slides.previous"));
    }

    [Fact]
    public void WhiteTogglesAsBlackDoes()
    {
        var shows = new FakeShows { Current = Show() };
        SlideKeys.Drive(shows, "slides.white");
        shows.Current = Show(ShowScreen.White);
        SlideKeys.Drive(shows, "slides.white");
        Assert.Equal(["screen White", "screen Slide"], shows.Calls);
    }

    [Fact]
    public void GoToJumpsByTheDecksNumberOrStartsThere()
    {
        var shows = new FakeShows { Open = new OpenDeck("deck", "Talk", 12) };
        Assert.True(SlideKeys.Drive(shows, SlideKeys.GoTo, 5));
        shows.Current = Show();
        Assert.True(SlideKeys.Drive(shows, SlideKeys.GoTo, 7));
        Assert.Equal(["start", "goto 6"], shows.Calls);
        Assert.False(SlideKeys.Drive(new FakeShows(), SlideKeys.GoTo, 5));
    }

    [Fact]
    public void GoToWithoutAShowTypesTheNumberThenReturn()
    {
        Assert.Equal(["1", "2", "Enter"], SlideKeys.GoToKeys(12));
        Assert.Empty(SlideKeys.GoToKeys(null));
        Assert.Equal(12, SlideKeys.SlideNumber(" 12 "));
        Assert.Null(SlideKeys.SlideNumber("0"));
        Assert.Null(SlideKeys.SlideNumber("-3"));
        Assert.Null(SlideKeys.SlideNumber("two"));
    }
}
