using Notcho.Deck;

namespace Notcho.Services.Deck;

// The gamepad module's seams: the computer's controllers, kept behind an interface so the module can be tested with a fake.

/// <summary>Whether a phone may be a game controller right now, and if not, why.</summary>
public enum GamepadAccess
{
    Allowed,
    /// <summary>Game controllers are turned off on the computer.</summary>
    Off,
    /// <summary>The system hasn't allowed Notcho to press keys (Accessibility, on a Mac).</summary>
    NeedsPermission,
    /// <summary>The computer can't make a controller now (a driver isn't installed, or there's no way at all).</summary>
    Unavailable
}

/// <summary>
/// The computer's side of the gamepad socket: whether phones may be controllers, and a controller (a player) for each one
/// that is. Calls come on the sockets' threads.
/// </summary>
interface IDeckGamepads
{
    /// <summary>Whether this computer can make controllers at all: the Gamepad page is hidden from phones when it can't.</summary>
    bool IsAvailable { get; }

    /// <summary>The Gamepad page's name, for Settings ▸ Deck ▸ Phone pages.</summary>
    string PageName { get; }

    GamepadAccess Access { get; }

    /// <summary>A sentence for a refusal, saying what to do on the computer.</summary>
    string Explain(GamepadAccess access);

    /// <summary>A sentence for a phone turned away because four are playing.</summary>
    string Full { get; }

    /// <summary><c>xbox</c> or <c>keys</c>: what the computer makes of a controller, for the phone to say.</summary>
    string Kind { get; }

    /// <summary>A controller for the phone, as the lowest free player; null when four are playing or one can't be made.</summary>
    IDeckGamepad? Join(string deviceId);

    /// <summary>Something <see cref="Access"/> depends on changed. May be raised on any thread.</summary>
    event EventHandler? AccessChanged;
}

/// <summary>One phone's controller. Disposing it unplugs it, letting go of everything held, and frees its player.</summary>
public interface IDeckGamepad : IDisposable
{
    /// <summary>1 to 4.</summary>
    int Player { get; }

    bool CanRumble { get; }

    void Update(GamepadState state);

    /// <summary>A game set the motors: heavy then light, 0 to 1. Raised on any thread.</summary>
    event Action<double, double>? Rumble;
}
