using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Shiny;
using Notcho.Platform;
using MauiWindow = Microsoft.Maui.Controls.Window;
using MauiView = Microsoft.Maui.Controls.View;
using WinUIWindow = Microsoft.UI.Xaml.Window;

namespace Notcho.Windows;

/// <summary>
/// Desktop widgets on Windows: a window with no title bar or frame, acrylic behind the card, rounded by
/// DWM, out of the taskbar and Alt+Tab, and held at the bottom of the window stack, so every app window
/// covers it, clicked or not. The header is a caption region, so Windows drags the window by it.
/// </summary>
[Singleton]
sealed partial class WindowsDesktopWidgetWindows : IDesktopWidgetWindows
{
    const uint WM_WINDOWPOSCHANGING = 0x0046;
    const uint WM_NCDESTROY = 0x0082;
    const uint SWP_NOSIZE = 0x0001;
    const uint SWP_NOMOVE = 0x0002;
    const uint SWP_NOZORDER = 0x0004;
    const uint SWP_NOACTIVATE = 0x0010;
    const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    const int DWMWCP_ROUND = 2;
    static readonly IntPtr HWND_BOTTOM = new(1);
    static readonly IntPtr HWND_TOPMOST = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    struct WindowPos
    {
        public IntPtr Hwnd;
        public IntPtr HwndInsertAfter;
        public int X;
        public int Y;
        public int Cx;
        public int Cy;
        public uint Flags;
    }

    delegate IntPtr SubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data);

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc proc, UIntPtr id, UIntPtr data);

    [DllImport("comctl32.dll")]
    static extern IntPtr DefSubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForSystem();

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>Kept for as long as the app runs: Windows calls it for every widget's window messages.</summary>
    static readonly SubclassProc KeepAtBottom = OnMessage;
    /// <summary>Widgets opened from the plate, which sit above app windows until they're put away or dragged off.</summary>
    static readonly HashSet<IntPtr> raised = new();
    /// <summary>The header each widget's caption follows, and the handler it follows it with, to take off if it's configured again.</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MauiWindow, Drag> drags = new();
    static readonly IntPtr HWND_TOP = IntPtr.Zero;

    public void Configure(MauiWindow window, MauiView dragHandle)
    {
        if (window.Handler?.PlatformView is not WinUIWindow native)
            return;

        var app = native.AppWindow;
        BorderlessWindow.Apply(native);
        app.IsShownInSwitchers = false;
        native.SystemBackdrop = new Microsoft.UI.Xaml.Media.DesktopAcrylicBackdrop();

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(native);
        var round = DWMWCP_ROUND;
        _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        SetWindowSubclass(hwnd, KeepAtBottom, UIntPtr.Zero, UIntPtr.Zero);
        SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

        // Configured on every handler change: the last handlers come off first, so they're never doubled up.
        if (drags.TryGetValue(window, out var last))
        {
            last.Handle.SizeChanged -= last.Update;
            window.SizeChanged -= last.Update;
        }
        EventHandler update = (_, _) => SetCaption(native, dragHandle);
        dragHandle.SizeChanged += update;
        window.SizeChanged += update;
        drags.AddOrUpdate(window, new Drag(dragHandle, update));
        SetCaption(native, dragHandle);
    }

    sealed record Drag(MauiView Handle, EventHandler Update);

    /// <summary>Whatever else moves the window in the stack (a click on it, Show Desktop), it goes back to the bottom.</summary>
    static IntPtr OnMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data)
    {
        // The window's gone: it's no longer raised, whatever it was.
        if (message == WM_NCDESTROY)
            raised.Remove(hwnd);
        if (message == WM_WINDOWPOSCHANGING && lParam != IntPtr.Zero && !raised.Contains(hwnd))
        {
            var pos = Marshal.PtrToStructure<WindowPos>(lParam);
            if ((pos.Flags & SWP_NOZORDER) == 0)
            {
                pos.HwndInsertAfter = HWND_BOTTOM;
                Marshal.StructureToPtr(pos, lParam, false);
            }
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    /// <summary>Makes the header a caption region, in the window's physical pixels, so it drags the window.</summary>
    static void SetCaption(WinUIWindow native, MauiView handle)
    {
        if (handle.Handler?.PlatformView is not FrameworkElement element || element.XamlRoot == null || native.Content is not UIElement root)
            return;

        var scale = element.XamlRoot.RasterizationScale;
        var origin = element.TransformToVisual(root).TransformPoint(new global::Windows.Foundation.Point(0, 0));
        var rect = new global::Windows.Graphics.RectInt32(
            (int)Math.Round(origin.X * scale),
            (int)Math.Round(origin.Y * scale),
            (int)Math.Round(element.ActualWidth * scale),
            (int)Math.Round(element.ActualHeight * scale));
        InputNonClientPointerSource.GetForWindowId(native.AppWindow.Id).SetRegionRects(NonClientRegionKind.Caption, [rect]);
    }

    static double Scale(WinUIWindow native) => GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(native)) / 96d;

    public Point? GetPosition(MauiWindow window)
    {
        if (window.Handler?.PlatformView is not WinUIWindow native)
            return null;
        var scale = Scale(native);
        var at = native.AppWindow.Position;
        return new Point(at.X / scale, at.Y / scale);
    }

    public void SetPosition(MauiWindow window, Point topLeft)
    {
        if (window.Handler?.PlatformView is not WinUIWindow native)
            return;
        var scale = Scale(native);
        native.AppWindow.Move(new global::Windows.Graphics.PointInt32((int)Math.Round(topLeft.X * scale), (int)Math.Round(topLeft.Y * scale)));
    }

    public void SetSize(MauiWindow window, Size size)
    {
        if (window.Handler?.PlatformView is not WinUIWindow native)
            return;
        var scale = Scale(native);
        native.AppWindow.Resize(new global::Windows.Graphics.SizeInt32((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale)));
    }

    public void Present(MauiWindow window, Action? lostFocus)
    {
        if (window.Handler?.PlatformView is not WinUIWindow native)
            return;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(native);
        if (lostFocus != null)
        {
            raised.Add(hwnd);
            void Lost(object sender, WindowActivatedEventArgs e)
            {
                if (e.WindowActivationState != WindowActivationState.Deactivated)
                    return;
                native.Activated -= Lost;
                lostFocus();
            }
            native.Activated += Lost;
        }
        SetWindowPos(hwnd, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE);
        native.Activate();
    }

    public void Rest(MauiWindow window)
    {
        if (window.Handler?.PlatformView is not WinUIWindow native)
            return;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(native);
        raised.Remove(hwnd);
        SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    public void Float(MauiWindow window)
    {
        if (window.Handler?.PlatformView is not WinUIWindow native)
            return;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(native);
        // Out of the keep-at-bottom watch, and over every window that isn't topmost itself.
        raised.Add(hwnd);
        SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    public Rect WorkArea
    {
        get
        {
            var area = DisplayArea.Primary.WorkArea;
            var scale = GetDpiForSystem() / 96d;
            return new Rect(area.X / scale, area.Y / scale, area.Width / scale, area.Height / scale);
        }
    }
}
