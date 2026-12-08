using System.Globalization;
using System.Text.Json.Serialization;

namespace Notcho.Deck;

// The gamepad socket: a paired phone's on-screen controller (Shiny's GamepadView on the phone app's Gamepad page)
// becoming a controller on the computer, and the games' rumble coming back. JSON text frames, one object each, "t"
// first, like the input socket.

/// <summary>A frame on the gamepad socket, either way. Which fields mean anything depends on <see cref="T"/>.</summary>
/// <param name="T">What it is: one of <see cref="GamepadMessages"/>.</param>
/// <param name="Token">The device token, in <see cref="GamepadMessages.Auth"/>.</param>
/// <param name="B">The buttons held, in <see cref="GamepadMessages.Pad"/>: bit n is the W3C standard gamepad's button n (<see cref="GamepadButtons"/>).</param>
/// <param name="A">The sticks and triggers, in <see cref="GamepadMessages.Pad"/>: left x, left y, right x, right y (-1 to 1, down positive), left trigger, right trigger (0 to 1).</param>
/// <param name="Player">Which player the phone is, 1 to 4, in <see cref="GamepadMessages.Ready"/>.</param>
/// <param name="Rumble">Whether games can rumble it, in <see cref="GamepadMessages.Ready"/>.</param>
/// <param name="Strong">The heavy motor, 0 to 1, in <see cref="GamepadMessages.Rumble"/>.</param>
/// <param name="Weak">The light motor, 0 to 1, in <see cref="GamepadMessages.Rumble"/>.</param>
/// <param name="Kind">What the computer turns it into, in <see cref="GamepadMessages.Ready"/>: <c>xbox</c> (a real controller) or <c>keys</c> (key presses).</param>
/// <param name="Why">Why it's refused, in <see cref="GamepadMessages.Denied"/> (see <see cref="GamepadDenials"/>).</param>
/// <param name="Message">A sentence for the phone to show with a refusal.</param>
public sealed record GamepadFrame(
    string T,
    string? Token = null,
    uint B = 0,
    IReadOnlyList<double>? A = null,
    int Player = 0,
    bool Rumble = false,
    double Strong = 0,
    double Weak = 0,
    string? Kind = null,
    string? Why = null,
    string? Message = null);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(GamepadFrame))]
public sealed partial class GamepadJson : JsonSerializerContext;

/// <summary>The kinds of frame on the gamepad socket.</summary>
public static class GamepadMessages
{
    /// <summary>Phone to computer, first: the device token.</summary>
    public const string Auth = DeckSockets.Auth;

    /// <summary>Phone to computer: the whole controller, every time anything on it changes.</summary>
    public const string Pad = "pad";

    /// <summary>Computer to phone: it's a controller now, and which player.</summary>
    public const string Ready = "ready";

    /// <summary>Computer to phone: what's sent now is ignored, and why.</summary>
    public const string Denied = "denied";

    /// <summary>Computer to phone: a game wants the controller to rumble (both 0: stop).</summary>
    public const string Rumble = "rumble";
}

/// <summary>Why the computer won't take a controller from a phone right now.</summary>
public static class GamepadDenials
{
    /// <summary>Game controllers are turned off on the computer.</summary>
    public const string Off = "off";

    /// <summary>Four phones are controllers already.</summary>
    public const string Full = "full";

    /// <summary>The system hasn't allowed Notcho to press keys (Accessibility, on a Mac).</summary>
    public const string NeedsPermission = "needsPermission";

    /// <summary>The computer can't make a controller (a driver isn't installed, or this system has no way).</summary>
    public const string Unavailable = "unavailable";
}

public static class GamepadRoutes
{
    /// <summary>The gamepad module's id: the Gamepad page's.</summary>
    public const string Module = "gamepad";

    /// <summary>The gamepad socket: a WebSocket on the Deck's port, the module's route.</summary>
    public const string Socket = DeckRoutes.ModulePrefix + Module;

    /// <summary>At most four players, as an Xbox has.</summary>
    public const int MaxPlayers = 4;
}

/// <summary>The W3C standard gamepad's buttons, by index: the bits of <see cref="GamepadFrame.B"/>.</summary>
public static class GamepadButtons
{
    public const int A = 0;
    public const int B = 1;
    public const int X = 2;
    public const int Y = 3;
    public const int LeftShoulder = 4;
    public const int RightShoulder = 5;
    public const int LeftTrigger = 6;
    public const int RightTrigger = 7;
    public const int Back = 8;
    public const int Start = 9;
    public const int LeftStick = 10;
    public const int RightStick = 11;
    public const int Up = 12;
    public const int Down = 13;
    public const int Left = 14;
    public const int Right = 15;
    public const int Guide = 16;
    public const int Count = 17;

    /// <summary>Their names as a key map writes them.</summary>
    public static readonly IReadOnlyList<string> Names = ["a", "b", "x", "y", "lb", "rb", "lt", "rt", "back", "start", "ls", "rs", "up", "down", "left", "right", "guide"];
}

/// <summary>A controller, whole: what's held and where the sticks and triggers are, every value kept to its range.</summary>
public readonly record struct GamepadState(uint Buttons, double LeftX, double LeftY, double RightX, double RightY, double LeftTrigger, double RightTrigger)
{
    public static readonly GamepadState Idle = default;

    public bool Held(int button) => (this.Buttons & (1u << button)) != 0;

    /// <summary>A pad frame, checked: unknown buttons dropped, axes clamped, anything that isn't a number taken as rest.</summary>
    public static GamepadState From(GamepadFrame frame)
    {
        var a = frame.A ?? [];
        double At(int i, double min) => i < a.Count && Double.IsFinite(a[i]) ? Math.Clamp(a[i], min, 1) : 0;
        var buttons = frame.B & ((1u << GamepadButtons.Count) - 1);
        // A trigger held with no analogue value is all the way in.
        var lt = Math.Max(At(4, 0), (buttons & (1u << GamepadButtons.LeftTrigger)) != 0 && At(4, 0) == 0 ? 1 : 0);
        var rt = Math.Max(At(5, 0), (buttons & (1u << GamepadButtons.RightTrigger)) != 0 && At(5, 0) == 0 ? 1 : 0);
        return new GamepadState(buttons, At(0, -1), At(1, -1), At(2, -1), At(3, -1), lt, rt);
    }
}

/// <summary>
/// Which key each button presses, for a computer that turns a controller into key presses (a Mac, where no app may make a
/// real one). The left stick presses the d-pad's keys once it's pushed past halfway; the triggers, their buttons' keys.
/// Written as text, "a=X, b=Z, start=Enter": a button's name, then a key as a keystroke key names it.
/// </summary>
public sealed class GamepadKeyMap
{
    /// <summary>How far a stick is pushed before it counts as its direction.</summary>
    public const double StickThreshold = 0.5;

    readonly IReadOnlyDictionary<int, InputKey> keys;

    GamepadKeyMap(IReadOnlyDictionary<int, InputKey> keys) => this.keys = keys;

    /// <summary>Player 1: RetroArch's keyboard defaults, which most emulators share.</summary>
    public const string Player1 = "up=Up, down=Down, left=Left, right=Right, a=X, b=Z, x=S, y=A, lb=Q, rb=W, lt=E, rt=R, start=Enter, back=Space, ls=1, rs=2";

    /// <summary>Player 2: the letters on the other side of the keyboard.</summary>
    public const string Player2 = "up=I, down=K, left=J, right=L, a=N, b=B, x=H, y=G, lb=T, rb=Y, lt=U, rt=O, start=P, back=Semicolon";

    public static string DefaultFor(int player) => player switch
    {
        1 => Player1,
        2 => Player2,
        _ => ""
    };

    public InputKey? KeyFor(int button) => this.keys.TryGetValue(button, out var key) ? key : null;

    /// <summary>A map as written; anything it can't read is left out rather than failing the rest.</summary>
    public static GamepadKeyMap Parse(string? text)
    {
        var keys = new Dictionary<int, InputKey>();
        var entries = (text ?? "").Split([',', '\n', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.Split('=', 2, StringSplitOptions.TrimEntries))
            .Where(p => p.Length == 2);
        foreach (var pair in entries)
        {
            var button = IndexOf(pair[0]);
            // "Shift+Quote" reads as its key: the modifiers aren't held for a controller's button.
            var combo = KeyCombo.Parse(pair[1]);
            var key = combo == null ? null : InputKeys.Find(combo.Code);
            if (button >= 0 && key != null)
                keys[button] = key;
        }
        return new GamepadKeyMap(keys);
    }

    static int IndexOf(string name)
    {
        for (var i = 0; i < GamepadButtons.Names.Count; i++)
        {
            if (String.Equals(GamepadButtons.Names[i], name, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    /// <summary>The buttons a state holds as this map sees them: the left stick counts as the d-pad past the threshold.</summary>
    public static uint Pressed(GamepadState state)
    {
        var buttons = state.Buttons;
        if (state.LeftY <= -StickThreshold)
            buttons |= 1u << GamepadButtons.Up;
        if (state.LeftY >= StickThreshold)
            buttons |= 1u << GamepadButtons.Down;
        if (state.LeftX <= -StickThreshold)
            buttons |= 1u << GamepadButtons.Left;
        if (state.LeftX >= StickThreshold)
            buttons |= 1u << GamepadButtons.Right;
        if (state.LeftTrigger >= StickThreshold)
            buttons |= 1u << GamepadButtons.LeftTrigger;
        if (state.RightTrigger >= StickThreshold)
            buttons |= 1u << GamepadButtons.RightTrigger;
        return buttons;
    }

    /// <summary>
    /// The keys to press and let go to move from one state to the next, lets-go first. Two buttons on one key hold it
    /// while either is held.
    /// </summary>
    public IReadOnlyList<(InputKey Key, bool Down)> Changes(GamepadState from, GamepadState to)
    {
        var before = this.HeldKeys(Pressed(from));
        var after = this.HeldKeys(Pressed(to));
        var ups = before.Where(k => !after.Contains(k)).Select(k => (k, false));
        var downs = after.Where(k => !before.Contains(k)).Select(k => (k, true));
        return ups.Concat(downs).ToList();
    }

    HashSet<InputKey> HeldKeys(uint buttons)
        => Enumerable.Range(0, GamepadButtons.Count)
            .Where(b => (buttons & (1u << b)) != 0)
            .Select(this.KeyFor)
            .OfType<InputKey>()
            .ToHashSet();
}
