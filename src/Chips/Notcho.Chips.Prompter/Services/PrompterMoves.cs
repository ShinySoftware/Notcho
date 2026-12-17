namespace Notcho.Services;

/// <summary>How the script moves while it plays. Stored by name: never renamed.</summary>
public enum PrompterGuidance
{
    /// <summary>On a timer, at the set speed, with no microphone.</summary>
    Scroll,

    /// <summary>Following the voice word by word: each word is marked as it's said.</summary>
    Words,

    /// <summary>On the timer while a voice is heard, and still while it isn't.</summary>
    Voice
}

/// <summary>The script's typeface. Stored by name: never renamed.</summary>
public enum PrompterFont
{
    Sans,
    Serif,
    Mono
}

/// <summary>The colour the word being read is marked in. Stored by name: never renamed.</summary>
public enum PrompterHighlight
{
    Yellow,
    White,
    Green,
    Blue,
    Pink,
    Orange
}

/// <summary>How the teleprompter screen is turned, for the glass of a teleprompter rig. Stored by name: never renamed.</summary>
public enum PrompterFlip
{
    None,
    Horizontal,
    Vertical,
    Both
}

/// <summary>A move a key asks for while reading.</summary>
public enum PrompterMove
{
    None,
    /// <summary>Play or pause; in the voice modes, the microphone on or off.</summary>
    Toggle,
    PreviousSentence,
    NextSentence,
    PreviousWord,
    NextWord,
    /// <summary>A screenful back up the script.</summary>
    ScreenUp,
    ScreenDown,
    /// <summary>Back to the top.</summary>
    Start,
    PreviousPage,
    NextPage,
    /// <summary>Stop, put the screen away and give the keyboard back.</summary>
    Stop
}

/// <summary>
/// The keys while reading: Space plays or pauses, ←/→ a sentence, ⇧←/⇧→ a word, ↑/↓ a
/// screenful, ⌘↑ the top, ⌘←/⌘→ a page, Esc stops. Keys come named as the heads name them: "Space", "Left", "Up",
/// "Escape", with "Shift+" and "Primary+" (⌘ on a Mac, Ctrl on Windows) before them when held.
/// </summary>
public static class PrompterKeys
{
    public static PrompterMove Move(string key) => key switch
    {
        "Space" => PrompterMove.Toggle,
        "Left" => PrompterMove.PreviousSentence,
        "Right" => PrompterMove.NextSentence,
        "Shift+Left" => PrompterMove.PreviousWord,
        "Shift+Right" => PrompterMove.NextWord,
        "Up" or "PageUp" => PrompterMove.ScreenUp,
        "Down" or "PageDown" => PrompterMove.ScreenDown,
        "Primary+Up" or "Home" => PrompterMove.Start,
        "Primary+Left" => PrompterMove.PreviousPage,
        "Primary+Right" => PrompterMove.NextPage,
        "Escape" => PrompterMove.Stop,
        _ => PrompterMove.None
    };
}

/// <summary>
/// Voice-activated pacing: whether someone's speaking, from when the recognizer last heard new words. Recognizers send
/// partial results many times a second while a voice goes on and nothing while it's quiet, so a short gap is a breath
/// and a longer one is silence.
/// </summary>
public sealed class VoicePacer
{
    /// <summary>How long after the last words heard it keeps scrolling: a breath between phrases doesn't stop it.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(1.2);

    DateTimeOffset lastHeard = DateTimeOffset.MinValue;
    string lastText = "";

    /// <summary>A result came in. Only text that changed counts: a recognizer repeats its last result as it ends.</summary>
    public void Heard(string text, DateTimeOffset at)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0 || trimmed == this.lastText)
            return;
        this.lastText = trimmed;
        this.lastHeard = at;
    }

    /// <summary>An utterance ended: the next one's first words are new even when they're the same words.</summary>
    public void Ended() => this.lastText = "";

    public void Reset()
    {
        this.lastHeard = DateTimeOffset.MinValue;
        this.lastText = "";
    }

    /// <summary>A voice was heard within <see cref="Hold"/> of <paramref name="now"/>.</summary>
    public bool IsSpeaking(DateTimeOffset now) => this.lastHeard != DateTimeOffset.MinValue && now - this.lastHeard <= Hold;
}
