using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WinUIWindow = Microsoft.UI.Xaml.Window;

namespace Notcho.Windows;

/// <summary>
/// Lets the notch's window take the keyboard while a text box in it may be typed in, and hands it back after, so the panel
/// can be typed in on Windows as it is on a Mac.
/// </summary>
/// <remarks>
/// <para>
/// Shiny's notch window is <c>WS_EX_NOACTIVATE</c>: a click on it is delivered without taking the foreground from the app
/// the person is in, which Snap and pasted snippets act on. While typing is allowed (<see cref="Allow"/>, only while the
/// pointer is on the box or it's being typed in, as <c>PanelMenu.LetType</c> asks) the style is taken off, so a click
/// activates the window and the box has the keyboard; it goes back on once no view in the window is allowed any more, and
/// if the window is still in front then, the foreground goes back to the window that had it before.
/// </para>
/// <para>
/// Windows lets a process bring its own window forward only while it's in front or has had the last input (a click on the
/// notch counts, as it's delivered to the notch even without activating it). So <see cref="Take"/> works after a click on
/// the nacho or anywhere in the panel; opened from a shortcut (heard by a low-level hook, so the input was the app in front's),
/// Windows refuses and the box takes the keyboard at the first click in it. Nothing gets round the lock.
/// </para>
/// <para>
/// Which window to give the foreground back to is followed with <c>WM_ACTIVATE</c>, in a subclass of the window's own
/// (id 2: <see cref="NotchWindowCutout"/> has 1): the window it was taken from, or the one the person went to when they
/// clicked away, since that's where they'd be after.
/// </para>
/// </remarks>
static unsafe partial class PanelKeyboard
{
    const int GWL_EXSTYLE = -20;
    const long WS_EX_NOACTIVATE = 0x08000000;
    const uint WM_ACTIVATE = 0x0006;
    const uint WM_NCDESTROY = 0x0082;
    const int WA_INACTIVE = 0;
    const nuint SubclassId = 2;

    /// <summary>A window typing is allowed in: whether it was no-activate before, and the window to give the foreground back to.</summary>
    sealed class Typing(WinUIWindow native)
    {
        public readonly WinUIWindow Native = native;
        public bool NoActivate;
        public IntPtr Previous;
    }

    /// <summary>The windows typing is allowed in now, by handle.</summary>
    static readonly Dictionary<IntPtr, Typing> TypingWindows = [];

    /// <summary>
    /// The window each view allowed typing in and what to call when it loses the keyboard, by view: a view switching typing
    /// off from Unloaded may no longer have a window to find it by.
    /// </summary>
    static readonly Dictionary<View, (IntPtr Hwnd, Action? Lost)> TypingViews = [];

    /// <summary>Allows the window holding <paramref name="view"/> to take the keyboard, or stops it once no other view in it is.</summary>
    public static void Allow(View view, bool allow, Action? lost)
    {
        if (!allow)
        {
            if (TypingViews.Remove(view, out var entry))
                End(entry.Hwnd);
            return;
        }

        if (view.Window?.Handler?.PlatformView is not WinUIWindow native)
            return;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(native);
        if (hwnd == IntPtr.Zero)
            return;
        var moved = TypingViews.Remove(view, out var old) && old.Hwnd != hwnd;
        TypingViews[view] = (hwnd, lost);
        Begin(hwnd, native);
        // Moved to another window: the one before keeps the keyboard only for views still in it.
        if (moved)
            End(old.Hwnd);
    }

    /// <summary>
    /// Brings the box's window to the front and puts the keyboard in the box, as far as Windows allows (see the remarks):
    /// refused, the box is focused all the same, and a click in it brings the keyboard.
    /// </summary>
    public static void Take(View textBox)
    {
        if (textBox.Window?.Handler?.PlatformView is WinUIWindow native)
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(native);
            if (hwnd != IntPtr.Zero && GetForegroundWindow() != hwnd)
                SetForegroundWindow(hwnd);
        }
        textBox.Focus();
    }

    static void Begin(IntPtr hwnd, WinUIWindow native)
    {
        if (TypingWindows.ContainsKey(hwnd))
            return;
        var style = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        var front = GetForegroundWindow();
        var typing = new Typing(native)
        {
            NoActivate = (style & WS_EX_NOACTIVATE) != 0,
            Previous = front == hwnd ? IntPtr.Zero : front
        };
        TypingWindows[hwnd] = typing;
        if (typing.NoActivate)
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(style & ~WS_EX_NOACTIVATE));
        SetWindowSubclass(hwnd, &OnMessage, SubclassId, 0);
    }

    /// <summary>
    /// The window goes back to never activating once no view in it is allowed typing, and the foreground goes back to the
    /// window that had it, unless the person has already gone elsewhere (the notch isn't in front any more).
    /// </summary>
    static void End(IntPtr hwnd)
    {
        var stillTyping = TypingViews.Values.Any(v => v.Hwnd == hwnd);
        if (stillTyping || !TypingWindows.Remove(hwnd, out var typing))
            return;
        RemoveWindowSubclass(hwnd, &OnMessage, SubclassId);
        if (typing.NoActivate)
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64() | WS_EX_NOACTIVATE));
        if (GetForegroundWindow() == hwnd && typing.Previous != IntPtr.Zero && IsWindow(typing.Previous))
            SetForegroundWindow(typing.Previous);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static IntPtr OnMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, nuint id, nuint data)
    {
        try
        {
            if (message == WM_ACTIVATE && TypingWindows.TryGetValue(hwnd, out var typing))
                Activated(hwnd, typing, (wParam.ToInt64() & 0xFFFF) != WA_INACTIVE, lParam);
            else if (message == WM_NCDESTROY)
                Destroyed(hwnd);
        }
        catch
        {
            // A managed exception must not cross back into user32.
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    /// <summary>
    /// Activated, <paramref name="other"/> is the window it took the foreground from; deactivated, the one the person went
    /// to, which is where they'll want to be when typing ends. Losing it tells each view in the window, after the message,
    /// as a text box isn't always told.
    /// </summary>
    static void Activated(IntPtr hwnd, Typing typing, bool active, IntPtr other)
    {
        if (other != IntPtr.Zero && other != hwnd)
            typing.Previous = other;
        if (active)
            return;
        var lost = TypingViews.Values.Where(v => v.Hwnd == hwnd && v.Lost != null).Select(v => v.Lost!).ToList();
        typing.Native.DispatcherQueue.TryEnqueue(() =>
        {
            // Another window of another thread gives no handle: the one in front now, once it's been put there.
            if (other == IntPtr.Zero)
            {
                var front = GetForegroundWindow();
                if (front != IntPtr.Zero && front != hwnd)
                    typing.Previous = front;
            }
            lost.ForEach(l => l());
        });
    }

    /// <summary>The window has gone: nothing of it is kept.</summary>
    static void Destroyed(IntPtr hwnd)
    {
        TypingWindows.Remove(hwnd);
        var gone = TypingViews.Where(v => v.Value.Hwnd == hwnd).Select(v => v.Key).ToList();
        gone.ForEach(v => TypingViews.Remove(v));
        RemoveWindowSubclass(hwnd, &OnMessage, SubclassId);
    }

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static partial IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindow(IntPtr hwnd);

    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowSubclass(IntPtr hwnd, delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, nuint, nuint, IntPtr> proc, nuint id, nuint data);

    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RemoveWindowSubclass(IntPtr hwnd, delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, nuint, nuint, IntPtr> proc, nuint id);

    [LibraryImport("comctl32.dll")]
    private static partial IntPtr DefSubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
}
