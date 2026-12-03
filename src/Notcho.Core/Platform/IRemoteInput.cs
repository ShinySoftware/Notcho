using Notcho.Deck;

namespace Notcho.Platform;

/// <summary>
/// Moves this computer's own pointer and types into whatever has focus: for a paired phone's touchpad and
/// keyboard, and for the deck's keystroke keys. One per head. Calls may come on any thread, never two at once.
/// </summary>
public interface IRemoteInput
{
    /// <summary>This head can do it at all.</summary>
    bool IsAvailable { get; }

    /// <summary>The system lets Notcho do it now (Accessibility, on a Mac). Always true where there's nothing to allow.</summary>
    bool IsTrusted { get; }

    /// <summary>Asks the system to let Notcho control the computer: its own prompt, and its settings opened where it's allowed.</summary>
    void RequestTrust();

    /// <summary>Where the system lets an app control the computer, for Settings to point at; null where there's nothing to allow.</summary>
    string? TrustLocation { get; }

    /// <summary>Moves the pointer by this much from where it is, kept on a display.</summary>
    void Move(double dx, double dy);

    /// <param name="which">0 left, 1 right.</param>
    /// <param name="clicks">1 for a click, 2 for the second of a double-click, and so on.</param>
    void Button(int which, bool down, int clicks);

    /// <summary>Scrolls by this many pixels: positive is down and right, the way a page moves under the wheel.</summary>
    void Wheel(double dx, double dy);

    /// <summary>Presses and lets go of a key, with the modifiers (<see cref="InputModifiers"/>) held around it.</summary>
    void Key(InputKey key, IReadOnlyList<string> modifiers);

    /// <summary>Types text as it is, whatever the keyboard layout.</summary>
    void Text(string text);
}
