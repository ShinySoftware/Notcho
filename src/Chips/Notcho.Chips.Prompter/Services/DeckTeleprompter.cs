using Notcho.Deck;
using Shiny;

namespace Notcho.Services;

// The teleprompter module's seam: the notch's teleprompter as a phone sees it, kept behind an interface so the module can
// be tested with a fake.

/// <summary>
/// The computer's side of the teleprompter hub: what a phone is told, and what it may ask. Commands come on the hub's
/// threads; the implementation hands them to the main thread.
/// </summary>
interface IDeckTeleprompter
{
    /// <summary>The Prompter page's name, for Settings ▸ Deck ▸ Phone pages.</summary>
    string PageName { get; }

    /// <summary>Everything a phone shows, as it is now. Read on any thread.</summary>
    TeleprompterView Snapshot();

    /// <summary>A phone's command, already checked (a seek is 0 to 1).</summary>
    void Do(TeleprompterCommand command);

    /// <summary>
    /// A phone's script, already checked (its length, its line breaks): kept unless the teleprompter is rolling or
    /// following the voice. Done once it's kept or refused.
    /// </summary>
    Task<bool> EditAsync(string script);

    /// <summary>Anything but the place changed: started, paused, the script, the speed, the size, the voice. Any thread.</summary>
    event EventHandler? Changed;

    /// <summary>The place or the followed word moved: ~30 times a second while it runs. Any thread.</summary>
    event EventHandler? Moved;
}

/// <summary>The teleprompter service and its settings, as the module sees them.</summary>
[Singleton(AsSelf = true)]
public sealed class DeckTeleprompter : IDeckTeleprompter
{
    /// <summary>Points a press moves: the same steps as the tab's own buttons.</summary>
    const double SpeedStep = 4;
    const double FontStep = 2;
    const double NudgePoints = 40;

    readonly TeleprompterService prompter;
    readonly IDispatcher dispatcher;
    readonly DeckTeleprompterLocalized l;

    readonly PrompterSettings settings;

    public DeckTeleprompter(TeleprompterService prompter, PrompterSettings settings, IDispatcher dispatcher, Notcho.Services.DeckTeleprompterLocalized l)
    {
        this.prompter = prompter;
        this.settings = settings;
        this.dispatcher = dispatcher;
        this.l = l;
        prompter.StateChanged += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        // Voice-activated: the script starts or stops scrolling with the voice, so phones glide or hold.
        prompter.SpeakingChanged += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        prompter.Scrolled += (_, _) => this.Moved?.Invoke(this, EventArgs.Empty);
        prompter.WordChanged += (_, _) => this.Moved?.Invoke(this, EventArgs.Empty);
        settings.Changed += (_, key) =>
        {
            // Only what a phone shows; the width and height change nothing there (the place is a share of the script).
            if (key is nameof(PrompterSettings.TeleprompterScript) or nameof(PrompterSettings.TeleprompterSpeed)
                or nameof(PrompterSettings.TeleprompterFontSize) or nameof(PrompterSettings.TeleprompterFollowVoice) or nameof(PrompterSettings.TeleprompterGuidance))
                this.Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    public string PageName => this.l.PageName;

    public event EventHandler? Changed;

    public event EventHandler? Moved;

    public TeleprompterView Snapshot()
    {
        var running = this.prompter.IsRunning;
        var follower = this.prompter.Follower;
        var words = follower.Words;
        var current = follower.Current;
        // The notch marks the word whenever there is one (and greys what's been read), listening or not; so does the phone.
        var word = current >= 0 && current < words.Count ? words[current] : null;
        return new TeleprompterView(
            this.prompter.Script,
            running,
            this.prompter.Progress,
            // How fast the share moves while it rolls (voice-activated, while a voice is heard), for the phone to glide
            // between frames; unknown until measured.
            this.prompter.ProgressRate,
            this.prompter.Speed,
            this.prompter.FontSize,
            this.prompter.CanFollowVoice,
            this.prompter.IsListening,
            word == null ? null : new TeleprompterWord(current, word.Paragraph, word.Start, word.Length));
    }

    public void Do(TeleprompterCommand command) => this.dispatcher.Dispatch(() => this.Run(command));

    public Task<bool> EditAsync(string script) => this.dispatcher.DispatchAsync(() => this.Edit(script));

    /// <summary>Not while it plays: the words would change under the reader.</summary>
    bool Edit(string script)
    {
        if (this.prompter.IsPlaying)
            return false;
        this.settings.TeleprompterScript = script;
        return true;
    }

    void Run(TeleprompterCommand command)
    {
        switch (command.Action)
        {
            case TeleprompterAction.Toggle:
                this.prompter.Toggle();
                break;
            case TeleprompterAction.Restart:
                this.prompter.Restart();
                break;
            case TeleprompterAction.Faster:
                this.prompter.ChangeSpeed(SpeedStep);
                break;
            case TeleprompterAction.Slower:
                this.prompter.ChangeSpeed(-SpeedStep);
                break;
            case TeleprompterAction.Bigger:
                this.prompter.ChangeFontSize(FontStep);
                break;
            case TeleprompterAction.Smaller:
                this.prompter.ChangeFontSize(-FontStep);
                break;
            case TeleprompterAction.Back:
                this.prompter.Nudge(-NudgePoints);
                break;
            case TeleprompterAction.Forward:
                this.prompter.Nudge(NudgePoints);
                break;
            case TeleprompterAction.Seek:
                this.prompter.SeekToProgress(command.Progress);
                break;
            // Only where the tab offers it too: Settings turns following the voice on.
            case TeleprompterAction.ToggleListening when this.prompter.CanFollowVoice:
                _ = this.prompter.ToggleListening();
                break;
        }
    }
}
