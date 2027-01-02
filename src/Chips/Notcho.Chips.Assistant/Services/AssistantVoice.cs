using Microsoft.Extensions.Logging;
using Notcho.Chips;
using Notcho.Platform;
using Shiny.AiConversation;
using Shiny.AiConversation.Voice;
using Shiny.AiConversation.Voice.Infrastructure;
using Shiny.Audio;
using Shiny.Speech;

namespace Notcho.Services;

/// <summary>
/// Talking to the Assistant: a key pressed anywhere (its own <see cref="IGlobalKey"/> owner, <see cref="KeyOwner"/>)
/// opens the notch on the Assistant and listens, puts what's said into the open conversation (a new one when the list
/// shows), and reads the reply aloud while it shows in the tab. Shiny.AiConversation.Voice's conversation does the
/// listening, the turn and the speaking; this keeps it on the conversation the tab has open.
/// </summary>
/// <remarks>
/// Only on while <see cref="AssistantSettings.AssistantVoiceOn"/>; it can be on with Dictation, each on its own key, and
/// the key pressed last has the turn (<see cref="VoiceInputs"/>): pressing Dictation's while this listens or reads a reply
/// pauses it (out of the listening, the reply silent, still shown), until this key is pressed again. Captions and the
/// Teleprompter hear alongside it whatever it does: the listening is shared (<see cref="SpeechToText.ListenAsync"/>). Pressing
/// the key while a reply is read stops it and listens again; Esc stops it. A paired phone can be its microphone (the
/// Deck's Microphone page): its button is the key, and while it's attached the voice hears the phone, by Parakeet or
/// Whisper on this computer (<see cref="SpeechToText.FromPhone"/>), reply and all.
/// </remarks>
[Singleton(AsSelf = true)]
public sealed class AssistantVoice : IVoiceInput
{
    /// <summary>The Assistant's name for its key with <see cref="IGlobalKey"/>.</summary>
    public const string KeyOwner = "Assistant";

    readonly IGlobalKey? key;
    readonly AssistantService assistant;
    readonly AssistantSettings settings;
    readonly AiClients clients;
    readonly AssistantVoiceLocalized l;
    readonly INotches notches;
    readonly VoiceInputs voiceInputs;
    /// <summary>Tells Get started when the person has talked to the Assistant.</summary>
    readonly GuideMarks? guide;
    readonly IDispatcher dispatcher;
    readonly ILogger logger;
    readonly VoiceConversation voice;
    /// <summary>What the voice hears through: ending its listening ends the phrase being said, as a held trigger's way up does.</summary>
    readonly AssistantSpeechToText hearing;
    readonly TimeProvider time;
    /// <summary>When <c>assistant.talk</c>'s last hold was called off by a tap: the tap that follows carries on with the listening it began.</summary>
    DateTimeOffset? tappedFrom;
    readonly SemaphoreSlim gate = new(1, 1);
    CancellationTokenSource? following;
    bool started;
    bool turnHeard;

    public AssistantVoice(
        IEnumerable<IGlobalKey> keys,
        SpeechToText speech,
        SpeechOutput speakers,
        IEnumerable<ITextToSpeechService> voices,
        IEnumerable<IAudioPlayer> players,
        AssistantService assistant,
        AssistantSettings settings,
        AiClients clients,
        Notcho.Services.AssistantVoiceLocalized l,
        INotches notches,
        VoiceInputs voiceInputs,
        IDispatcher dispatcher,
        TimeProvider time,
        ILoggerFactory logging,
        GuideMarks? guide = null)
    {
        this.guide = guide;
        this.key = keys.FirstOrDefault();
        this.assistant = assistant;
        this.settings = settings;
        this.clients = clients;
        this.l = l;
        this.notches = notches;
        this.voiceInputs = voiceInputs;
        this.dispatcher = dispatcher;
        this.logger = logging.CreateLogger<AssistantVoice>();
        this.time = time;
        var player = players.FirstOrDefault();
        this.hearing = new AssistantSpeechToText(speech);
        this.voice = new VoiceConversation(
            this.hearing,
            new AssistantTextToSpeech(voices.FirstOrDefault(), settings, speakers),
            new DefaultSoundProvider(player),
            time,
            player,
            null,
            logging.CreateLogger<VoiceConversation>());
        // Whatever lets the conversation go (another opened, the list, a delete) lets the voice go from it first.
        assistant.BeforeRelease = this.DetachAsync;
    }

    /// <summary>The platform has a key to watch (Linux doesn't).</summary>
    public bool IsSupported => this.key != null;

    /// <summary>The key can be watched: on a Mac, Accessibility is allowed.</summary>
    public bool IsTrusted => this.key?.IsTrusted == true;

    public void RequestTrust() => this.key?.RequestTrust();

    /// <summary>Watching for the key now (on, and allowed).</summary>
    public bool IsWatching => this.key?.Watched.ContainsKey(KeyOwner) == true;

    /// <summary>The keys that can be pressed to talk: those no other feature is watching.</summary>
    public IReadOnlyList<KeyBinding> Bindings => (this.key?.Bindings ?? []).Select(KeyBinding.Find).OfType<KeyBinding>().ToList();

    public KeyBinding Binding => KeyBinding.Resolve(this.settings.AssistantVoiceKey, this.key?.Bindings ?? []);

    public VoiceState State => this.voice.State;

    /// <summary>What was last heard, while it's being listened to or answered; empty otherwise.</summary>
    public string Heard { get; private set; } = "";

    /// <summary>The voice's state or what it heard changed (on the main thread).</summary>
    public event EventHandler? Changed;

    /// <summary>Watches for the key while it's on, and follows Settings from then on.</summary>
    public void Start()
    {
        if (this.started || !this.IsSupported)
            return;
        this.started = true;
        this.key!.Changed += (_, e) =>
        {
            if (e.Owner == KeyOwner && e.Event == GlobalKeyEvent.Down)
                _ = this.TalkAsync();
            else if (e.Event == GlobalKeyEvent.Escape && this.voice.State != VoiceState.Off)
                _ = this.voice.StopSpeaking();
        };
        this.settings.Changed += (_, name) =>
        {
            if (name is nameof(AssistantSettings.AssistantVoiceOn) && !this.settings.AssistantVoiceOn)
                _ = this.DetachAsync();
            if (name is nameof(AssistantSettings.AssistantVoiceOn) or nameof(AssistantSettings.AssistantVoiceKey))
                this.Follow();
        };
        this.Follow();
    }

    /// <summary>
    /// Watching while on, on the key Settings has. Not allowed yet: asked again whenever Settings is opened on it, as the
    /// system says nothing when Accessibility is turned on.
    /// </summary>
    public void Follow()
    {
        if (this.key == null)
            return;
        if (!this.settings.AssistantVoiceOn)
        {
            this.key.Stop(KeyOwner);
            return;
        }
        var watching = this.key.Watch(KeyOwner, this.Binding.Name);
        this.logger.LogInformation("Assistant voice on {Key}: {Watching}", this.Binding.Name, watching ? "watching" : "not allowed yet");
    }

    /// <summary>
    /// The key, or the tab's microphone: the notch opens on the Assistant, the voice joins the open conversation (a new
    /// one from the list), and it listens. Pressed while a reply is read, that stops and it listens again.
    /// </summary>
    public async Task TalkAsync()
    {
        await this.gate.WaitAsync();
        try
        {
            this.dispatcher.Dispatch(() => this.notches.OpenPinned(AssistantChip.TabId));
            var session = await this.assistant.EnsureOpenAsync();
            if (session == null)
                return;
            if (!ReferenceEquals(this.voice.Session, session))
                await this.AttachAsync(session);
            // Dictation listening types what it has and lets go; paused for it before, the voice comes back.
            await this.voiceInputs.TakeAsync(this);
            if (this.voice.State == VoiceState.Paused)
                await this.voice.Resume();
            await this.voice.PushToTalk();
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Talking to the Assistant");
        }
        finally
        {
            this.gate.Release();
        }
    }

    /// <summary>
    /// <c>assistant.talk</c> held: talking from the trigger's way down, as the key's press does, and the phrase being said
    /// ended on its way up, taken as said (the voice's own listening left, as its pause would). Called off (a tap, Esc,
    /// another key with it), the listening carries on until the person pauses, as after a press of the key.
    /// </summary>
    public Task<IAsyncDisposable> HoldAsync(CancellationToken ct)
    {
        this.tappedFrom = null;
        _ = this.TalkAsync();
        return Notcho.Services.Deck.DeckHold.Of(() =>
        {
            if (ct.IsCancellationRequested)
                this.tappedFrom = this.time.GetUtcNow();
            else
                _ = this.EndPhraseAsync();
        });
    }

    /// <summary>
    /// <c>assistant.talk</c> tapped: talking, as the key's press does, until the person pauses. The tap that ends a hold a
    /// moment ago carries on with the listening the hold began, rather than starting it again.
    /// </summary>
    public Task TapAsync()
    {
        var carryOn = this.tappedFrom is { } from && this.time.GetUtcNow() - from < Notcho.Services.Deck.PressRules.TapTime;
        this.tappedFrom = null;
        return carryOn ? Task.CompletedTask : this.TalkAsync();
    }

    /// <summary>Esc: a reply being read stops, as the key's Esc does.</summary>
    public Task EscapeAsync() => this.voice.State != VoiceState.Off ? this.voice.StopSpeaking() : Task.CompletedTask;

    /// <summary>The phrase being said is ended now and taken as said: the listening is left once it's heard to its end.</summary>
    async Task EndPhraseAsync()
    {
        try
        {
            if (this.hearing.IsListening)
                await this.hearing.Stop();
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Ending what's said to the Assistant");
        }
    }

    string IVoiceInput.Id => "assistant";

    /// <summary>Listening, waiting for the reply, or reading it: a reply read aloud would be heard by the other.</summary>
    bool IVoiceInput.IsListening => this.voice.State is not (VoiceState.Off or VoiceState.Paused or VoiceState.WaitingForWakeWord);

    /// <summary>Dictation's key was pressed: the reply stops being read and the microphone closes until this key's next press.</summary>
    async Task IVoiceInput.LetGoAsync()
    {
        try
        {
            await this.voice.Pause();
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Letting go of the microphone for Dictation");
        }
    }

    string IVoiceInput.Name => this.l.Name;

    /// <summary>Everywhere: talking from a phone needs no key.</summary>
    bool IVoiceInput.CanStartRemotely => true;

    string? IVoiceInput.RemoteProblem
        => !this.settings.AssistantVoiceOn ? this.l.VoiceOff
            : this.settings.CurrentProvider() is not { } provider || this.clients.Problem(provider) != null ? this.l.NoService
            : null;

    /// <summary>The phone's button down: as the key's press, the notch opening on the Assistant and the voice listening.</summary>
    Task IVoiceInput.StartRemotelyAsync() => this.TalkAsync();

    /// <summary>
    /// The phone's button up: nothing to do here, as the phone's audio has ended and the recognizer has finished the phrase,
    /// which the voice takes as said.
    /// </summary>
    Task IVoiceInput.StopRemotelyAsync() => Task.CompletedTask;

    async Task AttachAsync(IAiSession session)
    {
        await this.DetachCoreAsync();
        var access = await this.voice.RequestAccess();
        if (access != Shiny.AccessState.Available)
            this.logger.LogInformation("Assistant voice: speech recognition is {Access}", access);
        await this.voice.Attach(session, new VoiceOptions
        {
            // Pressed to talk, never listening for a word: nothing is heard unless asked.
            WakeWord = null,
            Interruption = InterruptionMode.QuietWords,
            ToolAcknowledgement = null
        });
        var cts = new CancellationTokenSource();
        this.following = cts;
        _ = this.FollowAsync(cts.Token);
    }

    /// <summary>Lets the voice go from the conversation (turned off, or the conversation closed).</summary>
    public async Task DetachAsync()
    {
        await this.gate.WaitAsync();
        try
        {
            await this.DetachCoreAsync();
        }
        finally
        {
            this.gate.Release();
        }
    }

    async Task DetachCoreAsync()
    {
        this.following?.Cancel();
        this.following?.Dispose();
        this.following = null;
        if (this.voice.Session != null)
            await this.voice.Detach();
        this.Heard = "";
        this.Raise();
    }

    /// <summary>
    /// Follows the voice: what's heard and its state for the tab, and the view given the conversation again once a
    /// spoken turn has ended (the AgentView shows what it ran itself, not what the voice did).
    /// </summary>
    async Task FollowAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var e in this.voice.GetEvents(ct))
                await this.OnVoiceAsync(e);
        }
        catch (OperationCanceledException)
        {
            // Let go.
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Following the Assistant's voice");
        }
    }

    async Task OnVoiceAsync(VoiceEvent e)
    {
        switch (e)
        {
            case InterimTranscript interim:
                this.Heard = interim.Text;
                this.Raise();
                break;

            case FinalTranscript final:
                this.Heard = final.Text;
                this.guide?.Mark(AssistantGuide.Talked);
                this.turnHeard = true;
                this.Raise();
                break;

            case VoiceStateChanged { State: VoiceState.Thinking }:
                // The words are in the conversation now: shown at once, with the reply to follow.
                this.Raise();
                await this.assistant.ReloadAsync();
                break;

            case VoiceStateChanged changed:
                if ((changed.State is VoiceState.Off or VoiceState.Listening or VoiceState.FollowUp) && this.turnHeard)
                {
                    this.turnHeard = false;
                    await this.assistant.ReloadAsync();
                }
                if (changed.State == VoiceState.Off)
                    this.Heard = "";
                this.Raise();
                break;

            case VoiceError error:
                this.logger.LogWarning(error.Error, "The Assistant's voice");
                break;
        }
    }

    void Raise() => this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));
}
