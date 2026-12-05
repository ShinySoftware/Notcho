namespace Notcho.Services;

/// <summary>
/// A key Dictation can be held on, by name ("RightOption", "F13"), with what it's called on screen. Modifiers held on
/// their own (right ⌥, right Ctrl) type nothing if a press is missed, which makes them the best choice; the F13 to F19
/// keys are for keyboards that have them, or keys remapped to them.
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

/// <summary>What a press of the dictation key means.</summary>
public enum PushToTalkAction
{
    None,
    /// <summary>Start listening (it may yet be called off, if the press turns out to be a tap).</summary>
    Start,
    /// <summary>The key came up after a real hold: stop and type what was said.</summary>
    Finish,
    /// <summary>A tap, not a hold: stop listening and drop it.</summary>
    Cancel,
    /// <summary>The second tap of a double tap: keep listening, hands free, until the key is pressed again.</summary>
    HandsFree
}

/// <summary>
/// Hold to talk, and double tap for hands free, from the key's ups and downs alone, apart from the platform and the
/// clock so it's tested. Listening starts the moment the key goes down, so the first word isn't lost; a press shorter
/// than <see cref="TapLength"/> is a tap, and two taps within <see cref="DoubleTapGap"/> start hands-free listening,
/// ended by the next press.
/// </summary>
public sealed class PushToTalkGesture
{
    public static readonly TimeSpan TapLength = TimeSpan.FromMilliseconds(250);
    public static readonly TimeSpan DoubleTapGap = TimeSpan.FromMilliseconds(450);

    DateTimeOffset? downAt;
    DateTimeOffset? lastTap;

    /// <summary>Hands-free listening is on: the next press ends it.</summary>
    public bool IsHandsFree { get; private set; }

    /// <summary>Double tap is offered.</summary>
    public bool DoubleTap { get; set; } = true;

    public PushToTalkAction Down(DateTimeOffset at)
    {
        if (this.downAt != null)
            return PushToTalkAction.None;
        this.downAt = at;
        if (this.IsHandsFree)
            return PushToTalkAction.None;
        return PushToTalkAction.Start;
    }

    public PushToTalkAction Up(DateTimeOffset at)
    {
        if (this.downAt is not { } down)
            return PushToTalkAction.None;
        this.downAt = null;

        // The press that ends hands-free listening.
        if (this.IsHandsFree)
        {
            this.IsHandsFree = false;
            this.lastTap = null;
            return PushToTalkAction.Finish;
        }

        if (at - down >= TapLength)
        {
            this.lastTap = null;
            return PushToTalkAction.Finish;
        }

        // A tap: the second one close behind the first starts hands-free listening.
        if (this.DoubleTap && this.lastTap is { } previous && down - previous <= DoubleTapGap)
        {
            this.lastTap = null;
            this.IsHandsFree = true;
            return PushToTalkAction.HandsFree;
        }
        this.lastTap = at;
        return PushToTalkAction.Cancel;
    }

    /// <summary>Hands-free listening started from elsewhere (the Deck's key): the next press of the key ends it.</summary>
    public void StartHandsFree()
    {
        this.downAt = null;
        this.lastTap = null;
        this.IsHandsFree = true;
    }

    /// <summary>Called off from outside (Esc, another key, too long): back to waiting for a press.</summary>
    public void Reset()
    {
        this.downAt = null;
        this.lastTap = null;
        this.IsHandsFree = false;
    }

    /// <summary>The key is down now.</summary>
    public bool IsHeld => this.downAt != null;
}
