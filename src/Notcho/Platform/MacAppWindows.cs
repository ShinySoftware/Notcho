using AppKit;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// Other apps' windows on a Mac, for window sets and joined windows: listed and moved through Snap's snapper (the window
/// server's list, Accessibility to move), minimised to the Dock and back through each window's Accessibility element, and an
/// app opened again by its bundle through the head's launcher. Needs Accessibility, as Snap does.
/// </summary>
[Singleton]
sealed class MacAppWindows(IWindowSnapper snapper, IAppLauncher launcher) : IAppWindows
{
    public bool IsTrusted => snapper.IsTrusted;

    public void RequestTrust() => snapper.RequestTrust();

    public IReadOnlyList<SnapWindow> Windows() => snapper.Windows();

    public Rect? Move(SnapWindow window, Rect frame) => snapper.Move(window, frame);

    public bool IsMinimized(SnapWindow window) => MacWindowSnapper.IsMinimized(window);

    public bool SetMinimized(SnapWindow window, bool minimized) => MacWindowSnapper.SetMinimized(window, minimized);

    static double PrimaryHeight => NSScreen.Screens.FirstOrDefault()?.Frame.Height ?? 0;

    /// <summary>From the primary display's top left, y down, as the window server's frames are.</summary>
    public Point Pointer
    {
        get
        {
            var at = NSEvent.CurrentMouseLocation;
            return new Point(at.X, PrimaryHeight - at.Y);
        }
    }

    public bool IsButtonDown => (NSEvent.CurrentPressedMouseButtons & 1) != 0;

    public Task<string?> LaunchAsync(string appPath, CancellationToken cancellationToken) => launcher.OpenAsync(appPath, cancellationToken);
}
