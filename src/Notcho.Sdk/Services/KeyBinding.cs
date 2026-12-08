namespace Notcho.Services;

/// <summary>
/// A key <see cref="Platform.IGlobalKey"/> can watch (Dictation's push to talk, Capture's screenshot key), by name
/// ("RightOption", "F13"), with what it's called on screen. Modifiers held on their own (right ⌥, right Ctrl) type
/// nothing if a press is missed, which makes them the best choice; the F13 to F19 keys are for keyboards that have
/// them, or keys remapped to them.
/// </summary>
public sealed record KeyBinding(string Name, string MacName, string WindowsName, bool IsModifier)
{
    public static readonly KeyBinding RightOption = new("RightOption", "Right ⌥", "Right Alt", true);
    public static readonly KeyBinding RightCommand = new("RightCommand", "Right ⌘", "Right Windows", true);
    public static readonly KeyBinding RightControl = new("RightControl", "Right ⌃", "Right Ctrl", true);
    public static readonly KeyBinding RightShift = new("RightShift", "Right ⇧", "Right Shift", true);
    public static readonly KeyBinding Function = new("Fn", "fn", "fn", true);

    /// <summary>Every key, in the order Settings offers them.</summary>
    public static readonly IReadOnlyList<KeyBinding> All =
    [
        RightOption, RightCommand, RightControl, RightShift, Function,
        .. Enumerable.Range(13, 7).Select(n => new KeyBinding($"F{n}", $"F{n}", $"F{n}", false))
    ];

    /// <summary>The default: right ⌥ on a Mac, right Ctrl on Windows.</summary>
    public static KeyBinding Default(bool mac) => mac ? RightOption : RightControl;

    public static KeyBinding? Find(string? name) => All.FirstOrDefault(k => String.Equals(k.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The binding for a stored name, among those the platform offers; the platform's first when it isn't one of them.</summary>
    public static KeyBinding Resolve(string? name, IReadOnlyList<string> offered)
    {
        var found = Find(name);
        return found != null && offered.Contains(found.Name) ? found : Find(offered.FirstOrDefault()) ?? RightOption;
    }

    public string DisplayName(bool mac) => mac ? this.MacName : this.WindowsName;
}
