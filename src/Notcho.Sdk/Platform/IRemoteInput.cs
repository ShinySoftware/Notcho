using Notcho.Deck;

namespace Notcho.Platform;

/// <summary>
/// Moves this computer's own pointer and types into whatever has focus: for a paired phone's touchpad and
/// keyboard, the deck's keystroke keys, and another computer's keyboard and mouse driving this one (the KVM). One per
/// head. Calls may come on any thread, never two at once.
/// </summary>
/// <remarks>
/// The members after <see cref="Text"/> are what a whole keyboard and mouse need; a head that can't do one leaves it as
/// it is here, doing nothing. What's held down is the caller's to let go of: the KVM keeps track and lets go of it all.
/// </remarks>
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

    /// <param name="which">0 left, 1 right, 2 middle, 3 back, 4 forward.</param>
    /// <param name="clicks">1 for a click, 2 for the second of a double-click, and so on.</param>
    void Button(int which, bool down, int clicks);

    /// <summary>Scrolls by this many pixels: positive is down and right, the way a page moves under the wheel.</summary>
    void Wheel(double dx, double dy);

    /// <summary>Presses and lets go of a key, with the modifiers (<see cref="InputModifiers"/>) held around it.</summary>
    void Key(InputKey key, IReadOnlyList<string> modifiers);

    /// <summary>Types text as it is, whatever the keyboard layout.</summary>
    void Text(string text);

    /// <summary>
    /// Puts the pointer at a place in global coordinates (this computer's own: points on a Mac, pixels on Windows, as
    /// <see cref="SnapDisplay.Frame"/> has them), as a move or, with a button held, a drag. Absolute, so the system's
    /// pointer acceleration isn't added to what the other computer's already had.
    /// </summary>
    void MoveTo(double x, double y)
    {
    }

    /// <summary>
    /// A key going down or up on its own, so it can be held: a held Shift, a held arrow, a modifier for the clicks after
    /// it. A second down without an up is the key repeating. A key this system doesn't have is dropped.
    /// </summary>
    void Press(InputKey key, bool down)
    {
    }

    /// <summary>
    /// Scrolls the way a page moves (positive is down and right): by pixels, as a trackpad does, or by a wheel's notches
    /// (<paramref name="lines"/>), as a mouse does.
    /// </summary>
    void Scroll(double dx, double dy, bool lines) => this.Wheel(lines ? dx * 40 : dx, lines ? dy * 40 : dy);

    /// <summary>
    /// How many of <see cref="MoveTo"/>'s units make one of the desktop's points on <paramref name="display"/> (the space
    /// <see cref="ScreenDisplay.Frame"/> is measured in): 1 where they're the same (a Mac's points), the display's scale
    /// where <see cref="MoveTo"/> takes pixels (Windows, X11). For the Assistant's Drive, which goes by the screen's points.
    /// </summary>
    double UnitsPerPoint(ScreenDisplay display) => 1;

    /// <summary>Where the pointer is now, in <see cref="MoveTo"/>'s units; null where the head can't say.</summary>
    Point? PointerAt => null;
}
