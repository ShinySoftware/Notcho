using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Speech;
using Notcho.Chips;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>The two sides of the Translation tab: what was typed, and what it is in the other language.</summary>
public enum TranslationSide
{
    Original,
    Translation
}

/// <summary>Which language the Translation tab's picker is choosing, when it shows.</summary>
public enum TranslationPicking
{
    None,
    From,
    To
}

/// <summary>
/// The Translation tab: text typed or pasted in one language, translated into another, and either side read
/// aloud in a voice for its language.
/// </summary>
/// <remarks>
/// <para>
/// MyMemory translates unless a DeepL key is saved in Settings: it needs no account or key, works the
/// source language out when asked to, and gives anonymous use a daily allowance (about 5,000 characters)
/// per network. It takes at most 500 bytes a request, so longer text goes in pieces split at sentences
/// (see <see cref="TranslationText.Chunk"/>). With a DeepL key, DeepL translates instead - better, and
/// in one request - except into or from the few languages it lacks, which still go to MyMemory.
/// With AI picked and a service set up in the Assistant, that service translates every language instead
/// (see <see cref="TranslationAi"/>).
/// </para>
/// <para>
/// Typing doesn't translate on every key: a translation starts once typing pauses (or at once, for a
/// paste or the popup's Translate button), and a newer one cancels any still on its way. The same text
/// in the same languages isn't sent again. The text goes to whichever service translates it, and nowhere
/// else; it isn't kept between launches.
/// </para>
/// <para>
/// Reading aloud is the head's text-to-speech (Shiny.Speech: AVSpeechSynthesizer on macOS, Windows'
/// speech synthesis), with the side's language as its culture so the voice speaks it. Linux has no
/// speech engine, so nothing is read aloud there and the tab offers no speak buttons.
/// </para>
/// </remarks>
[Singleton]
public sealed class TranslationService
{
    /// <summary>The most text translated at once: a few requests' worth, against a free daily allowance.</summary>
    public const int MaxLength = 2000;

    /// <summary>How long typing has to stop for before what's typed is translated.</summary>
    static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(900);
    /// <summary>How long an AI service has to answer: a model running on this computer takes far longer than a translator.</summary>
    static readonly TimeSpan AiTimeout = TimeSpan.FromSeconds(60);
    const string MyMemoryUrl = "https://api.mymemory.translated.net/get";

    readonly TranslationSettings settings;
    readonly Secrets secrets;
    readonly IEnumerable<IAiChat> chats;
    readonly IClipboardWatcher clipboard;
    readonly ClipboardService history;
    readonly TimeProvider time;
    readonly IDispatcher dispatcher;
    readonly ITextToSpeechService? speech;
    /// <summary>The speakers picked in Settings, which reading aloud goes through.</summary>
    readonly SpeechOutput speakers;
    /// <summary>The app's one listening, shared with every feature that hears: Speak joins it while it's on.</summary>
    readonly SpeechToText listener;
    /// <summary>Speak's share of the listening, while it's on.</summary>
    SpeechListening? dictating;
    /// <summary>The text before the phrase being dictated, which each new hearing of it is added to.</summary>
    string dictatedBefore = "";
    readonly ILogger logger;
    readonly TranslationServiceLocalized l;
    readonly HttpClient http = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(15) };
    /// <summary>Cancels the translation waiting on a pause in typing, or on its way, when a newer one starts.</summary>
    CancellationTokenSource? pending;
    /// <summary>What the translation showing was made from, so the same request isn't sent twice.</summary>
    string? translatedKey;
    /// <summary>Counts readings aloud, so only the latest one clears <see cref="Speaking"/> as it ends.</summary>
    int speakings;

    public TranslationService(
        TranslationSettings settings,
        Secrets secrets,
        IEnumerable<IAiChat> chats,
        IClipboardWatcher clipboard,
        ClipboardService history,
        TimeProvider time,
        IDispatcher dispatcher,
        IEnumerable<ITextToSpeechService> speech,
        SpeechToText listener,
        SpeechOutput speakers,
        ILogger<TranslationService> logger,
        Notcho.Services.TranslationServiceLocalized l)
    {
        this.speakers = speakers;
        this.l = l;
        this.listener = listener;
        // Another engine, or Whisper's model arriving: Speak shows whether it can listen.
        this.listener.Changed += (_, _) => dispatcher.Dispatch(this.Raise);
        this.settings = settings;
        this.secrets = secrets;
        this.chats = chats;
        this.clipboard = clipboard;
        this.history = history;
        this.time = time;
        this.dispatcher = dispatcher;
        this.logger = logger;
        // Not every head registers text to speech (Linux has no OS engine); then nothing is read aloud.
        this.speech = speech.FirstOrDefault();

        // A DeepL key saved or removed changes who translates: the tab says so, and translates again.
        secrets.Changed += (_, key) =>
        {
            if (key != nameof(TranslationSecrets.DeepLKey))
                return;
            this.dispatcher.Dispatch(() =>
            {
                this.Raise();
                this.TranslateNow();
            });
        };
        // So does AI turned on or off, on the tab, in Settings or on another computer.
        settings.Changed += (_, key) =>
        {
            if (key != nameof(TranslationSettings.TranslationUsesAi))
                return;
            this.dispatcher.Dispatch(() =>
            {
                this.Raise();
                this.TranslateNow();
            });
        };
    }

    /// <summary>What the tab shows changed: it's built again.</summary>
    public event EventHandler? Changed;

    /// <summary>The recognizer every speech-to-text part of Notcho shares, for the notes it shows when it can't listen.</summary>
    public SpeechToText Speech => this.listener;

    /// <summary>The text can be spoken instead of typed: there's a recognizer (the computer's own, or Whisper).</summary>
    public bool CanDictate => this.listener.IsSupported;

    /// <summary>The recognizer is listening for the text to translate.</summary>
    public bool IsDictating { get; private set; }

    /// <summary>
    /// Starts listening for the text, added after what's there, in the language translated from (or the
    /// computer's own when that's worked out from the text); or stops. Translated as it's heard, after a pause.
    /// </summary>
    public async Task ToggleDictationAsync()
    {
        if (!this.CanDictate)
            return;
        if (this.IsDictating)
        {
            this.IsDictating = false;
            this.Raise();
            await this.StopListeningAsync();
            return;
        }
        if (!this.listener.IsReady)
        {
            this.Problem = SpeechText.NeedsModel;
            this.Raise();
            return;
        }

        try
        {
            this.dictatedBefore = String.IsNullOrWhiteSpace(this.Text) ? "" : this.Text.TrimEnd() + " ";
            // Joined alongside whatever else listens; the language asked for is heard by all of them while Speak is on.
            var dictating = await this.listener.ListenAsync(new SpeechListenOptions
            {
                Culture = this.DictationCulture(),
                PreferOnDevice = true,
                SilenceTimeout = TimeSpan.FromSeconds(3)
            });
            this.dictating = dictating;
            this.IsDictating = true;
            this.Problem = null;
            _ = this.ReadDictationAsync(dictating);
        }
        catch (SpeechUnavailableException ex)
        {
            this.Problem = ex.Access != null ? this.l.AllowMicrophone : ex.Message;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't start listening for the text to translate");
            this.Problem = this.l.CouldntStartListening;
        }
        this.Raise();
    }

    async Task StopListeningAsync()
    {
        var dictating = this.dictating;
        this.dictating = null;
        if (dictating == null)
            return;
        try
        {
            // The phrase being said is heard to its end, so it's in the text.
            await dictating.StopAsync();
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't stop listening for the text to translate");
        }
    }

    /// <summary>The language to listen in: the one translated from, else the one last detected, else the computer's.</summary>
    System.Globalization.CultureInfo DictationCulture()
    {
        var language = this.From == TranslationLanguage.Auto ? this.Detected : this.From;
        if (language is not { Speech.Length: > 0 } known)
            return System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            return System.Globalization.CultureInfo.GetCultureInfo(known.Speech);
        }
        catch (System.Globalization.CultureNotFoundException)
        {
            return System.Globalization.CultureInfo.CurrentUICulture;
        }
    }

    /// <summary>What the listening hears for Speak, taken on on the main thread, until Speak leaves it.</summary>
    async Task ReadDictationAsync(SpeechListening dictating)
    {
        try
        {
            await foreach (var heard in dictating)
                this.dispatcher.Dispatch(() => this.OnDictated(dictating, heard));
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Listening for the text to translate");
        }
    }

    /// <summary>A phrase grows as it's said, then is final; the next one is added after it.</summary>
    void OnDictated(SpeechListening dictating, SpeechHeard result)
    {
        if (result.Error is { } error)
        {
            if (this.listener.IsPlatform)
                Views.Dictation.Report(error.Message);
            // A passing error the recognizer gets over by itself; one it couldn't has ended Speak's listening.
            if (result.IsFatal && ReferenceEquals(dictating, this.dictating))
            {
                this.dictating = null;
                this.IsDictating = false;
                this.Problem = VoiceNotesText.Explain(error.Message);
                this.Raise();
            }
            return;
        }
        // Its last phrase, heard as it left, still goes in; words for a Speak since started don't.
        if (this.dictating != null && !ReferenceEquals(dictating, this.dictating))
            return;
        Views.Dictation.Heard();
        var text = this.dictatedBefore + result.Text.Trim();
        if (result.IsFinal)
            this.dictatedBefore = text + " ";
        this.SetText(text);
        this.Raise();
    }

    /// <summary>The text to translate, as typed or pasted (up to <see cref="MaxLength"/>).</summary>
    public string Text { get; private set; } = "";

    /// <summary>More was typed or pasted than <see cref="MaxLength"/>; the rest was left off.</summary>
    public bool Truncated { get; private set; }

    /// <summary>The text in <see cref="To"/>; null before the first translation, or when it failed.</summary>
    public string? Translation { get; private set; }

    /// <summary>Why the last translation failed (no connection, out of allowance), until the next one works.</summary>
    public string? Problem { get; private set; }

    public bool IsTranslating { get; private set; }

    /// <summary>A translation is coming: waiting for typing to pause, or on its way.</summary>
    public bool IsBusy => this.waiting || this.IsTranslating;

    /// <summary>Waiting for typing to pause before translating.</summary>
    bool waiting;

    /// <summary>
    /// The text is being typed in the panel itself. Until it stops, the tab updates in place rather than being
    /// built again (which would take the keyboard from the box), and the panel stays open.
    /// </summary>
    public bool IsTyping { get; private set; }

    /// <summary>
    /// Typing in the panel started or stopped. Both are raised as changes: starting is ignored by everything
    /// that builds the tab, and stopping builds it again.
    /// </summary>
    public void SetTyping(bool typing)
    {
        if (this.IsTyping == typing)
            return;
        this.IsTyping = typing;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The language the text was found to be in, when <see cref="From"/> is worked out; null otherwise or before.</summary>
    public TranslationLanguage? Detected { get; private set; }

    /// <summary>The tab shows the language picker. Not kept: it opens on the text.</summary>
    public TranslationPicking Picking { get; private set; }

    /// <summary>The side being read aloud now, if any.</summary>
    public TranslationSide? Speaking { get; private set; }

    public TranslationLanguage From => TranslationLanguage.Find(this.settings.TranslationFrom) ?? TranslationLanguage.Auto;

    public TranslationLanguage To => TranslationLanguage.All.FirstOrDefault(l => l.Code == this.settings.TranslationTo) ?? TranslationLanguage.All[1];

    /// <summary>The language the original is in, as far as is known: the one picked, or the one found.</summary>
    public TranslationLanguage? OriginalLanguage => this.From == TranslationLanguage.Auto ? this.Detected : this.From;

    /// <summary>A DeepL key is saved, so DeepL translates (where it has both languages).</summary>
    public bool HasDeepLKey => this.secrets.DeepLKey != null;

    /// <summary>AI could translate here at all: the Assistant is running, with a service set up or not.</summary>
    public bool HasAi => this.chats.Any();

    /// <summary>The Assistant has a service ready to ask, so AI can be picked.</summary>
    public bool IsAiReady => this.ReadyAi != null;

    /// <summary>AI translates: it's picked, and there's a service to ask.</summary>
    public bool UsesAi => this.PickedAi != null;

    IAiChat? ReadyAi => this.chats.FirstOrDefault(c => c.IsReady);

    IAiChat? PickedAi => this.settings.TranslationUsesAi ? this.ReadyAi : null;

    /// <summary>Picks AI, or goes back to DeepL or MyMemory; what's there is translated again. Nothing without a service ready.</summary>
    public void ToggleAi()
    {
        if (this.IsAiReady)
            this.settings.TranslationUsesAi = !this.settings.TranslationUsesAi;
    }

    /// <summary>Who translates the current pair, for the tab to say where the text goes.</summary>
    public string EngineName => this.EngineFor(this.PickedAi, this.From, this.To);

    string EngineFor(IAiChat? ai, TranslationLanguage from, TranslationLanguage to)
        => ai != null ? ai.ServiceName ?? "AI" : this.UsesDeepL(from, to) ? "DeepL" : "MyMemory";

    /// <summary>This head can read text aloud. Never on Linux, which has no speech engine.</summary>
    public bool CanSpeak => this.speech != null && !OperatingSystem.IsLinux();

    bool UsesDeepL(TranslationLanguage from, TranslationLanguage to)
        => this.HasDeepLKey && to.DeepLTarget != null && from.DeepLSource != null;

    // ---------------------------------------------------------------------------------------------
    // The text
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// New text to translate, as it's typed: translated once typing pauses, or at once when
    /// <paramref name="now"/> (a paste). Typing alone doesn't rebuild the tab; the translation starting does.
    /// </summary>
    public void SetText(string? text, bool now = false)
    {
        var full = (text ?? "").Replace("\r\n", "\n");
        var clipped = full.Length > MaxLength ? full[..MaxLength] : full;
        var truncated = full.Length > MaxLength;
        if (clipped == this.Text && truncated == this.Truncated)
        {
            if (now)
                this.TranslateNow();
            return;
        }

        this.Text = clipped;
        this.Truncated = truncated;

        // Nothing left to translate: the translation goes at once, rather than after the pause.
        if (String.IsNullOrWhiteSpace(clipped))
        {
            this.pending?.Cancel();
            this.translatedKey = null;
            _ = this.StopSpeakingAsync();
            this.Show(null, null, null);
            return;
        }

        if (now)
        {
            this.TranslateNow();
            return;
        }
        // Said as soon as there's a change, so the translation side shows it's coming rather than going stale.
        this.waiting = true;
        this.Raise();
        this.Schedule(TypingPause);
    }

    /// <summary>Pastes the newest text on the clipboard and translates it at once. Nothing on it: nothing happens.</summary>
    public void Paste()
    {
        var newest = this.history.Items.MaxBy(i => i.Copied)?.Text;
        if (String.IsNullOrWhiteSpace(newest))
            return;
        this.SetText(newest, now: true);
    }

    /// <summary>Clears both sides, and stops reading aloud.</summary>
    public void Clear()
    {
        this.pending?.Cancel();
        // Dictation carries on, if it's on, but from nothing: what it heard before goes too.
        this.dictatedBefore = "";
        this.Text = "";
        this.Truncated = false;
        this.Translation = null;
        this.Problem = null;
        this.Detected = null;
        this.IsTranslating = false;
        this.waiting = false;
        this.translatedKey = null;
        _ = this.StopSpeakingAsync();
        this.Raise();
    }

    /// <summary>Puts the translation on the clipboard.</summary>
    public void CopyTranslation()
    {
        if (!String.IsNullOrEmpty(this.Translation))
            this.clipboard.SetText(this.Translation);
    }

    // ---------------------------------------------------------------------------------------------
    // Languages
    // ---------------------------------------------------------------------------------------------

    /// <summary>Opens the language picker for one side, or closes it (<see cref="TranslationPicking.None"/>).</summary>
    public void SetPicking(TranslationPicking picking)
    {
        if (this.Picking == picking)
            return;
        this.Picking = picking;
        this.Raise();
    }

    /// <summary>
    /// Picks a language for the side the picker is open for, closes the picker, and translates again.
    /// Picking the other side's language swaps the two, so they're never the same.
    /// </summary>
    public void Choose(TranslationLanguage language)
    {
        var picking = this.Picking;
        this.Picking = TranslationPicking.None;
        if (picking == TranslationPicking.From)
        {
            if (language.Code == this.To.Code)
                this.settings.TranslationTo = this.From == TranslationLanguage.Auto ? (this.Detected ?? this.To).Code : this.From.Code;
            this.settings.TranslationFrom = language.Code;
        }
        else if (picking == TranslationPicking.To && language != TranslationLanguage.Auto)
        {
            if (language.Code == this.From.Code)
                this.settings.TranslationFrom = this.To.Code;
            this.settings.TranslationTo = language.Code;
        }
        this.LanguagesChanged();
    }

    /// <summary>
    /// Swaps the languages, and the translation becomes the text to translate back. A worked-out source
    /// swaps as the language it was found to be; before anything's been found there's nothing to swap.
    /// </summary>
    public void Swap()
    {
        var from = this.OriginalLanguage;
        if (from == null || from.Code == this.To.Code)
            return;
        var to = this.To;
        this.settings.TranslationFrom = to.Code;
        this.settings.TranslationTo = from.Code;
        if (!String.IsNullOrWhiteSpace(this.Translation))
        {
            this.Text = this.Translation;
            this.Truncated = false;
        }
        this.LanguagesChanged();
    }

    void LanguagesChanged()
    {
        this.Detected = null;
        this.Translation = null;
        this.Problem = null;
        _ = this.StopSpeakingAsync();
        this.Raise();
        this.TranslateNow();
    }

    // ---------------------------------------------------------------------------------------------
    // Translating
    // ---------------------------------------------------------------------------------------------

    /// <summary>Translates what's there now, rather than after a pause.</summary>
    public void TranslateNow() => this.Schedule(TimeSpan.Zero);

    void Schedule(TimeSpan delay)
    {
        // One per keystroke: the last is cancelled and let go (its token, already handed out, still reads as cancelled).
        var old = this.pending;
        old?.Cancel();
        old?.Dispose();
        var cancel = this.pending = new CancellationTokenSource();
        _ = this.TranslateAsync(delay, cancel.Token);
    }

    /// <summary>The translation of the text as it is, in the languages as they are, once <paramref name="delay"/> has passed quietly.</summary>
    /// <returns>Nothing; what it finds goes on the service and <see cref="Changed"/> says so.</returns>
    public async Task TranslateAsync(TimeSpan delay, CancellationToken cancel)
    {
        try
        {
            if (delay > TimeSpan.Zero)
                await Task.Delay(delay, this.time, cancel).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        this.waiting = false;

        var text = this.Text;
        var from = this.From;
        var to = this.To;
        var ai = this.PickedAi;
        var engine = this.EngineFor(ai, from, to);
        var key = $"{(ai != null ? "AI " : "")}{engine}|{from.Code}|{to.Code}|{text}";

        if (String.IsNullOrWhiteSpace(text))
        {
            this.Show(null, null, null);
            return;
        }
        if (key == this.translatedKey && this.Translation != null)
        {
            // The same text as last time: nothing to fetch, and nothing coming any more.
            this.Raise();
            return;
        }
        if (from.Code == to.Code)
        {
            this.Show(null, null, this.l.PickTwoLanguages);
            return;
        }

        this.IsTranslating = true;
        this.Problem = null;
        this.Raise();

        TranslationResult? result = null;
        string? problem = null;
        try
        {
            result = await this.WithAsync(ai, engine, text, from, to, cancel).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            // A newer translation took over; it says what happens next.
            return;
        }
        catch (TranslationException ex)
        {
            problem = ex.Message;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            this.logger.LogDebug(ex, "Translation with {Engine} failed", engine);
            problem = this.l.CouldntReachFormat(engine);
        }

        if (cancel.IsCancellationRequested)
            return;
        this.translatedKey = result != null ? key : null;
        this.Show(result?.Text, from == TranslationLanguage.Auto ? TranslationLanguage.FromDetected(result?.DetectedLanguage) : null, problem);
    }

    /// <summary>The text translated by the engine given: the AI service, else DeepL where it has both languages, else MyMemory.</summary>
    /// <exception cref="TranslationException">The engine couldn't, with why.</exception>
    Task<TranslationResult> WithAsync(IAiChat? ai, string engine, string text, TranslationLanguage from, TranslationLanguage to, CancellationToken cancel)
        => ai != null ? this.AiAsync(ai, engine, text, from, to, cancel)
            : this.UsesDeepL(from, to) ? this.DeepLAsync(text, from, to, cancel)
            : this.MyMemoryAsync(text, from, to, cancel);

    /// <summary>
    /// Text translated for another feature (<see cref="ITextTranslation.TranslateAsync"/>), with the engine the tab would
    /// pick for these languages, never touching the tab's text, translation or state: null when it couldn't, or the
    /// languages are the same. At most <see cref="MaxLength"/> characters go.
    /// </summary>
    public async Task<string?> TranslateQuietlyAsync(string text, TranslationLanguage from, TranslationLanguage to, CancellationToken cancel)
    {
        var words = text.Length > MaxLength ? text[..MaxLength] : text;
        if (String.IsNullOrWhiteSpace(words) || from.Code == to.Code)
            return null;
        var ai = this.PickedAi;
        var engine = this.EngineFor(ai, from, to);
        try
        {
            var result = await this.WithAsync(ai, engine, words, from, to, cancel).ConfigureAwait(false);
            return result.Text.Length > 0 ? result.Text : null;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is TranslationException or HttpRequestException or TaskCanceledException or IOException)
        {
            this.logger.LogDebug(ex, "Translating for another feature with {Engine} failed", engine);
            return null;
        }
    }

    void Show(string? translation, TranslationLanguage? detected, string? problem)
    {
        this.waiting = false;
        this.IsTranslating = false;
        this.Translation = translation;
        this.Detected = detected;
        this.Problem = problem;
        this.Raise();
    }

    /// <summary>
    /// The Assistant's service. Each kind of client fails in its own way, so whatever it throws is said with the
    /// service's name rather than left to look like a lost connection.
    /// </summary>
    async Task<TranslationResult> AiAsync(IAiChat ai, string engine, string text, TranslationLanguage from, TranslationLanguage to, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(AiTimeout);
        TranslationResult result;
        try
        {
            result = await TranslationAi.TranslateAsync(ai, text, from, to, limit.Token).ConfigureAwait(true);
        }
        catch (Exception) when (cancel.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancel);
        }
        catch (OperationCanceledException)
        {
            throw new TranslationException(this.l.CouldntReachFormat(engine));
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Translating with the AI service failed");
            throw new TranslationException(this.l.AiCouldntTranslateFormat(engine, ex.Message));
        }
        return result.Text.Length > 0 ? result : throw new TranslationException(this.l.AiNoTranslationFormat(engine));
    }

    /// <summary>
    /// MyMemory, a piece at a time. Each piece's spaces and line breaks either side are kept out of the
    /// request and put back around its translation, so paragraphs survive. A worked-out source is worked
    /// out from the first piece and given for the rest, so every piece is read as the same language.
    /// </summary>
    async Task<TranslationResult> MyMemoryAsync(string text, TranslationLanguage from, TranslationLanguage to, CancellationToken cancel)
    {
        var translated = new StringBuilder();
        string? detected = null;
        foreach (var chunk in TranslationText.Chunk(text))
        {
            var trimmed = chunk.Trim();
            var lead = chunk[..(chunk.Length - chunk.TrimStart().Length)];
            var trail = chunk[chunk.TrimEnd().Length..];
            translated.Append(lead);
            if (trimmed.Length > 0)
            {
                var source = from == TranslationLanguage.Auto ? TranslationLanguage.FromDetected(detected)?.Code ?? from.Code : from.Code;
                var url = $"{MyMemoryUrl}?q={Uri.EscapeDataString(trimmed)}&langpair={Uri.EscapeDataString(TranslationText.MyMemoryPair(source, to.Code))}";
                using var response = await this.http.GetAsync(url, cancel).ConfigureAwait(true);
                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                    throw new TranslationException(this.l.MyMemoryQuota);
                var json = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(true);
                var piece = TranslationText.ParseMyMemory(json);
                detected ??= piece.DetectedLanguage;
                translated.Append(piece.Text);
            }
            translated.Append(trimmed.Length > 0 ? trail : "");
        }
        return new TranslationResult(translated.ToString(), detected);
    }

    /// <summary>DeepL, in one request, with the saved key.</summary>
    async Task<TranslationResult> DeepLAsync(string text, TranslationLanguage from, TranslationLanguage to, CancellationToken cancel)
    {
        var key = this.secrets.DeepLKey ?? throw new TranslationException(this.l.NoDeepLKey);
        var source = from == TranslationLanguage.Auto ? null : from.DeepLSource;
        using var request = new HttpRequestMessage(HttpMethod.Post, TranslationText.DeepLEndpoint(key))
        {
            Content = new StringContent(TranslationText.DeepLRequest(text, source, to.DeepLTarget!), Encoding.UTF8, "application/json")
        };
        request.Headers.TryAddWithoutValidation("Authorization", $"DeepL-Auth-Key {key}");
        using var response = await this.http.SendAsync(request, cancel).ConfigureAwait(true);
        if (!response.IsSuccessStatusCode)
            throw new TranslationException(TranslationText.DeepLReason(response.StatusCode));
        var json = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(true);
        return TranslationText.ParseDeepL(json);
    }

    // ---------------------------------------------------------------------------------------------
    // Reading aloud
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Reads a side aloud in its language's voice, or stops if that side is already being read. Starting
    /// one side stops the other. The original, worked out but not yet found, is read in the system's voice.
    /// </summary>
    public async Task SpeakAsync(TranslationSide side)
    {
        if (this.speech == null || !this.CanSpeak)
            return;
        if (this.Speaking == side)
        {
            await this.StopSpeakingAsync().ConfigureAwait(true);
            return;
        }

        var text = side == TranslationSide.Original ? this.Text : this.Translation;
        if (String.IsNullOrWhiteSpace(text))
            return;
        var language = side == TranslationSide.Original ? this.OriginalLanguage : this.To;

        var turn = ++this.speakings;
        this.Speaking = side;
        this.Raise();
        try
        {
            if (this.speech.IsSpeaking)
                await this.speech.StopAsync().ConfigureAwait(true);
            await this.speech.SpeakAsync(text, this.speakers.Apply(new TextToSpeechOptions
            {
                Culture = SpeechCulture(language),
                // What's typed is read as typed: brackets are words here, not stage directions.
                AnnotationHandling = SpeechAnnotationHandling.Preserve
            })).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Reading {Side} aloud failed", side);
        }
        finally
        {
            // A newer reading (or a stop) has taken over; it clears this when it ends.
            if (turn == this.speakings)
                this.dispatcher.Dispatch(() =>
                {
                    if (turn != this.speakings)
                        return;
                    this.Speaking = null;
                    this.Raise();
                });
        }
    }

    /// <summary>Stops reading aloud, if it is.</summary>
    public async Task StopSpeakingAsync()
    {
        if (this.Speaking == null)
            return;
        this.speakings++;
        this.Speaking = null;
        this.Raise();
        try
        {
            if (this.speech?.IsSpeaking == true)
                await this.speech.StopAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Stopping speech failed");
        }
    }

    /// <summary>The culture a language is read aloud in; null (the system's voice) when it's unknown or this computer has no such culture.</summary>
    static CultureInfo? SpeechCulture(TranslationLanguage? language)
    {
        if (language == null || language.Speech.Length == 0)
            return null;
        try
        {
            return CultureInfo.GetCultureInfo(language.Speech);
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    void Raise() => this.Changed?.Invoke(this, EventArgs.Empty);
}
