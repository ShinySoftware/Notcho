namespace Notcho.Platform;

/// <summary>
/// The system's own setting that hides its menu bar until the pointer reaches the top of the screen (macOS's "Automatically
/// hide and show the menu bar"), which the top plate turns on to take the menu bar's place. Only where there's such a
/// setting and Notcho can change it; nothing is registered elsewhere.
/// </summary>
public interface IMenuBarHiding
{
    /// <summary>The system hides its menu bar by itself now, whoever turned that on.</summary>
    bool HidesItself { get; }

    /// <summary>
    /// Turns the system's hiding on or off. Throws <see cref="InvalidOperationException"/> with words to show when the system
    /// wouldn't (on a Mac, Notcho not allowed to control System Events).
    /// </summary>
    void SetHidesItself(bool hides);
}
