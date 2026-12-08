using AppKit;
using CoreAnimation;
using CoreGraphics;
using Foundation;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// The edge light on a Mac: a borderless window over each display it's on, at the screen saver's level and on every
/// Space (full screen apps too), that ignores the mouse and asks to be left out of captures. In it, a band round the
/// edges in the light's colour whose shadow, in the same colour, is the soft glow falling off towards the middle.
/// </summary>
/// <remarks>
/// Drawn by Core Animation, so changing the look is a few layer properties and nothing is drawn by hand. The windows
/// follow the displays: one plugged in or taken away, or a resolution changed, and they're laid out again. It steps aside
/// while the Mac's own Edge Light is showing (see EdgeLightService and <see cref="MacSystemEdgeLight"/>).
/// </remarks>
[Singleton]
sealed class MacEdgeLight : IEdgeLight
{
    readonly List<NSWindow> windows = [];
    EdgeLightLook? look;
    NSObject? screensObserver;

    public void Show(EdgeLightLook look) => OnMain(() =>
    {
        this.look = look.Clamped();
        this.screensObserver ??= NSNotificationCenter.DefaultCenter.AddObserver(NSApplication.DidChangeScreenParametersNotification, _ =>
        {
            if (this.look is { } current)
                this.Layout(current);
        });
        this.Layout(this.look);
    });

    public void Hide() => OnMain(() =>
    {
        this.look = null;
        if (this.screensObserver is { } observer)
            NSNotificationCenter.DefaultCenter.RemoveObserver(observer);
        this.screensObserver = null;
        foreach (var window in this.windows)
            Drop(window);
        this.windows.Clear();
    });

    /// <summary>A window for each display it's on (made or reused), each one's glow set to the look.</summary>
    void Layout(EdgeLightLook look)
    {
        var screens = look.AllDisplays ? NSScreen.Screens : NSScreen.Screens.Take(1).ToArray();
        while (this.windows.Count > screens.Length)
        {
            Drop(this.windows[^1]);
            this.windows.RemoveAt(this.windows.Count - 1);
        }
        for (var i = 0; i < screens.Length; i++)
        {
            if (i == this.windows.Count)
                this.windows.Add(Make());
            var window = this.windows[i];
            window.SetFrame(screens[i].Frame, true);
            Glow(window.ContentView!, look);
            window.OrderFrontRegardless();
        }
    }

    /// <summary>
    /// Closed and let go, not just hidden: each a screen-sized backing store, and the next Show makes its own.
    /// </summary>
    static void Drop(NSWindow window)
    {
        window.OrderOut(null);
        window.Close();
        window.Dispose();
    }

    static NSWindow Make()
    {
        var window = new NSWindow(new CGRect(0, 0, 100, 100), NSWindowStyle.Borderless, NSBackingStore.Buffered, false)
        {
            IsOpaque = false,
            BackgroundColor = NSColor.Clear,
            HasShadow = false,
            Level = NSWindowLevel.ScreenSaver,
            IgnoresMouseEvents = true,
            // Asked to be left out of screenshots, recordings and shares: the people on the call see the face it lights,
            // not the light.
            SharingType = NSWindowSharingType.None,
            CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.FullScreenAuxiliary | NSWindowCollectionBehavior.Stationary | NSWindowCollectionBehavior.IgnoresCycle
        };
        window.ReleaseWhenClosed(false);
        window.ContentView = new NSView(new CGRect(0, 0, 100, 100))
        {
            WantsLayer = true,
            AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable
        };
        return window;
    }

    /// <summary>
    /// The band and its glow: a solid band a little under half the width at the very edge, and a shadow reaching the rest
    /// of the way in. The band's inner corners are rounded, as a ring light's are.
    /// </summary>
    static void Glow(NSView view, EdgeLightLook look)
    {
        var root = view.Layer!;
        var band = root.Sublayers?.OfType<CAShapeLayer>().FirstOrDefault();
        if (band == null)
        {
            band = new CAShapeLayer { FillRule = CAShapeLayer.FillRuleEvenOdd, ShadowOffset = CGSize.Empty, ShadowOpacity = 1 };
            root.AddSublayer(band);
        }

        var bounds = view.Bounds;
        var solid = look.Width * 0.45;
        var inner = bounds.Inset((nfloat)solid, (nfloat)solid);
        using var path = new CGPath();
        // Past the screen's edge, so the shadow doesn't show a soft outer edge where the display ends.
        path.AddRect(bounds.Inset(-200, -200));
        path.AddRoundedRect(inner, (nfloat)Math.Min(look.Width, inner.Width / 2), (nfloat)Math.Min(look.Width, inner.Height / 2));

        var (red, green, blue) = look.Colour;
        using var colour = new CGColor((nfloat)red, (nfloat)green, (nfloat)blue, 1);

        CATransaction.Begin();
        CATransaction.DisableActions = true;
        band.Frame = bounds;
        band.Path = path;
        band.FillColor = colour;
        band.ShadowColor = colour;
        band.ShadowRadius = (nfloat)(look.Width * 0.55);
        band.Opacity = (float)look.Brightness;
        CATransaction.Commit();
    }

    static void OnMain(Action action)
    {
        if (NSThread.IsMain)
            action();
        else
            NSApplication.SharedApplication.BeginInvokeOnMainThread(action);
    }
}
