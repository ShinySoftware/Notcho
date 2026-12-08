using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Speech;

namespace Notcho.Services;

/// <summary>
/// The teleprompter's state: whether it is running and how far it has scrolled. The notch reads the
/// offset on every frame and scrolls its text to it.
/// </summary>
/// <remarks>
/// Two ways to move: the timer scrolls at a set speed, or listening follows the reader's voice through the
/// script word by word, with the speech to text Settings picks (the computer's own, or Whisper, which moves a
/// phrase at a time). Starting one stops the other.
/// </remarks>
[Singleton]
public sealed class TeleprompterService
{
    readonly PrompterSettings settings;
    readonly IDispatcherTimer timer;
    readonly TimeProvider time;
    readonly IDispatcher dispatcher;
    readonly SpeechToText speech;
    readonly ILogger logger;
    readonly TeleprompterServiceLocalized l;
    DateTimeOffset lastTick;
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
            }
            // Turned off while listening: stop, and drop the highlight with it.
            else if (key == nameof(PrompterSettings.TeleprompterFollowVoice) && !this.CanFollowVoice)
            {
                this.Follower.Reset();
                this.ListenProblem = null;
                if (this.IsListening)
                    _ = this.StopListening();
            }
        };

        this.speech = speech;
        this.speech.ResultReceived += (_, result) => this.dispatcher.Dispatch(() => this.OnHeard(result));
        this.speech.Error += (_, error) => this.dispatcher.Dispatch(() => this.OnSpeechError(error));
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

    /// <summary>It can, and Settings says to offer it.</summary>
    public bool CanFollowVoice => this.CanListen && this.settings.TeleprompterFollowVoice;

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

    /// <summary>The tab measured the script. A phone's seek from before it had is carried out now, in the same scroll.</summary>
    public void Measured(double height)
    {
        if (height <= 0)
            return;
        this.ScriptHeight = height;
        if (this.seekPending)
        {
            this.seekPending = false;
            this.Offset = this.heldProgress * height;
        }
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

    public void Toggle()
    {
        if (this.IsListening)
            _ = this.StopListening();

        this.IsRunning = !this.IsRunning;
        if (this.IsRunning)
        {
            this.lastTick = this.time.GetUtcNow();
            this.timer.Start();
        }
        else
        {
            this.timer.Stop();
        }
        this.StateChanged?.Invoke(this, EventArgs.Empty);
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

    public Task ToggleListening() => this.IsListening ? this.StopListening() : this.StartListening();

    async Task StartListening()
    {
        if (this.speech.IsListening || !this.CanFollowVoice)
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
            var access = await this.speech.RequestAccess();
            if (access != AccessState.Available)
            {
                this.ListenProblem = access == AccessState.NotSupported
                    ? this.l.NoRecognition
                    : this.l.AllowMicrophone;
                this.StateChanged?.Invoke(this, EventArgs.Empty);
                return;
            }

            if (this.IsRunning)
            {
                this.IsRunning = false;
                this.timer.Stop();
            }

            await this.speech.Start(new SpeechRecognitionOptions
            {
                // On the device where it can be: no network round trip, and no cap on a session's length.
                PreferOnDevice = true,
                // Reading pauses for breath, a slide, a sip of water; none of those should end an utterance early.
                SilenceTimeout = TimeSpan.FromSeconds(4)
            });
            this.IsListening = true;
            this.ListenProblem = null;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Teleprompter could not start listening");
            this.ListenProblem = this.l.CouldntListen;
        }
        this.StateChanged?.Invoke(this, EventArgs.Empty);
    }

    async Task StopListening()
    {
        this.IsListening = false;
        this.StateChanged?.Invoke(this, EventArgs.Empty);
        try
        {
            await this.speech.Stop();
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Teleprompter could not stop listening");
        }
    }

    void OnHeard(SpeechRecognitionResult result)
    {
        if (this.IsListening)
            Views.Dictation.Heard();
        if (this.IsListening && this.Follower.Hear(result.Text, result.IsFinal))
            this.WordChanged?.Invoke(this, EventArgs.Empty);
    }

    void OnSpeechError(SpeechRecognitionError error)
    {
        this.logger.LogDebug(error.Exception, "Teleprompter speech: {Message}", error.Message);
        if (this.speech.IsPlatform)
            Views.Dictation.Report(error.Message);
        // The session gets over passing errors on its own; one it couldn't, it has stopped.
        if (this.IsListening && !this.speech.IsListening)
        {
            this.IsListening = false;
            this.ListenProblem = VoiceNotesText.Explain(error.Message);
            this.StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void ChangeSpeed(double delta) => this.settings.TeleprompterSpeed = this.Speed + delta;

    // The setting's Changed rebuilds the tab at the new size; raising StateChanged as well built it twice.
    public void ChangeFontSize(double delta) => this.settings.TeleprompterFontSize = this.FontSize + delta;

    void OnTick()
    {
        var now = this.time.GetUtcNow();
        this.Offset += this.Speed * (now - this.lastTick).TotalSeconds;
        this.lastTick = now;
        this.Scrolled?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The script ran off the end; stop where it is.</summary>
    public void ReachedEnd()
    {
        if (!this.IsRunning)
            return;

        this.IsRunning = false;
        this.timer.Stop();
        this.StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
