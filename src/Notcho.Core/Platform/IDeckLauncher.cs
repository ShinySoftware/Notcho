namespace Notcho.Platform;

/// <summary>
/// What the deck's own keys do outside Notcho: open a URL, an app or a file, run a Shortcut or a script.
/// Core has one for every platform (<c>DeckLauncher</c>); a head may register its own instead.
/// </summary>
public interface IDeckLauncher
{
    /// <summary>Whether this platform has Shortcuts (macOS).</summary>
    bool HasShortcuts { get; }

    /// <summary>The kind of script this platform runs ("zsh", "PowerShell or batch", "sh"), for Settings.</summary>
    string ScriptKind { get; }

    void OpenUrl(Uri url);

    /// <summary>Opens an app, or a file in its default app.</summary>
    void Open(string path);

    Task RunShortcutAsync(string name, CancellationToken cancellationToken);

    /// <summary>
    /// Runs a script with fixed arguments and waits for it, up to <paramref name="timeout"/> (then it's
    /// killed). Throws with the script's error output when it exits with a failure.
    /// </summary>
    Task RunScriptAsync(string path, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken);
}
