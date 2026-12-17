using global::Windows.ApplicationModel.DataTransfer;
using DataRequest = global::Windows.ApplicationModel.DataTransfer.DataRequest;
using WinUIWindow = Microsoft.UI.Xaml.Window;

namespace Notcho.Windows;

/// <summary>
/// The Windows share UI, by the notch's window, for whatever Notcho shares (the File Tray's files, the Share tab's
/// invitation). A window's share manager asks every handler it has to fill each request, so there's one handler per
/// window, filling it with what was shown last: one per feature would put files and text in the same request.
/// </summary>
static class WindowsShareUi
{
    static IntPtr hooked;
    static Func<DataRequest, Task>? filling;

    /// <summary>
    /// Opens the share UI, <paramref name="fill"/> giving it what's shared when it asks. False when there's no notch
    /// window to show it by. Through the interop that ties it to a window: unpackaged apps have no CoreWindow.
    /// </summary>
    public static bool Show(Func<DataRequest, Task> fill)
    {
        var window = Microsoft.Maui.Controls.Application.Current?.Windows
            .OrderByDescending(w => w.Title == "Notch")
            .Select(w => w.Handler?.PlatformView)
            .OfType<WinUIWindow>()
            .FirstOrDefault();
        if (window == null)
            return false;

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        filling = fill;
        if (hooked != hwnd)
        {
            hooked = hwnd;
            DataTransferManagerInterop.GetForWindow(hwnd).DataRequested += async (_, e) =>
            {
                var current = filling;
                if (current == null)
                    return;

                var deferral = e.Request.GetDeferral();
                try
                {
                    await current(e.Request);
                }
                finally
                {
                    deferral.Complete();
                }
            };
        }
        DataTransferManagerInterop.ShowShareUIForWindow(hwnd);
        return true;
    }
}
