namespace Notcho.Platform;

/// <summary>
/// Shortcuts <see cref="IGlobalKey"/> can watch as an owner's key, besides the keys held on their own
/// (<see cref="Services.KeyBinding"/>): a key pressed with ⌃, ⌥ or ⌘ held (Ctrl, Alt or the Windows key), written as a
/// binding like <c>Control+Option+Left</c>, the modifiers always in the same order. A shortcut is kept from the app in
/// front, so it does only what it's watched for.
/// </summary>
public static class KeyShortcuts
{
    /// <summary>The modifiers a shortcut is written with, in the order they're written (and macOS's menus show them).</summary>
    static readonly (KeyStrokeModifiers Flag, string Name)[] Names =
    [
        (KeyStrokeModifiers.Control, "Control"),
        (KeyStrokeModifiers.Option, "Option"),
        (KeyStrokeModifiers.Shift, "Shift"),
        (KeyStrokeModifiers.Command, "Command")
    ];

    /// <summary>
    /// The keys a shortcut can be made with, in the order Settings offers them, named as <see cref="KeyStrokes"/> names
    /// them: the arrows and the keys that type nothing, the letters and digits, a little punctuation, and F1 to F12. The
    /// punctuation is where it is on a US keyboard, as both heads read keys by their place.
    /// </summary>
    public static readonly IReadOnlyList<string> Keys =
    [
        "Left", "Right", "Up", "Down", "Return", "Delete", "Space", "Home", "End", "PageUp", "PageDown",
        .. Enumerable.Range('A', 26).Select(c => ((char)c).ToString()),
        .. Enumerable.Range('0', 10).Select(c => ((char)c).ToString()),
        "[", "]", "-", "=", ",", ".",
        .. Enumerable.Range(1, 12).Select(n => $"F{n}")
    ];

    /// <summary>A shortcut as a binding: its modifiers in order, then its key, between plus signs.</summary>
    public static string Format(KeyStroke shortcut)
        => String.Join('+', Names.Where(n => shortcut.Modifiers.HasFlag(n.Flag)).Select(n => n.Name).Append(shortcut.Key));

    /// <summary>
    /// A binding read as a shortcut, its key spelled as <see cref="Keys"/> has it; null for anything else (a key held on its
    /// own, a key that isn't offered, or no ⌃, ⌥ or ⌘, as Shift alone is typing).
    /// </summary>
    public static KeyStroke? Parse(string? binding)
    {
        if (String.IsNullOrWhiteSpace(binding))
            return null;
        // Split from the end, so a key that's a sign of its own ("=", "-") is never taken for a separator.
        var last = binding.LastIndexOf('+', binding.Length - 2 < 0 ? 0 : binding.Length - 2);
        if (last <= 0)
            return null;
        var key = Keys.FirstOrDefault(k => String.Equals(k, binding[(last + 1)..], StringComparison.OrdinalIgnoreCase));
        var parts = binding[..last].Split('+');
        var flags = parts.Select(p => Names.FirstOrDefault(n => String.Equals(n.Name, p, StringComparison.OrdinalIgnoreCase)).Flag).ToList();
        if (key == null || flags.Contains(KeyStrokeModifiers.None) || flags.Distinct().Count() != flags.Count)
            return null;
        var modifiers = flags.Aggregate(KeyStrokeModifiers.None, (all, f) => all | f);
        return IsShortcut(modifiers) ? new KeyStroke(modifiers, key) : null;
    }

    /// <summary>Modifiers that make a shortcut of a key: ⌃, ⌥ or ⌘ among them, as Shift alone is typing.</summary>
    public static bool IsShortcut(KeyStrokeModifiers modifiers)
        => (modifiers & (KeyStrokeModifiers.Control | KeyStrokeModifiers.Option | KeyStrokeModifiers.Command)) != 0;

    /// <summary>The same shortcut written the one way, so two spellings of it are seen to be the same; null when it isn't one.</summary>
    public static string? Normalise(string? binding) => Parse(binding) is { } shortcut ? Format(shortcut) : null;

    /// <summary>The shortcut as it's shown: "⌃ ⌥ ←" on a Mac, "Ctrl + Alt + ←" on Windows.</summary>
    public static string Label(KeyStroke shortcut, bool mac) => KeyStrokes.Label(shortcut, mac);

    /// <summary>Just the modifiers, as they're shown: "⌃ ⌥" on a Mac, "Ctrl + Alt" on Windows.</summary>
    public static string Label(KeyStrokeModifiers modifiers, bool mac)
    {
        if (modifiers == KeyStrokeModifiers.None)
            return "";
        var label = KeyStrokes.Label(new KeyStroke(modifiers, "?"), mac);
        return label[..^(mac ? 2 : 4)];
    }
}
