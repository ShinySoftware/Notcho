using System.Text;

namespace Notcho.Platform;

/// <summary>How the Linux head sees keys pressed in other apps, and presses keys in them.</summary>
public enum LinuxInputBackend
{
    /// <summary>Neither: no display to talk to (a console, or a session the head can't tell).</summary>
    None,
    /// <summary>An X11 session: XRecord sees every key, XTest presses them.</summary>
    X11,
    /// <summary>A Wayland session: the desktop portal's GlobalShortcuts and RemoteDesktop, as far as the desktop offers them.</summary>
    Portal
}

/// <summary>
/// The arithmetic behind the Linux head's global keys and typing, kept here, away from X11 and D-Bus, so it can be tested:
/// which backend a session gets, Notcho's key names as the kernel's key codes (which X11's are, plus 8), as the portal's
/// shortcut triggers, and text as the keysyms that type it.
/// </summary>
/// <remarks>
/// Keys are read by their place, as on the other heads: the kernel's codes are the keys of a US keyboard, whatever layout
/// is in use, so a shortcut is on the same keys in every layout. The portal is told keysym names instead, as its triggers
/// are written in them; the desktop shows its own dialog to confirm them anyway.
/// </remarks>
public static class LinuxKeys
{
    /// <summary>Esc's code: Esc goes to every owner.</summary>
    public const int EscapeCode = 1;

    /// <summary>The left Ctrl's keysym, pressed with V to paste.</summary>
    public const uint ControlKeysym = 0xffe3;

    /// <summary>The left Shift's keysym, held to type a key's second level.</summary>
    public const uint ShiftKeysym = 0xffe1;

    /// <summary>V's keysym, pressed with Ctrl to paste.</summary>
    public const uint PasteKeysym = 0x76;

    /// <summary>X11's modifier masks a shortcut is told apart by: Shift, Control, Mod1 (Alt) and Mod4 (the Super key).</summary>
    public const uint X11ShortcutMask = X11Shift | X11Control | X11Alt | X11Super;

    const uint X11Shift = 0x01;
    const uint X11Control = 0x04;
    const uint X11Alt = 0x08;
    const uint X11Super = 0x40;

    /// <summary>
    /// The keys held on their own X11 can watch, the default first: right Ctrl, as on Windows, then the other right-hand
    /// modifiers and F13 to F19. No fn: it never reaches the system.
    /// </summary>
    public static readonly IReadOnlyList<string> X11Bindings =
    [
        "RightControl", "RightOption", "RightShift", "RightCommand",
        .. Enumerable.Range(13, 7).Select(n => $"F{n}")
    ];

    /// <summary>
    /// The keys held on their own the portal can be asked for: F13 to F19 only, as a desktop won't bind a modifier on its
    /// own (right Alt) as a shortcut. The desktop's dialog lets the person pick another key there and then. F14 comes
    /// first, as the first is what a feature starts with: today's keymaps put XF86Tools on F13's key, which GNOME opens its
    /// Settings with, and nothing on F19's, while F14 to F18 carry XF86Launch5 to 9, which nothing takes.
    /// </summary>
    public static readonly IReadOnlyList<string> PortalBindings = ["F14", "F15", "F16", "F17", "F18", "F13", "F19"];

    /// <summary>
    /// Every key by Notcho's name (<see cref="Services.KeyBinding"/>'s, <see cref="KeyShortcuts.Keys"/> and
    /// <see cref="KeyStrokes"/>'), with the kernel's code for it and its keysym's name, as the portal writes triggers. Kept
    /// in one list so the names and codes can't drift apart; the first name of a code is the one it's shown by.
    /// </summary>
    static readonly (string Name, int Code, string? Keysym)[] Table =
    [
        ("RightControl", 97, null), ("RightOption", 100, null), ("RightShift", 54, null), ("RightCommand", 126, null),
        ("Escape", EscapeCode, "Escape"), ("Return", 28, "Return"), ("Tab", 15, "Tab"), ("Space", 57, "space"),
        ("Delete", 14, "BackSpace"), ("ForwardDelete", 111, "Delete"), ("Insert", 110, "Insert"),
        ("Left", 105, "Left"), ("Right", 106, "Right"), ("Up", 103, "Up"), ("Down", 108, "Down"),
        ("Home", 102, "Home"), ("End", 107, "End"), ("PageUp", 104, "Page_Up"), ("PageDown", 109, "Page_Down"),
        ("PrintScreen", 99, "Print"),
        ("A", 30, "a"), ("B", 48, "b"), ("C", 46, "c"), ("D", 32, "d"), ("E", 18, "e"), ("F", 33, "f"), ("G", 34, "g"),
        ("H", 35, "h"), ("I", 23, "i"), ("J", 36, "j"), ("K", 37, "k"), ("L", 38, "l"), ("M", 50, "m"), ("N", 49, "n"),
        ("O", 24, "o"), ("P", 25, "p"), ("Q", 16, "q"), ("R", 19, "r"), ("S", 31, "s"), ("T", 20, "t"), ("U", 22, "u"),
        ("V", 47, "v"), ("W", 17, "w"), ("X", 45, "x"), ("Y", 21, "y"), ("Z", 44, "z"),
        ("1", 2, "1"), ("2", 3, "2"), ("3", 4, "3"), ("4", 5, "4"), ("5", 6, "5"), ("6", 7, "6"), ("7", 8, "7"), ("8", 9, "8"),
        ("9", 10, "9"), ("0", 11, "0"),
        ("-", 12, "minus"), ("=", 13, "equal"), ("[", 26, "bracketleft"), ("]", 27, "bracketright"), (";", 39, "semicolon"),
        ("'", 40, "apostrophe"), ("`", 41, "grave"), ("\\", 43, "backslash"), (",", 51, "comma"), (".", 52, "period"),
        ("/", 53, "slash"),
        ("F1", 59, "F1"), ("F2", 60, "F2"), ("F3", 61, "F3"), ("F4", 62, "F4"), ("F5", 63, "F5"), ("F6", 64, "F6"),
        ("F7", 65, "F7"), ("F8", 66, "F8"), ("F9", 67, "F9"), ("F10", 68, "F10"), ("F11", 87, "F11"), ("F12", 88, "F12"),
        ("F13", 183, "F13"), ("F14", 184, "F14"), ("F15", 185, "F15"), ("F16", 186, "F16"), ("F17", 187, "F17"),
        ("F18", 188, "F18"), ("F19", 189, "F19"),
        // The number pad's Enter is Return too; only read, never asked for by name.
        ("Return", 96, "KP_Enter")
    ];

    static readonly Dictionary<string, int> Codes = Table
        .DistinctBy(k => k.Name, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(k => k.Name, k => k.Code, StringComparer.OrdinalIgnoreCase);

    static readonly Dictionary<int, string> Names = Table
        .DistinctBy(k => k.Code)
        .ToDictionary(k => k.Code, k => k.Name);

    static readonly Dictionary<string, string> Keysyms = Table
        .Where(k => k.Keysym != null)
        .DistinctBy(k => k.Name, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(k => k.Name, k => k.Keysym!, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The codes of keys that only say a modifier is down (both Ctrls, Shifts, Alts and Super keys, and Caps Lock): they type
    /// nothing, so they're never shown as a key pressed.
    /// </summary>
    static readonly HashSet<int> ModifierCodes = [29, 97, 42, 54, 56, 100, 125, 126, 58];

    /// <summary>
    /// The backend a session gets, from its environment: Wayland (by <c>WAYLAND_DISPLAY</c> or <c>XDG_SESSION_TYPE</c>) goes
    /// through the portal even where XWayland runs, as XRecord there sees only the keys meant for X11 apps and XTest reaches
    /// only them; an X11 session with a display goes through X11 itself.
    /// </summary>
    public static LinuxInputBackend Backend(string? sessionType, string? waylandDisplay, string? display)
    {
        if (!String.IsNullOrEmpty(waylandDisplay) || String.Equals(sessionType, "wayland", StringComparison.OrdinalIgnoreCase))
            return LinuxInputBackend.Portal;
        return String.IsNullOrEmpty(display) ? LinuxInputBackend.None : LinuxInputBackend.X11;
    }

    /// <summary>The kernel's code for a key by Notcho's name, or null for a name it doesn't know.</summary>
    public static int? Code(string name) => Codes.TryGetValue(name, out var code) ? code : null;

    /// <summary>X11's key code for the kernel's: X adds 8 to every one.</summary>
    public static int X11Code(int code) => code + 8;

    /// <summary>The kernel's key code for X11's.</summary>
    public static int FromX11Code(int x11Code) => x11Code - 8;

    /// <summary>The key only says a modifier is down: it types nothing.</summary>
    public static bool IsModifier(int code) => ModifierCodes.Contains(code);

    /// <summary>A shortcut's modifiers as X11's masks; the Super key is <see cref="KeyStrokeModifiers.Command"/>, as Windows' key is.</summary>
    public static uint X11Mask(KeyStrokeModifiers modifiers)
    {
        var mask = 0u;
        if (modifiers.HasFlag(KeyStrokeModifiers.Shift))
            mask |= X11Shift;
        if (modifiers.HasFlag(KeyStrokeModifiers.Control))
            mask |= X11Control;
        if (modifiers.HasFlag(KeyStrokeModifiers.Option))
            mask |= X11Alt;
        if (modifiers.HasFlag(KeyStrokeModifiers.Command))
            mask |= X11Super;
        return mask;
    }

    /// <summary>The modifiers an X11 key event's state says were held, leaving out Caps Lock, Num Lock and AltGr.</summary>
    public static KeyStrokeModifiers FromX11Mask(uint state)
    {
        var modifiers = KeyStrokeModifiers.None;
        if ((state & X11Shift) != 0)
            modifiers |= KeyStrokeModifiers.Shift;
        if ((state & X11Control) != 0)
            modifiers |= KeyStrokeModifiers.Control;
        if ((state & X11Alt) != 0)
            modifiers |= KeyStrokeModifiers.Option;
        if ((state & X11Super) != 0)
            modifiers |= KeyStrokeModifiers.Command;
        return modifiers;
    }

    /// <summary>
    /// A binding as the portal's preferred trigger (the XDG shortcuts spec: <c>CTRL+ALT+Left</c>, <c>F13</c>): a key held on
    /// its own that a desktop can bind, or a shortcut. Null for a modifier on its own (right Alt), which no desktop binds.
    /// </summary>
    public static string? PortalTrigger(string binding)
    {
        if (KeyShortcuts.Parse(binding) is { } shortcut)
        {
            if (!Keysyms.TryGetValue(shortcut.Key, out var keysym))
                return null;
            var parts = new List<string>();
            if (shortcut.Modifiers.HasFlag(KeyStrokeModifiers.Control))
                parts.Add("CTRL");
            if (shortcut.Modifiers.HasFlag(KeyStrokeModifiers.Option))
                parts.Add("ALT");
            if (shortcut.Modifiers.HasFlag(KeyStrokeModifiers.Shift))
                parts.Add("SHIFT");
            if (shortcut.Modifiers.HasFlag(KeyStrokeModifiers.Command))
                parts.Add("LOGO");
            parts.Add(keysym);
            return String.Join('+', parts);
        }
        return PortalBindings.Contains(binding, StringComparer.OrdinalIgnoreCase) && Keysyms.TryGetValue(binding, out var key) ? key : null;
    }

    /// <summary>
    /// A key pressed, as it's shown (<see cref="IGlobalKey.Typed"/>): its name or the character on its cap on a US keyboard,
    /// with the modifiers held. Null for a modifier on its own or a key with no name here.
    /// </summary>
    public static KeyStroke? Stroke(int code, KeyStrokeModifiers modifiers)
        => !IsModifier(code) && Names.TryGetValue(code, out var name) ? new KeyStroke(modifiers, name) : null;

    /// <summary>
    /// The keysyms that type a text, a character each: Latin-1 as itself, a new line as Return, a tab as Tab, anything else
    /// as its Unicode keysym (0x1000000 and the code point). Other control characters type nothing, so they're left out.
    /// </summary>
    public static IReadOnlyList<uint> TextKeysyms(string text)
    {
        var keysyms = new List<uint>(text.Length);
        foreach (var rune in text.EnumerateRunes().Where(r => r.Value is '\n' or '\t' || !Rune.IsControl(r)))
            keysyms.Add(Keysym(rune));
        return keysyms;
    }

    static uint Keysym(Rune rune) => rune.Value switch
    {
        '\n' => 0xff0d,
        '\t' => 0xff09,
        >= 0x20 and <= 0x7e => (uint)rune.Value,
        >= 0xa0 and <= 0xff => (uint)rune.Value,
        _ => 0x01000000u | (uint)rune.Value
    };
}
