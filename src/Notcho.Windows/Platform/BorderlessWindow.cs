using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using FrameworkElement = Microsoft.UI.Xaml.FrameworkElement;
using WinUIWindow = Microsoft.UI.Xaml.Window;

namespace Notcho.Windows;

/// <summary>
/// Takes the frame and title bar off a window the plate or a desktop widget is in, and gives back the room they had, so
/// the content fills the window from its top.
/// </summary>
static partial class BorderlessWindow
{
    const int GWL_STYLE = -16;
    const int GWL_EXSTYLE = -20;
    const long WS_DLGFRAME = 0x00400000;
    const long WS_EX_WINDOWEDGE = 0x00000100;
    const uint SWP_NOSIZE = 0x0001;
    const uint SWP_NOMOVE = 0x0002;
    const uint SWP_NOZORDER = 0x0004;
    const uint SWP_NOACTIVATE = 0x0010;
    const uint SWP_FRAMECHANGED = 0x0020;

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static partial IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    /// <summary>Removes the frame and title bar: now, so they're never seen, and again once the content has loaded.</summary>
    /// <remarks>
    /// MAUI insets a window's content by the title bar's height (32 points), and takes that off when it sees the window's
    /// style change to one without a title bar, but only once the content has loaded. The plate's loads well after its
    /// window is made (the rest of Notcho is starting), so with the one change, before it, the strip stayed, pushing the
    /// tiles down and cutting off their bottoms. The second changes nothing about the window: it's for MAUI to hear.
    /// </remarks>
    public static void Apply(WinUIWindow native)
    {
        Remove(native);
        if (native.Content is FrameworkElement { IsLoaded: false } content)
            content.Loaded += OnLoaded;

        void OnLoaded(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
        {
            ((FrameworkElement)sender).Loaded -= OnLoaded;
            Remove(native);
        }
    }

    static void Remove(WinUIWindow native)
    {
        // Closed before its content loaded: there's no window left to change.
        if (native.AppWindow?.Presenter is not OverlappedPresenter presenter)
            return;
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        RemoveDialogFrame(WinRT.Interop.WindowNative.GetWindowHandle(native));
    }

    /// <summary>
    /// The presenter leaves a dialog's raised frame, 3 pixels a side, which the content lost from its height. Set even when
    /// it's already gone: Windows announces a style being set whether or not it's different, and MAUI listens for that.
    /// </summary>
    static void RemoveDialogFrame(IntPtr hwnd)
    {
        SetWindowLongPtr(hwnd, GWL_STYLE, new IntPtr(GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64() & ~WS_DLGFRAME));
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64() & ~WS_EX_WINDOWEDGE));
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }
}
