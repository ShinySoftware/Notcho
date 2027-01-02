using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MauiView = Microsoft.Maui.Controls.View;
using WinUIWindow = Microsoft.UI.Xaml.Window;

namespace Notcho.Windows;

/// <summary>
/// Keys pressed while a view's window is the one in front, for <see cref="Platform.IPlatformUi.TrackKeys"/>: a keyboard
/// hook on the UI thread (<c>WH_KEYBOARD</c>, this thread's alone), put in with the first view and asked on every key. A key
/// goes to the newest view still on screen in the foreground window, named as the Mac names it ("Down", "Primary+c",
/// "Shift+Left", a letter typed), and is kept only when that view used it. Typing in a text box, Alt and Windows-key
/// shortcuts, the modifiers alone and media keys always go on.
/// </summary>
static unsafe partial class TrackedKeys
{
    const int WhKeyboard = 2;
    const int HcAction = 0;
    const int VkControl = 0x11;
    const int VkShift = 0x10;
    const int VkLeftWindows = 0x5B;
    const int VkRightWindows = 0x5C;

    static readonly List<(WeakReference<MauiView> View, Func<string, bool> Key)> Views = [];
    static IntPtr hook;

    /// <summary>Hears keys for the view from now on, for as long as it's on screen. On the UI thread.</summary>
    public static void Track(MauiView view, Func<string, bool> key)
    {
        Views.RemoveAll(r => !r.View.TryGetTarget(out _));
        Views.Add((new WeakReference<MauiView>(view), key));
        if (hook == IntPtr.Zero)
            hook = SetWindowsHookExW(WhKeyboard, &OnKey, IntPtr.Zero, GetCurrentThreadId());
    }

    [UnmanagedCallersOnly]
    static IntPtr OnKey(int code, IntPtr wParam, IntPtr lParam)
    {
        var flags = lParam.ToInt64();
        // Bit 31 is a key coming up, bit 29 Alt held: neither is a tracked view's.
        var going = code == HcAction && (flags & (1L << 31)) == 0 && (flags & (1L << 29)) == 0;
        var vk = (int)wParam.ToInt64();
        var shortcut = GetKeyState(VkLeftWindows) < 0 || GetKeyState(VkRightWindows) < 0;
        if (!going || shortcut || WindowsShowWindows.IsPassedThrough(vk) || WindowsShowWindows.KeyName(vk) is not { } key)
            return CallNextHookEx(hook, code, wParam, lParam);
        var front = GetForegroundWindow();
        var to = Views
            .Select(r => (View: r.View.TryGetTarget(out var v) ? v : null, r.Key))
            .LastOrDefault(r => r.View != null && IsShownIn(r.View, front));
        if (to.View == null || IsTyping(to.View))
            return CallNextHookEx(hook, code, wParam, lParam);
        var name = (GetKeyState(VkControl) < 0 ? "Primary+" : "") + (GetKeyState(VkShift) < 0 ? "Shift+" : "") + key;
        return to.Key(name) ? new IntPtr(1) : CallNextHookEx(hook, code, wParam, lParam);
    }

    /// <summary>The view is loaded in the window that's in front.</summary>
    static bool IsShownIn(MauiView view, IntPtr front)
        => view.Handler?.PlatformView is FrameworkElement { XamlRoot: not null }
            && view.Window?.Handler?.PlatformView is WinUIWindow native
            && WinRT.Interop.WindowNative.GetWindowHandle(native) == front;

    /// <summary>A text box in the view's window has the keyboard: its keys are the box's.</summary>
    static bool IsTyping(MauiView view)
        => view.Handler?.PlatformView is FrameworkElement { XamlRoot: { } root }
            && Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root) is TextBox or PasswordBox or RichEditBox or AutoSuggestBox;

    [LibraryImport("user32.dll")]
    private static partial IntPtr SetWindowsHookExW(int kind, delegate* unmanaged<int, IntPtr, IntPtr, IntPtr> procedure, IntPtr module, uint thread);

    [LibraryImport("user32.dll")]
    private static partial IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial short GetKeyState(int key);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();
}
