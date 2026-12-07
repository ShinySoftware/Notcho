using System.Runtime.Versioning;
using AVFoundation;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// The Mac's own Edge Light, in Control Center's Video Effects (macOS 26.2 and later). AVFoundation says whether it's
/// switched on and whether it's showing, and opens the Video Effects menu; turning it on is Control Center's alone (its
/// helper is behind a private entitlement, and there's no Shortcuts action). Notcho's own light steps aside while it shows.
/// </summary>
/// <remarks>
/// Supported when a camera has a format that can take it: the light is a video effect, lit while an app uses the camera.
/// Asked again each time, as a camera can be plugged in or taken away.
/// </remarks>
[Singleton]
sealed class MacSystemEdgeLight : ISystemEdgeLight
{
    public bool IsSupported => OperatingSystem.IsMacOSVersionAtLeast(26, 2) && ACameraTakesIt();

    public bool IsEnabled => OperatingSystem.IsMacOSVersionAtLeast(26, 2) && AVCaptureDevice.EdgeLightEnabled;

    public bool IsActive => OperatingSystem.IsMacOSVersionAtLeast(26, 2) && AVCaptureDevice.EdgeLightActive;

    /// <summary>On the main thread whoever asks: presentation mode's steps run on a worker, and AppKit ignores this there.</summary>
    public void ShowControls() => AppKit.NSApplication.SharedApplication.BeginInvokeOnMainThread(
        () => AVCaptureDevice.ShowSystemUserInterface(AVCaptureSystemUserInterface.VideoEffects));

    [SupportedOSPlatform("macos26.2")]
    static bool ACameraTakesIt() => Cameras().Any(c => c.Formats.Any(f => f.EdgeLightSupported));

    static AVCaptureDevice[] Cameras()
    {
        var session = AVCaptureDeviceDiscoverySession.Create(
            [AVCaptureDeviceType.BuiltInWideAngleCamera, AVCaptureDeviceType.External, AVCaptureDeviceType.ContinuityCamera],
            AVMediaTypes.Video,
            AVCaptureDevicePosition.Unspecified);
        return session.Devices;
    }
}
