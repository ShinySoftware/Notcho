namespace Notcho.Platform;

/// <summary>What a key typed in another app did to the text where the cursor is, as far as a watcher can tell.</summary>
public enum TypedKind
{
    /// <summary>Text went in: a character, or a space, a tab ("\t") or a new line ("\n").</summary>
    Text,
    /// <summary>The character before the cursor went.</summary>
    Backspace,
    /// <summary>
    /// What was typed lately no longer leads up to the cursor: a click, another app, an arrow, a shortcut (⌘V, Ctrl+Z),
    /// a key that typed nothing it could read, or a password field.
    /// </summary>
    Reset
}

/// <summary>One key typed in another app, reduced to what it did to the text: never kept beyond the call.</summary>
/// <param name="Text">What it typed, for <see cref="TypedKind.Text"/>; empty otherwise.</param>
public readonly record struct TypedKey(TypedKind Kind, string Text = "")
{
    public static readonly TypedKey Reset = new(TypedKind.Reset);
    public static readonly TypedKey Backspace = new(TypedKind.Backspace);
}

/// <summary>
/// Keys typed in any app, for Clipboard's text expansion to spot an abbreviation as it's typed. Shares the head's one
/// tap or hook with <see cref="IGlobalKey"/> (macOS: the event tap, which needs Accessibility; Windows: the low-level
/// keyboard hook). Keys Notcho presses itself, keys typed into a password field or under Secure Keyboard Entry, and
/// anything typed with ⌘ or Ctrl held are never reported as text. One per head that can; Linux has none, so text
/// expansion isn't offered there.
/// </summary>
public interface ITypingWatcher
{
    /// <summary>The system lets Notcho see keys typed in other apps now. Always true where there's nothing to allow.</summary>
    bool IsTrusted { get; }

    /// <summary>Asks for what <see cref="IsTrusted"/> needs: the system's prompt, and its settings opened where it's allowed.</summary>
    void RequestTrust();

    /// <summary>
    /// Starts handing every key typed to <paramref name="typed"/>, replacing any handler before it. It's called on the tap's
    /// own thread while the key waits, so it must be quick and must not block; returning true keeps that key from the app
    /// in front (the key that completed an abbreviation). False when it can't start (not allowed yet).
    /// </summary>
    bool Start(Func<TypedKey, bool> typed);

    /// <summary>Stops handing keys on; the tap or hook goes once nothing else needs it.</summary>
    void Stop();
}
