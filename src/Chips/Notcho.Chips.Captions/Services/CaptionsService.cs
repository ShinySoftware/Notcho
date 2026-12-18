using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// Live captions: what the presenter says, written on the screen as it's said, for the people in the room who can't hear
/// it. Turned on, the overlay (<see cref="ICaptionOverlay"/>) goes up on the slide show's display, or the one Settings
/// picks, and the words come from Notcho's one recognizer: the computer's microphone as Settings ▸ Speech picks it, or a
/// paired phone's (the Deck's Microphone page, through <see cref="IVoiceInput.StartRemotelyAsync"/>).
/// </summary>
/// <remarks>
/// <para>
/// Captions are a voice input like Dictation and the Assistant's voice: they take the microphone through
/// <see cref="VoiceInputs.TakeAsync"/> as they start, and let go when another input takes it (<see cref="IVoiceInput.LetGoAsync"/>),
/// the overlay staying up. Unlike those, captions are meant to run through a whole talk, so once the microphone is free
/// again (the input that took it has stopped listening, and no phone is attached) they take it back by themselves, on
/// the next <see cref="TickAsync"/>. What was said to Dictation meanwhile isn't captioned.
/// </para>
/// <para>
/// A phone's talk is captioned whatever the source picked: the phone's button turns captions on if they're off, the
/// recognizer hears the phone while it talks, and once the phone lets go captions go back to the computer's microphone
/// (when that's the source) after the phone's been let go of. Captions stay up through presentation mode: they're for
/// presenting.
/// </para>
/// </remarks>
[Singleton(AsSelf = true)]
sealed class CaptionsService : IVoiceInput
{
    /// <summary>Captions' name for their shortcut with <see cref="IGlobalKey"/>.</summary>
    public const string KeyOwner = "Captions";

    /// <summary>The Settings page's id: never renamed.</summary>
    public const string PageId = "Captions";

    /// <summary>Get started's step, done once captions first show a phrase (stored: never renamed).</summary>
    public const string ShownStep = "captions.first";

    /// <summary>How often captions look at the quiet, the microphone and the recognizer while they're on.</summary>
    public static readonly TimeSpan TickEvery = TimeSpan.FromSeconds(1);

    /// <summary>After listening couldn't start, how long before it's tried again by itself.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(5);

    /// <summary>How many characters of the last words the closed notch shows.</summary>
    const int LatestLength = 22;

    readonly ICaptionsHearing hearing;
    readonly VoiceInputs voices;
    readonly CaptionsSettings settings;
    readonly ICaptionOverlay? overlay;
    readonly ISlideShows? shows;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly ILogger logger;
    readonly CaptionsServiceLocalized l;
    readonly GuideMarks? guide;
    readonly CaptionsTranscript transcript = new();
    IDispatcherTimer? timer;
    /// <summary>Moves on whenever listening is stopped or let go of: a start under way that finds it moved gives up.</summary>
    int generation;
    bool listening;
    bool starting;
    /// <summary>A phone is talking to captions now.</summary>
    bool remote;
    /// <summary>A slide show starting turned captions on, so its end turns them off.</summary>
    bool byShow;
    bool showRunning;
    bool started;
    string? shownDisplay;
    DateTimeOffset retryAt;

    public CaptionsService(
        ICaptionsHearing hearing,
        VoiceInputs voices,
        CaptionsSettings settings,
        IEnumerable<ICaptionOverlay> overlays,
        IEnumerable<ISlideShows> shows,
        IDispatcher dispatcher,
        TimeProvider time,
        ILogger<CaptionsService> logger,
        Notcho.Services.CaptionsServiceLocalized l,
        GuideMarks? guide = null)
    {
        this.hearing = hearing;
        this.voices = voices;
        this.settings = settings;
        this.overlay = overlays.FirstOrDefault(o => o.IsSupported);
        this.shows = shows.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.time = time;
        this.logger = logger;
        this.l = l;
        this.guide = guide;
        hearing.Heard += (_, heard) => this.dispatcher.Dispatch(() => this.OnHeard(heard.Text, heard.IsFinal));
        hearing.Failed += (_, message) => this.dispatcher.Dispatch(() => this.OnFailed(message));
    }

    /// <summary>This head can show captions (macOS and Windows; never Linux).</summary>
    public bool IsSupported => this.overlay != null;

    /// <summary>The overlay is up.</summary>
    public bool IsOn { get; private set; }

    /// <summary>Captions are hearing words now (from the computer or a phone).</summary>
    public bool IsHearing => this.listening;

    /// <summary>A phone is talking to captions now.</summary>
    public bool FromPhone => this.remote;

    /// <summary>On, but not hearing anything: waiting for a phone, for the microphone to be free, or after a problem.</summary>
    public bool IsWaiting => this.IsOn && !this.listening;

    /// <summary>Why captions can't listen (no model, no microphone allowed), until they next do.</summary>
    public string? Problem { get; private set; }

    /// <summary>The last words shown, cut short, for the closed notch.</summary>
    public string Latest => this.transcript.Latest(LatestLength);

    /// <summary>What's showing, for the tests.</summary>
    internal CaptionsTranscript Transcript => this.transcript;

    /// <summary>The overlay's look, from Settings.</summary>
    public CaptionStyle Style => this.settings.Style;

    /// <summary>The display captions go on: the slide show's while one fills a display, else the one Settings picks (null for the main one).</summary>
    public string? DisplayId => this.shows?.Screen?.Id ?? (this.settings.CaptionsDisplay is { Length: > 0 } picked ? picked : null);

    /// <summary>The displays the overlay can go on, for Settings.</summary>
    public IReadOnlyList<CaptionDisplay> Displays => this.overlay?.Displays ?? [];

    /// <summary>On or off, hearing or waiting, or a problem: the page, the notch and the deck key show it. On the main thread.</summary>
    public event EventHandler? Changed;

    /// <summary>The words showing changed. On the main thread.</summary>
    public event EventHandler? WordsChanged;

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
    /// Puts the overlay up and, with this computer as the source, starts listening (taking the microphone from another
    /// input that has it). With a phone as the source it waits for the phone's talk.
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
        Usage.Action("captions.on", ("from", from));
        this.timer ??= this.MakeTimer();
        this.timer?.Start();
        this.Changed?.Invoke(this, EventArgs.Empty);
        this.WordsChanged?.Invoke(this, EventArgs.Empty);
        if (this.settings.CaptionsSource == CaptionsSource.Computer && !this.remote)
            await this.ListenAsync();
    }

    /// <summary>Stops listening and takes the overlay away.</summary>
    public async Task TurnOffAsync()
    {
        if (!this.IsOn)
            return;
        this.IsOn = false;
        this.byShow = false;
        this.Problem = null;
        this.timer?.Stop();
        await this.StopListeningAsync();
        this.overlay?.Hide();
        this.shownDisplay = null;
        this.transcript.Clear();
        Usage.Action("captions.off");
        this.Changed?.Invoke(this, EventArgs.Empty);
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
    /// Once a second while on: old lines go after a quiet spell, a recognizer that stopped by itself is noticed, and
    /// listening starts again once the microphone is free (and any wait after a problem is over).
    /// </summary>
    internal async Task TickAsync()
    {
        if (!this.IsOn)
            return;
        var now = this.time.GetUtcNow();
        if (this.transcript.ClearIfQuiet(now))
            this.ShowWords();
        // It stopped by itself: a phone's talk ended, or it gave up.
        if (this.listening && !this.starting && !this.hearing.IsListening)
        {
            this.listening = false;
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
        if (this.ShouldListen && now >= this.retryAt && this.MicrophoneFree)
            await this.ListenAsync();
    }

    /// <summary>On, with this computer as the source, not hearing a phone, and not listening already.</summary>
    bool ShouldListen => this.IsOn && !this.listening && !this.starting && !this.remote && this.settings.CaptionsSource == CaptionsSource.Computer;

    /// <summary>Nobody's using the microphone: the input that took it last is done, the recognizer is idle, no phone is attached.</summary>
    bool MicrophoneFree
        => !this.hearing.IsListening
            && !this.hearing.FromPhone
            && (this.voices.Holder is not { } holder || ReferenceEquals(holder, this) || !holder.IsListening);

    /// <summary>Takes the microphone and starts the recognizer; says why not when it can't, and tries again later.</summary>
    async Task ListenAsync()
    {
        if (this.listening || this.starting || !this.IsOn)
            return;
        var mine = ++this.generation;
        this.starting = true;
        try
        {
            await this.voices.TakeAsync(this);
            // Something that isn't a voice input holds the recognizer: waited for, quietly.
            if (mine != this.generation || this.hearing.IsListening)
                return;
            if (this.hearing.Problem is { } problem)
            {
                this.Fail(problem);
                return;
            }
            if (!await this.hearing.RequestAccessAsync())
            {
                this.Fail(this.l.AllowMicrophone);
                return;
            }
            if (mine != this.generation || !this.IsOn)
                return;
            await this.hearing.StartAsync();
            if (mine != this.generation || !this.IsOn)
            {
                // Let go of, or turned off, while it started.
                await this.hearing.StopAsync();
                return;
            }
            this.listening = true;
            this.Problem = null;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Captions couldn't start listening");
            this.Fail(this.l.CouldntListen);
        }
        finally
        {
            this.starting = false;
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    void Fail(string problem)
    {
        this.Problem = problem;
        this.retryAt = this.time.GetUtcNow() + RetryAfter;
    }

    /// <summary>Stops the recognizer, when it's captions that started it.</summary>
    async Task StopListeningAsync()
    {
        ++this.generation;
        if (!this.listening)
            return;
        this.listening = false;
        try
        {
            await this.hearing.StopAsync();
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Stopping captions' recognizer");
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    void OnHeard(string text, bool isFinal)
    {
        if (!this.listening || !this.IsOn)
            return;
        if (!this.transcript.Hear(text, isFinal, this.time.GetUtcNow()))
            return;
        this.ShowWords();
        if (isFinal && this.transcript.Phrases.Count > 0)
            this.guide?.Mark(ShownStep);
    }

    void ShowWords()
    {
        this.overlay?.Update([.. this.transcript.Phrases], this.transcript.Partial);
        this.WordsChanged?.Invoke(this, EventArgs.Empty);
    }

    void OnFailed(string message)
    {
        this.logger.LogDebug("Captions' recognizer: {Message}", message);
        // A passing error the recognizer gets over by itself; one it couldn't, it has stopped.
        if (!this.listening || this.hearing.IsListening)
            return;
        this.listening = false;
        this.Fail(message);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    void OnSetting(string name)
    {
        if (!this.IsOn)
            return;
        if (name == nameof(CaptionsSettings.CaptionsSource))
        {
            // A phone from now on: the computer's microphone is let go of (a phone talking now carries on).
            if (this.settings.CaptionsSource == CaptionsSource.Phone && !this.remote)
                _ = this.StopListeningAsync();
            this.Problem = null;
            this.retryAt = default;
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
        else if (name is not (nameof(CaptionsSettings.CaptionsKey) or nameof(CaptionsSettings.CaptionsWithShow)))
        {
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

    string IVoiceInput.Id => "captions";

    bool IVoiceInput.IsListening => this.listening || this.starting;

    /// <summary>Another input took the microphone: captions stop listening, the overlay staying up, until it's free again.</summary>
    Task IVoiceInput.LetGoAsync() => this.dispatcher.DispatchAsync(this.StopListeningAsync);

    string IVoiceInput.Name => this.l.Name;

    /// <summary>Wherever the overlay can show: the phone needs nothing else of this computer.</summary>
    bool IVoiceInput.CanStartRemotely => this.IsSupported;

    string? IVoiceInput.RemoteProblem => this.IsSupported ? null : this.l.RemoteUnsupported;

    /// <summary>The phone's button: captions on if they're off, and the recognizer hearing the phone (attached already).</summary>
    Task IVoiceInput.StartRemotelyAsync() => this.dispatcher.DispatchAsync(this.StartRemoteAsync);

    /// <summary>
    /// The phone let go, or went: its audio has ended, so the recognizer finishes the phrase it was hearing; given a
    /// moment for that, then stopped. Not waited for, so the phone's next words aren't held up.
    /// </summary>
    Task IVoiceInput.StopRemotelyAsync()
    {
        this.dispatcher.Dispatch(() => _ = this.FinishRemoteAsync());
        return Task.CompletedTask;
    }

    async Task StartRemoteAsync()
    {
        this.remote = true;
        if (!this.IsOn)
            await this.TurnOnAsync(CaptionsFrom.Phone);
        // Hearing the computer until now: started again, so the recognizer hears the phone.
        else if (this.listening)
            await this.StopListeningAsync();
        this.Problem = null;
        await this.ListenAsync();
    }

    async Task FinishRemoteAsync()
    {
        if (!this.remote)
            return;
        this.remote = false;
        var mine = this.generation;
        for (var waited = 0; waited < 30 && mine == this.generation && this.listening && this.hearing.IsListening; waited++)
            await Task.Delay(100);
        if (mine == this.generation)
            await this.StopListeningAsync();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>What turned captions on, for the usage data: ids, never words.</summary>
static class CaptionsFrom
{
    public const string Person = "person";
    public const string Phone = "phone";
    public const string Show = "show";
}
