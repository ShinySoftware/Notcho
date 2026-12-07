namespace Notcho.Platform;

/// <summary>
/// An edge light the system draws itself: the Mac's Edge Light (macOS 26.2 and later), in Control Center's Video Effects.
/// Only the system can turn it on. An app can see whether it's switched on and open the menu that switches it, nothing
/// more, and it lights only while an app is using the camera.
/// </summary>
/// <remarks>
/// Notcho's own (<see cref="IEdgeLight"/>) steps aside while this one is showing, and comes back when it stops.
/// </remarks>
public interface ISystemEdgeLight
{
    /// <summary>This computer has one: a new enough system and a camera that supports it.</summary>
    bool IsSupported { get; }

    /// <summary>Switched on in the system's menu.</summary>
    bool IsEnabled { get; }

    /// <summary>Showing on screen now: switched on, and an app using the camera. Any thread.</summary>
    bool IsActive { get; }

    /// <summary>Opens the system's menu with its switch. Any thread.</summary>
    void ShowControls();
}
