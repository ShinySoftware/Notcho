using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// Live captions, part of Presentation: the words wrapped and trimmed to the lines shown, where the region and the box sit for each place, a
/// partial replacing the phrase being said and a final committing it, the style from Settings, and the captions taking
/// turns with the microphone and a phone, all with fakes: never a microphone or a window.
/// </summary>
public sealed class PresentationCaptionsTests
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

        var style = settings.CaptionsStyle;

        Assert.Equal(0xFFFFE135u, style.Text);
        Assert.Equal(0x800B1F4Bu, style.Background);
        Assert.Equal(CaptionPosition.TopRight, style.Position);
        Assert.Equal(CaptionsLook.MostLines, style.MaxLines);

        settings.CaptionsBackgroundOn = false;
        Assert.False(settings.CaptionsStyle.HasBackground);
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
        Assert.Contains(nameof(DesktopSettings.CaptionsDisplay), settings.MachineKeys);
        Assert.Contains(nameof(DesktopSettings.CaptionsPosition), settings.MachineKeys);
        Assert.Contains(nameof(DesktopSettings.CaptionsMargin), settings.MachineKeys);
        Assert.Contains(nameof(DesktopSettings.CaptionsSource), settings.MachineKeys);
        Assert.DoesNotContain(nameof(DesktopSettings.CaptionsSize), settings.MachineKeys);
    }

    [Theory]
    [InlineData("#FF112233", 0xFF112233u)]
    [InlineData("#112233", 0xFF112233u)]
    [InlineData("nonsense", 0xFFFFFFFFu)]
    public void Colours_ReadAsArgb(string hex, uint argb) => Assert.Equal(argb, CaptionsLook.Argb(hex, 0xFFFFFFFF));

    [Fact]
    public async Task TurningOn_ShowsTheOverlay_AndJoinsTheListening()
    {
        var c = Make();

        await c.Captions.TurnOnAsync(CaptionsFrom.Person);

        Assert.True(c.Captions.IsOn);
        Assert.True(c.Overlay.Shown);
        Assert.True(c.Recognizer.IsListening);
        Assert.True(c.Captions.IsHearing);
        Assert.Equal(1, c.Listeners.Count);
        Assert.Equal(TimeSpan.FromSeconds(1.2), c.Recognizer.Options?.SilenceTimeout);
    }

    [Fact]
    public async Task Words_GoToTheOverlay_APartialInPlace_AFinalCommitted()
    {
        var c = Make();
        await c.Captions.TurnOnAsync(CaptionsFrom.Person);

        c.Recognizer.Say("good mor", false);
        await WaitFor(() => c.Overlay.Last.Partial == "good mor");
        Assert.Empty(c.Overlay.Last.Phrases);

        c.Recognizer.Say("Good morning.", true);
        await WaitFor(() => c.Overlay.Last.Phrases.Count == 1);
        Assert.Equal(["Good morning."], c.Overlay.Last.Phrases);
        Assert.Equal("", c.Overlay.Last.Partial);
        Assert.Equal("Good morning.", c.Captions.Latest);
    }

    [Fact]
    public async Task APhraseSaidToItsEnd_IsToldWithItsWords_ForTheAudiencesPhones()
    {
        var c = Make();
        var said = new List<string>();
        c.Captions.PhraseSaid += (_, phrase) => said.Add(phrase);
        await c.Captions.TurnOnAsync(CaptionsFrom.Person);

        c.Recognizer.Say("good mor", false);
        await WaitFor(() => c.Captions.Partial == "good mor");
        Assert.Empty(said);
        c.Recognizer.Say("Good morning.", true);
        await WaitFor(() => said.Count == 1);
        Assert.Equal(["Good morning."], said);
        Assert.Equal("", c.Captions.Partial);
    }

    [Fact]
    public async Task WhatsSaidToDictationAndTheAssistant_IsCaptionedToo()
    {
        var c = Make();
        await c.Captions.TurnOnAsync(CaptionsFrom.Person);

        // Dictation's key, then the Assistant's: they take turns with each other, never with captions.
        var dictation = new Input("dictation", c.Listeners);
        var assistant = new Input("assistant", c.Listeners);
        await dictation.PressAsync(c.Voices);
        c.Recognizer.Say("Dear team,", true);
        await assistant.PressAsync(c.Voices);
        c.Recognizer.Say("What's the weather?", true);
        await WaitFor(() => c.Overlay.Last.Phrases.Count == 2);

        Assert.Equal(1, dictation.LetGo);
        Assert.False(dictation.IsListening);
        Assert.True(assistant.IsListening);
        Assert.True(c.Captions.IsHearing);
        Assert.Equal(["Dear team,", "What's the weather?"], c.Overlay.Last.Phrases);
        // One microphone all along.
        Assert.Equal(1, c.Recognizer.Starts);

        await assistant.LetGoAsync();
        Assert.True(c.Captions.IsHearing);
        Assert.True(c.Recognizer.IsListening);
    }

    [Fact]
    public async Task APhone_TurnsCaptionsOn_AndIsLetGoOfWhenItStops()
    {
        var c = Make(source: CaptionsSource.Phone);
        var input = (IVoiceInput)c.Captions;
        Assert.True(input.CanStartRemotely);
        Assert.Null(input.RemoteProblem);
        Assert.Equal("captions", input.Id);

        await input.StartRemotelyAsync();

        Assert.True(c.Captions.IsOn);
        Assert.True(c.Overlay.Shown);
        Assert.True(c.Captions.FromPhone);
        Assert.True(input.IsListening);
        Assert.True(c.Captions.IsHearing);

        // The phone's audio ends: with a phone as the source, captions leave the listening (and wait for the next).
        c.Recognizer.FinalOnStop = "The last words.";
        await input.StopRemotelyAsync();
        await WaitFor(() => !input.IsListening && !c.Captions.IsHearing && !c.Listeners.IsListening);

        Assert.False(c.Captions.FromPhone);
        Assert.True(c.Captions.IsOn);
        Assert.Equal(1, c.Recognizer.Starts);
        Assert.Equal(["The last words."], c.Overlay.Last.Phrases);
    }

    [Fact]
    public async Task APhoneWhileHearingTheComputer_IsHeardAlongside_AndCaptionsCarryOn()
    {
        var c = Make();
        await c.Captions.TurnOnAsync(CaptionsFrom.Person);
        var input = (IVoiceInput)c.Captions;

        await input.StartRemotelyAsync();
        Assert.True(input.IsListening);
        Assert.Equal(1, c.Recognizer.Starts);

        await input.StopRemotelyAsync();
        await WaitFor(() => !input.IsListening);

        // The phone is let go of; captions go on hearing (the listening goes back to the computer underneath).
        Assert.True(c.Captions.IsHearing);
        Assert.True(c.Recognizer.IsListening);
    }

    [Fact]
    public async Task WithAPhoneAsTheSource_TurningOnWaitsForIt()
    {
        var c = Make(source: CaptionsSource.Phone);

        await c.Captions.TurnOnAsync(CaptionsFrom.Person);
        c.Clock.Advance(TimeSpan.FromSeconds(5));
        await c.Captions.TickAsync();

        Assert.True(c.Overlay.Shown);
        Assert.True(c.Captions.IsWaiting);
        Assert.Equal(0, c.Recognizer.Starts);
    }

    [Fact]
    public async Task AProblem_IsSaid_AndTriedAgainLater()
    {
        var c = Make();
        c.Ears.Unavailable = new SpeechUnavailableException("No model");

        await c.Captions.TurnOnAsync(CaptionsFrom.Person);
        Assert.Equal("No model", c.Captions.Problem);
        Assert.False(c.Recognizer.IsListening);

        c.Ears.Unavailable = null;
        c.Clock.Advance(TimeSpan.FromSeconds(1));
        await c.Captions.TickAsync();
        Assert.False(c.Recognizer.IsListening);

        c.Clock.Advance(CaptionsService.RetryAfter);
        await c.Captions.TickAsync();
        Assert.True(c.Recognizer.IsListening);
        Assert.Null(c.Captions.Problem);
    }

    [Fact]
    public async Task StatusChanged_GoesOnlyWhenWhatsShownChanges()
    {
        var c = Make();
        var changes = 0;
        c.Captions.StatusChanged += (_, _) => changes++;
        c.Ears.Unavailable = new SpeechUnavailableException("No model");

        await c.Captions.TurnOnAsync(CaptionsFrom.Person);
        Assert.Equal("No model", c.Captions.Status);
        var afterOn = changes;
        Assert.True(afterOn > 0);

        // Tried again and failing the same way: the tab and Settings aren't built again for it.
        c.Clock.Advance(CaptionsService.RetryAfter);
        await c.Captions.TickAsync();
        Assert.Equal(afterOn, changes);

        c.Ears.Unavailable = null;
        c.Clock.Advance(CaptionsService.RetryAfter);
        await c.Captions.TickAsync();
        Assert.True(changes > afterOn);
        Assert.NotEqual("No model", c.Captions.Status);
    }

    [Fact]
    public async Task OnlyTheCaptionsOwnSettings_LayTheOverlayOutAgain()
    {
        var c = Make();
        c.Captions.Start();
        await c.Captions.TurnOnAsync(CaptionsFrom.Person);
        var showings = c.Overlay.Showings;

        // Presentation's other settings share the document: nothing to the captions.
        c.Settings.PresentHideIcons = !c.Settings.PresentHideIcons;
        Assert.Equal(showings, c.Overlay.Showings);

        c.Settings.CaptionsSize = 60;
        Assert.Equal(showings + 1, c.Overlay.Showings);
    }

    [Fact]
    public void APhone_FindsCaptionsByTheirId_AfterThePushToTalkInputs()
    {
        var input = (IVoiceInput)Make().Captions;

        Assert.Equal("captions", input.Id);
        Assert.True(input.RemoteOrder > 0);
    }

    [Fact]
    public async Task NotAllowed_AsksForTheMicrophone()
    {
        var c = Make();
        c.Ears.Access = Shiny.AccessState.Denied;

        await c.Captions.TurnOnAsync(CaptionsFrom.Person);

        Assert.NotNull(c.Captions.Problem);
        Assert.True(c.Captions.IsWaiting);
    }

    [Fact]
    public async Task ListeningThatEndsUnderCaptions_IsSaid_AndJoinedAgainLater()
    {
        var c = Make();
        await c.Captions.TurnOnAsync(CaptionsFrom.Person);

        // A recognizer that keeps stopping as it starts: the listening gives up for everyone.
        for (var i = 0; i < SpeechListeners.MostQuickEnds; i++)
        {
            await WaitFor(() => c.Recognizer.IsListening);
            c.Recognizer.Die("Siri and Dictation are off");
            await Task.Delay(60);
        }
        await WaitFor(() => !c.Captions.IsHearing);
        Assert.NotNull(c.Captions.Problem);
        Assert.True(c.Captions.IsOn);

        c.Clock.Advance(CaptionsService.RetryAfter);
        await c.Captions.TickAsync();
        Assert.True(c.Captions.IsHearing);
        Assert.Null(c.Captions.Problem);
    }

    [Fact]
    public async Task TurningOff_StopsListening_AndTakesTheOverlayAway()
    {
        var c = Make();
        await c.Captions.TurnOnAsync(CaptionsFrom.Person);
        c.Recognizer.Say("some words", true);
        await WaitFor(() => c.Captions.Latest.Length > 0);

        await c.Captions.ToggleAsync();

        Assert.False(c.Captions.IsOn);
        Assert.False(c.Overlay.Shown);
        Assert.False(c.Recognizer.IsListening);
        Assert.False(c.Listeners.IsListening);
        Assert.Equal("", c.Captions.Latest);
    }

    [Fact]
    public void WithoutAnOverlay_APhoneIsToldWhy()
    {
        var captions = Make(overlay: false).Captions;
        var input = (IVoiceInput)captions;

        Assert.False(captions.IsSupported);
        Assert.False(input.CanStartRemotely);
        Assert.NotNull(input.RemoteProblem);
    }

    [Fact]
    public async Task ASlideShow_TurnsCaptionsOnAndOff_OnItsDisplay()
    {
        var shows = new Shows();
        var made = Make(shows: shows, withShow: true);
        var captions = made.Captions;
        var overlay = made.Overlay;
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
        var made = Make(shows: shows, withShow: true);
        var captions = made.Captions;
        var overlay = made.Overlay;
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

    static readonly Deck.DeckKey CaptionsKey = new() { Id = "k", ActionId = PresentationDeckActions.CaptionsId };

    [Fact]
    public async Task TheButton_ShowsAndHidesCaptions_LitWhileTheyreUp()
    {
        var c = Make(source: CaptionsSource.Phone);
        var action = PresentationDeckActions.Captions(c.Captions, new PresentationDeckActionsLocalized(Strings.For<PresentationDeckActions>()));
        Assert.Equal("presentation.captions", action.Id);
        Assert.True(action.IsAvailable);
        Assert.Equal("captions.bubble", action.Button(CaptionsKey)?.Symbol);
        Assert.False(action.State(CaptionsKey).IsActive);

        await action.Run(CaptionsKey, TestContext.Current.CancellationToken);
        await WaitFor(() => c.Captions.IsOn);
        Assert.True(c.Overlay.Shown);
        Assert.True(action.State(CaptionsKey).IsActive);

        await action.Run(CaptionsKey, TestContext.Current.CancellationToken);
        await WaitFor(() => !c.Captions.IsOn);
        Assert.False(c.Overlay.Shown);
        Assert.False(action.State(CaptionsKey).IsActive);
    }

    [Fact]
    public void TheButton_IsntOffered_WhereCaptionsCantShow()
    {
        var c = Make(overlay: false);
        var action = PresentationDeckActions.Captions(c.Captions, new PresentationDeckActionsLocalized(Strings.For<PresentationDeckActions>()));

        Assert.False(action.IsAvailable);
    }

    static DesktopSettings Settings()
    {
        var settings = new DesktopSettings();
        settings.Bind(new DrawTests.MemorySettings());
        return settings;
    }

    /// <summary>Captions over the real shared listening, its recognizer a fake.</summary>
    sealed record Made(CaptionsService Captions, FakeRecognizer Recognizer, FakeEars Ears, SpeechListeners Listeners, FakeOverlay Overlay, VoiceInputs Voices, Clock Clock, DesktopSettings Settings);

    static Made Make(CaptionsSource source = CaptionsSource.Computer, bool overlay = true, Shows? shows = null, bool withShow = false)
    {
        var settings = Settings();
        settings.CaptionsSource = source;
        settings.CaptionsWithShow = withShow;
        var recognizer = new FakeRecognizer();
        var ears = new FakeEars(new SpeechEar(recognizer));
        var listeners = FakeSpeech.Listeners(ears);
        var screen = new FakeOverlay();
        var clock = new Clock();
        var captions = new CaptionsService(
            new Hearing(listeners), settings, overlay ? [screen] : [], shows == null ? [] : [shows], new Inline(), clock,
            NullLogger<CaptionsService>.Instance, new CaptionsServiceLocalized(Strings.For<CaptionsService>()));
        return new Made(captions, recognizer, ears, listeners, screen, new VoiceInputs(), clock, settings);
    }

    /// <summary>Captions' ears as the chip has them, over the test's listening.</summary>
    sealed class Hearing(SpeechListeners listeners) : ICaptionsHearing
    {
        public Task<SpeechListening> ListenAsync()
            => listeners.ListenAsync(new SpeechListenOptions { PreferOnDevice = true, SilenceTimeout = TimeSpan.FromSeconds(1.2) });
    }

    sealed class FakeOverlay : ICaptionOverlay
    {
        public bool Shown { get; private set; }
        public string? Display { get; private set; }
        public int Updates { get; private set; }
        public int Showings { get; private set; }
        public (IReadOnlyList<string> Phrases, string Partial) Last { get; private set; } = ([], "");

        public bool IsSupported => true;

        public IReadOnlyList<CaptionDisplay> Displays => [new("main", "Built-in", true)];

        public void Show(CaptionStyle style, string? displayId)
        {
            this.Shown = true;
            this.Display = displayId;
            this.Showings++;
        }

        public void Update(IReadOnlyList<string> phrases, string partial)
        {
            this.Updates++;
            this.Last = (phrases, partial);
        }

        public void Hide() => this.Shown = false;
    }

    /// <summary>A push-to-talk input (Dictation, the Assistant's voice): its key takes its turn, then it joins the listening.</summary>
    sealed class Input(string id, SpeechListeners listeners) : IVoiceInput
    {
        SpeechListening? listening;

        public string Id => id;
        public bool IsListening => this.listening?.IsListening == true;
        public int LetGo { get; private set; }

        public async Task PressAsync(VoiceInputs voices)
        {
            await voices.TakeAsync(this);
            this.listening = await listeners.ListenAsync();
        }

        public async Task LetGoAsync()
        {
            this.LetGo++;
            if (this.listening is { } joined)
                await joined.StopAsync();
            this.listening = null;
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
