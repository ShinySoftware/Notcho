using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// Live captions: the words wrapped and trimmed to the lines shown, where the region and the box sit for each place, a
/// partial replacing the phrase being said and a final committing it, the style from Settings, and the captions taking
/// turns with the microphone and a phone, all with fakes: never a microphone or a window.
/// </summary>
public sealed class CaptionsTests
{
    /// <summary>Every character ten points wide: easy sums.</summary>
    static double Mono(string text) => text.Length * 10;

    static CaptionStyle Style(CaptionPosition position = CaptionPosition.BottomCenter, int lines = 2, uint background = 0xBF000000)
        => new(CaptionFont.System, false, 40, 0xFFFFFFFF, background, position, 20, lines);

    [Fact]
    public void Wrap_PutsAsManyWordsOnALineAsFit()
    {
        var lines = CaptionLayout.Wrap("the quick brown fox jumps", 110, Mono);

        Assert.Equal(["the quick", "brown fox", "jumps"], lines);
    }

    [Fact]
    public void Wrap_BreaksAWordTooWideForALine()
    {
        var lines = CaptionLayout.Wrap("a supercalifragilistic word", 80, Mono);

        Assert.Equal(["a", "supercal", "ifragili", "stic", "word"], lines);
        Assert.All(lines, l => Assert.True(Mono(l) <= 80));
    }

    [Fact]
    public void Wrap_IgnoresExtraSpaces()
        => Assert.Equal(["one two"], CaptionLayout.Wrap("  one   two  ", 200, Mono));

    [Fact]
    public void Lines_KeepsTheLastOnes_WithThePartialLast()
    {
        var lines = CaptionLayout.Lines(["first phrase here", "second one"], "and now this", 110, 2, Mono);

        // "first", "phrase here", "second one", "and now", "this" wrapped: the last two show.
        Assert.Equal(["and now", "this"], lines);
    }

    [Fact]
    public void Lines_AlwaysAtLeastOne_AndNoneForNoWords()
    {
        Assert.Single(CaptionLayout.Lines(["a b c d e f"], "", 30, 0, Mono));
        Assert.Empty(CaptionLayout.Lines([], "  ", 300, 2, Mono));
    }

    [Theory]
    [InlineData(CaptionPosition.TopLeft, 20, 20)]
    [InlineData(CaptionPosition.TopCenter, 400, 20)]
    [InlineData(CaptionPosition.TopRight, 780, 20)]
    [InlineData(CaptionPosition.MiddleLeft, 20, 200)]
    [InlineData(CaptionPosition.MiddleCenter, 400, 200)]
    [InlineData(CaptionPosition.MiddleRight, 780, 200)]
    [InlineData(CaptionPosition.BottomLeft, 20, 380)]
    [InlineData(CaptionPosition.BottomCenter, 400, 380)]
    [InlineData(CaptionPosition.BottomRight, 780, 380)]
    public void Place_PutsABoxAtEachOfTheNinePlaces(CaptionPosition position, double x, double y)
    {
        var placed = CaptionLayout.Place(position, new CaptionBox(0, 0, 1000, 500), 200, 100, 20);

        Assert.Equal(new CaptionBox(x, y, 200, 100), placed);
    }

    [Fact]
    public void Place_NeverGoesPastTheArea()
    {
        var placed = CaptionLayout.Place(CaptionPosition.BottomRight, new CaptionBox(100, 50, 300, 200), 280, 190, 60);

        Assert.True(placed.X >= 100 && placed.Right <= 400);
        Assert.True(placed.Y >= 50 && placed.Bottom <= 250);
    }

    [Fact]
    public void RowsAndColumns_MakeThePlaceBack()
    {
        foreach (var position in Enum.GetValues<CaptionPosition>())
            Assert.Equal(position, CaptionLayout.At(CaptionLayout.Row(position), CaptionLayout.Column(position)));
    }

    [Fact]
    public void Region_IsEightyPercentWide_AndAsHighAsTheLines()
    {
        var style = Style(lines: 3);

        var region = CaptionLayout.Region(style, new CaptionBox(0, 0, 1500, 1000), 50);

        Assert.Equal(1200, region.Width);
        Assert.Equal(3 * 50 + style.Padding * 2, region.Height);
        Assert.Equal(150, region.X);
        Assert.Equal(1000 - 20 - region.Height, region.Y);
    }

    [Fact]
    public void Box_HugsTheWidestLine_AgainstTheRegionsSide()
    {
        var style = Style(CaptionPosition.BottomLeft);
        var region = new CaptionBox(100, 100, 800, 200);

        var box = CaptionLayout.Box(style, region, [300, 420], 50);

        Assert.Equal(420 + style.Padding * 2, box.Width);
        Assert.Equal(2 * 50 + style.Padding * 2, box.Height);
        Assert.Equal(100, box.X);
        Assert.Equal(region.Bottom, box.Bottom);
        Assert.Equal(box.X + style.Padding, CaptionLayout.LineX(style, box, 300));
    }

    [Fact]
    public void LineX_CentresAndRightAligns()
    {
        var box = new CaptionBox(0, 0, 500, 100);

        Assert.Equal(150, CaptionLayout.LineX(Style(CaptionPosition.BottomCenter), box, 200));
        Assert.Equal(500 - Style().Padding - 200, CaptionLayout.LineX(Style(CaptionPosition.TopRight), box, 200));
    }

    static readonly DateTimeOffset Now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Transcript_APartialReplacesTheLast_AFinalCommitsIt()
    {
        var transcript = new CaptionsTranscript();

        Assert.True(transcript.Hear("hello", false, Now));
        Assert.True(transcript.Hear("hello every", false, Now));
        Assert.Equal("hello every", transcript.Partial);
        Assert.Empty(transcript.Phrases);

        Assert.True(transcript.Hear("Hello everyone.", true, Now));
        Assert.Equal(["Hello everyone."], transcript.Phrases);
        Assert.Equal("", transcript.Partial);

        Assert.True(transcript.Hear("today", false, Now));
        Assert.Equal(["Hello everyone."], transcript.Phrases);
        Assert.Equal("today", transcript.Partial);
    }

    [Fact]
    public void Transcript_AFinalWithoutWords_CommitsThePartial()
    {
        var transcript = new CaptionsTranscript();
        transcript.Hear("so there we are", false, Now);

        Assert.True(transcript.Hear("", true, Now));

        Assert.Equal(["so there we are"], transcript.Phrases);
        Assert.False(transcript.Hear("", true, Now));
    }

    [Fact]
    public void Transcript_TheSamePartialAgain_ChangesNothing()
    {
        var transcript = new CaptionsTranscript();
        transcript.Hear("same", false, Now);

        Assert.False(transcript.Hear("same ", false, Now));
    }

    [Fact]
    public void Transcript_KeepsOnlyTheLastPhrases()
    {
        var transcript = new CaptionsTranscript();
        for (var i = 0; i < CaptionsTranscript.KeptPhrases + 5; i++)
            transcript.Hear($"phrase {i}", true, Now);

        Assert.Equal(CaptionsTranscript.KeptPhrases, transcript.Phrases.Count);
        Assert.Equal($"phrase {CaptionsTranscript.KeptPhrases + 4}", transcript.Phrases[^1]);
    }

    [Fact]
    public void Transcript_ClearsAfterAQuietSpell()
    {
        var transcript = new CaptionsTranscript();
        transcript.Hear("words", true, Now);

        Assert.False(transcript.ClearIfQuiet(Now + CaptionsTranscript.ClearAfter - TimeSpan.FromSeconds(1)));
        Assert.True(transcript.ClearIfQuiet(Now + CaptionsTranscript.ClearAfter));
        Assert.True(transcript.IsEmpty);
    }

    [Fact]
    public void Transcript_LatestIsCutAtAWord()
    {
        var transcript = new CaptionsTranscript();
        transcript.Hear("Thank you all for coming this morning", true, Now);

        Assert.Equal("…coming this morning", transcript.Latest(22));
        Assert.Equal("Thank you all for coming this morning", transcript.Latest(80));
    }

    [Fact]
    public void Settings_MakeTheStyle()
    {
        var settings = Settings();
        settings.CaptionsTextColour = "#FFE135";
        settings.CaptionsBackground = "#0B1F4B";
        settings.CaptionsBackgroundOpacity = 50;
        settings.CaptionsPosition = CaptionPosition.TopRight;
        settings.CaptionsLines = 9;

        var style = settings.Style;

        Assert.Equal(0xFFFFE135u, style.Text);
        Assert.Equal(0x800B1F4Bu, style.Background);
        Assert.Equal(CaptionPosition.TopRight, style.Position);
        Assert.Equal(CaptionsSettings.MostLines, style.MaxLines);

        settings.CaptionsBackgroundOn = false;
        Assert.False(settings.Style.HasBackground);
    }

    [Fact]
    public void Settings_StartAtTheBottomCentreOfTheMainDisplay()
    {
        var settings = Settings();

        Assert.Equal(CaptionPosition.BottomCenter, settings.CaptionsPosition);
        Assert.Equal("", settings.CaptionsDisplay);
        Assert.Equal(CaptionsSource.Computer, settings.CaptionsSource);
        Assert.Equal(2, settings.CaptionsLines);
        Assert.False(settings.CaptionsWithShow);
        Assert.Contains(nameof(CaptionsSettings.CaptionsDisplay), settings.MachineKeys);
        Assert.Contains(nameof(CaptionsSettings.CaptionsPosition), settings.MachineKeys);
        Assert.DoesNotContain(nameof(CaptionsSettings.CaptionsSize), settings.MachineKeys);
    }

    [Theory]
    [InlineData("#FF112233", 0xFF112233u)]
    [InlineData("#112233", 0xFF112233u)]
    [InlineData("nonsense", 0xFFFFFFFFu)]
    public void Colours_ReadAsArgb(string hex, uint argb) => Assert.Equal(argb, CaptionsSettings.Argb(hex, 0xFFFFFFFF));

    [Fact]
    public async Task TurningOn_ShowsTheOverlay_AndTakesTheMicrophone()
    {
        var (captions, hearing, overlay, voices, _) = Make();
        var dictation = new Input("dictation") { IsListening = true };
        await voices.TakeAsync(dictation);

        await captions.TurnOnAsync(CaptionsFrom.Person);

        Assert.True(captions.IsOn);
        Assert.True(overlay.Shown);
        Assert.Equal(1, dictation.LetGo);
        Assert.True(hearing.IsListening);
        Assert.True(captions.IsHearing);
        Assert.Same(captions, voices.Holder);
    }

    [Fact]
    public async Task Words_GoToTheOverlay_APartialInPlace_AFinalCommitted()
    {
        var (captions, hearing, overlay, _, _) = Make();
        await captions.TurnOnAsync(CaptionsFrom.Person);

        hearing.Say("good mor", false);
        Assert.Empty(overlay.Last.Phrases);
        Assert.Equal("good mor", overlay.Last.Partial);

        hearing.Say("Good morning.", true);
        Assert.Equal(["Good morning."], overlay.Last.Phrases);
        Assert.Equal("", overlay.Last.Partial);
        Assert.Equal("Good morning.", captions.Latest);
    }

    [Fact]
    public async Task WordsHeardForSomeoneElse_AreNotShown()
    {
        var (captions, hearing, overlay, _, _) = Make();
        await captions.TurnOnAsync(CaptionsFrom.Person);
        await ((IVoiceInput)captions).LetGoAsync();
        var updates = overlay.Updates;

        hearing.Say("dictated words", true);

        Assert.Equal(updates, overlay.Updates);
    }

    [Fact]
    public async Task LettingGo_KeepsTheOverlay_AndTakesTheMicrophoneBackOnceItsFree()
    {
        var (captions, hearing, overlay, voices, clock) = Make();
        await captions.TurnOnAsync(CaptionsFrom.Person);

        var dictation = new Input("dictation");
        var letGo = await voices.TakeAsync(dictation);
        dictation.IsListening = true;

        Assert.Same(captions, letGo);
        Assert.False(hearing.IsListening);
        Assert.False(captions.IsHearing);
        Assert.True(overlay.Shown);

        // Dictation still listening: captions wait.
        clock.Advance(TimeSpan.FromSeconds(1));
        await captions.TickAsync();
        Assert.False(hearing.IsListening);

        // Dictation done: captions take it back by themselves.
        dictation.IsListening = false;
        clock.Advance(TimeSpan.FromSeconds(1));
        await captions.TickAsync();
        Assert.True(hearing.IsListening);
        Assert.Same(captions, voices.Holder);
        Assert.Equal(2, hearing.Starts);
    }

    [Fact]
    public async Task APhone_TurnsCaptionsOn_AndIsLetGoOfWhenItStops()
    {
        var (captions, hearing, overlay, _, _) = Make(source: CaptionsSource.Phone);
        var input = (IVoiceInput)captions;
        Assert.True(input.CanStartRemotely);
        Assert.Null(input.RemoteProblem);
        Assert.Equal("captions", input.Id);

        hearing.FromPhone = true;
        await input.StartRemotelyAsync();

        Assert.True(captions.IsOn);
        Assert.True(overlay.Shown);
        Assert.True(captions.FromPhone);
        Assert.True(input.IsListening);

        // The phone's audio ends: the recognizer finishes and stops, and captions stop listening.
        hearing.EndOfAudio();
        await input.StopRemotelyAsync();
        await WaitFor(() => !input.IsListening);

        Assert.False(captions.FromPhone);
        Assert.True(captions.IsOn);
        Assert.Equal(1, hearing.Starts);
    }

    [Fact]
    public async Task APhoneWhileHearingTheComputer_IsHeardInstead_ThenTheComputerAgain()
    {
        var (captions, hearing, _, _, clock) = Make();
        await captions.TurnOnAsync(CaptionsFrom.Person);
        var input = (IVoiceInput)captions;

        hearing.FromPhone = true;
        await input.StartRemotelyAsync();
        Assert.Equal(2, hearing.Starts);
        Assert.Equal(1, hearing.Stops);

        hearing.EndOfAudio();
        await input.StopRemotelyAsync();
        await WaitFor(() => !input.IsListening);

        // Still attached: not yet.
        clock.Advance(TimeSpan.FromSeconds(1));
        await captions.TickAsync();
        Assert.False(hearing.IsListening);

        // The module lets the phone go: the computer's microphone again.
        hearing.FromPhone = false;
        clock.Advance(TimeSpan.FromSeconds(1));
        await captions.TickAsync();
        Assert.True(hearing.IsListening);
        Assert.Equal(3, hearing.Starts);
    }

    [Fact]
    public async Task WithAPhoneAsTheSource_TurningOnWaitsForIt()
    {
        var (captions, hearing, overlay, _, clock) = Make(source: CaptionsSource.Phone);

        await captions.TurnOnAsync(CaptionsFrom.Person);
        clock.Advance(TimeSpan.FromSeconds(5));
        await captions.TickAsync();

        Assert.True(overlay.Shown);
        Assert.True(captions.IsWaiting);
        Assert.Equal(0, hearing.Starts);
    }

    [Fact]
    public async Task AProblem_IsSaid_AndTriedAgainLater()
    {
        var (captions, hearing, _, _, clock) = Make();
        hearing.Problem = "No model";

        await captions.TurnOnAsync(CaptionsFrom.Person);
        Assert.Equal("No model", captions.Problem);
        Assert.False(hearing.IsListening);

        hearing.Problem = null;
        clock.Advance(TimeSpan.FromSeconds(1));
        await captions.TickAsync();
        Assert.False(hearing.IsListening);

        clock.Advance(CaptionsService.RetryAfter);
        await captions.TickAsync();
        Assert.True(hearing.IsListening);
        Assert.Null(captions.Problem);
    }

    [Fact]
    public async Task TurningOff_StopsListening_AndTakesTheOverlayAway()
    {
        var (captions, hearing, overlay, _, _) = Make();
        await captions.TurnOnAsync(CaptionsFrom.Person);
        hearing.Say("some words", true);

        await captions.ToggleAsync();

        Assert.False(captions.IsOn);
        Assert.False(overlay.Shown);
        Assert.False(hearing.IsListening);
        Assert.Equal("", captions.Latest);
    }

    [Fact]
    public void WithoutAnOverlay_APhoneIsToldWhy()
    {
        var (captions, _, _, _, _) = Make(overlay: false);
        var input = (IVoiceInput)captions;

        Assert.False(captions.IsSupported);
        Assert.False(input.CanStartRemotely);
        Assert.NotNull(input.RemoteProblem);
    }

    [Fact]
    public async Task ASlideShow_TurnsCaptionsOnAndOff_OnItsDisplay()
    {
        var shows = new Shows();
        var (captions, _, overlay, _, _) = Make(shows: shows, withShow: true);
        captions.Start();

        shows.Run(new ShowDisplay("projector", "Projector", false, new Rect(0, 0, 1920, 1080)));
        await WaitFor(() => captions.IsOn);
        Assert.Equal("projector", overlay.Display);

        shows.Stop();
        await WaitFor(() => !captions.IsOn);
        Assert.False(overlay.Shown);
    }

    [Fact]
    public async Task ASlideShow_LeavesCaptionsThatWereAlreadyOn()
    {
        var shows = new Shows();
        var (captions, _, overlay, _, _) = Make(shows: shows, withShow: true);
        captions.Start();
        await captions.TurnOnAsync(CaptionsFrom.Person);

        shows.Run(new ShowDisplay("projector", "Projector", false, new Rect(0, 0, 1920, 1080)));
        Assert.Equal("projector", overlay.Display);
        shows.Stop();

        Assert.True(captions.IsOn);
        Assert.Null(overlay.Display);
    }

    static async Task WaitFor(Func<bool> done)
    {
        for (var i = 0; i < 100 && !done(); i++)
            await Task.Delay(20);
        Assert.True(done());
    }

    static CaptionsSettings Settings()
    {
        var settings = new CaptionsSettings();
        settings.Bind(new DrawTests.MemorySettings());
        return settings;
    }

    static (CaptionsService Captions, FakeHearing Hearing, FakeOverlay Overlay, VoiceInputs Voices, Clock Clock) Make(
        CaptionsSource source = CaptionsSource.Computer, bool overlay = true, Shows? shows = null, bool withShow = false)
    {
        var settings = Settings();
        settings.CaptionsSource = source;
        settings.CaptionsWithShow = withShow;
        var hearing = new FakeHearing();
        var screen = new FakeOverlay();
        var voices = new VoiceInputs();
        var clock = new Clock();
        var captions = new CaptionsService(
            hearing, voices, settings, overlay ? [screen] : [], shows == null ? [] : [shows], new Inline(), clock,
            NullLogger<CaptionsService>.Instance, new CaptionsServiceLocalized(Strings.For<CaptionsService>()));
        return (captions, hearing, screen, voices, clock);
    }

    sealed class FakeHearing : ICaptionsHearing
    {
        public bool IsListening { get; private set; }
        public bool FromPhone { get; set; }
        public string? Problem { get; set; }
        public int Starts { get; private set; }
        public int Stops { get; private set; }

        public Task<bool> RequestAccessAsync() => Task.FromResult(true);

        public Task StartAsync()
        {
            this.Starts++;
            this.IsListening = true;
            return Task.CompletedTask;
        }

        public Task StopAsync()
        {
            this.Stops++;
            this.IsListening = false;
            return Task.CompletedTask;
        }

        /// <summary>The phone's audio ended: the recognizer finishes by itself.</summary>
        public void EndOfAudio() => this.IsListening = false;

        public void Say(string text, bool isFinal) => this.Heard?.Invoke(this, (text, isFinal));

        public event EventHandler<(string Text, bool IsFinal)>? Heard;

        public event EventHandler<string>? Failed
        {
            add { }
            remove { }
        }
    }

    sealed class FakeOverlay : ICaptionOverlay
    {
        public bool Shown { get; private set; }
        public string? Display { get; private set; }
        public int Updates { get; private set; }
        public (IReadOnlyList<string> Phrases, string Partial) Last { get; private set; } = ([], "");

        public bool IsSupported => true;

        public IReadOnlyList<CaptionDisplay> Displays => [new("main", "Built-in", true)];

        public void Show(CaptionStyle style, string? displayId)
        {
            this.Shown = true;
            this.Display = displayId;
        }

        public void Update(IReadOnlyList<string> phrases, string partial)
        {
            this.Updates++;
            this.Last = (phrases, partial);
        }

        public void Hide() => this.Shown = false;
    }

    sealed class Input(string id) : IVoiceInput
    {
        public string Id => id;
        public bool IsListening { get; set; }
        public int LetGo { get; private set; }

        public Task LetGoAsync()
        {
            this.LetGo++;
            this.IsListening = false;
            return Task.CompletedTask;
        }
    }

    sealed class Shows : ISlideShows
    {
        public PresenterShow? Current { get; private set; }
        public ShowDisplay? Screen { get; private set; }
        public OpenDeck? Open => null;

        public void Run(ShowDisplay display)
        {
            this.Current = new PresenterShow("deck", "Talk", 0, 1, 10, 0, ShowScreen.Slide, null, null, null, 1, null, TimeSpan.Zero, false);
            this.Screen = display;
            this.Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Stop()
        {
            this.Current = null;
            this.Screen = null;
            this.Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Start(int? slide = null, bool? windowed = null) { }
        public void End() { }
        public void Next() { }
        public void Previous() { }
        public void GoTo(int slide) { }
        public void SetScreen(ShowScreen screen) { }
        public void PauseTimer(bool paused) { }
        public void ResetTimer() { }

        public event EventHandler? Changed;
    }

    sealed class Clock : TimeProvider
    {
        DateTimeOffset now = Now;

        public override DateTimeOffset GetUtcNow() => this.now;

        public void Advance(TimeSpan by) => this.now += by;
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
}
