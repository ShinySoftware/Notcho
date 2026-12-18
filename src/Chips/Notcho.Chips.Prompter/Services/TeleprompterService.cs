using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Speech;

namespace Notcho.Services;

/// <summary>
/// The teleprompter's state: whether it is running and how far it has scrolled. The notch reads the
/// offset on every frame and scrolls its text to it.
/// </summary>
/// <remarks>
/// Three ways to move (<see cref="PrompterGuidance"/>), picked in Settings, and play starts the one picked: the timer
/// scrolls at a set speed; listening follows the reader's voice through the script word by word, with the speech to text
/// Settings picks (the computer's own, or Whisper, which moves a phrase at a time); or the timer scrolls only while a
/// voice is heard. The voice modes join the listening every feature shares (<see cref="SpeechToText.ListenAsync"/>), so
/// they go on following while someone dictates, talks to the Assistant or has captions up.
/// </remarks>
[Singleton]
public sealed class TeleprompterService
{
    /// <summary>How long the screen waits for the tab before it measures the script itself: the tab measures on every frame.</summary>
    static readonly TimeSpan LeadFor = TimeSpan.FromSeconds(1);

    readonly PrompterSettings settings;
    readonly IDispatcherTimer timer;
    readonly TimeProvider time;
    readonly IDispatcher dispatcher;
    readonly SpeechToText speech;
    readonly ILogger logger;
    readonly TeleprompterServiceLocalized l;
    /// <summary>The Teleprompter's share of the listening, while it follows a voice.</summary>
    SpeechListening? listening;
    readonly VoicePacer pacer = new();
    DateTimeOffset lastTick;
    /// <summary>When the tab last measured the script: until a second has gone by, the screen doesn't.</summary>
    DateTimeOffset lastLead = DateTimeOffset.MinValue;
    /// <summary>The text size the script was measured at: the speed is the tab's points, so it's scaled to the screen's.</summary>
    double measuredFontSize;
    /// <summary>
    /// Where it is, 0 to 1, while there's no layout to work it out from: the last place before the script or its size
    /// changed, or a phone's seek before the tab ever laid the script out.
    /// </summary>
    double heldProgress;
    /// <summary>A phone sought while there was no layout: the tab goes there once it measures the script.</summary>
    bool seekPending;

    public TeleprompterService(PrompterSettings settings, IDispatcher dispatcher, TimeProvider time, SpeechToText speech, ILogger<TeleprompterService> logger, Notcho.Services.TeleprompterServiceLocalized l)
    {
        this.l = l;
        this.settings = settings;
        this.time = time;
        this.dispatcher = dispatcher;
        this.logger = logger;
        this.timer = dispatcher.CreateTimer();
        this.timer.Interval = TimeSpan.FromMilliseconds(33);
        this.timer.Tick += (_, _) => this.OnTick();

        this.Follower = new ScriptFollower(this.Script);
        settings.Changed += (_, key) =>
        {
            // A new script starts the voice over from its first word. Subscribed before the notch's own
            // handler, so the tab it rebuilds already reads the new words.
            if (key == nameof(PrompterSettings.TeleprompterScript))
                this.Follower = new ScriptFollower(this.Script);
            // Laid out afresh at another size: the height the tab measured is the old layout's. Phones keep being told
            // the last place until it's measured again, rather than jumping to the top.
            if (key is nameof(PrompterSettings.TeleprompterScript) or nameof(PrompterSettings.TeleprompterFontSize) or nameof(PrompterSettings.TeleprompterWidth))
            {
                this.heldProgress = this.Progress;
                this.ScriptHeight = 0;
                // Put back at the same share once it's measured again, whoever measures.
                this.seekPending = true;
            }
            // Another way to move while it plays: it pauses, and play starts the new one.
            else if (key is nameof(PrompterSettings.TeleprompterGuidance) or nameof(PrompterSettings.TeleprompterFollowVoice))
            {
                this.ListenProblem = null;
                if (this.IsPlaying)
                    this.Pause();
            }
        };

        this.speech = speech;
        // Another engine, or Whisper's model arriving: the bar says whether it can listen.
        this.speech.Changed += (_, _) => this.dispatcher.Dispatch(() => this.StateChanged?.Invoke(this, EventArgs.Empty));
    }

    /// <summary>The recognizer every speech-to-text part of Notcho shares, for the notes it shows when it can't listen.</summary>
    public SpeechToText Speech => this.speech;

    public bool IsRunning { get; private set; }

    /// <summary>Following the reader's voice instead of scrolling on a timer.</summary>
    public bool IsListening { get; private set; }

    /// <summary>This computer can follow a voice: with its own recognizer, or with Whisper (on Linux, the only one).</summary>
    public bool CanListen => this.speech.IsSupported;

    /// <summary>It can, and Settings picked one of the voice modes: play turns the microphone on.</summary>
    public bool CanFollowVoice => this.CanListen && this.settings.TeleprompterGuidance != PrompterGuidance.Scroll;

    /// <summary>How play moves the script: Settings' choice, or the timer where there's no recognizer to listen with.</summary>
    public PrompterGuidance Guidance => this.CanListen ? this.settings.TeleprompterGuidance : PrompterGuidance.Scroll;

    /// <summary>Rolling or listening: play was pressed and pause wasn't.</summary>
    public bool IsPlaying => this.IsRunning || this.IsListening;

    /// <summary>
    /// The script moving on its own now: the timer runs, and in the voice-activated mode a voice is being heard. What
    /// phones glide by.
    /// </summary>
    public bool IsScrolling => this.IsRunning && (this.Guidance != PrompterGuidance.Voice || this.IsSpeaking);

    /// <summary>The speed in the points the script was measured in: the tab's, or the screen's at its bigger size.</summary>
    double PointsPerSecond => this.Speed * (this.measuredFontSize > 0 ? this.measuredFontSize / this.FontSize : 1);

    /// <summary>How far through the script it moves a second, 0 when it isn't moving or hasn't been measured: what phones glide by.</summary>
    public double ProgressRate => this.IsScrolling && this.ScriptHeight > 0 ? this.PointsPerSecond / this.ScriptHeight : 0;

    /// <summary>Voice-activated, and a voice was heard a moment ago: the script scrolls.</summary>
    public bool IsSpeaking { get; private set; }

    /// <summary>
    /// The word at the reading line of whatever shows the script, for keys that move a sentence or a page from where the
    /// timer has got to (it moves no word). Set by the tab while it shows.
    /// </summary>
    public Func<int>? WordInView { get; set; }

    /// <summary>Why listening couldn't start (no permission, say), until it next does.</summary>
    public string? ListenProblem { get; private set; }

    /// <summary>The script as words, and the one the reader is on.</summary>
    public ScriptFollower Follower { get; private set; }

    /// <summary>Points scrolled from the top of the script.</summary>
    public double Offset { get; private set; }

    /// <summary>
    /// How far the script scrolls before it's all gone by, in points, as the tab last laid it out; 0 until the tab has
    /// (or since the script or its size changed). Offset over this is how far through the script it is, which is what
    /// phones are told, since they lay the words out at their own size.
    /// </summary>
    public double ScriptHeight { get; private set; }

    /// <summary>
    /// How far through the script, 0 to 1, as a share of <see cref="ScriptHeight"/>: what phones are told, since each
    /// lays the words out at its own size. Until the tab has measured, the last place known.
    /// </summary>
    public double Progress => this.ScriptHeight > 0 ? Math.Clamp(this.Offset / this.ScriptHeight, 0, 1) : this.heldProgress;

    /// <summary>
    /// The tab (or, while no tab shows, the screen: <paramref name="leads"/> false) measured the script, at a text size. A
    /// phone's seek from before it had is carried out now, in the same scroll; measured afresh at another height, the
    /// place is kept as a share of it, so changing who measures never jumps.
    /// </summary>
    /// <returns>Whether the measure was taken: the place is in this view's points.</returns>
    public bool Measured(double height, double fontSize, bool leads = true)
    {
        if (height <= 0)
            return false;
        var now = this.time.GetUtcNow();
        if (leads)
            this.lastLead = now;
        else if (now - this.lastLead < LeadFor)
            return false;
        if (this.ScriptHeight > 0 && Math.Abs(height - this.ScriptHeight) > 0.5 && !this.seekPending)
            this.Offset = this.Offset * height / this.ScriptHeight;
        this.ScriptHeight = height;
        this.measuredFontSize = fontSize;
        if (this.seekPending)
        {
            this.seekPending = false;
            this.Offset = this.heldProgress * height;
        }
        return true;
    }

    public string Script => this.settings.TeleprompterScript;
    public double FontSize => this.settings.TeleprompterFontSize;
    public double Speed => this.settings.TeleprompterSpeed;
    public double Width => this.settings.TeleprompterWidth;
    public double Height => this.settings.TeleprompterHeight;

    /// <summary>Raised ~30 times a second while running.</summary>
    public event EventHandler? Scrolled;

    /// <summary>Started, paused or restarted.</summary>
    public event EventHandler? StateChanged;

    /// <summary>The reader moved on to another word.</summary>
    public event EventHandler? WordChanged;

    /// <summary>Voice-activated: a voice started or stopped being heard, so the script started or stopped scrolling.</summary>
    public event EventHandler? SpeakingChanged;

    /// <summary>Esc, or the end of the script: the screen goes, and the tab gives the keyboard back.</summary>
    public event EventHandler? Stopped;

    /// <summary>Play or pause, the way Settings picked: the timer, the voice, or the timer while a voice is heard.</summary>
    public void Toggle()
    {
        if (this.IsPlaying)
            this.Pause();
        else
            _ = this.PlayAsync();
    }

    /// <summary>Starts the way Settings picked. Played at the end, it starts again from the top.</summary>
    public async Task PlayAsync()
    {
        if (this.IsPlaying)
            return;
        if (this.AtEnd)
            this.Restart();
        if (this.Guidance != PrompterGuidance.Scroll)
        {
            await this.StartListening();
            if (!this.IsListening || this.Guidance != PrompterGuidance.Voice)
                return;
        }
        this.pacer.Reset();
        this.IsSpeaking = false;
        this.IsRunning = true;
        this.lastTick = this.time.GetUtcNow();
        this.timer.Start();
        this.StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Stops the timer and the microphone, keeping the place.</summary>
    public void Pause()
    {
        var was = this.IsPlaying;
        this.IsRunning = false;
        this.IsSpeaking = false;
        this.timer.Stop();
        if (this.IsListening)
            _ = this.StopListening();
        else if (was)
            this.StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The script has all gone by: the timer ran it off the end, or the voice read its last word.</summary>
    bool AtEnd => this.Guidance == PrompterGuidance.Words
        ? this.Follower.IsAtEnd
        : this.ScriptHeight > 0 && this.Offset >= this.ScriptHeight;

    /// <summary>A key or a tap: moves the place, plays, pauses or stops.</summary>
    public void Move(PrompterMove move)
    {
        var follower = this.Follower;
        // The word moves start from the marked word, unless the timer has carried the script on past it.
        var from = this.Guidance == PrompterGuidance.Words || (!this.IsRunning && follower.Current >= 0)
            ? follower.Current
            : this.WordInView?.Invoke() ?? follower.Current;
        switch (move)
        {
            case PrompterMove.Toggle:
                this.Toggle();
                break;
            case PrompterMove.Stop:
                this.Pause();
                this.Stopped?.Invoke(this, EventArgs.Empty);
                break;
            case PrompterMove.Start:
                this.Restart();
                break;
            case PrompterMove.ScreenUp:
                this.Nudge(-this.Height * 0.8);
                break;
            case PrompterMove.ScreenDown:
                this.Nudge(this.Height * 0.8);
                break;
            case PrompterMove.PreviousWord:
                this.JumpTo(Math.Max(0, from - 1));
                break;
            case PrompterMove.NextWord:
                this.JumpTo(from + 1);
                break;
            case PrompterMove.PreviousSentence:
                this.JumpTo(follower.SentenceFrom(Math.Max(0, from), forward: false));
                break;
            case PrompterMove.NextSentence:
                this.JumpTo(follower.SentenceFrom(from, forward: true));
                break;
            case PrompterMove.PreviousPage:
                this.JumpTo(follower.PageStart(this.PageBack(from)));
                break;
            case PrompterMove.NextPage:
                this.JumpTo(follower.PageStart(follower.PageOf(Math.Max(0, from)) + 1));
                break;
        }
    }

    /// <summary>Back a page: to the start of this one, or the one before when it's already at its start.</summary>
    int PageBack(int from)
    {
        var page = this.Follower.PageOf(Math.Max(0, from));
        return from > this.Follower.PageStart(page) ? page : page - 1;
    }

    /// <summary>How many pages the script has, and the one being read (from 0).</summary>
    public (int Page, int Count) Pages
    {
        get
        {
            var from = this.Guidance == PrompterGuidance.Words || !this.IsRunning ? this.Follower.Current : this.WordInView?.Invoke() ?? this.Follower.Current;
            return (this.Follower.PageOf(Math.Max(0, from)), this.Follower.PageStarts.Count);
        }
    }

    /// <summary>
    /// Puts the reader on a word, tapped or reached by a key: it's marked, the script scrolls to it, and the voice expects
    /// it next. The timer, running, carries on from there.
    /// </summary>
    public void JumpTo(int word)
    {
        if (word < 0)
            return;
        this.seekPending = false;
        this.Follower.JumpTo(word);
        this.WordChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Restart()
    {
        this.Offset = 0;
        this.heldProgress = 0;
        this.seekPending = false;
        this.Follower.Reset();
        this.WordChanged?.Invoke(this, EventArgs.Empty);
        this.Scrolled?.Invoke(this, EventArgs.Empty);
        this.StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Nudge(double points)
    {
        this.seekPending = false;
        this.Offset = Math.Max(0, this.Offset + points);
        this.Scrolled?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Scrolls to a point the tab worked out: where the word being read is.</summary>
    public void SeekTo(double offset)
    {
        this.seekPending = false;
        this.Offset = Math.Max(0, offset);
        this.Scrolled?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Scrolls to a share of the script, 0 to 1: a phone dragged its own copy there. Before the tab has laid the script
    /// out there's no height to scale by, so it's held and the tab goes there when it measures.
    /// </summary>
    public void SeekToProgress(double progress)
    {
        progress = Math.Clamp(progress, 0, 1);
        if (this.ScriptHeight > 0)
        {
            this.SeekTo(progress * this.ScriptHeight);
            return;
        }
        this.heldProgress = progress;
        this.seekPending = true;
        this.Scrolled?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The microphone on or off: the phone's and the Deck's voice button, which is play in the voice modes.</summary>
    public Task ToggleListening()
    {
        if (this.IsListening)
        {
            this.Pause();
            return Task.CompletedTask;
        }
        return this.CanFollowVoice ? this.PlayAsync() : Task.CompletedTask;
    }

    async Task StartListening()
    {
        if (this.IsListening || !this.CanFollowVoice)
            return;
        // Whisper without its model: the bar says so, with the way to Settings, rather than failing here.
        if (!this.speech.IsReady)
        {
            this.ListenProblem = SpeechText.NeedsModel;
            this.StateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        try
        {
            // Joined alongside whatever else listens: Dictation, the Assistant and captions hear the same words.
            var listening = await this.speech.ListenAsync(new SpeechListenOptions
            {
                // On the device where it can be: no network round trip, and no cap on a session's length.
                PreferOnDevice = true,
                // Reading pauses for breath, a slide, a sip of water; none of those should end an utterance early.
                SilenceTimeout = TimeSpan.FromSeconds(4)
            });
            this.listening = listening;
            this.IsListening = true;
            this.ListenProblem = null;
            _ = this.ReadAsync(listening);
        }
        catch (SpeechUnavailableException ex)
        {
            this.ListenProblem = ex.Access is { } access
                ? access == AccessState.NotSupported ? this.l.NoRecognition : this.l.AllowMicrophone
                : ex.Message;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Teleprompter could not start listening");
            this.ListenProblem = this.l.CouldntListen;
        }
        this.StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>What the listening hears, taken on on the main thread, until the Teleprompter leaves it.</summary>
    async Task ReadAsync(SpeechListening listening)
    {
        try
        {
            await foreach (var heard in listening)
                this.dispatcher.Dispatch(() => this.OnHeard(listening, heard));
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Teleprompter's listening");
        }
    }

    async Task StopListening()
    {
        var listening = this.listening;
        this.listening = null;
        this.IsListening = false;
        this.StateChanged?.Invoke(this, EventArgs.Empty);
        if (listening == null)
            return;
        try
        {
            await listening.DisposeAsync();
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Teleprompter could not stop listening");
        }
    }

    void OnHeard(SpeechListening listening, SpeechHeard heard)
    {
        if (!this.IsListening || !ReferenceEquals(listening, this.listening))
            return;
        if (heard.Error is { } error)
        {
            this.OnSpeechError(error, heard.IsFatal);
            return;
        }
        Views.Dictation.Heard();
        this.Hear(heard.Text, heard.IsFinal);
    }

    /// <summary>
    /// What the recognizer heard, taken on in the mode picked. Public so the voice modes can be checked without a
    /// microphone (DevFlow's prompter-move): there it's heard whether listening or not.
    /// </summary>
    public void Hear(string text, bool isFinal = true)
    {
        if (this.Guidance == PrompterGuidance.Voice)
        {
            this.pacer.Heard(text, this.time.GetUtcNow());
            if (isFinal)
                this.pacer.Ended();
            this.CheckSpeaking();
            return;
        }
        if (!this.Follower.Hear(text, isFinal))
            return;
        this.WordChanged?.Invoke(this, EventArgs.Empty);
        // The last word read: the script is done, and so is listening.
        if (this.Follower.IsAtEnd && this.IsPlaying)
            this.End();
    }

    /// <summary>Voice-activated: says so when a voice starts or stops being heard.</summary>
    void CheckSpeaking()
    {
        var speaking = this.IsRunning && this.pacer.IsSpeaking(this.time.GetUtcNow());
        if (speaking == this.IsSpeaking)
            return;
        this.IsSpeaking = speaking;
        // The timer starts afresh from now rather than catching up on the silence.
        this.lastTick = this.time.GetUtcNow();
        this.SpeakingChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The end of the script: it stops, the screen goes, and the panel folds away.</summary>
    void End()
    {
        this.Pause();
        this.Stopped?.Invoke(this, EventArgs.Empty);
    }

    void OnSpeechError(SpeechRecognitionError error, bool fatal)
    {
        this.logger.LogDebug(error.Exception, "Teleprompter speech: {Message}", error.Message);
        if (this.speech.IsPlatform)
            Views.Dictation.Report(error.Message);
        // The listening gets over passing errors on its own; one it couldn't, it has ended.
        if (fatal)
        {
            this.listening = null;
            this.IsListening = false;
            this.IsRunning = false;
            this.IsSpeaking = false;
            this.timer.Stop();
            this.ListenProblem = VoiceNotesText.Explain(error.Message);
            this.StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void ChangeSpeed(double delta) => this.settings.TeleprompterSpeed = this.Speed + delta;

    // The setting's Changed rebuilds the tab at the new size; raising StateChanged as well built it twice.
    public void ChangeFontSize(double delta) => this.settings.TeleprompterFontSize = this.FontSize + delta;

    void OnTick()
    {
        if (this.Guidance == PrompterGuidance.Voice)
        {
            this.CheckSpeaking();
            if (!this.IsSpeaking)
                return;
        }
        var now = this.time.GetUtcNow();
        // The speed is in the tab's points: measured on the screen, at a bigger size, it scrolls as far in words.
        this.Offset += this.PointsPerSecond * (now - this.lastTick).TotalSeconds;
        this.lastTick = now;
        this.Scrolled?.Invoke(this, EventArgs.Empty);
        if (this.ScriptHeight > 0 && this.Offset >= this.ScriptHeight)
            this.ReachedEnd();
    }

    /// <summary>The script ran off the end: stop where it is.</summary>
    public void ReachedEnd()
    {
        if (!this.IsRunning)
            return;
        this.End();
    }
}
