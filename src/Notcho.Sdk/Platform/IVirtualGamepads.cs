using Notcho.Deck;

namespace Notcho.Platform;

/// <summary>What a head turns a phone's controller into.</summary>
public enum VirtualGamepadKind
{
    /// <summary>A real controller every game sees: an Xbox 360 pad (ViGEmBus on Windows, uinput on Linux).</summary>
    Controller,

    /// <summary>Key presses from a key map: where no app may make a real controller (macOS).</summary>
    Keys
}

/// <summary>
/// Game controllers made for phones: each phone on the phone app's Gamepad page is one, player 1 to 4. One per head.
/// Calls may come on any thread.
/// </summary>
public interface IVirtualGamepads
{
    VirtualGamepadKind Kind { get; }

    /// <summary>Why no controller can be made now (a driver to install, a permission to give); null when one can.</summary>
    string? Problem { get; }

    /// <summary>The system has to let Notcho press keys first (Accessibility, on a Mac): what <see cref="RequestTrust"/> asks for.</summary>
    bool NeedsTrust { get; }

    /// <summary>Asks the system to let Notcho press keys, where <see cref="NeedsTrust"/>.</summary>
    void RequestTrust();

    /// <summary>Where to get what <see cref="Problem"/> says is missing, for Settings to link to; null when there's nothing to get.</summary>
    string? ProblemLink { get; }

    /// <summary>A controller for a player. <paramref name="keys"/> is what each button presses, for <see cref="VirtualGamepadKind.Keys"/>.</summary>
    /// <exception cref="InvalidOperationException">It can't be made: <see cref="Problem"/> says why.</exception>
    IVirtualGamepad Create(int player, GamepadKeyMap keys);
}

/// <summary>One player's controller. Disposing it unplugs it, letting go of everything held.</summary>
public interface IVirtualGamepad : IDisposable
{
    /// <summary>Games can rumble it, and <see cref="Rumble"/> says when.</summary>
    bool CanRumble { get; }

    /// <summary>The controller, whole, as the phone has it now.</summary>
    void Update(GamepadState state);

    /// <summary>A game set the motors: heavy then light, 0 to 1 (both 0 to stop). Raised on any thread.</summary>
    event Action<double, double>? Rumble;
}
