using System.Runtime.InteropServices;
using AppKit;
using Foundation;

namespace Notcho.MacOS;

/// <summary>
/// Keeps a window looking as it does while Notcho isn't the app in front, whatever is: for the notch, whose Liquid Glass
/// otherwise changed with it. The glass is muted while its window looks inactive and takes on the full colour of what's
/// behind it once it looks active, and any click on the notch brings Notcho to the front, so the whole notch turned the
/// colour of the wallpaper (green, on a teal one) until another app came to the front again.
/// </summary>
/// <remarks>
/// AppKit asks a window whether to draw as active through private methods (<c>_hasActiveAppearance</c> and
/// <c>_hasActiveAppearanceIgnoringKeyFocus</c>). They're replaced on the window's class, as
/// <see cref="MacPlatformUi"/> replaces <c>canBecomeKeyWindow</c> for typing: windows kept here answer no, and every
/// other window of the class gets the class's own answer. Where a method is missing, it's left alone and the window
/// changes as before. A window is let go of when it closes, so a later window at the same address isn't taken for it.
/// </remarks>
static class MacInactiveLook
{
    static readonly string[] Selectors = ["_hasActiveAppearance", "_hasActiveAppearanceIgnoringKeyFocus"];

    /// <summary>The windows that always look inactive, by handle.</summary>
    static readonly HashSet<IntPtr> windows = [];
    /// <summary>Each class's own implementation of each replaced method, to answer for every other window.</summary>
    static readonly Dictionary<(IntPtr Class, IntPtr Selector), IntPtr> originals = [];

    [DllImport("/usr/lib/libobjc.dylib")]
    static extern IntPtr class_getMethodImplementation(IntPtr cls, IntPtr name);

    [DllImport("/usr/lib/libobjc.dylib")]
    static extern IntPtr class_getInstanceMethod(IntPtr cls, IntPtr name);

    [DllImport("/usr/lib/libobjc.dylib")]
    static extern IntPtr class_replaceMethod(IntPtr cls, IntPtr name, IntPtr imp, string types);

    [DllImport("/usr/lib/libobjc.dylib")]
    static extern IntPtr object_getClass(IntPtr obj);

    [DllImport("/usr/lib/libobjc.dylib")]
    static extern IntPtr class_getSuperclass(IntPtr cls);

    /// <summary>From now on <paramref name="window"/> looks inactive, until it closes. On the main thread.</summary>
    public static void Keep(NSWindow window)
    {
        var handle = window.Handle.Handle;
        if (!windows.Add(handle))
            return;
        var cls = window.Class.Handle;
        foreach (var name in Selectors)
            Override(cls, ObjCRuntime.Selector.GetHandle(name));
        NSObject? closing = null;
        closing = NSWindow.Notifications.ObserveWillClose(window, (_, _) =>
        {
            windows.Remove(handle);
            closing?.Dispose();
        });
        // Drawn again at once in the look it keeps, rather than at the next change of app in front.
        window.ContentView?.SetNeedsDisplayInRect(window.ContentView.Bounds);
    }

    static void Override(IntPtr cls, IntPtr selector)
    {
        if (originals.ContainsKey((cls, selector)) || class_getInstanceMethod(cls, selector) == IntPtr.Zero)
            return;
        originals[(cls, selector)] = class_getMethodImplementation(cls, selector);
        unsafe
        {
            delegate* unmanaged<IntPtr, IntPtr, byte> answer = &HasActiveAppearance;
            class_replaceMethod(cls, selector, (IntPtr)answer, "B@:");
        }
    }

    [UnmanagedCallersOnly]
    static unsafe byte HasActiveAppearance(IntPtr self, IntPtr selector)
    {
        if (windows.Contains(self))
            return 0;
        // The class's own answer from before, found by walking up from this window's class.
        for (var c = object_getClass(self); c != IntPtr.Zero; c = class_getSuperclass(c))
        {
            if (originals.TryGetValue((c, selector), out var original))
                return ((delegate* unmanaged<IntPtr, IntPtr, byte>)original)(self, selector);
        }
        return 0;
    }
}
