using System.Runtime.InteropServices;
using AppKit;
using CoreGraphics;
using Foundation;
using Shiny;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// The slide show's windows on AppKit. Full screen is a borderless window covering the display at the screen saver's
/// level (above the menu bar and the Dock), on every Space and beside full-screen apps: not macOS's own full screen, so
/// there's no new Space, no animation, it lands on the display asked for, and Notcho decides when it leaves. Keys go to
/// the show through a local event monitor while it runs, and the display is kept awake.
/// </summary>
/// <remarks>
/// A titled window can't cover the menu bar (AppKit pulls it back under it, even with the title bar hidden), and a
/// borderless window can't take the keyboard, which a single display needs (the slides are the only window). So the
/// window class MAUI uses (plain NSWindow) is taught to answer <c>canBecomeKeyWindow</c> yes for the show's windows only,
/// and with its own answer for every other window (the notch's and the plate's never take the keyboard). Swapping one
/// window's class instead, as KVO does, crashed: KVO had already swapped it.
/// </remarks>
[Singleton]
sealed class MacShowWindows : IShowWindows, IDisposable
{
    const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    const string ObjCLib = "/usr/lib/libobjc.dylib";

    [DllImport(CoreGraphicsLib)]
    static extern int CGDisplayIsBuiltin(uint display);

    [DllImport(ObjCLib)]
    static extern IntPtr class_getInstanceMethod(IntPtr cls, IntPtr selector);

    [DllImport(ObjCLib)]
    static extern IntPtr method_getImplementation(IntPtr method);

    [DllImport(ObjCLib)]
    static extern IntPtr method_setImplementation(IntPtr method, IntPtr implementation);

    [DllImport(ObjCLib)]
    static extern IntPtr sel_registerName(string name);

    [DllImport(ObjCLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool class_addMethod(IntPtr cls, IntPtr selector, IntPtr implementation, string types);

    /// <summary>The show's windows, by their native window: they take the keyboard borderless, and the show has their keys.</summary>
    static readonly HashSet<IntPtr> ShowWindows = [];
    /// <summary>The audience view's invite windows: they take the keyboard borderless too, but their keys are the invite's, not the show's.</summary>
    static readonly HashSet<IntPtr> InviteWindows = [];
    /// <summary>The teleprompter screen's windows: borderless and keyed too, with keys of their own, modifiers and all.</summary>
    static readonly HashSet<IntPtr> PrompterWindows = [];
    /// <summary>What the window class answered before it was taught, for every window that isn't the show's.</summary>
    static unsafe delegate* unmanaged<IntPtr, IntPtr, byte> inheritedCanBecomeKey;

    /// <summary>Windows placed in a window once already: moved or resized by hand since, they stay where they were put.</summary>
    readonly HashSet<IntPtr> placed = [];
    readonly NSObject screensObserver;

    public MacShowWindows()
    {
        this.screensObserver = NSNotificationCenter.DefaultCenter.AddObserver(NSApplication.DidChangeScreenParametersNotification, _ =>
            this.DisplaysChanged?.Invoke(this, EventArgs.Empty));
    }

    public event EventHandler? DisplaysChanged;

    public IReadOnlyList<ShowDisplay> Displays
    {
        get
        {
            var screens = NSScreen.Screens;
            var ids = MacPlateWindows.DisplayIds(screens);
            return screens.Select((s, i) => new ShowDisplay(ids[i], s.LocalizedName, CGDisplayIsBuiltin(MacPlateWindows.DisplayOf(s)) != 0, Flip(s.Frame))).ToList();
        }
    }

    public void Configure(Window window, ShowWindowRole role)
    {
        if (window.Handler?.PlatformView is not NSWindow native)
            return;
        var set = role switch
        {
            ShowWindowRole.Invite => InviteWindows,
            ShowWindowRole.Prompter => PrompterWindows,
            _ => ShowWindows
        };
        set.Add(native.Handle.Handle);
        Teach(native);
        native.ReleaseWhenClosed(false);
        native.Appearance = NSAppearance.GetAppearance(NSAppearance.NameDarkAqua);
        native.BackgroundColor = NSColor.Black;
        native.TabbingMode = NSWindowTabbingMode.Disallowed;
        // Notcho is an agent app: without this its windows hide whenever another app comes forward.
        native.HidesOnDeactivate = false;
    }

    public void FullScreen(Window window, string displayId)
    {
        if (window.Handler?.PlatformView is not NSWindow native)
            return;
        var screen = Screen(displayId);
        native.StyleMask = NSWindowStyle.Borderless;
        native.HasShadow = false;
        native.MovableByWindowBackground = false;
        // An invite goes over the slides on its display (in their place while it's up), as all that must be seen over a show does.
        native.Level = InviteWindows.Contains(native.Handle.Handle) ? NSWindowLevel.ScreenSaver + 1 : NSWindowLevel.ScreenSaver;
        native.CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.Stationary
            | NSWindowCollectionBehavior.FullScreenAuxiliary | NSWindowCollectionBehavior.IgnoresCycle;
        SetFrame(window, native, screen.Frame);
        this.placed.Remove(native.Handle.Handle);
        native.OrderFrontRegardless();
        // The pointer out of the room's way until it's moved.
        NSCursor.SetHiddenUntilMouseMoves(true);
    }

    public void Windowed(Window window, string? displayId, Size size)
    {
        if (window.Handler?.PlatformView is not NSWindow native)
            return;
        var screen = Screen(displayId);
        native.StyleMask = NSWindowStyle.Titled | NSWindowStyle.Closable | NSWindowStyle.Miniaturizable | NSWindowStyle.Resizable;
        native.TitleVisibility = NSWindowTitleVisibility.Visible;
        native.HasShadow = true;
        native.Level = NSWindowLevel.Normal;
        native.CollectionBehavior = NSWindowCollectionBehavior.Default;
        // Kept where it is when it's already on that display (moved or resized by hand); otherwise centred on it.
        var handle = native.Handle.Handle;
        if (this.placed.Contains(handle) && native.Screen == screen)
            return;
        this.placed.Add(handle);
        var visible = screen.VisibleFrame;
        var width = Math.Min(size.Width, visible.Width);
        var height = Math.Min(size.Height, visible.Height);
        var frame = new CGRect(visible.X + (visible.Width - width) / 2, visible.Y + (visible.Height - height) / 2, width, height);
        SetFrame(window, native, frame);
        native.OrderFrontRegardless();
    }

    public void Present(Window window)
    {
        if (window.Handler?.PlatformView is not NSWindow native)
            return;
        // Notcho has no Dock icon: brought forward first, or the window takes the keyboard behind the app in front.
#pragma warning disable CA1422
        NSApplication.SharedApplication.Activate();
#pragma warning restore CA1422
        native.MakeKeyAndOrderFront(null);
        // Activating finishes a moment later and gives the keyboard back to the window that had it last (the one MAUI
        // opened last): asked again once it has.
        NSTimer.CreateScheduledTimer(TimeSpan.FromMilliseconds(150), _ =>
        {
            if (native.IsVisible && IsKeyed(native.Handle.Handle))
                native.MakeKeyAndOrderFront(null);
        });
    }

    public IDisposable BeginShow(Func<string, bool> key)
    {
        var monitor = NSEvent.AddLocalMonitorForEventsMatchingMask(NSEventMask.KeyDown, e => OnKey(e, key));
        // The display stays on for the length of the show, without touching Keep Awake's own hold.
        var activity = NSProcessInfo.ProcessInfo.BeginActivity(NSActivityOptions.IdleDisplaySleepDisabled | NSActivityOptions.UserInitiated, "Slide show");
        return new Session(() =>
        {
            NSEvent.RemoveMonitor(monitor);
            NSProcessInfo.ProcessInfo.EndActivity(activity);
            // The windows close with the show: a native window's address may be another window's later.
            ShowWindows.Clear();
            this.placed.Clear();
        });
    }

    public IDisposable BeginInvite(Func<string, bool> key)
    {
        var monitor = NSEvent.AddLocalMonitorForEventsMatchingMask(NSEventMask.KeyDown, e => OnInviteKey(e, key));
        return new Session(() =>
        {
            NSEvent.RemoveMonitor(monitor);
            // Its windows close with it: a native window's address may be another window's later.
            InviteWindows.Clear();
        });
    }

    public IDisposable BeginPrompter(Func<string, bool> key)
    {
        var monitor = NSEvent.AddLocalMonitorForEventsMatchingMask(NSEventMask.KeyDown, e => OnPrompterKey(e, key));
        // The display stays on while the script's up, as for a show.
        var activity = NSProcessInfo.ProcessInfo.BeginActivity(NSActivityOptions.IdleDisplaySleepDisabled | NSActivityOptions.UserInitiated, "Teleprompter");
        return new Session(() =>
        {
            NSEvent.RemoveMonitor(monitor);
            NSProcessInfo.ProcessInfo.EndActivity(activity);
            PrompterWindows.Clear();
        });
    }

    /// <summary>
    /// A key in the teleprompter screen goes to the teleprompter with its modifiers (⌘← is a page back); one it doesn't
    /// use goes on as usual, so ⌘Q and ⌘W still work.
    /// </summary>
    static NSEvent OnPrompterKey(NSEvent e, Func<string, bool> key)
    {
        var window = e.Window;
        if (window == null || !PrompterWindows.Contains(window.Handle.Handle))
            return e;
        return ModifiedKeyName(e) is { } name && key(name) ? null! : e;
    }

    /// <summary>
    /// The key's name with the modifiers held before it, as <see cref="IShowWindows.BeginPrompter"/> promises them:
    /// "Shift+Left", "Primary+Up" (⌘), "Control+Space". Null for a key it has no name for.
    /// </summary>
    internal static string? ModifiedKeyName(NSEvent e)
    {
        if (KeyName(e) is not { } name)
            return null;
        var flags = e.ModifierFlags;
        var prefix = ((flags & NSEventModifierMask.ControlKeyMask) != 0 ? "Control+" : "")
            + ((flags & NSEventModifierMask.AlternateKeyMask) != 0 ? "Alt+" : "")
            + ((flags & NSEventModifierMask.CommandKeyMask) != 0 ? "Primary+" : "")
            + ((flags & NSEventModifierMask.ShiftKeyMask) != 0 ? "Shift+" : "");
        return prefix + name;
    }

    /// <summary>A show, invite or teleprompter window: one that takes the keyboard borderless.</summary>
    static bool IsKeyed(IntPtr handle) => ShowWindows.Contains(handle) || InviteWindows.Contains(handle) || PrompterWindows.Contains(handle);

    /// <summary>A key in an invite window goes to the invite, ⌘ and ⌃ shortcuts aside; every other key there is kept, as in the show's.</summary>
    static NSEvent OnInviteKey(NSEvent e, Func<string, bool> key)
    {
        var window = e.Window;
        if (window == null || !InviteWindows.Contains(window.Handle.Handle))
            return e;
        if ((e.ModifierFlags & (NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ControlKeyMask)) != 0)
            return e;
        var name = KeyName(e);
        if (name != null)
            key(name);
        return null!;
    }

    /// <summary>
    /// A key in one of the show's windows goes to the show; ⌘ and ⌃ shortcuts (⌘Q, ⌘Tab) and keys in Notcho's other
    /// windows go on as usual. Every other key in a show window is kept (null), used or not: a window with nothing to
    /// type in beeps at one.
    /// </summary>
    static NSEvent OnKey(NSEvent e, Func<string, bool> key)
    {
        var window = e.Window;
        if (window == null || !ShowWindows.Contains(window.Handle.Handle))
            return e;
        if ((e.ModifierFlags & (NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ControlKeyMask)) != 0)
            return e;
        var name = KeyName(e);
        if (name != null)
            key(name);
        return null!;
    }

    /// <summary>The key's name as <see cref="IShowWindows.BeginShow"/> promises it: by key code for the keys that move, else what was typed.</summary>
    static string? KeyName(NSEvent e) => e.KeyCode switch
    {
        123 => "Left",
        124 => "Right",
        125 => "Down",
        126 => "Up",
        49 => "Space",
        36 or 76 => "Return",
        53 => "Escape",
        51 => "Backspace",
        116 => "PageUp",
        121 => "PageDown",
        115 => "Home",
        119 => "End",
        _ => e.CharactersIgnoringModifiers is { Length: 1 } typed ? typed.ToLowerInvariant() : null
    };

    /// <summary>
    /// Teaches the window's class (MAUI's, once) to answer <c>canBecomeKeyWindow</c> yes for the show's windows, and as
    /// it always did for the rest. A class with an answer of its own is left alone: its show windows stay titled.
    /// </summary>
    static unsafe void Teach(NSWindow native)
    {
        // Once: every window MAUI makes here is of one class (plain NSWindow on the AppKit head today).
        if (inheritedCanBecomeKey != null)
            return;
        var cls = ObjCRuntime.Class.GetHandle(native.GetType());
        var selector = sel_registerName("canBecomeKeyWindow");
        var method = class_getInstanceMethod(cls, selector);
        if (cls == IntPtr.Zero || method == IntPtr.Zero)
            return;
        var answer = (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, byte>)&CanBecomeKey;
        // A subclass gets a method of its own; NSWindow itself (which has one) has its answer replaced, and the old one
        // kept for every other window.
        var inherited = class_addMethod(cls, selector, answer, "c@:")
            ? method_getImplementation(method)
            : method_setImplementation(method, answer);
        inheritedCanBecomeKey = (delegate* unmanaged<IntPtr, IntPtr, byte>)inherited;
    }

    [UnmanagedCallersOnly]
    static unsafe byte CanBecomeKey(IntPtr self, IntPtr selector)
        => IsKeyed(self) ? (byte)1 : inheritedCanBecomeKey(self, selector);

    /// <summary>MAUI's own size is set too, or it puts the window back to that on its next layout.</summary>
    static void SetFrame(Window window, NSWindow native, CGRect frame)
    {
        window.Width = frame.Width;
        window.Height = frame.Height;
        native.SetFrame(frame, true);
    }

    /// <summary>The display with that id, or the main one.</summary>
    static NSScreen Screen(string? displayId)
    {
        var screens = NSScreen.Screens;
        var ids = MacPlateWindows.DisplayIds(screens);
        var index = displayId == null ? -1 : Array.IndexOf(ids, displayId);
        return index >= 0 ? screens[index] : NSScreen.MainScreen ?? screens[0];
    }

    /// <summary>AppKit counts up from the primary display's bottom edge; the show, down from its top.</summary>
    static Rect Flip(CGRect r)
    {
        var height = NSScreen.Screens.FirstOrDefault()?.Frame.Height ?? 0;
        return new Rect(r.X, height - (r.Y + r.Height), r.Width, r.Height);
    }

    public void Dispose() => NSNotificationCenter.DefaultCenter.RemoveObserver(this.screensObserver);

    sealed class Session(Action stop) : IDisposable
    {
        bool stopped;

        public void Dispose()
        {
            if (this.stopped)
                return;
            this.stopped = true;
            stop();
        }
    }
}
