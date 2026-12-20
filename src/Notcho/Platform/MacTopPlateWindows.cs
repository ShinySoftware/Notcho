using AppKit;
using CoreGraphics;
using Foundation;
using Notcho.Platform;
using Shiny;

namespace Notcho.MacOS;

/// <summary>
/// The wide top plate's window on AppKit: borderless, clear where nothing's drawn, at the notch's own level (one over the
/// menu bar's, so it covers that) and ordered right behind the notch. Never over a full-screen app's Space.
/// </summary>
[Singleton]
sealed class MacTopPlateWindows(IPlateWindows plates, IEnumerable<IMenuBarLook> looks) : ITopPlateWindows
{
    /// <summary>Each window's display, while it covers the menu bar there whole: Menu Bar's look would only show round its edges.</summary>
    readonly Dictionary<NSWindow, string?> covering = [];

    void Cover(NSWindow window, string? displayId, bool covers)
    {
        if (covers ? !this.covering.TryAdd(window, displayId) : !this.covering.Remove(window))
            return;
        foreach (var look in looks.OfType<MacMenuBarLook>())
            look.Cover(displayId, covers);
    }

    public bool HasCornerIndicator => true;

    public bool IsAsideKeyDown => NSEvent.CurrentModifierFlags.HasFlag(NSEventModifierMask.AlternateKeyMask);

    public bool IsButtonDown => (NSEvent.CurrentPressedMouseButtons & 1) != 0;

    public void Configure(Window window)
    {
        if (window.Handler?.PlatformView is not NSWindow native)
            return;
        plates.Configure(window);
        native.HasShadow = false;
        native.AnimationBehavior = NSWindowAnimationBehavior.None;
        native.Level = NSWindowLevel.Status;
        this.KeepFirstClick(native);
    }

    /// <summary>
    /// The first click after using another app is spent by AppKit on bringing Notcho to the front, and nothing in the window
    /// hears it: remembered, it's given to the window again right before its own mouse up, as the notch's window does, so a
    /// widget never takes two clicks. Until the window closes.
    /// </summary>
    void KeepFirstClick(NSWindow window)
    {
        NSEvent? spent = null;
        var monitor = NSEvent.AddLocalMonitorForEventsMatchingMask(NSEventMask.LeftMouseDown | NSEventMask.LeftMouseUp, e =>
        {
            if (e.Window != window)
                return e;
            if (e.Type == NSEventType.LeftMouseDown)
                spent = NSApplication.SharedApplication.Active ? null : e;
            else if (spent is { } down)
            {
                spent = null;
                window.SendEvent(down);
            }
            return e;
        });
        NSObject? closing = null;
        closing = NSNotificationCenter.DefaultCenter.AddObserver(NSWindow.WillCloseNotification, _ =>
        {
            NSEvent.RemoveMonitor(monitor);
            if (this.covering.TryGetValue(window, out var displayId))
                this.Cover(window, displayId, false);
            if (closing != null)
                NSNotificationCenter.DefaultCenter.RemoveObserver(closing);
        }, window);
    }

    public void Place(Window window, string? displayId, Rect frame, Window? notch, bool covers, bool fullWidth)
    {
        if (window.Handler?.PlatformView is not NSWindow native)
            return;
        var display = plates.GetScreen(displayId).Frame;
        plates.SetFrame(window, frame.Offset(display.X, display.Y));
        this.Cover(native, displayId, covers);
        if (notch?.Handler?.PlatformView is NSWindow above && above.IsVisible)
            native.OrderWindow(NSWindowOrderingMode.Below, above.WindowNumber);
    }

    public void SetVisible(Window window, bool visible)
    {
        if (window.Handler?.PlatformView is not NSWindow native)
            return;
        // Not ordered to the front as it's shown, as the edge plate is: it would cover the notch.
        native.IgnoresMouseEvents = !visible;
        // Placed again as it comes back, which covers it again.
        if (!visible && this.covering.TryGetValue(native, out var displayId))
            this.Cover(native, displayId, false);
        NSAnimationContext.RunAnimation(context =>
        {
            context.Duration = 0.15;
            ((NSWindow)native.Animator).AlphaValue = visible ? 1 : 0;
        });
    }

    public bool IsFullScreen(string? displayId) => plates.IsFullScreen(plates.GetScreen(displayId));

    public Point PointerOn(string? displayId)
    {
        var display = plates.GetScreen(displayId).Frame;
        var at = plates.PointerPosition;
        return new Point(at.X - display.X, at.Y - display.Y);
    }
}
