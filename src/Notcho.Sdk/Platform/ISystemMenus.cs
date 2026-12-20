namespace Notcho.Platform;

/// <summary>One of the front app's menus, where its title is along the top of the display.</summary>
/// <param name="Index">Its place in the app's menu bar, which is how it's opened.</param>
/// <param name="Title">Its title; the system's own menu says "Apple".</param>
/// <param name="IsSystem">The system's own menu, drawn as its logo.</param>
/// <param name="IsApp">The menu named for the app, drawn bolder.</param>
public sealed record SystemMenu(int Index, string Title, double X, double Width, bool IsSystem, bool IsApp);

/// <summary>The app whose menus are in the menu bar.</summary>
/// <param name="DisplayId">The display its menus are on, as the notch names displays; null when it isn't known.</param>
/// <param name="OnPrimary">That display is the primary one.</param>
/// <param name="Menus">Its menus from left to right, empty until Accessibility allows reading them.</param>
public sealed record SystemMenuApp(string Name, byte[]? Icon, string? DisplayId, bool OnPrimary, IReadOnlyList<SystemMenu> Menus)
{
    /// <summary>Its menus are on this display; null is the primary one.</summary>
    public bool IsOn(string? displayId) => displayId == null ? this.OnPrimary : displayId == this.DisplayId;
}

/// <summary>
/// The front app's menus, for a top plate that covers them. One per head whose menus are at the top of the screen (macOS);
/// none elsewhere. The real ones stay underneath, so shortcuts go on working and a title drawn over its own opens the app's own
/// menu. Reading them needs Accessibility. Called on the main thread; events come on it too.
/// </summary>
public interface ISystemMenus
{
    bool IsTrusted { get; }

    /// <summary>Asks for Accessibility: the system's prompt, and its settings opened where it's allowed.</summary>
    void RequestTrust();

    /// <summary>The app in front now; null until something watches.</summary>
    SystemMenuApp? App { get; }

    /// <summary>The app in front changed, or its menus did.</summary>
    event EventHandler? Changed;

    /// <summary>A menu is about to open.</summary>
    event EventHandler? Opening;

    /// <summary>Follows the app in front while a widget shows it, and not otherwise.</summary>
    void Watch(bool on);

    /// <summary>
    /// Takes the clicks on a widget at <paramref name="frame"/> (in the display's points), without Notcho coming to the front,
    /// which would take the app's own selection from it. With <paramref name="real"/> the app's titles are right under it and each opens
    /// the app's own menu; otherwise a click opens a copy of them all. Null <paramref name="frame"/> when the widget isn't showing.
    /// </summary>
    void Catch(string? displayId, Rect? frame, bool real, Action<bool>? pointerChanged);

    /// <summary>Opens the app's own menu, as a click on its title would.</summary>
    void Open(int index);
}
