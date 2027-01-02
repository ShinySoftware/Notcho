namespace Notcho.Platform;

/// <summary>The modifiers held with a key. Windows' key is <see cref="Command"/>, Alt is <see cref="Option"/>.</summary>
[Flags]
public enum KeyStrokeModifiers
{
    None = 0,
    Control = 1,
    Option = 2,
    Shift = 4,
    Command = 8
}

/// <summary>
/// A key pressed anywhere, as <see cref="IGlobalKey.Typed"/> hands it on for showing keys: the modifiers held, and the key.
/// </summary>
/// <param name="Key">
/// The key: one of the names in <see cref="KeyStrokes"/> for a key that types nothing (<c>Return</c>, <c>Left</c>,
/// <c>F5</c>), or the character on its cap otherwise ("4", "A", "/").
/// </param>
/// <param name="Posted">
/// Notcho posted it itself (the KVM, the Assistant's Drive), by the mark its events carry: a Mac's source user data,
/// Windows' <c>dwExtraInfo</c>. False where the head can't tell, and for every key of the person's own.
/// </param>
public sealed record KeyStroke(KeyStrokeModifiers Modifiers, string Key, bool Posted = false);

/// <summary>
/// How a key pressed is shown, and whether it is at all. Typing is never shown, only shortcuts (a key with ⌘, ⌃ or ⌥,
/// Ctrl, Alt or Windows' key) and keys that type nothing (Return, Esc, the arrows, the F keys), so a password typed during
/// a recording never shows up in it.
/// </summary>
public static class KeyStrokes
{
    /// <summary>Keys that type nothing, by name, with what a Mac and Windows call them on screen.</summary>
    static readonly Dictionary<string, (string Mac, string Windows)> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Return"] = ("↩", "Enter"),
        ["Escape"] = ("⎋", "Esc"),
        ["Tab"] = ("⇥", "Tab"),
        ["Space"] = ("Space", "Space"),
        ["Delete"] = ("⌫", "Backspace"),
        ["ForwardDelete"] = ("⌦", "Delete"),
        ["Left"] = ("←", "←"),
        ["Right"] = ("→", "→"),
        ["Up"] = ("↑", "↑"),
        ["Down"] = ("↓", "↓"),
        ["Home"] = ("↖", "Home"),
        ["End"] = ("↘", "End"),
        ["PageUp"] = ("⇞", "Page Up"),
        ["PageDown"] = ("⇟", "Page Down"),
        ["Insert"] = ("Insert", "Insert"),
        ["PrintScreen"] = ("Print Screen", "Print Screen")
    };

    /// <summary>Keys that type nothing but are shown only with a shortcut's modifier, as alone they're part of typing.</summary>
    static readonly HashSet<string> Typing = new(StringComparer.OrdinalIgnoreCase) { "Space", "Delete", "ForwardDelete", "Tab" };

    /// <summary>A name <see cref="KeyStroke.Key"/> can have for a key that types nothing (or an F key).</summary>
    public static bool IsNamed(string key) => Named.ContainsKey(key) || IsFunction(key);

    /// <summary>
    /// Worth showing: a shortcut (⌘, ⌃ or ⌥ held; Shift alone is typing), or a key that types nothing and isn't part of
    /// typing (Return, Esc, the arrows, an F key).
    /// </summary>
    public static bool IsWorthShowing(KeyStroke stroke)
    {
        if ((stroke.Modifiers & (KeyStrokeModifiers.Command | KeyStrokeModifiers.Control | KeyStrokeModifiers.Option)) != 0)
            return true;
        return IsNamed(stroke.Key) && !Typing.Contains(stroke.Key);
    }

    /// <summary>
    /// The key as it's shown: on a Mac its modifiers' symbols in the order macOS's menus use (⌃ ⌥ ⇧ ⌘) and then the key, a
    /// space between each ("⇧ ⌘ 4"); on Windows "Ctrl + Alt + Shift + Win + K".
    /// </summary>
    public static string Label(KeyStroke stroke, bool mac)
    {
        var m = stroke.Modifiers;
        var parts = new List<string>();
        if (m.HasFlag(KeyStrokeModifiers.Control))
            parts.Add(mac ? "⌃" : "Ctrl");
        if (m.HasFlag(KeyStrokeModifiers.Option))
            parts.Add(mac ? "⌥" : "Alt");
        if (m.HasFlag(KeyStrokeModifiers.Shift))
            parts.Add(mac ? "⇧" : "Shift");
        if (m.HasFlag(KeyStrokeModifiers.Command))
            parts.Add(mac ? "⌘" : "Win");
        parts.Add(KeyName(stroke.Key, mac));
        return String.Join(mac ? " " : " + ", parts);
    }

    /// <summary>A named key as the platform calls it; a character (or an F key) as on its cap, in capitals.</summary>
    static string KeyName(string key, bool mac)
    {
        if (Named.TryGetValue(key, out var name))
            return mac ? name.Mac : name.Windows;
        return key.ToUpperInvariant();
    }

    static bool IsFunction(string key)
        => key.Length is 2 or 3 && (key[0] == 'F' || key[0] == 'f') && Int32.TryParse(key.AsSpan(1), out var n) && n is >= 1 and <= 24;
}

/// <summary>
/// The pill's text as keys come: the same combination pressed again while the pill's still up is counted ("⌘ Z ×3")
/// rather than shown afresh, so undoing five times reads as that.
/// </summary>
public sealed class KeyPill
{
    string? last;
    int count;
    DateTimeOffset at;

    /// <summary>A combination was pressed now: what the pill shows.</summary>
    public string Press(string label, DateTimeOffset now)
    {
        this.count = label == this.last && now - this.at < InputEcho.PillLife ? this.count + 1 : 1;
        this.last = label;
        this.at = now;
        return this.count > 1 ? $"{label} ×{this.count}" : label;
    }
}
