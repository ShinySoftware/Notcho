using System.Text.Json.Serialization;

namespace Notcho.Deck;

// The mouse and keyboard socket: what a paired phone sends to move the computer's pointer and type, and what
// the computer answers. JSON text frames, one object each, "t" first. The phone side is a plain script
// (remote.js), so the names here are the ones it writes.

/// <summary>A frame on the input socket, either way. Which fields mean anything depends on <see cref="T"/>.</summary>
/// <param name="T">What it is: one of <see cref="InputMessages"/>.</param>
/// <param name="Token">The device token, in <see cref="InputMessages.Auth"/>.</param>
/// <param name="Dx">Across, in pixels: a move or a scroll.</param>
/// <param name="Dy">Down, in pixels: a move or a scroll.</param>
/// <param name="B">The button: 0 left, 1 right.</param>
/// <param name="Down">Whether the button went down (or up).</param>
/// <param name="Code">A key, by its DOM <c>KeyboardEvent.code</c> (see <see cref="InputKeys"/>).</param>
/// <param name="Mods">Modifiers held for a key: <c>shift</c>, <c>ctrl</c>, <c>alt</c>, <c>meta</c>.</param>
/// <param name="S">Text typed, in <see cref="InputMessages.Text"/>.</param>
/// <param name="Os">The computer's system, in <see cref="InputMessages.Ready"/>: <c>mac</c>, <c>windows</c> or <c>linux</c>.</param>
/// <param name="Why">Why it's refused, in <see cref="InputMessages.Denied"/> (see <see cref="InputDenials"/>).</param>
/// <param name="Message">A sentence for the phone to show with a refusal.</param>
public sealed record InputFrame(
    string T,
    string? Token = null,
    double Dx = 0,
    double Dy = 0,
    int B = 0,
    bool Down = false,
    string? Code = null,
    IReadOnlyList<string>? Mods = null,
    string? S = null,
    string? Os = null,
    string? Why = null,
    string? Message = null);

/// <summary>The kinds of frame on the input socket.</summary>
public static class InputMessages
{
    /// <summary>Phone to computer, first: the device token (the server's own <see cref="DeckSockets.Auth"/> frame).</summary>
    public const string Auth = DeckSockets.Auth;

    /// <summary>Computer to phone: what's sent now moves the pointer and types.</summary>
    public const string Ready = "ready";

    /// <summary>Computer to phone: what's sent now is ignored, and why.</summary>
    public const string Denied = "denied";

    public const string Move = "move";
    public const string Button = "btn";
    public const string Wheel = "wheel";
    public const string Key = "key";
    public const string Text = "text";
}

/// <summary>Why the computer won't take mouse and keyboard from a phone right now.</summary>
public static class InputDenials
{
    /// <summary>Mouse and keyboard are turned off on the computer.</summary>
    public const string Off = "off";

    /// <summary>This phone hasn't been given mouse and keyboard.</summary>
    public const string NotAllowed = "notAllowed";

    /// <summary>The computer's system hasn't allowed Notcho to control it (Accessibility, on a Mac).</summary>
    public const string NeedsPermission = "needsPermission";

    /// <summary>This computer can't be driven this way.</summary>
    public const string Unsupported = "unsupported";
}

public static class InputRoutes
{
    /// <summary>The input module's id: the Remote page's.</summary>
    public const string Module = "remote";

    /// <summary>The input socket: a WebSocket on the Deck's port, the module's route.</summary>
    public const string Socket = DeckRoutes.ModulePrefix + Module;
}

/// <summary>Modifier names, as they travel.</summary>
public static class InputModifiers
{
    public const string Shift = "shift";
    public const string Control = "ctrl";
    public const string Alt = "alt";
    public const string Meta = "meta";

    public static readonly IReadOnlyList<string> All = [Shift, Control, Alt, Meta];
}

/// <summary>A key the input socket and the deck's keystroke keys can press, with each system's own code for it.</summary>
/// <param name="Code">The DOM <c>KeyboardEvent.code</c>: layout-independent, a key's place rather than its letter.</param>
/// <param name="Mac">The macOS virtual key code (<c>kVK_*</c>).</param>
/// <param name="Windows">The Windows virtual key (<c>VK_*</c>).</param>
/// <param name="Extended">Windows sends it with <c>KEYEVENTF_EXTENDEDKEY</c> (the arrows and the block above them).</param>
public sealed record InputKey(string Code, ushort Mac, ushort Windows, bool Extended = false);

/// <summary>Every key that can be pressed remotely. Anything else is ignored.</summary>
public static class InputKeys
{
    public static readonly IReadOnlyList<InputKey> All = Build();

    static readonly Dictionary<string, InputKey> ByCode = All.ToDictionary(k => k.Code, StringComparer.Ordinal);

    public static InputKey? Find(string? code) => code != null && ByCode.TryGetValue(code, out var key) ? key : null;

    /// <summary>The modifier keys themselves, pressed around a key that has them.</summary>
    public static InputKey Modifier(string modifier) => modifier switch
    {
        InputModifiers.Shift => new InputKey("ShiftLeft", 0x38, 0x10),
        InputModifiers.Control => new InputKey("ControlLeft", 0x3B, 0x11),
        InputModifiers.Alt => new InputKey("AltLeft", 0x3A, 0x12),
        _ => new InputKey("MetaLeft", 0x37, 0x5B, Extended: true)
    };

    static List<InputKey> Build()
    {
        // macOS codes follow the ANSI keyboard's physical layout, so the letters are in no order.
        ushort[] macLetters = [0x00, 0x0B, 0x08, 0x02, 0x0E, 0x03, 0x05, 0x04, 0x22, 0x26, 0x28, 0x25, 0x2E, 0x2D, 0x1F, 0x23, 0x0C, 0x0F, 0x01, 0x11, 0x20, 0x09, 0x0D, 0x07, 0x10, 0x06];
        ushort[] macDigits = [0x1D, 0x12, 0x13, 0x14, 0x15, 0x17, 0x16, 0x1A, 0x1C, 0x19];
        ushort[] macFunctions = [0x7A, 0x78, 0x63, 0x76, 0x60, 0x61, 0x62, 0x64, 0x65, 0x6D, 0x67, 0x6F];

        var keys = new List<InputKey>();
        keys.AddRange(Enumerable.Range(0, 26).Select(i => new InputKey($"Key{(char)('A' + i)}", macLetters[i], (ushort)('A' + i))));
        keys.AddRange(Enumerable.Range(0, 10).Select(i => new InputKey($"Digit{i}", macDigits[i], (ushort)('0' + i))));
        keys.AddRange(Enumerable.Range(0, 12).Select(i => new InputKey($"F{i + 1}", macFunctions[i], (ushort)(0x70 + i))));
        keys.AddRange(
        [
            new InputKey("Enter", 0x24, 0x0D),
            new InputKey("Tab", 0x30, 0x09),
            new InputKey("Space", 0x31, 0x20),
            new InputKey("Backspace", 0x33, 0x08),
            new InputKey("Escape", 0x35, 0x1B),
            new InputKey("Delete", 0x75, 0x2E, true),
            new InputKey("Home", 0x73, 0x24, true),
            new InputKey("End", 0x77, 0x23, true),
            new InputKey("PageUp", 0x74, 0x21, true),
            new InputKey("PageDown", 0x79, 0x22, true),
            new InputKey("ArrowLeft", 0x7B, 0x25, true),
            new InputKey("ArrowUp", 0x7E, 0x26, true),
            new InputKey("ArrowRight", 0x7C, 0x27, true),
            new InputKey("ArrowDown", 0x7D, 0x28, true),
            new InputKey("Minus", 0x1B, 0xBD),
            new InputKey("Equal", 0x18, 0xBB),
            new InputKey("BracketLeft", 0x21, 0xDB),
            new InputKey("BracketRight", 0x1E, 0xDD),
            new InputKey("Backslash", 0x2A, 0xDC),
            new InputKey("Semicolon", 0x29, 0xBA),
            new InputKey("Quote", 0x27, 0xDE),
            new InputKey("Comma", 0x2B, 0xBC),
            new InputKey("Period", 0x2F, 0xBE),
            new InputKey("Slash", 0x2C, 0xBF),
            new InputKey("Backquote", 0x32, 0xC0)
        ]);
        return keys;
    }
}

/// <summary>A key with the modifiers held for it: what a keystroke key presses.</summary>
public sealed record KeyCombo(string Code, IReadOnlyList<string> Modifiers)
{
    static readonly Dictionary<string, string> ModifierNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["cmd"] = InputModifiers.Meta, ["command"] = InputModifiers.Meta, ["meta"] = InputModifiers.Meta,
        ["super"] = InputModifiers.Meta, ["win"] = InputModifiers.Meta, ["windows"] = InputModifiers.Meta, ["⌘"] = InputModifiers.Meta,
        ["ctrl"] = InputModifiers.Control, ["control"] = InputModifiers.Control, ["⌃"] = InputModifiers.Control,
        ["alt"] = InputModifiers.Alt, ["option"] = InputModifiers.Alt, ["opt"] = InputModifiers.Alt, ["⌥"] = InputModifiers.Alt,
        ["shift"] = InputModifiers.Shift, ["⇧"] = InputModifiers.Shift
    };

    static readonly Dictionary<string, string> KeyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["enter"] = "Enter", ["return"] = "Enter", ["↩"] = "Enter",
        ["tab"] = "Tab", ["space"] = "Space", ["backspace"] = "Backspace",
        ["esc"] = "Escape", ["escape"] = "Escape", ["delete"] = "Delete", ["del"] = "Delete",
        ["home"] = "Home", ["end"] = "End", ["pageup"] = "PageUp", ["pgup"] = "PageUp", ["pagedown"] = "PageDown", ["pgdn"] = "PageDown",
        ["left"] = "ArrowLeft", ["right"] = "ArrowRight", ["up"] = "ArrowUp", ["down"] = "ArrowDown",
        ["←"] = "ArrowLeft", ["→"] = "ArrowRight", ["↑"] = "ArrowUp", ["↓"] = "ArrowDown",
        ["-"] = "Minus", ["minus"] = "Minus", ["="] = "Equal", ["equal"] = "Equal", ["plus"] = "Equal",
        ["["] = "BracketLeft", ["]"] = "BracketRight", ["\\"] = "Backslash", [";"] = "Semicolon", ["'"] = "Quote",
        [","] = "Comma", ["."] = "Period", ["/"] = "Slash", ["`"] = "Backquote"
    };

    static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["Enter"] = "Return", ["Escape"] = "Esc", ["Backspace"] = "Backspace", ["Delete"] = "Delete",
        ["ArrowLeft"] = "←", ["ArrowRight"] = "→", ["ArrowUp"] = "↑", ["ArrowDown"] = "↓",
        ["PageUp"] = "Page Up", ["PageDown"] = "Page Down", ["Minus"] = "-", ["Equal"] = "=",
        ["BracketLeft"] = "[", ["BracketRight"] = "]", ["Backslash"] = "\\", ["Semicolon"] = ";", ["Quote"] = "'",
        ["Comma"] = ",", ["Period"] = ".", ["Slash"] = "/", ["Backquote"] = "`"
    };

    /// <summary>
    /// A combination as typed: names joined with "+", modifiers first ("Cmd+Shift+4", "ctrl+alt+delete", "F5",
    /// "Right"). Null when it names no key, or a key that can't be pressed.
    /// </summary>
    public static KeyCombo? Parse(string? text)
    {
        if (String.IsNullOrWhiteSpace(text))
            return null;

        // A lone "+" can't be told from the separator; "Shift+=" types it.
        var parts = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return null;

        var modifiers = new List<string>();
        foreach (var part in parts[..^1])
        {
            if (!ModifierNames.TryGetValue(part, out var modifier))
                return null;
            if (!modifiers.Contains(modifier))
                modifiers.Add(modifier);
        }

        var code = KeyCode(parts[^1]);
        return code == null ? null : new KeyCombo(code, InputModifiers.All.Where(modifiers.Contains).ToList());
    }

    static string? KeyCode(string name)
    {
        if (KeyNames.TryGetValue(name, out var named))
            return named;
        if (name.Length == 1 && Char.IsAsciiLetter(name[0]))
            return $"Key{Char.ToUpperInvariant(name[0])}";
        if (name.Length == 1 && Char.IsAsciiDigit(name[0]))
            return $"Digit{name}";
        var function = name.Length is 2 or 3 && (name[0] is 'F' or 'f') && Int32.TryParse(name[1..], out var n) && n is >= 1 and <= 12;
        if (function)
            return $"F{name[1..]}";
        return InputKeys.Find(name)?.Code;
    }

    /// <summary>The combination the way the computer writes shortcuts: "⌘⇧4" on a Mac, "Ctrl+Shift+4" elsewhere.</summary>
    public string Format(bool mac)
    {
        var key = Names.TryGetValue(this.Code, out var name) ? name
            : this.Code.StartsWith("Key", StringComparison.Ordinal) ? this.Code[3..]
            : this.Code.StartsWith("Digit", StringComparison.Ordinal) ? this.Code[5..]
            : this.Code;
        if (mac)
        {
            var symbols = this.Modifiers.Select(m => m switch
            {
                InputModifiers.Control => "⌃",
                InputModifiers.Alt => "⌥",
                InputModifiers.Shift => "⇧",
                _ => "⌘"
            });
            // The Mac's own order: Control, Option, Shift, Command.
            var ordered = String.Concat(new[] { "⌃", "⌥", "⇧", "⌘" }.Where(symbols.Contains));
            return ordered + (key.Length == 1 || ordered.Length == 0 ? key : " " + key);
        }

        var words = this.Modifiers.Select(m => m switch
        {
            InputModifiers.Control => "Ctrl",
            InputModifiers.Alt => "Alt",
            InputModifiers.Shift => "Shift",
            _ => OperatingSystem.IsWindows() ? "Win" : "Super"
        });
        return String.Join("+", words.Append(key));
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(InputFrame))]
public sealed partial class InputJson : JsonSerializerContext;
