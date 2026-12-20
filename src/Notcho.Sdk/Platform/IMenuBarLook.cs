namespace Notcho.Platform;

/// <summary>How the colour behind the menu bar is cut.</summary>
public enum MenuBarShape
{
    /// <summary>Edge to edge, as the menu bar itself is.</summary>
    Full,
    /// <summary>A pill, inset from the display's edges.</summary>
    Rounded,
    /// <summary>Two pills, one either side of the camera notch; a display without one has a single pill.</summary>
    Split,
    /// <summary>
    /// Two pills that hug what's in the menu bar: one round the front app's menus, one round the status items, following
    /// them as they change. Needs Accessibility to measure them; without it, it's <see cref="Split"/>.
    /// </summary>
    Fit
}

/// <summary>
/// What's drawn behind the menu bar: a colour, or a gradient from left to right, cut to a shape, with a border and a
/// shadow if asked for. The menu bar's text and items stay on top of it.
/// </summary>
/// <param name="From">The colour on the left (the only one when it's the same as <paramref name="To"/>).</param>
/// <param name="To">The colour on the right.</param>
/// <param name="Opacity">How much of the colour shows, 0 to 1: under 1 the wallpaper shows through it.</param>
/// <param name="Border">The border's colour, or null for none.</param>
/// <param name="Glass">Drawn as macOS's own glass, tinted with <paramref name="From"/> at <paramref name="Opacity"/>, rather than as paint.</param>
/// <param name="Clear">
/// No colour at all: the wallpaper drawn over the menu bar's own backdrop, edge to edge, so the menu bar looks see-through.
/// The colours, opacity, shape, border and shadow don't apply.
/// </param>
public sealed record MenuBarLook(Color From, Color To, double Opacity, MenuBarShape Shape, Color? Border, bool Shadow, bool Glass = false, bool Clear = false);

/// <summary>
/// Colours the menu bar: a window behind it on every display that has one. One per head
/// that can (macOS); none elsewhere. Called on the main thread; events come on it too.
/// </summary>
public interface IMenuBarLook
{
    /// <summary>Draws the look behind the menu bar on every display, or takes it away (null).</summary>
    void Show(MenuBarLook? look);

    /// <summary>
    /// The menu bar's text is light (white) now, or dark; null until it's known. macOS chooses it from the wallpaper, not
    /// from what's drawn behind the menu bar, so a look has to suit it to stay readable.
    /// </summary>
    bool? TextIsLight { get; }

    /// <summary><see cref="TextIsLight"/> changed (a new wallpaper, or light and dark mode).</summary>
    event EventHandler? TextChanged;

    /// <summary>
    /// A top plate covers the main display's menu bar whole: there's no look to draw there, and nothing to hide in it, as
    /// its status items are the plate's (the Menu Bar chip's widget) for as long as it stays covered.
    /// </summary>
    bool IsCovered => false;

    /// <summary><see cref="IsCovered"/> changed. On the main thread.</summary>
    event EventHandler? CoveredChanged
    {
        add { }
        remove { }
    }
}
