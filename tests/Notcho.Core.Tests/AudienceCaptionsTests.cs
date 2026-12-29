using System.Text.Json;
using Notcho.Chips;
using Notcho.Services;
using Shiny.Net.HttpServer.Testing;

namespace Notcho.Core.Tests;

/// <summary>
/// Live captions on the audience's phones (<see cref="AudienceCaptions"/>): each phrase translated once a language however
/// many phones read it, only into languages asked for lately and only so many at once, the phrase being said only as
/// spoken, and nothing kept once they're off; and the audience server's captions routes, apart from the state.
/// </summary>
public class AudienceCaptionsTests
{
    /// <summary>A translator that says what it was asked, and answers when told (or at once).</summary>
    sealed class FakeTranslator : ITextTranslation
    {
        public List<(string Text, string To)> Asked { get; } = [];

        public bool Hold { get; set; }

        public bool Fail { get; set; }

        readonly List<(TaskCompletionSource<string?> Done, string Text, string To)> held = [];

        public string TabId => "Translation";

        public IReadOnlyList<TextLanguage> Languages { get; } =
            [new("en", "English"), new("fr", "Français"), new("es", "Español"), new("de", "Deutsch"), new("it", "Italiano"), new("ja", "日本語"), new("ko", "한국어")];

        public void Translate(string text)
        {
        }

        public Task<string?> TranslateAsync(string text, string? fromCode, string toCode, CancellationToken cancellationToken = default)
        {
            lock (this.Asked)
                this.Asked.Add((text, toCode));
            if (this.Fail)
                return Task.FromResult<string?>(null);
            if (!this.Hold)
                return Task.FromResult<string?>($"[{toCode}] {text}");
            var done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (this.held)
                this.held.Add((done, text, toCode));
            return done.Task;
        }

        public void Release()
        {
            List<(TaskCompletionSource<string?> Done, string Text, string To)> all;
            lock (this.held)
            {
                all = [.. this.held];
                this.held.Clear();
            }
            foreach (var (done, text, to) in all)
                done.TrySetResult($"[{to}] {text}");
        }
    }

    sealed class Clock : TimeProvider
    {
        DateTimeOffset now = new(2026, 12, 29, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => this.now;

        public void Advance(TimeSpan by) => this.now += by;
    }

    static (AudienceCaptions Captions, FakeTranslator Translator, Clock Clock) Make()
    {
        var translator = new FakeTranslator();
        var clock = new Clock();
        var captions = new AudienceCaptions(clock, [translator]);
        captions.SetOn(true);
        return (captions, translator, clock);
    }

    static async Task WaitFor(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++)
            await Task.Delay(10);
        Assert.True(done());
    }

    [Fact]
    public void AsSpoken_APhoneSeesThePhrasesAndThePhraseBeingSaid()
    {
        var (captions, translator, _) = Make();
        captions.Said("Good morning.");
        captions.Hear("Today we");

        var view = captions.View(1, null);
        Assert.True(view.On);
        Assert.Null(view.Language);
        Assert.Equal(["Good morning."], view.Lines.Select(l => l.Text));
        Assert.Equal("Today we", view.Partial);
        Assert.True(view.Speaking);
        // Nobody asked for a language: nothing was sent to be translated.
        Assert.Empty(translator.Asked);
    }

    [Fact]
    public async Task EachPhraseIsTranslatedOnceALanguage_HoweverManyPhonesReadIt()
    {
        var (captions, translator, _) = Make();
        captions.Said("Good morning.");
        // The first phone to ask for French has what's showing translated, once.
        foreach (var _ in Enumerable.Range(0, 50))
            captions.View(1, "fr");
        await WaitFor(() => captions.View(1, "fr").Lines.Count == 1);
        Assert.Equal("[fr] Good morning.", captions.View(1, "fr").Lines.Single().Text);
        Assert.True(captions.View(1, "fr").Lines.Single().Translated);

        captions.Said("Let's begin.");
        foreach (var _ in Enumerable.Range(0, 50))
            captions.View(1, "fr");
        await WaitFor(() => captions.View(1, "fr").Lines.Count == 2);
        Assert.Equal(2, translator.Asked.Count(a => a.To == "fr"));
        // Spanish, never asked for, was never translated into.
        Assert.DoesNotContain(translator.Asked, a => a.To == "es");
    }

    [Fact]
    public async Task ATranslatedPhone_NeverSeesThePhraseBeingSaid_AndLinesComeInOrder()
    {
        var (captions, translator, _) = Make();
        captions.View(1, "de");
        translator.Hold = true;
        captions.Said("One.");
        captions.Said("Two.");
        captions.Hear("thr");

        var waiting = captions.View(1, "de");
        Assert.Empty(waiting.Lines);
        Assert.Equal("", waiting.Partial);
        Assert.True(waiting.Speaking);

        translator.Release();
        await WaitFor(() => captions.View(1, "de").Lines.Count == 2);
        Assert.Equal(["[de] One.", "[de] Two."], captions.View(1, "de").Lines.Select(l => l.Text));
        Assert.Equal("thr", captions.View(1, null).Partial);
    }

    [Fact]
    public async Task APhraseThatCantBeTranslated_ShowsAsSpoken()
    {
        var (captions, translator, _) = Make();
        translator.Fail = true;
        captions.View(1, "it");
        captions.Said("Ciao.");
        await WaitFor(() => captions.View(1, "it").Lines.Count == 1);
        var line = captions.View(1, "it").Lines.Single();
        Assert.Equal("Ciao.", line.Text);
        Assert.False(line.Translated);
    }

    [Fact]
    public async Task OnlySoManyLanguagesAtOnce_AndOnesNobodyReadsLapse()
    {
        var (captions, translator, clock) = Make();
        var codes = new[] { "en", "fr", "es", "de", "it" };
        foreach (var code in codes)
            Assert.Equal(code, captions.View(1, code).Language);
        var crowded = captions.View(1, "ja");
        Assert.Null(crowded.Language);
        Assert.True(crowded.Crowded);

        captions.Said("Hello.");
        await WaitFor(() => translator.Asked.Count == AudienceCaptions.MaxLanguages);
        Assert.DoesNotContain(translator.Asked, a => a.To == "ja");

        // Nobody reads the others for a while; Japanese keeps being asked for, and then there's room for Korean.
        clock.Advance(AudienceCaptions.LanguageLapse / 2);
        captions.View(1, "fr");
        clock.Advance(AudienceCaptions.LanguageLapse / 2 + TimeSpan.FromSeconds(1));
        Assert.Equal("ko", captions.View(1, "ko").Language);
        Assert.Equal("fr", captions.View(1, "fr").Language);
        captions.Said("Again.");
        await WaitFor(() => translator.Asked.Any(a => a.Text == "Again." && a.To == "ko"));
        Assert.DoesNotContain(translator.Asked, a => a.Text == "Again." && a.To == "en");
    }

    [Fact]
    public async Task TheSameWordsAgain_AreNotSentAgain()
    {
        var (captions, translator, _) = Make();
        captions.View(1, "es");
        captions.Said("Thank you.");
        await WaitFor(() => captions.View(1, "es").Lines.Count == 1);
        captions.Said("Thank you.");
        Assert.Equal(2, captions.View(1, "es").Lines.Count);
        Assert.Single(translator.Asked);
    }

    [Fact]
    public async Task NothingIsKeptOnceTheyreOff_NotEvenATranslationOnItsWay()
    {
        var (captions, translator, _) = Make();
        captions.View(1, "fr");
        translator.Hold = true;
        captions.Said("Secret plans.");
        captions.Hear("more");

        captions.SetOn(false);
        Assert.False(captions.View(1, "fr").On);
        Assert.Empty(captions.View(1, null).Lines);
        translator.Release();
        await Task.Delay(50);

        captions.SetOn(true);
        var again = captions.View(1, null);
        Assert.Empty(again.Lines);
        Assert.Equal("", again.Partial);
        // While off, nothing's taken at all.
        captions.SetOn(false);
        captions.Said("Not kept.");
        captions.SetOn(true);
        Assert.Empty(captions.View(1, null).Lines);
    }

    [Fact]
    public void WithoutATranslator_ThereAreNoLanguages_AndEveryoneSeesTheWordsAsSpoken()
    {
        var captions = new AudienceCaptions(new Clock(), []);
        captions.SetOn(true);
        captions.Said("Bonjour.");
        Assert.Empty(captions.Languages);
        var view = captions.View(1, "fr");
        Assert.Null(view.Language);
        Assert.False(view.Crowded);
        Assert.Equal("Bonjour.", view.Lines.Single().Text);
    }

    [Fact]
    public void APhraseThatRunsOn_IsCutFromItsStart()
    {
        var (captions, _, _) = Make();
        captions.Hear(new string('a', AudienceCaptions.MaxPartial * 2));
        Assert.True(captions.View(1, null).Partial.Length <= AudienceCaptions.MaxPartial + 1);
    }

    // ---------------------------------------------------------------------------------------------
    // The server
    // ---------------------------------------------------------------------------------------------

    sealed class NoShow : IAudienceShow
    {
        public AudienceSlide? Now() => null;

        public Task<byte[]?> PictureAsync(string deck, int slide, CancellationToken ct) => Task.FromResult<byte[]?>(null);

        public event EventHandler? Changed
        {
            add { }
            remove { }
        }
    }

    static async Task<JsonElement> Json(HttpResponseMessage response) => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    [Fact]
    public async Task ThePhonesFollowTheCaptionsOnTheirOwn_NeverMovingTheState()
    {
        var clock = new Clock();
        var room = new AudienceRoom(clock);
        room.SetAddress("http://192.168.1.2:47920/");
        var translator = new FakeTranslator();
        var captions = new AudienceCaptions(clock, [translator]);
        var server = new AudienceServer(room, new NoShow(), new AudiencePage(new AudiencePageLocalized(Strings.For<AudiencePage>())), captions: captions)
        {
            CaptionsEvery = TimeSpan.FromMilliseconds(50)
        };
        await using var app = TestHttpServer.Create(server.Configure);

        Assert.False(server.State(null).Captions);
        captions.SetOn(true);
        Assert.True(server.State(null).Captions);
        var stateVersion = server.Version;

        var languages = await Json(await app.Client.GetAsync("/api/languages"));
        Assert.Contains(languages.GetProperty("languages").EnumerateArray(), l => l.GetProperty("code").GetString() == "fr" && l.GetProperty("name").GetString() == "Français");

        await Task.Delay(100);
        var first = await Json(await app.Client.GetAsync("/api/captions?lang=fr"));
        var version = first.GetProperty("version").GetInt64();
        Assert.True(first.GetProperty("on").GetBoolean());
        Assert.Equal("fr", first.GetProperty("language").GetString());

        var waiting = app.Client.GetAsync($"/api/captions?since={version}&lang=fr");
        await Task.Delay(100);
        Assert.False(waiting.IsCompleted);
        // Words growing many times a second are gathered up; the phone gets the latest once the translation's in.
        foreach (var words in new[] { "Bon", "Bonjour à", "Bonjour à tous" })
            captions.Hear(words);
        captions.Said("Bonjour à tous.");
        var answered = await Json(await waiting.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(answered.GetProperty("version").GetInt64() > version);
        Assert.Equal("", answered.GetProperty("partial").GetString());
        await Task.Delay(150);
        var translated = await Json(await app.Client.GetAsync("/api/captions?lang=fr"));
        Assert.Equal("[fr] Bonjour à tous.", translated.GetProperty("lines")[0].GetProperty("text").GetString());
        var spoken = await Json(await app.Client.GetAsync("/api/captions?lang=xx"));
        Assert.Equal(JsonValueKind.Null, spoken.GetProperty("language").ValueKind);
        Assert.Equal("Bonjour à tous.", spoken.GetProperty("lines")[0].GetProperty("text").GetString());

        Assert.Equal(stateVersion, server.Version);
        captions.SetOn(false);
        Assert.True(server.Version > stateVersion);
        var off = await Json(await app.Client.GetAsync("/api/captions"));
        Assert.False(off.GetProperty("on").GetBoolean());
        Assert.Empty(off.GetProperty("lines").EnumerateArray());
    }

    [Fact]
    public void EveryLanguageOffered_HasANameOfItsOwn()
    {
        var names = TranslationLanguage.All.Select(l => l.Native).ToList();
        Assert.All(names, n => Assert.False(String.IsNullOrWhiteSpace(n)));
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.Equal("Français", TranslationLanguage.All.Single(l => l.Code == "fr").Native);
    }
}
