using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// Windows' part of resting on the system's icons: only the folder an Explorer window under the pointer shows (or the
/// desktop's), for dropping into any folder. The taskbar shows an app's windows itself and has no icons to read over, so
/// there's no menu bar or Dock here (<see cref="HasMenuBarAndDock"/>), and nothing to allow first.
/// </summary>
[Singleton]
sealed partial class WindowsDesktopIcons : IDesktopIcons
{
    const uint RootAncestor = 2;

    public bool HasMenuBarAndDock => false;

    public bool IsTrusted => true;

    public void RequestTrust() { }

    public IReadOnlyList<MenuBarIcon> MenuBarIcons() => [];

    public IReadOnlyList<DockIcon> DockIcons() => [];

    public IReadOnlyList<DockWindow> WindowsOf(DockIcon icon) => [];

    public void Bring(DockIcon icon, DockWindow window) { }

    public void OpenFiles(DockIcon icon, IReadOnlyList<string> paths) { }

    /// <summary>
    /// The folder under the pointer where it is now (in the screen's pixels, as the window under it is found; the point
    /// handed in is in points, and asked for the same moment), read from the shell's windows on a thread of the pool.
    /// </summary>
    public string? FolderAt(Point pointer)
    {
        if (!GetCursorPos(out var at))
            return null;
        var root = GetAncestor(WindowFromPoint(at), RootAncestor);
        if (root == IntPtr.Zero)
            return null;
        // The shell's windows are Explorer's, in another process: asked from the multithreaded apartment, never the UI
        // thread's, and given up on after a second rather than holding the drag up.
        var asking = Task.Run(() =>
        {
            ComInterop.JoinMultithreadedApartment();
            try
            {
                return WindowsFileSelection.FolderOf(root);
            }
            catch (COMException)
            {
                return null;
            }
            catch (InvalidCastException)
            {
                return null;
            }
        });
        return asking.Wait(TimeSpan.FromSeconds(1)) ? asking.Result : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Point32
    {
        public int X;
        public int Y;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out Point32 point);

    [LibraryImport("user32.dll")]
    private static partial IntPtr WindowFromPoint(Point32 point);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetAncestor(IntPtr hwnd, uint flags);
}
