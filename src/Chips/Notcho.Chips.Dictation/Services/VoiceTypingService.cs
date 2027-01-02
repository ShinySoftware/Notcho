using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Speech;
using Shiny.Speech.Whisper;
using Notcho.Platform;
using Notcho.Services.Deck;

namespace Notcho.Services;

/// <summary>Where Dictation is.</summary>
public enum VoiceTypingState
{
    Idle,
    /// <summary>The key is held (or hands-free listening is on): the microphone is open.</summary>
    Listening,
    /// <summary>The words are being worked out.</summary>
    Working,
    /// <summary>The text has gone in (for a moment).</summary>
    Done,
    /// <summary>Something went wrong, said for a moment.</summary>
    Problem
}

/// <summary>
/// Dictation: hold a key in any app, say what you want typed, let go, and the words go in where the cursor is. Double
/// tap the key to talk hands free until it's pressed again; Esc calls it off. The audio is kept while listening and
/// handed to the speech engine in use when it ends (Parakeet or Whisper), or the computer's own recognizer follows
/// along as you speak; the text is tidied (<see cref="VoiceTypingText"/>) and pasted or typed in.
/// </summary>
/// <remarks>
/// Without an <see cref="IGlobalKey"/> and an <see cref="ITextInserter"/> for the platform (Linux without XRecord, or
/// under Wayland without the desktop portal's GlobalShortcuts and RemoteDesktop) there's no Dictation, and Settings
/// doesn't offer it. It listens only while dictating, through the listening every feature shares
/// (<see cref="SpeechToText.ListenAsync"/>), so live captions and the Teleprompter go on hearing as it does: with Parakeet
/// or Whisper it takes the audio itself and works the whole dictation out at once, with the computer's own recognizer the
/// words. Its key takes the turn from the Assistant's voice (<see cref="VoiceInputs"/>) when pressed, and pressing theirs
/// while it listens types what it has so far. A paired phone can be the microphone (the Deck's Microphone page): it
/// starts and stops a dictation as the key's double tap and next press would (<see cref="IVoiceInput.StartRemotelyAsync"/>),
/// and the listening hears the phone, by whichever of Parakeet and Whisper is on this computer
/// (<see cref="SpeechToText.PhoneEngine"/>).
/// </remarks>
[Singleton(AsSelf = true)]
public sealed class VoiceTypingService : IVoiceInput
{
    /// <summary>The longest one dictation listens for.</summary>
    static readonly TimeSpan Longest = TimeSpan.FromMinutes(5);
    /// <summary>How long the tick, or a problem, stays in the notch.</summary>
    static readonly TimeSpan DoneFor = TimeSpan.FromSeconds(1.6);
    static readonly TimeSpan ProblemFor = TimeSpan.FromSeconds(4);
    /// <summary>How many dictations are kept in the recent list.</summary>
    public const int RecentCount = 20;
    /// <summary>How often the words so far are worked out again while listening, for the overlay (Parakeet's).</summary>
    static readonly TimeSpan PreviewEvery = TimeSpan.FromSeconds(1);
    /// <summary>Past this much audio, the words so far stop being worked out again: it would take too long each time.</summary>
    const int PreviewLongest = 16000 * 2 * 90;
    /// <summary>Dictation's name for its key with <see cref="IGlobalKey"/>, which watches other chips' keys too.</summary>
    public const string KeyOwner = "Dictation";
    /// <summary>A quarter of a second of 16 kHz, 16-bit audio: less isn't worth sending.</summary>
    const int ShortestAudio = 16000 * 2 / 4;
    /// <summary>Room for the first fifteen seconds of audio up front, so a short dictation never regrows its buffer.</summary>
    const int AudioStartsAt = 16000 * 2 * 15;

    readonly IGlobalKey? key;
    readonly ITextInserter? inserter;
    readonly SpeechToText speech;
    readonly VoiceInputs voiceInputs;
    /// <summary>Tells Get started when the person has done one of its steps.</summary>
    readonly GuideMarks? guide;
    readonly DictationSettings settings;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly ILogger logger;
    readonly VoiceTypingServiceLocalized l;
    readonly PushToTalkGesture gesture = new();
    /// <summary>When <c>dictation.talk</c>'s last hold began, for a tap that follows it.</summary>
    DateTimeOffset? heldFrom;
    /// <summary>When <c>dictation.talk</c> was last tapped, for a double tap.</summary>
    DateTimeOffset? lastTap;
    readonly List<string> heard = [];
    /// <summary>One transcription at a time: the words so far, then the final one, never both at once.</summary>
    readonly SemaphoreSlim transcribing = new(1, 1);
    /// <summary>The computer's own recognizer's words not yet final.</summary>
    string partial = "";
    /// <summary>The dictation the words being read are for (its <see cref="token"/> as it started).</summary>
    int listenedFor;
    MemoryStream? pcm;
    /// <summary>This dictation's share of the listening, while it listens.</summary>
    SpeechListening? listening;
    /// <summary>Reading the words the computer's own recognizer hears, until the dictation leaves the listening.</summary>
    Task? reading;
    /// <summary>The engine working this dictation out, chosen as it starts (a phone's is Parakeet or Whisper).</summary>
    SpeechEngine engine;
    CancellationTokenSource? session;
    /// <summary>The words-so-far loop's, inside the session's: finishing stops it so the final transcription isn't kept waiting.</summary>
    CancellationTokenSource? preview;
    DateTimeOffset startedAt;
    int token;
    bool started;
    bool live;

    public VoiceTypingService(
        IEnumerable<IGlobalKey> keys,
        IEnumerable<ITextInserter> inserters,
        SpeechToText speech,
        DictationSettings settings,
        IDispatcher dispatcher,
        TimeProvider time,
        ILogger<VoiceTypingService> logger,
        VoiceInputs voiceInputs,
        Notcho.Services.VoiceTypingServiceLocalized l,
        GuideMarks? guide = null)
    {
        this.voiceInputs = voiceInputs;
        this.guide = guide;
        this.key = keys.FirstOrDefault();
        this.inserter = inserters.FirstOrDefault();
        this.speech = speech;
        this.settings = settings;
        this.dispatcher = dispatcher;
        this.time = time;
        this.logger = logger;
        this.l = l;
    }

    /// <summary>The platform can dictate into other apps.</summary>
    public bool IsSupported => this.key != null && this.inserter != null;

    /// <summary>The system lets Notcho see the key and type into other apps (Accessibility, on a Mac).</summary>
    public bool IsTrusted => this.key?.IsTrusted == true && this.inserter?.IsTrusted == true;

    /// <summary>Asks for what <see cref="IsTrusted"/> needs.</summary>
    public void RequestTrust() => this.key?.RequestTrust();

    /// <summary>Watching for the key now (on, and allowed).</summary>
    public bool IsWatching => this.key?.Watched.ContainsKey(KeyOwner) == true;

    /// <summary>The keys the platform offers.</summary>
    public IReadOnlyList<KeyBinding> Bindings => (this.key?.Bindings ?? []).Select(KeyBinding.Find).OfType<KeyBinding>().ToList();

    /// <summary>
    /// The desktop binds the key, not Notcho (Linux under Wayland): the key picked is only a suggestion, confirmed or changed
    /// in the desktop's own dialog, and Esc doesn't call a dictation off.
    /// </summary>
    public bool DesktopBindsKey => this.key?.DesktopBindsKeys == true;

    /// <summary>The key the desktop has bound for Dictation, as it describes it, where <see cref="DesktopBindsKey"/>; null until it says.</summary>
    public string? DesktopTrigger => this.key?.DesktopTrigger(KeyOwner);

    /// <summary>The key in use.</summary>
    public KeyBinding Binding => KeyBinding.Resolve(this.settings.VoiceTypingKey, this.key?.Bindings ?? []);

    public VoiceTypingState State { get; private set; }

    /// <summary>Listening hands free (double tap), until the key is pressed again.</summary>
    public bool IsHandsFree => this.gesture.IsHandsFree;

    /// <summary>How long it has been listening.</summary>
    public TimeSpan Elapsed => this.State == VoiceTypingState.Listening ? this.time.GetUtcNow() - this.startedAt : TimeSpan.Zero;

    /// <summary>What went wrong, or where the text went, for the notch.</summary>
    public string? Message { get; private set; }

    /// <summary>The microphone's level, 0 to 1, while listening.</summary>
    public double Level { get; private set; }

    /// <summary>The words so far while listening and working, then what went in: for the overlay.</summary>
    public string Heard { get; private set; } = "";

    /// <summary>The state changed: the notch and the plate show it.</summary>
    public event EventHandler? Changed;

    /// <summary><see cref="Heard"/> changed, on the main thread.</summary>
    public event EventHandler? HeardChanged;

    /// <summary>The microphone's level moved (about 20 times a second while listening).</summary>
    public event EventHandler? LevelChanged;

    /// <summary>The last dictations, newest first.</summary>
    public IReadOnlyList<string> Recent => this.settings.VoiceTypingRecent;

    public void ClearRecent() => this.settings.VoiceTypingRecent = [];

    /// <summary>Copies a dictation (from the recent list) to the clipboard.</summary>
    public void Copy(string text) => this.inserter?.Copy(text);

    /// <summary>Types the last dictation again where the cursor is now (the Deck's key).</summary>
    public async Task PasteLastAsync()
    {
        if (this.inserter == null || this.Recent.FirstOrDefault() is not { } last)
            return;
        await this.inserter.InsertAsync(last, this.Method, this.settings.VoiceTypingRestoreClipboard).ConfigureAwait(true);
    }

    /// <summary>
    /// Starts hands-free listening, or types what was said if it's listening: the Deck's key, which can't be held.
    /// </summary>
    public Task ToggleHandsFreeAsync()
    {
        if (this.State == VoiceTypingState.Listening)
        {
            this.gesture.Reset();
            return this.FinishAsync();
        }
        this.gesture.StartHandsFree();
        return this.BeginAsync();
    }

    /// <summary>
    /// <c>dictation.talk</c> held: listening from the trigger's way down, so the first word isn't lost, and what was said
    /// typed on its way up; called off (a tap, Esc, another key pressed with it), it's dropped.
    /// </summary>
    public Task<IAsyncDisposable> HoldAsync(CancellationToken ct)
    {
        this.heldFrom = this.time.GetUtcNow();
        _ = this.BeginAsync();
        return DeckHold.Of(() =>
        {
            if (ct.IsCancellationRequested)
                this.Cancel();
            else
                _ = this.FinishAsync();
        });
    }

    /// <summary>
    /// <c>dictation.talk</c> tapped, as the key's tap always was: while it listens hands free, the tap types what was said;
    /// otherwise a second tap within <see cref="PushToTalkGesture.DoubleTapGap"/> of the first listens hands free (where
    /// Settings offers the double tap), and a first tap does nothing yet. A trigger that can't be held (a Deck key) taps.
    /// </summary>
    public Task TapAsync()
    {
        var now = this.time.GetUtcNow();
        // The tap's own down, when a hold began it a moment ago; else the tap is all there is.
        var down = this.heldFrom is { } from && now - from < PressRules.TapTime ? from : now;
        this.heldFrom = null;
        if (this.State == VoiceTypingState.Listening)
        {
            this.lastTap = null;
            this.gesture.Reset();
            return this.FinishAsync();
        }
        if (this.settings.VoiceTypingDoubleTap && this.lastTap is { } previous && down - previous <= PushToTalkGesture.DoubleTapGap)
        {
            this.lastTap = null;
            this.gesture.StartHandsFree();
            return this.BeginAsync();
        }
        this.lastTap = now;
        return Task.CompletedTask;
    }

    InsertMethod Method => Enum.TryParse<InsertMethod>(this.settings.VoiceTypingInsert, out var method) ? method : InsertMethod.Paste;

    /// <summary>Watches for the key while Dictation is on, and follows Settings from then on.</summary>
    public void Start()
    {
        if (this.started || !this.IsSupported)
            return;
        this.started = true;
        // Esc comes to every owner; the rest only for Dictation's own key.
        this.key!.Changed += (_, e) =>
        {
            if (e.Owner == KeyOwner)
                this.OnKey(e.Event);
        };
        this.settings.Changed += (_, name) =>
        {
            if (name is nameof(DictationSettings.VoiceTypingOn) or nameof(DictationSettings.VoiceTypingKey))
                this.Follow();
            else if (name is nameof(DictationSettings.VoiceTypingDoubleTap))
                this.gesture.DoubleTap = this.settings.VoiceTypingDoubleTap;
        };
        this.gesture.DoubleTap = this.settings.VoiceTypingDoubleTap;
        this.Follow();
    }

    /// <summary>
    /// Watching while on, on the key Settings has. Not allowed yet: asked again whenever Settings is opened on it
    /// (<see cref="Follow"/> is public for that), as the system says nothing when Accessibility is turned on.
    /// </summary>
    public void Follow()
    {
        if (this.key == null)
            return;
        if (!this.settings.VoiceTypingOn)
        {
            this.Cancel();
            this.key.Stop(KeyOwner);
            this.Changed?.Invoke(this, EventArgs.Empty);
            return;
        }
        var watching = this.key.Watch(KeyOwner, this.Binding.Name);
        this.logger.LogInformation("Dictation on {Key}: {Watching}", this.Binding.Name, watching ? "watching" : "not allowed yet");
        if (watching)
            _ = this.speech.Audio.RequestAccess();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    void OnKey(GlobalKeyEvent e)
    {
        this.logger.LogDebug("Dictation key {Event} while {State}", e, this.State);
        var now = this.time.GetUtcNow();
        switch (e)
        {
            case GlobalKeyEvent.Down:
                this.Act(this.gesture.Down(now));
                break;
            case GlobalKeyEvent.Up:
                this.Act(this.gesture.Up(now));
                break;
            case GlobalKeyEvent.Escape when this.State == VoiceTypingState.Listening:
                this.gesture.Reset();
                this.Cancel();
                break;
            // ⌥ held for ⌥E, Ctrl for Ctrl+C: a shortcut, not dictation.
            case GlobalKeyEvent.OtherKey when this.State == VoiceTypingState.Listening && !this.gesture.IsHandsFree:
                this.gesture.Reset();
                this.Cancel();
                break;
        }
    }

    void Act(PushToTalkAction action)
    {
        switch (action)
        {
            case PushToTalkAction.Start:
                _ = this.BeginAsync();
                break;
            case PushToTalkAction.Finish:
                _ = this.FinishAsync();
                break;
            case PushToTalkAction.Cancel:
                this.Cancel();
                break;
            case PushToTalkAction.HandsFree:
                // The second tap: listen until the next press, from now.
                _ = this.BeginAsync();
                break;
        }
    }

    async Task BeginAsync()
    {
        if (this.State == VoiceTypingState.Listening)
            return;
        // Still working out the last one: starting again would throw its words away.
        if (this.State == VoiceTypingState.Working)
        {
            this.gesture.Reset();
            return;
        }
        // A phone heard only by a model on this computer; the computer's microphone by the engine Settings picks.
        if (this.speech.Hearing is not { } engine || (!this.speech.FromPhone && this.speech.NeedsModel))
        {
            this.gesture.Reset();
            this.Show(VoiceTypingState.Problem, this.l.NeedsModel);
            return;
        }
        // The Assistant's voice listening lets go of the turn first; captions and the Teleprompter go on hearing.
        await this.voiceInputs.TakeAsync(this).ConfigureAwait(true);
        if (this.State == VoiceTypingState.Listening)
            return;

        var mine = ++this.token;
        this.listenedFor = mine;
        // The last dictation's are done with (it isn't listening or working): they go before new ones are made.
        this.preview?.Dispose();
        this.session?.Dispose();
        this.session = new CancellationTokenSource();
        this.preview = CancellationTokenSource.CreateLinkedTokenSource(this.session.Token);
        this.heard.Clear();
        this.partial = "";
        this.SetHeard("");
        this.startedAt = this.time.GetUtcNow();
        this.Level = 0;
        this.engine = engine;
        this.live = engine == SpeechEngine.Platform;
        this.Show(VoiceTypingState.Listening, null);
        this.Cue(start: true);
        // The model loads (about a second for Parakeet) while you speak, not after.
        if (engine == SpeechEngine.Parakeet)
            _ = this.speech.ParakeetModels.PrepareAsync();

        try
        {
            this.speech.LevelChanged += this.OnLevel;
            if (this.live)
            {
                // The words as the computer's own recognizer hears them, phrase by phrase, joined as they come.
                var listening = await this.speech.ListenAsync(new SpeechListenOptions(), this.session.Token).ConfigureAwait(true);
                if (await this.LeftMeanwhileAsync(listening, mine).ConfigureAwait(true))
                    return;
                this.listening = listening;
                this.reading = this.ReadAsync(listening, mine);
            }
            else
            {
                // The audio itself, from the first connected of the microphones picked in Settings (the system's default
                // when none is), or the phone's, worked out whole when the dictation ends.
                this.pcm = new MemoryStream(AudioStartsAt);
                var into = this.pcm;
                var listening = await this.speech.ListenAsync(new SpeechListenOptions
                {
                    Words = false,
                    Audio = audio =>
                    {
                        lock (into)
                            into.Write(audio.Span);
                    }
                }, this.session.Token).ConfigureAwait(true);
                if (await this.LeftMeanwhileAsync(listening, mine).ConfigureAwait(true))
                    return;
                this.listening = listening;
                // Only Parakeet is quick enough to work the words out again every second; Whisper shows the meter alone.
                if (engine == SpeechEngine.Parakeet)
                    _ = this.PreviewAsync(mine, into, this.preview.Token);
            }
        }
        catch (Exception ex) when (mine != this.token)
        {
            // Called off, or finished, while the microphone came on: nothing to say.
            this.logger.LogDebug(ex, "Dictation ended as it started listening");
            return;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Dictation couldn't start listening");
            await this.StopListeningAsync(graceful: false).ConfigureAwait(true);
            this.gesture.Reset();
            this.Show(VoiceTypingState.Problem, ex is SpeechUnavailableException { Access: null } unavailable ? unavailable.Message : this.l.CouldntListen);
            return;
        }

        // Listening too long: it stops and types what it has.
        this.dispatcher.DispatchDelayed(Longest, () =>
        {
            if (mine == this.token && this.State == VoiceTypingState.Listening)
            {
                this.gesture.Reset();
                _ = this.FinishAsync();
            }
        });
    }

    /// <summary>
    /// The dictation was finished or called off while the listening started (the key let go at once): it leaves again, and
    /// says so, so the microphone isn't left on for it.
    /// </summary>
    async Task<bool> LeftMeanwhileAsync(SpeechListening listening, int mine)
    {
        if (mine == this.token && this.State == VoiceTypingState.Listening)
            return false;
        await listening.DisposeAsync().ConfigureAwait(true);
        return true;
    }

    /// <summary>What the computer's own recognizer hears for this dictation, until it leaves the listening.</summary>
    async Task ReadAsync(SpeechListening listening, int mine)
    {
        try
        {
            await foreach (var heard in listening)
            {
                if (heard.IsWords)
                    this.dispatcher.Dispatch(() => this.OnHeard(heard, mine));
                else
                    this.logger.LogDebug(heard.Error?.Exception, "Dictation's recognizer: {Message}", heard.Error?.Message);
            }
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Reading what Dictation hears");
        }
    }

    void OnHeard(SpeechHeard result, int mine)
    {
        // Words for a dictation that's over and done with (one started since has its own).
        if (mine != this.listenedFor)
            return;
        var text = result.Text.Trim();
        if (result.IsFinal)
        {
            if (text.Length > 0)
                this.heard.Add(text);
            this.partial = "";
        }
        else
        {
            this.partial = text;
        }
        this.SetHeard(String.Join(' ', this.heard.Append(this.partial).Where(t => t.Length > 0)));
    }

    /// <summary>
    /// While listening with Parakeet: the audio so far worked out every second, for the overlay. Stops when listening
    /// does (the token moves on), and the final transcription waits for one under way.
    /// </summary>
    async Task PreviewAsync(int mine, MemoryStream into, CancellationToken cancel)
    {
        try
        {
            while (mine == this.token && this.State == VoiceTypingState.Listening)
            {
                await Task.Delay(PreviewEvery, cancel).ConfigureAwait(true);
                // The stream's own buffer, not a copy: it's only ever appended to, so what's there up to its length
                // now stays as it is (a regrown buffer leaves this one alone), without copying megabytes a second.
                ReadOnlyMemory<byte> audio;
                lock (into)
                    audio = into.Length is >= ShortestAudio and <= PreviewLongest ? Written(into) : ReadOnlyMemory<byte>.Empty;
                if (audio.Length > 0)
                {
                    var text = await this.TranscribeOneAtATimeAsync(audio, cancel).ConfigureAwait(true);
                    if (mine == this.token && this.State == VoiceTypingState.Listening)
                        this.SetHeard(text.Trim());
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Called off, or finished: the final transcription has the last word.
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Dictation's words so far");
        }
    }

    static ReadOnlyMemory<byte> Written(MemoryStream stream) => new(stream.GetBuffer(), 0, (int)stream.Length);

    void SetHeard(string text)
    {
        if (text == this.Heard)
            return;
        this.Heard = text;
        this.HeardChanged?.Invoke(this, EventArgs.Empty);
    }

    void OnLevel(object? sender, double level) => this.dispatcher.Dispatch(() =>
    {
        this.Level = level;
        this.LevelChanged?.Invoke(this, EventArgs.Empty);
    });

    /// <summary>
    /// Leaves the listening, returning the audio kept. Gracefully (the dictation finished), the phrase being said is heard
    /// to its end first: the last words aren't lost. Called off, it leaves at once.
    /// </summary>
    async Task<ReadOnlyMemory<byte>> StopListeningAsync(bool graceful)
    {
        // This session's, taken before the first await: a dictation started meanwhile keeps its own.
        var listening = this.listening;
        var reading = this.reading;
        var kept = this.pcm;
        this.listening = null;
        this.reading = null;
        this.pcm = null;
        this.speech.LevelChanged -= this.OnLevel;

        if (listening != null)
        {
            try
            {
                if (graceful)
                    await listening.StopAsync().ConfigureAwait(true);
                else
                    await listening.DisposeAsync().ConfigureAwait(true);
                // Every word it heard handed on before the dictation is worked out.
                if (reading != null)
                    await reading.ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                this.logger.LogDebug(ex, "Leaving the listening");
            }
        }
        if (kept == null)
            return ReadOnlyMemory<byte>.Empty;
        // Nothing writes to it any more: its buffer is handed on as it is.
        lock (kept)
            return Written(kept);
    }

    string IVoiceInput.Id => "dictation";

    bool IVoiceInput.IsListening => this.State == VoiceTypingState.Listening;

    /// <summary>Another feature's key was pressed while listening: what was said so far is typed, as letting go does.</summary>
    Task IVoiceInput.LetGoAsync() => this.dispatcher.DispatchAsync(() =>
    {
        this.gesture.Reset();
        return this.FinishAsync();
    });

    string IVoiceInput.Name => this.l.Name;

    /// <summary>Wherever it can type into apps: the phone needs no key, so the key's own support doesn't matter.</summary>
    bool IVoiceInput.CanStartRemotely => this.inserter != null;

    string? IVoiceInput.RemoteProblem
        => this.inserter == null ? this.l.RemoteUnsupported
            : !this.settings.VoiceTypingOn ? this.l.RemoteOff
            : !this.inserter.IsTrusted ? this.l.RemoteNotAllowed
            : null;

    /// <summary>The phone's button: listening hands free (the key's gestures can't end it) until the phone stops.</summary>
    Task IVoiceInput.StartRemotelyAsync() => this.dispatcher.DispatchAsync(() =>
    {
        if (this.State == VoiceTypingState.Listening)
            return Task.CompletedTask;
        this.gesture.StartHandsFree();
        return this.BeginAsync();
    });

    /// <summary>The phone let go, or went: what it said is typed. Not waited for, so the phone's next words aren't held up.</summary>
    Task IVoiceInput.StopRemotelyAsync()
    {
        this.dispatcher.Dispatch(() =>
        {
            this.gesture.Reset();
            _ = this.FinishAsync();
        });
        return Task.CompletedTask;
    }

    async Task FinishAsync()
    {
        if (this.State != VoiceTypingState.Listening)
            return;
        var mine = ++this.token;
        // A words-so-far transcription under way would hold the final one up: it's called off.
        this.preview?.Cancel();
        this.Show(VoiceTypingState.Working, null);
        var audio = await this.StopListeningAsync(graceful: true).ConfigureAwait(true);

        string text;
        try
        {
            text = await this.TranscribeAsync(audio).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Dictation couldn't transcribe");
            this.Show(VoiceTypingState.Problem, this.l.CouldntTranscribe);
            return;
        }
        if (mine != this.token)
            return;

        var tidy = VoiceTypingText.Tidy(text, this.settings.VoiceTypingFillers, VoiceTypingText.ParseReplacements(this.settings.VoiceTypingReplacements), this.settings.VoiceTypingSpaceAfter);
        if (tidy.Trim().Length == 0)
        {
            this.Show(VoiceTypingState.Problem, this.l.NothingHeard);
            return;
        }

        // Kept first, so words that couldn't go in can still be copied from the recent list.
        this.Remember(tidy.Trim());
        this.SetHeard(tidy.Trim());
        InsertResult result;
        try
        {
            result = await this.inserter!.InsertAsync(tidy, this.Method, this.settings.VoiceTypingRestoreClipboard).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Dictation couldn't type the text in");
            this.Show(VoiceTypingState.Problem, this.l.CouldntType);
            return;
        }
        this.Cue(start: false);
        if (result == InsertResult.LeftOnClipboard)
            this.Show(VoiceTypingState.Problem, this.l.OnClipboard);
        else
            this.Show(VoiceTypingState.Done, null);
    }

    async Task<string> TranscribeAsync(ReadOnlyMemory<byte> audio)
    {
        if (this.live)
            return String.Join(' ', this.heard.Append(this.partial).Where(t => t.Length > 0));
        // Under a quarter of a second of sound: nothing worth sending.
        if (audio.Length < ShortestAudio || VoiceTypingText.IsSilent(audio.Span))
            return "";
        return await this.TranscribeOneAtATimeAsync(audio, CancellationToken.None).ConfigureAwait(true);
    }

    async Task<string> TranscribeOneAtATimeAsync(ReadOnlyMemory<byte> audio, CancellationToken cancel)
    {
        await this.transcribing.WaitAsync(cancel).ConfigureAwait(true);
        try
        {
            if (this.engine == SpeechEngine.Parakeet)
                return (await this.speech.Parakeet.TranscribePcm16Async(audio, 16000, cancellationToken: cancel).ConfigureAwait(true)).Text;
            var samples = WhisperAudio.FromPcm16(audio.Span, 16000);
            return (await this.speech.Whisper.TranscribeSamplesAsync(samples, cancellationToken: cancel).ConfigureAwait(true)).Text;
        }
        finally
        {
            this.transcribing.Release();
        }
    }

    void Remember(string text)
    {
        var recent = this.settings.VoiceTypingRecent.Prepend(text).Take(RecentCount).ToList();
        this.settings.VoiceTypingRecent = recent;
        this.guide?.Mark(DictationGuide.Dictated);
    }

    /// <summary>Calls off listening: nothing is typed.</summary>
    public void Cancel()
    {
        if (this.State != VoiceTypingState.Listening)
            return;
        ++this.token;
        this.session?.Cancel();
        _ = this.StopListeningAsync(graceful: false);
        this.Show(VoiceTypingState.Idle, null);
    }

    void Show(VoiceTypingState state, string? message)
    {
        this.State = state;
        this.Message = message;
        this.Changed?.Invoke(this, EventArgs.Empty);
        if (state is not (VoiceTypingState.Done or VoiceTypingState.Problem))
            return;
        var mine = ++this.token;
        this.dispatcher.DispatchDelayed(state == VoiceTypingState.Done ? DoneFor : ProblemFor, () =>
        {
            if (mine == this.token)
                this.Show(VoiceTypingState.Idle, null);
        });
    }

    void Cue(bool start)
    {
        if (this.settings.VoiceTypingSounds)
            this.inserter?.PlayCue(start);
    }
}

/// <summary>Dictation's Get started steps, by id (stored once done: never renamed).</summary>
public static class DictationGuide
{
    /// <summary>Dictation is on (checked).</summary>
    public const string TurnedOn = "dictation.on";

    /// <summary>It may watch its key and type (checked).</summary>
    public const string Allowed = "dictation.access";

    /// <summary>The speech engine is ready (checked).</summary>
    public const string Model = "dictation.model";

    /// <summary>Something was dictated.</summary>
    public const string Dictated = "dictation.first";
}
