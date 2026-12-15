using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// Locks Windows as Windows+L does, with <c>LockWorkStation</c>: the session stays signed in behind the lock screen. It
/// only asks for the lock, which happens a moment later, and fails only where there's no interactive desktop to lock.
/// </summary>
[Singleton]
sealed partial class WindowsScreenLock : IScreenLock
{
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool LockWorkStation();

    public bool IsSupported => true;

    public bool Lock() => LockWorkStation();
}
