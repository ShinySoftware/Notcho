namespace Notcho.Platform;

/// <summary>Which side of the menu bar's dividers an item is on.</summary>
public enum MenuBarSection
{
    /// <summary>Right of the arrow: always in the menu bar.</summary>
    Shown,
    /// <summary>Between the dividers: shown when the arrow (or the key, or the notch) asks.</summary>
    Hidden,
    /// <summary>Left of the always hidden divider: shown only when everything is.</summary>
    AlwaysHidden
}

/// <summary>What the menu bar shows now.</summary>
public enum MenuBarReveal
{
    /// <summary>Only the shown items.</summary>
    None,
    /// <summary>The hidden items too.</summary>
    Hidden,
    /// <summary>Everything, the always hidden items too.</summary>
    All
}

/// <summary>
/// A status item in the menu bar, Notcho's own dividers left out.
/// </summary>
/// <param name="Id">The app (bundle id, or pid) and the item's place among that app's items: stable while the app runs.</param>
/// <param name="AppName">The app's name; the system's items are "macOS".</param>
/// <param name="Label">What the item says it is (its title or description), when it says anything.</param>
/// <param name="Section">Which side of the dividers it was last seen on.</param>
/// <param name="IsOnScreen">In the menu bar now; false while it's hidden.</param>
/// <param name="Picture">A PNG of the item as it was last shown, or the app's icon until it's been seen.</param>
/// <param name="IsAppIcon">The picture is the app's icon, not the item.</param>
public sealed record MenuBarExtra(
    string Id,
    string AppName,
    string? Label,
    MenuBarSection Section,
    bool IsOnScreen,
    byte[]? Picture,
    bool IsAppIcon
);

/// <summary>
/// Hides other apps' status items behind dividers in the menu bar and opens them. One per head that
/// can (macOS); none elsewhere. Needs Accessibility to list and press the items. Called on the main thread; events come on
/// it too.
/// </summary>
public interface IMenuBarExtras
{
    /// <summary>The system lets Notcho read and press other apps' items (Accessibility).</summary>
    bool IsTrusted { get; }

    /// <summary>Asks for Accessibility: the system's prompt, and its settings opened where it's allowed.</summary>
    void RequestTrust();

    /// <summary>The dividers are in the menu bar.</summary>
    bool IsEnabled { get; }

    /// <summary>Puts the dividers (and the arrow, unless <paramref name="arrow"/> is false) in the menu bar, or takes them out.</summary>
    void SetEnabled(bool enabled, bool arrow);

    /// <summary>What the menu bar shows now.</summary>
    MenuBarReveal Reveal { get; }

    /// <summary>
    /// Shows or hides the items behind the dividers. Nothing happens while the dividers aren't in. With
    /// <paramref name="animate"/>, the items glide out of the arrow, or back into it, where the head can show that.
    /// </summary>
    void SetReveal(MenuBarReveal reveal, bool animate = false);

    /// <summary>Every status item seen, right to left as they stand (the hidden ones where they were last seen).</summary>
    IReadOnlyList<MenuBarExtra> Items { get; }

    /// <summary>
    /// Lists the items again, and with <paramref name="pictures"/> takes their pictures too, where it can. Pictures only when
    /// they'll be looked at: pictures of the screen taken often put macOS's screen recording indicator in the menu bar.
    /// </summary>
    Task RefreshAsync(bool pictures = false);

    /// <summary>
    /// Opens an item, as a click on it would: shown first if it's hidden (left to <see cref="Reveal"/>'s caller to hide again).
    /// False when it couldn't be found on screen, even shown (no room for it, or its app has gone).
    /// </summary>
    Task<bool> PressAsync(string id);

    /// <summary>A status item's menu is open, or the pointer is in the menu bar: not the time to hide items.</summary>
    bool IsInUse { get; }

    /// <summary>The space between status items macOS is told to use (<c>NSStatusItemSpacing</c>), or null for its own.</summary>
    int? Spacing { get; set; }

    /// <summary>The items changed, or what's shown did.</summary>
    event EventHandler? Changed;

    /// <summary>The arrow was clicked: what it asks to show (the service decides, and hides again later).</summary>
    event EventHandler<MenuBarReveal>? RevealRequested;

    /// <summary>The arrow's menu asked for the notch's tab, or for Settings (true).</summary>
    event EventHandler<bool>? OpenRequested;
}
