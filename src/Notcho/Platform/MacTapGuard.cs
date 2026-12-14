using System.Runtime.InteropServices;
using AppKit;
using Foundation;

namespace Notcho.MacOS;

/// <summary>
/// Keeps Notcho's event taps from taking the Mac's input with them when Accessibility is taken away. A tap that filters
/// events (rather than only listening) sits in the path of every key and click: if it stays armed once Notcho isn't
/// allowed any more, macOS holds the input for it and nothing reaches any app until Notcho is gone, which can mean
/// holding the power button. So every filtering tap (the global keys, Snap's drags, screen cleaning) is registered here
/// while it's up; the moment Accessibility is found gone, each is disabled from this thread at once, then its owner
/// takes it down on the main thread. When Accessibility comes back, the owners that still want a tap make it again.
/// </summary>
/// <remarks>
/// Found gone by asking twice a second, and at once when macOS announces a change to who may use Accessibility. A tap
/// macOS turns off itself (it does on a permission change, or a tap too slow to answer) is turned on again only while
/// <see cref="Allowed"/>.
/// </remarks>
static class MacTapGuard
{
    const string ApplicationServicesLib = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    static readonly TimeSpan Every = TimeSpan.FromMilliseconds(500);

    [DllImport(ApplicationServicesLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool AXIsProcessTrusted();

    [DllImport(CoreGraphicsLib)]
    static extern void CGEventTapEnable(IntPtr tap, [MarshalAs(UnmanagedType.I1)] bool enable);

    static readonly object Gate = new();
    /// <summary>Each tap up now, by its owner.</summary>
    static readonly Dictionary<object, IntPtr> Taps = [];
    static Timer? timer;
    static NSObject? observer;
    static bool trusted = true;

    /// <summary>Lost: Accessibility was taken away and every tap was disabled; the owner takes its tap down. On the main thread.</summary>
    public static event Action? Lost;

    /// <summary>Accessibility is allowed again: an owner that still wants its tap makes it again. On the main thread.</summary>
    public static event Action? Regained;

    /// <summary>Notcho may use Accessibility now, asked afresh: a tap macOS turned off is turned on again only when it may.</summary>
    public static bool Allowed => AXIsProcessTrusted();

    /// <summary>A tap is up: disabled at once if Accessibility goes. Called on the tap's own thread once it's made.</summary>
    public static void Add(object owner, IntPtr tap)
    {
        lock (Gate)
        {
            Taps[owner] = tap;
            trusted = true;
        }
        Start();
    }

    /// <summary>A tap is going: called on its thread before it's let go of, so it's never disabled after.</summary>
    public static void Remove(object owner)
    {
        lock (Gate)
            Taps.Remove(owner);
    }

    /// <summary>Starts watching, once: a timer, and macOS's announcement of an Accessibility change.</summary>
    static void Start()
    {
        lock (Gate)
        {
            if (timer != null)
                return;
            timer = new Timer(_ => Check(), null, Every, Every);
        }
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            observer ??= NSDistributedNotificationCenter.DefaultCenter.AddObserver(new NSString("com.apple.accessibility.api"), _ =>
            {
                // The setting changes a moment after it's announced: asked now, and again shortly after.
                Check();
                Task.Delay(300).ContinueWith(_ => Check());
            }));
    }

    /// <summary>
    /// On any thread: when Accessibility has just gone, every tap is disabled here and now, then the owners hear of it on
    /// the main thread; when it has just come back, they hear that.
    /// </summary>
    static void Check()
    {
        var now = AXIsProcessTrusted();
        bool changed;
        lock (Gate)
        {
            changed = now != trusted;
            trusted = now;
            if (changed && !now)
            {
                foreach (var tap in Taps.Values)
                    CGEventTapEnable(tap, false);
            }
        }
        if (!changed)
            return;
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() => (now ? Regained : Lost)?.Invoke());
    }
}
