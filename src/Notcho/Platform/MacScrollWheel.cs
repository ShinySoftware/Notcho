using AppKit;
using Foundation;

namespace Notcho.MacOS;

/// <summary>
/// The wheel goes to a scroller that can move. AppKit gives it to the innermost one under the pointer, which keeps it even
/// with nothing to scroll: a table as tall as its rows in a tab the panel scrolls (Presentation), a strip of chips that
/// only goes sideways, or a text box with a few words in it, each stopped the tab moving for as long as the pointer was
/// over it. Here it goes on to the scroller around it, as the other heads' do by themselves.
/// </summary>
static class MacScrollWheel
{
    /// <summary>Less than this left to scroll is rounding.</summary>
    const double Slack = 1;

    static NSObject? monitor;
    /// <summary>Where a trackpad's gesture goes until it ends, its momentum too: reaching an end part way doesn't move what's around it.</summary>
    static NSScrollView? target;
    static bool decided;

    /// <summary>One local monitor for every window: it hears only what's scrolled over Notcho's own.</summary>
    public static void Register() => monitor ??= NSEvent.AddLocalMonitorForEventsMatchingMask(NSEventMask.ScrollWheel, OnScroll);

    static NSEvent OnScroll(NSEvent e)
    {
        var gesture = e.Phase != NSEventPhase.None || e.MomentumPhase != NSEventPhase.None;
        if (!gesture || e.Phase is NSEventPhase.Began or NSEventPhase.MayBegin)
            decided = false;
        if (!decided)
        {
            target = Pick(Under(e), e.ScrollingDeltaX, e.ScrollingDeltaY);
            decided = gesture && (target != null || e.ScrollingDeltaX != 0 || e.ScrollingDeltaY != 0);
        }
        if (target is not { Window: not null } to)
            return e;
        to.ScrollWheel(e);
        // Null swallows it: the binding says otherwise, but AppKit takes nil to mean the event is handled.
        return null!;
    }

    /// <summary>The view under the pointer, in the event's window.</summary>
    static NSView? Under(NSEvent e)
        => e.Window?.ContentView is { Superview: { } frame } ? frame.HitTest(frame.ConvertPointFromView(e.LocationInWindow, null)) : null;

    /// <summary>
    /// The scroller to give a scroll to instead of the innermost one around <paramref name="view"/>; null when that one can
    /// use it, or nothing around it can.
    /// </summary>
    internal static NSScrollView? Pick(NSView? view, double across, double down)
    {
        var inner = view as NSScrollView ?? view?.EnclosingScrollView;
        if (inner == null)
            return null;
        // Going sideways, it's a strip's own.
        if (Math.Abs(across) > Math.Abs(down) && Wide(inner))
            return null;
        // Before it's gone anywhere, only one that can't move at all is passed over.
        if (down == 0 ? Wide(inner) || Room(inner) > Slack : CanMove(inner, down))
            return null;
        var outer = inner.EnclosingScrollView;
        while (outer != null && Room(outer) <= Slack)
            outer = outer.EnclosingScrollView;
        return outer;
    }

    static bool Wide(NSScrollView scroller) => scroller.DocumentView is NSView content && content.Frame.Width > scroller.ContentView.Bounds.Width + Slack;

    /// <summary>How much there is to scroll, down.</summary>
    static double Room(NSScrollView scroller) => scroller.DocumentView is NSView content ? content.Frame.Height - scroller.ContentView.Bounds.Height : 0;

    /// <param name="down">AppKit's way: more than 0 moves the content down, towards its start.</param>
    static bool CanMove(NSScrollView scroller, double down)
    {
        var room = Room(scroller);
        if (room <= Slack)
            return false;
        var fromTop = scroller.DocumentView is NSView { IsFlipped: true } ? scroller.ContentView.Bounds.Y : room - scroller.ContentView.Bounds.Y;
        return down > 0 ? fromTop > Slack : fromTop < room - Slack;
    }
}
