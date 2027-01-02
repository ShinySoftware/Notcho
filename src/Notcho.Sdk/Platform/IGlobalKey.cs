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
/// needs Accessibility; Windows: a low-level keyboard hook; Linux: XRecord on X11, the desktop portal's GlobalShortcuts
/// under Wayland). Events come on the main thread.
/// </summary>
public interface IGlobalKey
{
    /// <summary>The key names this head offers (see <see cref="Services.KeyBinding"/>), the default first.</summary>
    IReadOnlyList<string> Bindings { get; }

    /// <summary>The system lets Notcho see keys pressed in other apps now. Always true where there's nothing to allow.</summary>
    bool IsTrusted { get; }

    /// <summary>Asks for what <see cref="IsTrusted"/> needs: the system's prompt, and its settings opened where it's allowed.</summary>
    void RequestTrust();

    /// <summary>
    /// Starts watching a key for an owner, or switches it to another. False when it can't (not allowed yet). Where
    /// <see cref="CanWatchShortcuts"/>, the binding may be a shortcut (<see cref="KeyShortcuts"/>, "Control+Option+Left"):
    /// it's down only while its key is pressed with exactly those modifiers, and kept from the app in front.
    /// </summary>
    bool Watch(string owner, string binding);

    /// <summary>
    /// <see cref="Watch"/> takes shortcuts as well as keys held on their own (Snap's). A head that can't says so by leaving
    /// this as it is.
    /// </summary>
    bool CanWatchShortcuts => false;

    /// <summary>
    /// What an owner's key does, in the person's words, for a head that shows it (the desktop's shortcuts dialog under
    /// Wayland): said before <see cref="Watch"/> by an owner whose name means nothing to a person (a binding's
    /// <c>Press.b-3</c>). Nothing elsewhere.
    /// </summary>
    void Describe(string owner, string description) { }

    /// <summary>
    /// The desktop binds the keys itself rather than Notcho seeing them (Linux under Wayland, through the portal's
    /// GlobalShortcuts): the key Notcho asks for is only a suggestion, the desktop shows its own dialog to confirm it or pick
    /// another, and it's changed in the desktop's settings from then on. Esc and other keys pressed while one is held
    /// aren't seen. A head that sees keys itself leaves this as it is.
    /// </summary>
    bool DesktopBindsKeys => false;

    /// <summary>
    /// What the desktop has bound for an owner, as it describes it ("Ctrl+Alt+D"), where <see cref="DesktopBindsKeys"/>;
    /// null when it hasn't said (not bound yet, or a head that sees keys itself).
    /// </summary>
    string? DesktopTrigger(string owner) => null;

    /// <summary>Stops watching the owner's key; the tap or hook goes once no owner is left.</summary>
    void Stop(string owner);

    /// <summary>The keys watched now: owner to key name.</summary>
    IReadOnlyDictionary<string, string> Watched { get; }

    event EventHandler<GlobalKeyEventArgs>? Changed;

    /// <summary>
    /// Starts handing every key pressed anywhere to <see cref="Typed"/> for an owner (Draw's showing keys), through the same
    /// tap or hook as the watched keys rather than one of its own. False when it can't (not allowed yet, or a head that
    /// can't): a head without it says so by leaving this as it is.
    /// </summary>
    bool WatchAll(string owner) => false;

    /// <summary>Stops handing keys on for the owner; the tap or hook goes once nobody watches anything.</summary>
    void StopAll(string owner)
    {
    }

    /// <summary>
    /// A key went down anywhere (not a repeat, not a modifier on its own, not one of the watched keys), while some owner
    /// has <see cref="WatchAll"/>. On the main thread.
    /// </summary>
    event EventHandler<KeyStroke>? Typed
    {
        add { }
        remove { }
    }
}
