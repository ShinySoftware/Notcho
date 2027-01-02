using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// Other apps' windows on Windows, for window sets and joined windows: listed and moved through Snap's snapper (in pixels, as
/// its frames are), minimised and restored with <c>ShowWindow</c>, the pointer from <c>GetCursorPos</c> and the button from
/// <c>GetAsyncKeyState</c>, and a program opened again by its .exe through the head's launcher. Nothing to allow.
/// </summary>
[Singleton]
sealed partial class WindowsAppWindows(IWindowSnapper snapper, IAppLauncher launcher) : IAppWindows
{
    const int SwMinimize = 6;
    const int SwRestore = 9;
    const int VkLeftButton = 0x01;

    public bool IsTrusted => snapper.IsTrusted;

    public void RequestTrust() => snapper.RequestTrust();

    public IReadOnlyList<SnapWindow> Windows() => snapper.Windows();

    public Rect? Move(SnapWindow window, Rect frame) => snapper.Move(window, frame);

    public bool IsMinimized(SnapWindow window) => window.Handle is IntPtr hwnd && IsWindow(hwnd) && IsIconic(hwnd);

    public bool SetMinimized(SnapWindow window, bool minimized)
        => window.Handle is IntPtr hwnd && IsWindow(hwnd) && ShowWindow(hwnd, minimized ? SwMinimize : SwRestore);

    public Point Pointer => GetCursorPos(out var at) ? new Point(at.X, at.Y) : new Point(-1, -1);

    // The button swapped for left-handed use is still the one that drags, which GetAsyncKeyState reports as the left.
    public bool IsButtonDown => (GetAsyncKeyState(VkLeftButton) & 0x8000) != 0;

    public Task<string?> LaunchAsync(string appPath, CancellationToken cancellationToken) => launcher.OpenAsync(appPath, cancellationToken);

    [StructLayout(LayoutKind.Sequential)]
    struct CursorPoint
    {
        public int X;
        public int Y;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out CursorPoint point);

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindow(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(IntPtr hwnd, int command);
}
