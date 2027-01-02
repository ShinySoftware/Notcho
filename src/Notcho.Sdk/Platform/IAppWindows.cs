namespace Notcho.Platform;

/// <summary>
/// Other apps' windows, listed, moved, minimised and their apps opened again, with the pointer and its button: what window
/// sets and joined windows need, narrower than Snap's <see cref="IWindowSnapper"/>. A Mac's and Windows' go through their
/// snapper; Linux under X11 has one of its own, through EWMH, as it has no snapper. None under Wayland.
/// </summary>
/// <remarks>Points from the top left of the primary display, y down. On the main thread.</remarks>
public interface IAppWindows
{
    /// <summary>The system lets Notcho move other apps' windows now.</summary>
    bool IsTrusted { get; }

    /// <summary>Asks for what <see cref="IsTrusted"/> needs, where there's anything to ask.</summary>
    void RequestTrust();

    /// <summary>Every other app's ordinary window showing on this desktop, front to back, each with its <see cref="SnapWindow.AppPath"/>.</summary>
    IReadOnlyList<SnapWindow> Windows();

    /// <summary>Moves and sizes a window; where it ended up, or null when it couldn't be moved.</summary>
    Rect? Move(SnapWindow window, Rect frame);

    /// <summary>The window is minimised (to the Dock or the taskbar). Asked of one listed earlier, which may not be showing now.</summary>
    bool IsMinimized(SnapWindow window);

    /// <summary>Minimises a window, or brings a minimised one back; whether it could.</summary>
    bool SetMinimized(SnapWindow window, bool minimized);

    /// <summary>Where the pointer is, in the same units as the windows' frames.</summary>
    Point Pointer { get; }

    /// <summary>The main mouse button is held: a window being dragged.</summary>
    bool IsButtonDown { get; }

    /// <summary>Opens an app again by its <see cref="SnapWindow.AppPath"/>; null once it's started, otherwise why not.</summary>
    Task<string?> LaunchAsync(string appPath, CancellationToken cancellationToken);
}
