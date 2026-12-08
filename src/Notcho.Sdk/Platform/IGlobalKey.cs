namespace Notcho.Platform;

/// <summary>What happened to a watched key, or around it.</summary>
public enum GlobalKeyEvent
{
    /// <summary>The owner's key went down.</summary>
    Down,
    /// <summary>The owner's key came up.</summary>
    Up,
    /// <summary>Esc was pressed, whatever is held: sent to every owner (Dictation calls itself off).</summary>
    Escape,
    /// <summary>Another key was pressed while the owner's key was held: it was a shortcut (⌥E, Ctrl+C), not the owner's.</summary>
    OtherKey
}

/// <summary>A watched key's event, and whose key it is (the name given to <see cref="IGlobalKey.Watch"/>).</summary>
public sealed record GlobalKeyEventArgs(string Owner, GlobalKeyEvent Event);

/// <summary>
/// Watches keys anywhere on the computer, whatever app is in front: Dictation's push to talk, Capture's screenshot key.
/// Each owner (by name) has one key; one tap or hook serves them all. One per head that can (macOS: an event tap, which
/// needs Accessibility; Windows: a low-level keyboard hook). Events come on the main thread.
/// </summary>
public interface IGlobalKey
{
    /// <summary>The key names this head offers (see <see cref="Services.KeyBinding"/>), the default first.</summary>
    IReadOnlyList<string> Bindings { get; }

    /// <summary>The system lets Notcho see keys pressed in other apps now. Always true where there's nothing to allow.</summary>
    bool IsTrusted { get; }

    /// <summary>Asks for what <see cref="IsTrusted"/> needs: the system's prompt, and its settings opened where it's allowed.</summary>
    void RequestTrust();

    /// <summary>Starts watching a key for an owner, or switches it to another. False when it can't (not allowed yet).</summary>
    bool Watch(string owner, string binding);

    /// <summary>Stops watching the owner's key; the tap or hook goes once no owner is left.</summary>
    void Stop(string owner);

    /// <summary>The keys watched now: owner to key name.</summary>
    IReadOnlyDictionary<string, string> Watched { get; }

    event EventHandler<GlobalKeyEventArgs>? Changed;
}
