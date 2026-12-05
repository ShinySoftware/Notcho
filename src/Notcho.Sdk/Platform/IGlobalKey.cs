namespace Notcho.Platform;

/// <summary>What happened to the watched key, or around it.</summary>
public enum GlobalKeyEvent
{
    /// <summary>The dictation key went down.</summary>
    Down,
    /// <summary>The dictation key came up.</summary>
    Up,
    /// <summary>Esc was pressed (Dictation calls itself off).</summary>
    Escape,
    /// <summary>Another key was pressed while the dictation key was held: it was a shortcut (⌥E, Ctrl+C), not dictation.</summary>
    OtherKey
}

/// <summary>
/// Watches one key anywhere on the computer, whatever app is in front, for Dictation's push to talk. One per head
/// that can (macOS: an event tap, which needs Accessibility; Windows: a low-level keyboard hook). Events come on the
/// main thread.
/// </summary>
public interface IGlobalKey
{
    /// <summary>The key names this head offers (see <see cref="Services.KeyBinding"/>), the default first.</summary>
    IReadOnlyList<string> Bindings { get; }

    /// <summary>The system lets Notcho see keys pressed in other apps now. Always true where there's nothing to allow.</summary>
    bool IsTrusted { get; }

    /// <summary>Asks for what <see cref="IsTrusted"/> needs: the system's prompt, and its settings opened where it's allowed.</summary>
    void RequestTrust();

    /// <summary>Starts watching a key, or switches to another. False when it can't (not allowed yet).</summary>
    bool Watch(string binding);

    /// <summary>Stops watching.</summary>
    void Stop();

    /// <summary>Watching now.</summary>
    bool IsWatching { get; }

    event EventHandler<GlobalKeyEvent>? Changed;
}
