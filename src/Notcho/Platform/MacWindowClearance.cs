using AppKit;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
using static Notcho.MacOS.MacAx;

namespace Notcho.MacOS;

/// <summary>
/// Keeps other apps' windows from going under the plate while it's the menu bar: once macOS hides its menu bar by itself it
/// gives windows the top of the screen, so a window zoomed, opened or dragged up there would start under the plate. The
/// front app's focused window is looked at a few times a second (only while there's a band to keep clear) and, if its top
/// is in the band, moved down to start below it, shorter by as much as it would otherwise run off the bottom. Through
/// Accessibility, which App menus already needs; never a full-screen window, never one being dragged, never Notcho's own.
/// </summary>
sealed class MacWindowClearance
{
    static readonly TimeSpan LookEvery = TimeSpan.FromMilliseconds(400);
    static readonly NSString FocusedWindow = new("AXFocusedWindow");
    static readonly NSString FullScreen = new("AXFullScreen");
    static readonly NSString Subrole = new("AXSubrole");
    const string StandardWindow = "AXStandardWindow";

    /// <summary>Each display's band, by display id: its frame in Accessibility's coordinates and how far down the band goes.</summary>
    readonly Dictionary<string, (CGRect Display, double Below)> bands = [];
    NSTimer? timer;
    int looking;

    /// <summary>Keeps a display's band clear, <paramref name="below"/> points from its top; zero lets it go.</summary>
    public void Set(string displayId, CGRect display, double below)
    {
        if (below > 0)
            this.bands[displayId] = (display, below);
        else
            this.bands.Remove(displayId);
        if (this.bands.Count > 0)
            this.timer ??= NSTimer.CreateRepeatingScheduledTimer(LookEvery, _ => this.Look());
        else
        {
            this.timer?.Invalidate();
            this.timer = null;
        }
    }

    void Look()
    {
        // Mid-drag the window is the person's: it's looked at again once they let go.
        if (!AXIsProcessTrusted() || (NSEvent.CurrentPressedMouseButtons & 1) != 0)
            return;
        if (NSWorkspace.SharedWorkspace.FrontmostApplication is not { } app || app.ProcessIdentifier == Environment.ProcessId)
            return;
        // One look at a time, off the main thread: an app slow to answer never holds Notcho up.
        if (Interlocked.Exchange(ref this.looking, 1) == 1)
            return;
        var pid = app.ProcessIdentifier;
        var bands = this.bands.Values.ToList();
        _ = Task.Run(() =>
        {
            try
            {
                WithApp(pid, 0, element => Clear(element, bands));
            }
            finally
            {
                Volatile.Write(ref this.looking, 0);
            }
        });
    }

    static int Clear(IntPtr app, IReadOnlyList<(CGRect Display, double Below)> bands)
    {
        var window = Copy(app, FocusedWindow);
        if (window == IntPtr.Zero)
            return 0;
        try
        {
            if (Text(window, Subrole) != StandardWindow || IsOn(window, FullScreen))
                return 0;
            var frame = FrameOf(window);
            if (frame.Width <= 0 || frame.Height <= 0)
                return 0;
            var middle = frame.GetMidX();
            var band = bands.FirstOrDefault(b => middle >= b.Display.X && middle < b.Display.GetMaxX() && frame.Y >= b.Display.Y - 1 && frame.Y < b.Display.GetMaxY());
            if (band.Below <= 0)
                return 0;
            var top = band.Display.Y + band.Below;
            if (frame.Y >= top - 0.5)
                return 0;
            var down = top - frame.Y;
            // Moved down whole if it fits; else its bottom stays where it was and it's that much shorter.
            var over = frame.GetMaxY() + down - band.Display.GetMaxY();
            MoveTo(window, new CGPoint(frame.X, top));
            if (over > 0)
                Resize(window, new CGSize(frame.Width, Math.Max(100, frame.Height - over)));
            return 1;
        }
        finally
        {
            CFRelease(window);
        }
    }

    static bool IsOn(IntPtr element, NSString attribute)
    {
        var value = Copy(element, attribute);
        if (value == IntPtr.Zero)
            return false;
        using var number = Runtime.GetNSObject<NSObject>(value, true);
        return number is NSNumber { BoolValue: true };
    }
}
