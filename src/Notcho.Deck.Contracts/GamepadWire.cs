using System.Globalization;
using System.Text.Json.Serialization;
using Shiny.UniversalHubs;

namespace Notcho.Deck;

// The gamepad module's hub: a paired phone's on-screen controller (Shiny's GamepadView on the phone app's Gamepad page)
// becoming a controller on the computer, and the games' rumble coming back.

/// <summary>
/// The Gamepad page's line to the computer, at <c>/api/p/gamepad</c> (<see cref="GamepadRoutes.Module"/>). The phone joins
/// once connected and hears <see cref="Told"/> where it stands (a player, or refused and why) at once and whenever that
/// changes; from then it sends its buttons and its sticks as they change, and hears a game's rumble.
/// </summary>
[UniversalHubContract]
public interface IGamepadHub
{
    /// <summary>Start: where the phone stands comes at once, as <see cref="Told"/>. Joining again only says it again.</summary>
    Task Join();

    /// <summary>
    /// The buttons held (<see cref="GamepadFrame.B"/>'s bits), whenever one changes: sent without waiting for an answer,
    /// every one, in order, so a tap shorter than a frame is never lost. Said again every
    /// <see cref="GamepadRoutes.HoldEvery"/> while anything is held, as the computer lets go of everything after
    /// <see cref="GamepadRoutes.LetGoAfter"/> without hearing from the phone.
    /// </summary>
    void Press(uint buttons);

    /// <summary>
    /// Where the sticks and triggers are (<see cref="GamepadFrame.A"/>), as they move: sent without waiting for an answer,
    /// and only the newest, so on a slow line the controller jumps to where the thumbs are.
    /// </summary>
    [HubDelivery(HubDelivery.Latest)]
    void Move(double[] axes);

    /// <summary>Where the phone stands: <see cref="GamepadMessages.Ready"/> or <see cref="GamepadMessages.Denied"/>. Only the newest matters.</summary>
    [HubDelivery(HubDelivery.Latest)]
    event Action<GamepadFrame> Told;

    /// <summary>A game wants the controller to rumble (<see cref="GamepadMessages.Rumble"/>; both 0: stop). Only the newest matters.</summary>
    [HubDelivery(HubDelivery.Latest)]
    event Action<GamepadFrame> Rumbled;
}

/// <summary>Something said about a controller, either way. Which fields mean anything depends on <see cref="T"/>.</summary>
/// <param name="T">What it is: one of <see cref="GamepadMessages"/>.</param>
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
[JsonSerializable(typeof(double[]))]
[JsonSerializable(typeof(uint))]
public sealed partial class GamepadJson : JsonSerializerContext;

/// <summary>The kinds of <see cref="GamepadFrame"/>.</summary>
public static class GamepadMessages
{
    /// <summary>The whole controller: what the module makes of a phone's buttons and sticks together.</summary>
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

    /// <summary>How often the phone says again what it holds, while it holds anything (<see cref="IGamepadHub.Press"/>).</summary>
    public static readonly TimeSpan HoldEvery = TimeSpan.FromMilliseconds(400);

    /// <summary>
    /// How long the computer goes without hearing from a phone that holds something before it lets go of everything: the
    /// phone's line dropped, and a held button shouldn't stay held while the hub waits for it to come back.
    /// </summary>
    public static readonly TimeSpan LetGoAfter = TimeSpan.FromSeconds(1);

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
