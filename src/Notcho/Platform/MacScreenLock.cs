using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// Locks the Mac as the Apple menu's Lock Screen (and Control-Command-Q) does, through <c>SACLockScreenImmediate</c> in
/// the private login framework, which is what that menu item calls. It needs no permission, and it locks whatever the
/// person has in Lock Screen settings.
/// </summary>
/// <remarks>
/// The other way, putting the display to sleep (<c>pmset displaysleepnow</c>), only locks when "Require password after
/// the screen saver begins or display is turned off" is set to Immediately, which an app can neither read nor set since
/// macOS 10.13 (it moved out of <c>com.apple.screensaver</c>'s <c>askForPassword</c> into the keychain-backed screen lock
/// setting). On a Mac set to a delay, or to never, the screen would just go dark and wake straight back to the desktop,
/// so a key that says Lock would leave it open. Where the framework or the call isn't there (a future macOS), the key
/// is hidden rather than offering one that might not lock.
/// </remarks>
[Singleton]
sealed class MacScreenLock : IScreenLock
{
    const string LoginLib = "/System/Library/PrivateFrameworks/login.framework/Versions/Current/login";

    [DllImport(LoginLib)]
    static extern int SACLockScreenImmediate();

    /// <summary>The login framework has the call on this macOS.</summary>
    static readonly Lazy<bool> HasLock = new(() => NativeLibrary.TryLoad(LoginLib, out var library) && NativeLibrary.TryGetExport(library, "SACLockScreenImmediate", out _));

    public bool IsSupported => HasLock.Value;

    public bool Lock()
    {
        if (!HasLock.Value)
            return false;
        // What it returns isn't documented (Apple's own callers ignore it), so a lock that worked is never reported as failed.
        _ = SACLockScreenImmediate();
        return true;
    }
}
