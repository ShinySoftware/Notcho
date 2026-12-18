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

/// <summary>
/// A key the input socket, the deck's keystroke keys and the KVM can press, with each system's own code for it.
/// <see cref="NoKey"/> for a system without the key: it's dropped there rather than guessed.
/// </summary>
/// <param name="Code">The DOM <c>KeyboardEvent.code</c>: layout-independent, a key's place rather than its letter.</param>
/// <param name="Mac">The macOS virtual key code (<c>kVK_*</c>).</param>
/// <param name="Windows">The Windows virtual key (<c>VK_*</c>).</param>
/// <param name="Extended">Windows sends it with <c>KEYEVENTF_EXTENDEDKEY</c> (the arrows and the block above them).</param>
/// <param name="Linux">The Linux kernel's key code (<c>KEY_*</c>, evdev), which X11's are plus 8.</param>
public sealed record InputKey(string Code, ushort Mac, ushort Windows, bool Extended = false, ushort Linux = InputKey.NoKey)
{
    /// <summary>A system has no such key.</summary>
    public const ushort NoKey = 0xFFFF;

    public bool OnMac => this.Mac != NoKey;
    public bool OnWindows => this.Windows != NoKey;
    public bool OnLinux => this.Linux != NoKey;
}

/// <summary>Every key that can be pressed remotely. Anything else is ignored.</summary>
public static class InputKeys
{
    const ushort No = InputKey.NoKey;

    public static readonly IReadOnlyList<InputKey> All = Build();

    static readonly Dictionary<string, InputKey> ByCode = All.ToDictionary(k => k.Code, StringComparer.Ordinal);
    static readonly Dictionary<ushort, InputKey> ByMac = All.Where(k => k.OnMac).ToDictionary(k => k.Mac);
    static readonly Dictionary<(ushort, bool), InputKey> ByWindows = All.Where(k => k.OnWindows).ToDictionary(k => (k.Windows, k.Extended));
    static readonly Dictionary<ushort, InputKey> ByLinux = All.Where(k => k.OnLinux).ToDictionary(k => k.Linux);

    public static InputKey? Find(string? code) => code != null && ByCode.TryGetValue(code, out var key) ? key : null;

    /// <summary>The key a Mac's key code is, or null for one that isn't in the table (fn, the media row).</summary>
    public static InputKey? FromMac(ushort code) => ByMac.GetValueOrDefault(code);

    /// <summary>
    /// The key a Windows virtual key is, with its extended flag telling Return from the numpad's Enter. A key whose flag
    /// isn't the table's (a right Shift some keyboards flag) is found by its virtual key alone.
    /// </summary>
    public static InputKey? FromWindows(ushort vk, bool extended)
        => ByWindows.GetValueOrDefault((vk, extended)) ?? ByWindows.GetValueOrDefault((vk, !extended));

    /// <summary>The key a Linux kernel key code is (X11's, less 8).</summary>
    public static InputKey? FromLinux(ushort code) => ByLinux.GetValueOrDefault(code);

    /// <summary>The modifier keys themselves, pressed around a key that has them.</summary>
    public static InputKey Modifier(string modifier) => modifier switch
    {
        InputModifiers.Shift => new InputKey("ShiftLeft", 0x38, 0x10, Linux: 42),
        InputModifiers.Control => new InputKey("ControlLeft", 0x3B, 0x11, Linux: 29),
        InputModifiers.Alt => new InputKey("AltLeft", 0x3A, 0x12, Linux: 56),
        _ => new InputKey("MetaLeft", 0x37, 0x5B, Extended: true, Linux: 125)
    };

    /// <summary>The modifier a key is (<see cref="InputModifiers"/>), left or right, or null for any other key.</summary>
    public static string? ModifierOf(string code) => code switch
    {
        "ShiftLeft" or "ShiftRight" => InputModifiers.Shift,
        "ControlLeft" or "ControlRight" => InputModifiers.Control,
        "AltLeft" or "AltRight" => InputModifiers.Alt,
        "MetaLeft" or "MetaRight" => InputModifiers.Meta,
        _ => null
    };

    static List<InputKey> Build()
    {
        // macOS codes follow the ANSI keyboard's physical layout, so the letters are in no order; so do Linux's.
        ushort[] macLetters = [0x00, 0x0B, 0x08, 0x02, 0x0E, 0x03, 0x05, 0x04, 0x22, 0x26, 0x28, 0x25, 0x2E, 0x2D, 0x1F, 0x23, 0x0C, 0x0F, 0x01, 0x11, 0x20, 0x09, 0x0D, 0x07, 0x10, 0x06];
        ushort[] linuxLetters = [30, 48, 46, 32, 18, 33, 34, 35, 23, 36, 37, 38, 50, 49, 24, 25, 16, 19, 31, 20, 22, 47, 17, 45, 21, 44];
        ushort[] macDigits = [0x1D, 0x12, 0x13, 0x14, 0x15, 0x17, 0x16, 0x1A, 0x1C, 0x19];
        ushort[] linuxDigits = [11, 2, 3, 4, 5, 6, 7, 8, 9, 10];
        ushort[] macFunctions = [0x7A, 0x78, 0x63, 0x76, 0x60, 0x61, 0x62, 0x64, 0x65, 0x6D, 0x67, 0x6F, 0x69, 0x6B, 0x71, 0x6A, 0x40, 0x4F, 0x50, 0x5A];
        ushort[] linuxFunctions = [59, 60, 61, 62, 63, 64, 65, 66, 67, 68, 87, 88, 183, 184, 185, 186, 187, 188, 189, 190];
        ushort[] macPad = [0x52, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5B, 0x5C];
        ushort[] linuxPad = [82, 79, 80, 81, 75, 76, 77, 71, 72, 73];

        var keys = new List<InputKey>();
        keys.AddRange(Enumerable.Range(0, 26).Select(i => new InputKey($"Key{(char)('A' + i)}", macLetters[i], (ushort)('A' + i), Linux: linuxLetters[i])));
        keys.AddRange(Enumerable.Range(0, 10).Select(i => new InputKey($"Digit{i}", macDigits[i], (ushort)('0' + i), Linux: linuxDigits[i])));
        keys.AddRange(Enumerable.Range(0, 20).Select(i => new InputKey($"F{i + 1}", macFunctions[i], (ushort)(0x70 + i), Linux: linuxFunctions[i])));
        keys.AddRange(Enumerable.Range(0, 10).Select(i => new InputKey($"Numpad{i}", macPad[i], (ushort)(0x60 + i), Linux: linuxPad[i])));
        keys.AddRange(
        [
            new InputKey("Enter", 0x24, 0x0D, Linux: 28),
            new InputKey("Tab", 0x30, 0x09, Linux: 15),
            new InputKey("Space", 0x31, 0x20, Linux: 57),
            new InputKey("Backspace", 0x33, 0x08, Linux: 14),
            new InputKey("Escape", 0x35, 0x1B, Linux: 1),
            new InputKey("Delete", 0x75, 0x2E, true, 111),
            new InputKey("Insert", 0x72, 0x2D, true, 110),
            new InputKey("Home", 0x73, 0x24, true, 102),
            new InputKey("End", 0x77, 0x23, true, 107),
            new InputKey("PageUp", 0x74, 0x21, true, 104),
            new InputKey("PageDown", 0x79, 0x22, true, 109),
            new InputKey("ArrowLeft", 0x7B, 0x25, true, 105),
            new InputKey("ArrowUp", 0x7E, 0x26, true, 103),
            new InputKey("ArrowRight", 0x7C, 0x27, true, 106),
            new InputKey("ArrowDown", 0x7D, 0x28, true, 108),
            new InputKey("Minus", 0x1B, 0xBD, Linux: 12),
            new InputKey("Equal", 0x18, 0xBB, Linux: 13),
            new InputKey("BracketLeft", 0x21, 0xDB, Linux: 26),
            new InputKey("BracketRight", 0x1E, 0xDD, Linux: 27),
            new InputKey("Backslash", 0x2A, 0xDC, Linux: 43),
            new InputKey("Semicolon", 0x29, 0xBA, Linux: 39),
            new InputKey("Quote", 0x27, 0xDE, Linux: 40),
            new InputKey("Comma", 0x2B, 0xBC, Linux: 51),
            new InputKey("Period", 0x2F, 0xBE, Linux: 52),
            new InputKey("Slash", 0x2C, 0xBF, Linux: 53),
            new InputKey("Backquote", 0x32, 0xC0, Linux: 41),
            // The key beside the left Shift on ISO keyboards.
            new InputKey("IntlBackslash", 0x0A, 0xE2, Linux: 86),
            new InputKey("CapsLock", 0x39, 0x14, Linux: 58),
            // Each side's own modifiers, so a held right ⌥ stays the right one (it types differently on some layouts).
            new InputKey("ShiftLeft", 0x38, 0xA0, Linux: 42),
            new InputKey("ShiftRight", 0x3C, 0xA1, Linux: 54),
            new InputKey("ControlLeft", 0x3B, 0xA2, Linux: 29),
            new InputKey("ControlRight", 0x3E, 0xA3, true, 97),
            new InputKey("AltLeft", 0x3A, 0xA4, Linux: 56),
            new InputKey("AltRight", 0x3D, 0xA5, true, 100),
            new InputKey("MetaLeft", 0x37, 0x5B, true, 125),
            new InputKey("MetaRight", 0x36, 0x5C, true, 126),
            new InputKey("ContextMenu", 0x6E, 0x5D, true, 127),
            new InputKey("NumpadDecimal", 0x41, 0x6E, Linux: 83),
            new InputKey("NumpadMultiply", 0x43, 0x6A, Linux: 55),
            new InputKey("NumpadAdd", 0x45, 0x6B, Linux: 78),
            new InputKey("NumpadSubtract", 0x4E, 0x6D, Linux: 74),
            new InputKey("NumpadDivide", 0x4B, 0x6F, true, 98),
            new InputKey("NumpadEnter", 0x4C, 0x0D, true, 96),
            new InputKey("NumpadEqual", 0x51, No, Linux: 117),
            // A Mac keyboard's Clear is where Num Lock is on a PC's.
            new InputKey("NumLock", 0x47, 0x90, true, 69),
            new InputKey("PrintScreen", No, 0x2C, true, 99),
            new InputKey("ScrollLock", No, 0x91, Linux: 70),
            new InputKey("Pause", No, 0x13, Linux: 119),
            new InputKey("AudioVolumeMute", 0x4A, 0xAD, true, 113),
            new InputKey("AudioVolumeDown", 0x49, 0xAE, true, 114),
            new InputKey("AudioVolumeUp", 0x48, 0xAF, true, 115)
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
