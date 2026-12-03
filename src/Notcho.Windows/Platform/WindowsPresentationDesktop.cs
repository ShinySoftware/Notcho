using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// The desktop's icons and the taskbar, by Windows' own settings: View ▸ Show desktop icons (the command the
/// desktop's context menu sends to the desktop window, which also saves it), and the taskbar's auto-hide.
/// Neither needs Explorer to restart.
/// </summary>
[Singleton]
sealed partial class WindowsPresentationDesktop : IPresentationDesktop
{
    const uint Command = 0x0111;
    /// <summary>The desktop's "Show desktop icons" command: toggles them.</summary>
    const nint ToggleDesktopIcons = 0x7402;
    const uint GetState = 4;
    const uint SetState = 10;
    const int AutoHide = 1;

    [StructLayout(LayoutKind.Sequential)]
    struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct AppBarData
    {
        public uint Size;
        public IntPtr Window;
        public uint CallbackMessage;
        public uint Edge;
        public Rect Bounds;
        public IntPtr Param;
    }

    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr FindWindow(string? className, string? title);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? className, string? title);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(IntPtr window);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial IntPtr SendMessage(IntPtr window, uint message, nint wParam, nint lParam);

    [LibraryImport("shell32.dll")]
    private static partial UIntPtr SHAppBarMessage(uint message, ref AppBarData data);

    public bool CanHideIcons => DesktopView() != IntPtr.Zero;

    public bool CanHideDock => FindWindow("Shell_TrayWnd", null) != IntPtr.Zero;

    public string DockName => "taskbar";

    public bool IconsHidden
    {
        get
        {
            var list = IconList();
            return list != IntPtr.Zero && !IsWindowVisible(list);
        }
    }

    public bool DockHidden => (TaskbarState() & AutoHide) != 0;

    public void SetIconsHidden(bool hidden)
    {
        var view = DesktopView();
        if (view == IntPtr.Zero)
            throw new InvalidOperationException("Couldn't find the desktop.");
        if (this.IconsHidden != hidden)
            SendMessage(view, Command, ToggleDesktopIcons, 0);
    }

    public void SetDockHidden(bool hidden)
    {
        var state = TaskbarState();
        var data = Taskbar();
        data.Param = hidden ? state | AutoHide : state & ~AutoHide;
        SHAppBarMessage(SetState, ref data);
    }

    static AppBarData Taskbar() => new() { Size = (uint)Marshal.SizeOf<AppBarData>(), Window = FindWindow("Shell_TrayWnd", null) };

    static nint TaskbarState()
    {
        var data = Taskbar();
        return (nint)(nuint)SHAppBarMessage(GetState, ref data);
    }

    /// <summary>
    /// The window that holds the desktop's icons: under Progman, or under one of the WorkerW windows Windows
    /// moves it to once a wallpaper slideshow or animation has run.
    /// </summary>
    static IntPtr DesktopView()
    {
        var view = FindWindowEx(FindWindow("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
        var worker = IntPtr.Zero;
        while (view == IntPtr.Zero)
        {
            worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null);
            if (worker == IntPtr.Zero)
                return IntPtr.Zero;
            view = FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null);
        }
        return view;
    }

    static IntPtr IconList()
    {
        var view = DesktopView();
        return view == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(view, IntPtr.Zero, "SysListView32", "FolderView");
    }
}
