namespace Notcho.Platform;

/// <summary>What Dictation's overlay is showing.</summary>
public enum DictationOverlayMode
{
    /// <summary>The microphone is open: a level meter, and the words so far.</summary>
    Listening,
    /// <summary>The words are being worked out.</summary>
    Working,
    /// <summary>The text has gone in.</summary>
    Done,
    /// <summary>Something went wrong: what, in the text.</summary>
    Problem
}

/// <summary>
/// Dictation's overlay: a small pill over everything, near the bottom of the screen the pointer is on, with what you say
/// written out as you say it. It never takes focus and every click goes through it, so the words still go into the app
/// in front. One per head that can show one; without it, Dictation shows on the notch alone.
/// </summary>
public interface IDictationOverlay
{
    /// <summary>Shows the overlay, or changes what it shows: the words so far, or what went wrong.</summary>
    /// <param name="handsFree">Listening until the key is pressed again, rather than while it's held.</param>
    void Show(DictationOverlayMode mode, string text, bool handsFree);

    /// <summary>The microphone's level, 0 to 1, while listening.</summary>
    void Level(double level);

    void Hide();
}
