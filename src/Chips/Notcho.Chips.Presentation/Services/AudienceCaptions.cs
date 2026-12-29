using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// Live captions as the audience's phones show them, each in its own language: the last few phrases said and the one
/// being said now, with each phrase translated once into each language the phones have asked for lately. Fed by
/// <see cref="AudienceService"/> while captions are up, the audience view is on and Settings lets the phones have them;
/// read by the audience server for each phone's <c>/api/captions</c>.
/// </summary>
/// <remarks>
/// <para>
/// A crowd costs no more than one translation a phrase a language: each phrase is sent to <see cref="ITextTranslation"/>
/// once for each language asked for within <see cref="LanguageLapse"/>, at most <see cref="MaxLanguages"/> at once
/// (a phone asking for another past those gets the words as spoken, and is told why), and the same words in the same
/// language are taken from a small cache rather than sent again. A language a phone picks mid-talk has the phrases already
/// showing translated too, once.
/// </para>
/// <para>
/// The phrase being said is shown only as spoken: to a phone reading another language it would be the wrong language
/// mixed into its own, changing many times a second, and translating it would cost a request for every word. A translated
/// phone is told someone's speaking instead, and the phrase arrives in its language once it's said.
/// </para>
/// <para>
/// Nothing is kept once they're off (<see cref="SetOn"/> false): the phrases, the phrase being said, their translations
/// and the cache go, and a translation still on its way is dropped when it comes. Safe on any thread.
/// </para>
/// </remarks>
[Singleton(AsSelf = true)]
sealed class AudienceCaptions
{
    /// <summary>The phrases a phone is sent: what fits a phone's card, newest last.</summary>
    public const int KeptPhrases = 6;

    /// <summary>The most languages translated into at once.</summary>
    public const int MaxLanguages = 5;

    /// <summary>The most translations remembered, by their words and language.</summary>
    public const int CacheSize = 256;

    /// <summary>The longest phrase being said a phone is sent, from its end: a phrase that runs on and on is cut.</summary>
    public const int MaxPartial = 300;

    /// <summary>A language nobody's asked for in this long isn't translated into any more.</summary>
    public static readonly TimeSpan LanguageLapse = TimeSpan.FromMinutes(2);

    /// <summary>The longest one translation may take before the phrase is shown as spoken.</summary>
    public static readonly TimeSpan TranslationTimeout = TimeSpan.FromSeconds(20);

    readonly Lock gate = new();
    readonly TimeProvider time;
    readonly ITextTranslation? translator;
    readonly ILogger logger;
    readonly HashSet<string> offered;
    readonly List<Phrase> phrases = [];
    /// <summary>Each language asked for, by its code, and when it last was.</summary>
    readonly Dictionary<string, DateTimeOffset> asked = new(StringComparer.Ordinal);
    readonly Dictionary<(string Language, string Text), string> cache = [];
    readonly Queue<(string Language, string Text)> cached = new();
    CancellationTokenSource cancel = new();
    string partial = "";
    long nextPhrase = 1;
    bool on;

    public AudienceCaptions(TimeProvider time, IEnumerable<ITextTranslation> translators, ILogger<AudienceCaptions>? logger = null)
    {
        this.time = time;
        this.translator = translators.FirstOrDefault();
        this.logger = logger ?? (ILogger)NullLogger.Instance;
        this.Languages = this.translator?.Languages ?? [];
        this.offered = this.Languages.Select(l => l.Code).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The languages a phone may pick, each by its own name; none without a translator, and phones see the words as spoken.</summary>
    public IReadOnlyList<TextLanguage> Languages { get; }

    /// <summary>The phones are shown captions now.</summary>
    public bool IsOn
    {
        get
        {
            lock (this.gate)
                return this.on;
        }
    }

    /// <summary>On or off. Any thread.</summary>
    public event EventHandler? Changed;

    /// <summary>The words, or a translation of them, changed: the phones' captions are sent again. Any thread.</summary>
    public event EventHandler? Updated;

    /// <summary>Shown to the phones, or not; off, every word and translation goes.</summary>
    public void SetOn(bool value)
    {
        CancellationTokenSource? stop = null;
        lock (this.gate)
        {
            if (this.on == value)
                return;
            this.on = value;
            if (!value)
            {
                this.phrases.Clear();
                this.partial = "";
                this.asked.Clear();
                this.cache.Clear();
                this.cached.Clear();
                stop = this.cancel;
                this.cancel = new CancellationTokenSource();
            }
        }
        // Cancelled, not disposed: a translation on its way still holds its token, and finds it cancelled when it's back.
        stop?.Cancel();
        this.Changed?.Invoke(this, EventArgs.Empty);
        this.Updated?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The phrase being said now, as it grows; empty between phrases.</summary>
    public void Hear(string? words)
    {
        var now = (words ?? "").Trim();
        if (now.Length > MaxPartial)
            now = "…" + now[^MaxPartial..].TrimStart();
        lock (this.gate)
        {
            if (!this.on || now == this.partial)
                return;
            this.partial = now;
        }
        this.Updated?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A phrase said to its end: shown at once as spoken, and translated into every language asked for lately.</summary>
    public void Said(string? words)
    {
        var text = (words ?? "").Trim();
        if (text.Length == 0)
            return;
        List<(Phrase Phrase, string Language)> work;
        CancellationToken token;
        lock (this.gate)
        {
            if (!this.on)
                return;
            this.partial = "";
            var phrase = new Phrase(this.nextPhrase++, text);
            this.phrases.Add(phrase);
            if (this.phrases.Count > KeptPhrases)
                this.phrases.RemoveRange(0, this.phrases.Count - KeptPhrases);
            work = this.Wanted(this.time.GetUtcNow()).Where(language => this.Begin(phrase, language)).Select(language => (phrase, language)).ToList();
            token = this.cancel.Token;
        }
        this.Run(work, token);
        this.Updated?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// What a phone is sent: its language's (when it asked for one that's offered and there's room for it), else as
    /// spoken. Asking counts as asking: a language goes on being translated into while phones ask for it.
    /// </summary>
    /// <param name="version">The version the server tells the page.</param>
    public AudienceCaptionsWire View(long version, string? language)
    {
        var wanted = language is { Length: > 0 and <= 16 } code && this.offered.Contains(code) ? code : null;
        List<(Phrase Phrase, string Language)> work = [];
        CancellationToken token;
        AudienceCaptionsWire view;
        lock (this.gate)
        {
            token = this.cancel.Token;
            if (!this.on)
                return new AudienceCaptionsWire(version, false, null, false, [], "", false);
            var serving = wanted != null && this.Ask(wanted, this.time.GetUtcNow(), work) ? wanted : null;
            view = this.Describe(version, serving, crowded: wanted != null && serving == null);
        }
        this.Run(work, token);
        return view;
    }

    /// <summary>Under the lock: the phone's view of the captions, in <paramref name="language"/> or as spoken.</summary>
    AudienceCaptionsWire Describe(long version, string? language, bool crowded)
    {
        if (language == null)
        {
            var lines = this.phrases.Select(p => new AudienceCaptionLine(p.Id, p.Text, false)).ToList();
            return new AudienceCaptionsWire(version, true, null, crowded, lines, this.partial, this.partial.Length > 0);
        }
        // In order: a phrase still being translated holds back those after it, so lines never arrive out of turn.
        var shown = new List<AudienceCaptionLine>();
        foreach (var phrase in this.phrases.TakeWhile(p => p.Done.ContainsKey(language)))
        {
            var translated = phrase.Done[language];
            shown.Add(new AudienceCaptionLine(phrase.Id, translated ?? phrase.Text, translated != null));
        }
        var waiting = shown.Count < this.phrases.Count;
        return new AudienceCaptionsWire(version, true, language, false, shown, "", waiting || this.partial.Length > 0);
    }

    /// <summary>
    /// Under the lock: a phone asked for <paramref name="language"/>. True when it's translated into: it already was, or
    /// there was room for it, in which case the phrases showing are put in <paramref name="work"/> to translate.
    /// </summary>
    bool Ask(string language, DateTimeOffset now, List<(Phrase Phrase, string Language)> work)
    {
        foreach (var lapsed in this.asked.Where(a => now - a.Value > LanguageLapse).Select(a => a.Key).ToList())
            this.asked.Remove(lapsed);
        var had = this.asked.ContainsKey(language);
        if (!had && this.asked.Count >= MaxLanguages)
            return false;
        this.asked[language] = now;
        if (!had)
            work.AddRange(this.phrases.Where(p => this.Begin(p, language)).Select(p => (p, language)));
        return true;
    }

    /// <summary>Under the lock: the languages asked for within <see cref="LanguageLapse"/>.</summary>
    IEnumerable<string> Wanted(DateTimeOffset now) => this.asked.Where(a => now - a.Value <= LanguageLapse).Select(a => a.Key).ToList();

    /// <summary>
    /// Under the lock: whether <paramref name="phrase"/> needs sending to be translated into <paramref name="language"/>:
    /// not when it's done, on its way, or in the cache (which is used at once).
    /// </summary>
    bool Begin(Phrase phrase, string language)
    {
        if (phrase.Done.ContainsKey(language) || phrase.Asking.Contains(language))
            return false;
        if (this.translator == null)
        {
            phrase.Done[language] = null;
            return false;
        }
        var key = (language, phrase.Text);
        if (this.cache.TryGetValue(key, out var known))
        {
            phrase.Done[language] = known;
            return false;
        }
        phrase.Asking.Add(language);
        return true;
    }

    void Run(List<(Phrase Phrase, string Language)> work, CancellationToken token)
    {
        foreach (var (phrase, language) in work)
            _ = this.TranslateAsync(phrase, language, token);
    }

    async Task TranslateAsync(Phrase phrase, string language, CancellationToken token)
    {
        string? translated = null;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(TranslationTimeout);
            translated = await this.translator!.TranslateAsync(phrase.Text, null, language, limit.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Shown as spoken: a phrase that couldn't be translated is never left waiting.
            this.logger.LogDebug(ex, "A caption couldn't be translated for the audience");
        }
        lock (this.gate)
        {
            // Off since, or on again since: nothing from before is kept.
            if (token.IsCancellationRequested || !this.on)
                return;
            phrase.Asking.Remove(language);
            phrase.Done[language] = String.IsNullOrWhiteSpace(translated) ? null : translated.Trim();
            if (phrase.Done[language] is { } kept)
                this.Remember(language, phrase.Text, kept);
        }
        this.Updated?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Under the lock: a translation kept for the same words again, the oldest forgotten past <see cref="CacheSize"/>.</summary>
    void Remember(string language, string text, string translated)
    {
        var key = (language, text);
        if (this.cache.TryAdd(key, translated))
            this.cached.Enqueue(key);
        while (this.cached.Count > CacheSize)
            this.cache.Remove(this.cached.Dequeue());
    }

    /// <summary>A phrase said, and what it is in each language it's been translated into (null where it couldn't be).</summary>
    sealed class Phrase(long id, string text)
    {
        public long Id { get; } = id;

        public string Text { get; } = text;

        public Dictionary<string, string?> Done { get; } = new(StringComparer.Ordinal);

        public HashSet<string> Asking { get; } = new(StringComparer.Ordinal);
    }
}
