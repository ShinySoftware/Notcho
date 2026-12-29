using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// Live captions, part of Presentation: what the presenter says, written on the screen as it's said, for the people in
/// the room who can't hear it. Turned on from the Presentation tab, Settings ▸ Presentation, the deck key, the shortcut
/// or a slide show starting, the overlay (<see cref="ICaptionOverlay"/>) goes up on the slide show's display, or the one Settings
/// picks, and the words come from Notcho's one recognizer: the computer's microphone as Settings ▸ Speech picks it, or a
/// paired phone's (the Deck's Microphone page, through <see cref="IVoiceInput.StartRemotelyAsync"/>).
/// </summary>
/// <remarks>
/// <para>
/// Captions join the listening every feature shares and never take a turn with anyone: what's said to Dictation or the
/// Assistant while they're up is captioned too, as the people in the room hear it. Should the listening end under them
/// (a problem it couldn't get over), they say so and join again after <see cref="RetryAfter"/>, on a
/// <see cref="TickAsync"/>.
/// </para>
/// <para>
/// A phone's talk is captioned whatever the source picked: the phone's button turns captions on if they're off, and the
/// listening hears the phone while it's attached. Once the phone lets go, captions with the computer as their source go on
/// hearing its microphone (the listening goes back to it by itself); with a phone as their source, they wait for the next.
/// They're an <see cref="IVoiceInput"/> only so the phone's Microphone page offers them. Captions stay up through
/// presentation mode: they're for presenting.
/// </para>
/// </remarks>
[Singleton(AsSelf = true)]
sealed class CaptionsService : IVoiceInput
{
    /// <summary>Captions' name for their shortcut with <see cref="IGlobalKey"/>: Presentation's, as one of its keys.</summary>
    public const string KeyOwner = "Presentation.Captions";

    /// <summary>Get started's step, done once captions first show a phrase (stored: never renamed).</summary>
    public const string ShownStep = "presentation.captions";

    /// <summary>The voice input's id, which the phone's Microphone page offers them by: never renamed.</summary>
    public const string InputId = "captions";

    /// <summary>How often captions look at the quiet, and at joining the listening again, while they're on.</summary>
    public static readonly TimeSpan TickEvery = TimeSpan.FromSeconds(1);

    /// <summary>After listening couldn't start, how long before it's tried again by itself.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(5);

    /// <summary>How many characters of the last words the closed notch shows.</summary>
    const int LatestLength = 22;

    readonly ICaptionsHearing hearing;
    readonly DesktopSettings settings;
    readonly ICaptionOverlay? overlay;
    readonly ISlideShows? shows;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly ILogger logger;
    readonly CaptionsServiceLocalized l;
    readonly GuideMarks? guide;
    readonly CaptionsTranscript transcript = new();
    IDispatcherTimer? timer;
    /// <summary>Moves on whenever listening is stopped: a start under way that finds it moved gives up.</summary>
    int generation;
    /// <summary>Captions' share of the listening, while they hear.</summary>
    SpeechListening? listening;
    bool starting;
    /// <summary>A phone is talking to captions now.</summary>
    bool remote;
    /// <summary>A slide show starting turned captions on, so its end turns them off.</summary>
    bool byShow;
    bool showRunning;
    bool started;
    string? shownDisplay;
    DateTimeOffset retryAt;
    /// <summary>What the status said when <see cref="StatusChanged"/> last went.</summary>
    string? shownStatus;

    public CaptionsService(
        ICaptionsHearing hearing,
        DesktopSettings settings,
        IEnumerable<ICaptionOverlay> overlays,
        IEnumerable<ISlideShows> shows,
        IDispatcher dispatcher,
        TimeProvider time,
        ILogger<CaptionsService> logger,
        Notcho.Services.CaptionsServiceLocalized l,
        GuideMarks? guide = null)
    {
        this.hearing = hearing;
        this.settings = settings;
        this.overlay = overlays.FirstOrDefault(o => o.IsSupported);
        this.shows = shows.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.time = time;
        this.logger = logger;
        this.l = l;
        this.guide = guide;
    }

    /// <summary>This head can show captions (macOS and Windows; never Linux).</summary>
    public bool IsSupported => this.overlay != null;

    /// <summary>The overlay is up.</summary>
    public bool IsOn { get; private set; }

    /// <summary>Captions are hearing words now (from the computer or a phone).</summary>
    public bool IsHearing => this.listening != null;

    /// <summary>A phone is talking to captions now.</summary>
    public bool FromPhone => this.remote;

    /// <summary>On, but not hearing anything: waiting for a phone, or after a problem.</summary>
    public bool IsWaiting => this.IsOn && this.listening == null;

    /// <summary>Why captions can't listen (no model, no microphone allowed), until they next do.</summary>
    public string? Problem { get; private set; }

    /// <summary>The last words shown, cut short, for the closed notch.</summary>
    public string Latest => this.transcript.Latest(LatestLength);

    /// <summary>What's showing, for the tests.</summary>
    internal CaptionsTranscript Transcript => this.transcript;

    /// <summary>The overlay's look, from Settings.</summary>
    public CaptionStyle Style => this.settings.CaptionsStyle;

    /// <summary>The display captions go on: the slide show's while one fills a display, else the one Settings picks (null for the main one).</summary>
    public string? DisplayId => this.shows?.Screen?.Id ?? (this.settings.CaptionsDisplay is { Length: > 0 } picked ? picked : null);

    /// <summary>The displays the overlay can go on, for Settings.</summary>
    public IReadOnlyList<CaptionDisplay> Displays => this.overlay?.Displays ?? [];

    /// <summary>On or off, hearing or waiting, or a problem: the notch and the deck key show it. On the main thread.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// What <see cref="Status"/> says, or whether captions are on, changed: the Presentation tab and Settings are built again
    /// on it, never for a retry that fails the same way again. On the main thread.
    /// </summary>
    public event EventHandler? StatusChanged;

    /// <summary>A line on what captions are doing: off, hearing, or what they're waiting for.</summary>
    public string Status
    {
        get
        {
            if (!this.IsOn)
                return this.l.OffAbout;
            if (this.Problem is { } problem)
                return problem;
            if (this.IsHearing)
                return this.remote ? this.l.HearingPhone : this.l.HearingComputer;
            return this.settings.CaptionsSource == CaptionsSource.Phone ? this.l.WaitingForPhone : this.l.WaitingForMicrophone;
        }
    }

    /// <summary>The words showing changed. On the main thread.</summary>
    public event EventHandler? WordsChanged;

    /// <summary>
    /// A phrase was said to its end, with its words: the audience's phones show it (translated, for those that ask). On the
    /// main thread. Never kept here past the overlay's own lines.
    /// </summary>
    public event EventHandler<string>? PhraseSaid;

    /// <summary>The phrase being said now, growing in place; empty between phrases and while captions are off.</summary>
    public string Partial => this.transcript.Partial;

    /// <summary>Says something changed, and that what shows changed when it did.</summary>
    void RaiseChanged()
    {
        this.Changed?.Invoke(this, EventArgs.Empty);
        var shown = $"{this.IsOn}|{this.Status}";
        if (shown == this.shownStatus)
            return;
        this.shownStatus = shown;
        this.StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Follows Settings and the slide show from launch.</summary>
    public void Start()
    {
        if (this.started)
            return;
        this.started = true;
        this.settings.Changed += (_, name) => this.OnSetting(name);
        if (this.shows != null)
        {
            this.showRunning = this.shows.Current != null;
            this.shows.Changed += (_, _) => this.dispatcher.Dispatch(this.OnShowChanged);
        }
    }

    /// <summary>The deck key, the shortcut and Settings' switch: on if off, off if on.</summary>
    public Task ToggleAsync() => this.IsOn ? this.TurnOffAsync() : this.TurnOnAsync(CaptionsFrom.Person);

    /// <summary>
    /// Puts the overlay up and, with this computer as the source, joins the listening (alongside anything else that hears).
    /// With a phone as the source it waits for the phone's talk.
    /// </summary>
    public async Task TurnOnAsync(string from)
    {
        if (this.IsOn || this.overlay == null)
            return;
        this.IsOn = true;
        this.Problem = null;
        this.retryAt = default;
        this.transcript.Clear();
        this.Restyle();
        Usage.Action("presentation.captions.on", ("from", from));
        this.timer ??= this.MakeTimer();
        this.timer?.Start();
        this.RaiseChanged();
        this.WordsChanged?.Invoke(this, EventArgs.Empty);
        if (this.ShouldListen)
            await this.ListenAsync();
    }

    /// <summary>Stops listening and takes the overlay away.</summary>
    public async Task TurnOffAsync()
    {
        if (!this.IsOn)
            return;
        this.IsOn = false;
        this.byShow = false;
        // Off: a phone talking to captions is let go of too.
        this.remote = false;
        this.Problem = null;
        this.timer?.Stop();
        await this.StopListeningAsync();
        this.overlay?.Hide();
        this.shownDisplay = null;
        this.transcript.Clear();
        Usage.Action("presentation.captions.off");
        this.RaiseChanged();
        this.WordsChanged?.Invoke(this, EventArgs.Empty);
    }

    IDispatcherTimer? MakeTimer()
    {
        try
        {
            var made = this.dispatcher.CreateTimer();
            made.Interval = TickEvery;
            made.Tick += (_, _) => _ = this.TickAsync();
            return made;
        }
        catch (NotSupportedException)
        {
            // A dispatcher without timers (the tests'): ticked by hand.
            return null;
        }
    }

    /// <summary>
    /// Once a second while on: old lines go after a quiet spell, and listening that ended under captions is joined again
    /// (once any wait after a problem is over).
    /// </summary>
    internal async Task TickAsync()
    {
        if (!this.IsOn)
            return;
        var now = this.time.GetUtcNow();
        if (this.transcript.ClearIfQuiet(now))
            this.ShowWords();
        if (this.ShouldListen && now >= this.retryAt)
            await this.ListenAsync();
    }

    /// <summary>On, with this computer as the source or a phone talking to captions, and not listening already.</summary>
    bool ShouldListen => this.IsOn && this.listening == null && !this.starting && (this.remote || this.settings.CaptionsSource == CaptionsSource.Computer);

    /// <summary>Joins the listening; says why not when it can't, and tries again later.</summary>
    async Task ListenAsync()
    {
        if (this.listening != null || this.starting || !this.IsOn)
            return;
        var mine = ++this.generation;
        this.starting = true;
        try
        {
            var joined = await this.hearing.ListenAsync();
            if (mine != this.generation || !this.IsOn)
            {
                // Turned off, or stopped, while it started.
                await joined.DisposeAsync();
                return;
            }
            this.listening = joined;
            this.Problem = null;
            _ = this.ReadAsync(joined);
        }
        catch (SpeechUnavailableException ex)
        {
            this.Fail(ex.Access != null ? this.l.AllowMicrophone : ex.Message);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Captions couldn't start listening");
            this.Fail(this.l.CouldntListen);
        }
        finally
        {
            this.starting = false;
            this.RaiseChanged();
        }
    }

    /// <summary>What the listening hears, taken on on the main thread, until captions leave it or it ends.</summary>
    async Task ReadAsync(SpeechListening joined)
    {
        try
        {
            await foreach (var heard in joined)
                this.dispatcher.Dispatch(() => this.OnHeard(joined, heard));
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Captions' listening");
        }
    }

    void Fail(string problem)
    {
        this.Problem = problem;
        this.retryAt = this.time.GetUtcNow() + RetryAfter;
    }

    /// <summary>
    /// Leaves the listening: at once, or (<paramref name="finishPhrase"/>) once the phrase being said is shown to its end.
    /// The overlay stays as it is.
    /// </summary>
    async Task StopListeningAsync(bool finishPhrase = false)
    {
        ++this.generation;
        if (this.listening is not { } joined)
            return;
        this.listening = null;
        this.RaiseChanged();
        try
        {
            if (finishPhrase)
                await joined.StopAsync();
            else
                await joined.DisposeAsync();
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Leaving captions' listening");
        }
    }

    void OnHeard(SpeechListening joined, SpeechHeard heard)
    {
        if (heard.Error is { } error)
        {
            this.OnFailed(joined, heard, error);
            return;
        }
        // A phrase finished as captions left still shows; words for a listening since joined again don't.
        if (!this.IsOn || (this.listening != null && !ReferenceEquals(joined, this.listening)))
            return;
        var said = this.transcript.Said;
        if (!this.transcript.Hear(heard.Text, heard.IsFinal, this.time.GetUtcNow()))
            return;
        this.ShowWords();
        if (this.transcript.Said != said)
            this.PhraseSaid?.Invoke(this, this.transcript.Phrases[^1]);
        if (heard.IsFinal && this.transcript.Phrases.Count > 0)
            this.guide?.Mark(ShownStep);
    }

    void ShowWords()
    {
        this.overlay?.Update([.. this.transcript.Phrases], this.transcript.Partial);
        this.WordsChanged?.Invoke(this, EventArgs.Empty);
    }

    void OnFailed(SpeechListening joined, SpeechHeard heard, Shiny.Speech.SpeechRecognitionError error)
    {
        this.logger.LogDebug(error.Exception, "Captions' recognizer: {Message}", error.Message);
        // A passing error the listening gets over by itself; one it couldn't has ended captions' share of it.
        if (!heard.IsFatal || !ReferenceEquals(joined, this.listening))
            return;
        this.listening = null;
        this.Fail(VoiceNotesText.Explain(error.Message));
        this.RaiseChanged();
    }

    void OnSetting(string name)
    {
        if (!this.IsOn)
            return;
        if (name == nameof(DesktopSettings.CaptionsSource))
        {
            // A phone from now on: captions stop hearing the computer (a phone talking now carries on).
            if (this.settings.CaptionsSource == CaptionsSource.Phone && !this.remote)
                _ = this.StopListeningAsync();
            this.Problem = null;
            this.retryAt = default;
            this.RaiseChanged();
        }
        else if (name.StartsWith("Captions", StringComparison.Ordinal) && name is not (nameof(DesktopSettings.CaptionsKey) or nameof(DesktopSettings.CaptionsWithShow)))
        {
            // Only the captions' own look and place: the rest of Presentation's settings are nothing to them.
            this.Restyle();
        }
    }

    /// <summary>A slide show started, ended or moved: captions come and go with it when Settings says, and follow its display.</summary>
    void OnShowChanged()
    {
        var running = this.shows?.Current != null;
        if (running != this.showRunning)
        {
            this.showRunning = running;
            if (running && this.settings.CaptionsWithShow && !this.IsOn)
            {
                this.byShow = true;
                _ = this.TurnOnAsync(CaptionsFrom.Show);
                return;
            }
            if (!running && this.byShow)
            {
                _ = this.TurnOffAsync();
                return;
            }
        }
        if (this.IsOn && this.DisplayId != this.shownDisplay)
            this.Restyle();
    }

    /// <summary>The overlay laid out again with the style and display as they are now.</summary>
    void Restyle()
    {
        if (!this.IsOn || this.overlay == null)
            return;
        this.shownDisplay = this.DisplayId;
        this.overlay.Show(this.Style, this.shownDisplay);
        this.overlay.Update([.. this.transcript.Phrases], this.transcript.Partial);
    }

    string IVoiceInput.Id => InputId;

    /// <summary>After Dictation and the Assistant on the phone's Microphone page, though Presentation is added before them.</summary>
    int IVoiceInput.RemoteOrder => 100;

    /// <summary>A phone is talking to captions: while it is, the phone stays attached as the microphone.</summary>
    bool IVoiceInput.IsListening => this.remote;

    string IVoiceInput.Name => this.l.Name;

    /// <summary>Wherever the overlay can show: the phone needs nothing else of this computer.</summary>
    bool IVoiceInput.CanStartRemotely => this.IsSupported;

    string? IVoiceInput.RemoteProblem => this.IsSupported ? null : this.l.RemoteUnsupported;

    /// <summary>
    /// The phone's button: captions on if they're off, and listening (the listening hears the phone while it's attached,
    /// for captions and everything else that hears).
    /// </summary>
    Task IVoiceInput.StartRemotelyAsync() => this.dispatcher.DispatchAsync(this.StartRemoteAsync);

    /// <summary>
    /// The phone let go, or went: its audio has ended and the listening works out the phrase it was hearing. With the
    /// computer as their source captions go on listening (to the computer's microphone, once the phone is let go of);
    /// with a phone as their source they leave once that phrase is shown, and wait for the next. Not waited for, so the
    /// phone's next words aren't held up.
    /// </summary>
    Task IVoiceInput.StopRemotelyAsync()
    {
        this.dispatcher.Dispatch(() => _ = this.FinishRemoteAsync());
        return Task.CompletedTask;
    }

    async Task StartRemoteAsync()
    {
        this.remote = true;
        this.Problem = null;
        this.retryAt = default;
        if (!this.IsOn)
            await this.TurnOnAsync(CaptionsFrom.Phone);
        else
            await this.ListenAsync();
        this.RaiseChanged();
    }

    async Task FinishRemoteAsync()
    {
        if (!this.remote)
            return;
        this.remote = false;
        this.RaiseChanged();
        if (this.settings.CaptionsSource == CaptionsSource.Phone)
            await this.StopListeningAsync(finishPhrase: true);
    }
}

/// <summary>What turned captions on, for the usage data: ids, never words.</summary>
static class CaptionsFrom
{
    public const string Person = "person";
    public const string Phone = "phone";
    public const string Show = "show";
}
