using System.Runtime.InteropServices;
using AppKit;
using CoreAnimation;
using CoreGraphics;
using Foundation;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// The side notches' windows on AppKit. Each lip is a borderless panel that ignores the mouse, can't become key and never
/// activates, on every Space but not over a full-screen one, just under the Dock; in it one layer, the pill, whose frame is
/// set with implicit animations off, so a lip swelling is a few layer properties and nothing runs while it's still. The
/// shelf's MAUI window is made borderless (so it never takes the keyboard from the app in front), clear round its card,
/// at the same level, on every Space and out of the window cycle. The Dock's edge is read from its own settings and each
/// screen's visible frame.
/// </summary>
[Singleton]
sealed class MacSideWindows : ISideWindows
{
    const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    /// <summary>kCGDockWindowLevelKey: the Dock's level. The side goes just under it, above every app's windows.</summary>
    const int DockWindowLevelKey = 7;
    /// <summary>The Dock's settings are read at most this often.</summary>
    static readonly TimeSpan DockReadEvery = TimeSpan.FromSeconds(3);

    [DllImport(CoreGraphicsLib)]
    static extern int CGWindowLevelForKey(int key);

    readonly Dictionary<string, (NSPanel Window, CALayer Pill)> lips = [];
    readonly TimeProvider time;
    (NotchSide? Side, DateTimeOffset At) dock = (null, DateTimeOffset.MinValue);

    public MacSideWindows(TimeProvider time) => this.time = time;

    static NSWindowLevel Level => (NSWindowLevel)(CGWindowLevelForKey(DockWindowLevelKey) - 1);

    static double PrimaryHeight => NSScreen.Screens.FirstOrDefault()?.Frame.Height ?? 0;

    static Rect Flip(CGRect r, double primary) => new(r.X, primary - (r.Y + r.Height), r.Width, r.Height);

    static CGRect Unflip(Rect r, double primary) => new(r.X, primary - (r.Y + r.Height), r.Width, r.Height);

    public IReadOnlyList<SideDisplay> Displays()
    {
        var screens = NSScreen.Screens;
        if (screens.Length == 0)
            return [];
        var primary = screens[0].Frame.Height;
        var ids = MacPlateWindows.DisplayIds(screens);
        var dockSide = this.ReadDock();
        var shown = new List<(NSScreen Screen, Rect Frame, Rect Visible)>();
        for (var i = 0; i < screens.Length; i++)
            shown.Add((screens[i], Flip(screens[i].Frame, primary), Flip(screens[i].VisibleFrame, primary)));
        // The Dock on a side is where a screen's visible frame stops short of that edge; hidden, it could come out on any of
        // them, so that edge is left to it everywhere.
        var inset = shown.Select(s => dockSide switch
        {
            NotchSide.Left => s.Visible.Left - s.Frame.Left > 1,
            NotchSide.Right => s.Frame.Right - s.Visible.Right > 1,
            _ => false
        }).ToList();
        var anywhere = dockSide != null && !inset.Any(i => i);
        return shown
            .Select((s, i) => new SideDisplay(ids[i], s.Screen.LocalizedName, s.Frame, s.Visible, i == 0, dockSide != null && (inset[i] || anywhere) ? dockSide : null))
            .ToList();
    }

    /// <summary>The left or right edge the Dock is on, from its own settings; null along the bottom.</summary>
    NotchSide? ReadDock()
    {
        var now = this.time.GetUtcNow();
        if (now - this.dock.At < DockReadEvery)
            return this.dock.Side;
        using var defaults = new NSUserDefaults("com.apple.dock", NSUserDefaultsType.SuiteName);
        NotchSide? side = defaults.StringForKey("orientation") switch
        {
            "left" => NotchSide.Left,
            "right" => NotchSide.Right,
            _ => null
        };
        this.dock = (side, now);
        return side;
    }

    public Point PointerPosition
    {
        get
        {
            var at = NSEvent.CurrentMouseLocation;
            return new Point(at.X, PrimaryHeight - at.Y);
        }
    }

    public bool IsButtonDown => NSEvent.CurrentPressedMouseButtons != 0;

    public bool IsFullScreen(SideDisplay display) => MacPlateWindows.CoveredByAnother(display.Frame);

    public void ShowLips(IReadOnlyList<SideLip> wanted)
    {
        var primary = PrimaryHeight;
        foreach (var gone in this.lips.Keys.Where(k => wanted.All(w => w.Key != k)).ToList())
        {
            var (window, _) = this.lips[gone];
            window.OrderOut(null);
            window.Close();
            window.Dispose();
            this.lips.Remove(gone);
        }
        foreach (var lip in wanted)
        {
            if (!this.lips.TryGetValue(lip.Key, out var made))
            {
                made = Make();
                this.lips[lip.Key] = made;
            }
            Draw(made.Window, made.Pill, lip, primary);
        }
    }

    static (NSPanel Window, CALayer Pill) Make()
    {
        var panel = new NSPanel(new CGRect(0, 0, 10, 10), NSWindowStyle.Borderless | NSWindowStyle.NonactivatingPanel, NSBackingStore.Buffered, false)
        {
            IsOpaque = false,
            BackgroundColor = NSColor.Clear,
            HasShadow = false,
            Level = Level,
            IgnoresMouseEvents = true,
            BecomesKeyOnlyIfNeeded = true,
            HidesOnDeactivate = false,
            CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.Stationary | NSWindowCollectionBehavior.IgnoresCycle
        };
        panel.ReleaseWhenClosed(false);
        panel.ContentView = new NSView(new CGRect(0, 0, 10, 10)) { WantsLayer = true, AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable };
        var pill = new CALayer { BorderWidth = 0.5f };
        panel.ContentView.Layer!.AddSublayer(pill);
        return (panel, pill);
    }

    /// <summary>The window at the lip's area and the pill inside it, set at once with no animation.</summary>
    static void Draw(NSPanel window, CALayer pill, SideLip lip, double primary)
    {
        var area = Unflip(lip.Area, primary);
        if (window.Frame != area)
            window.SetFrame(area, false);
        // The pill in the window's own coordinates, y up.
        var x = lip.Pill.X - lip.Area.X;
        var y = lip.Area.Bottom - lip.Pill.Bottom;
        using var fill = new CGColor((nfloat)lip.Red, (nfloat)lip.Green, (nfloat)lip.Blue, (nfloat)lip.Opacity);
        using var rim = new CGColor(1, 1, 1, (nfloat)(0.35 * lip.Opacity));
        CATransaction.Begin();
        CATransaction.DisableActions = true;
        pill.Frame = new CGRect(x, y, lip.Pill.Width, lip.Pill.Height);
        pill.CornerRadius = (nfloat)(lip.Pill.Width / 2);
        pill.BackgroundColor = fill;
        pill.BorderColor = rim;
        CATransaction.Commit();
        if (!window.IsVisible)
            window.OrderFrontRegardless();
    }

    public void Configure(Window window)
    {
        if (window.Handler?.PlatformView is not NSWindow native)
            return;
        native.StyleMask = NSWindowStyle.Borderless;
        native.IsOpaque = false;
        native.BackgroundColor = NSColor.Clear;
        native.HasShadow = true;
        native.Appearance = NSAppearance.GetAppearance(NSAppearance.NameDarkAqua);
        native.CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.Stationary | NSWindowCollectionBehavior.IgnoresCycle;
        native.MovableByWindowBackground = false;
        native.ReleaseWhenClosed(false);
        native.HidesOnDeactivate = false;
        native.Level = Level;
        if (native.ContentView is { } content)
        {
            content.WantsLayer = true;
            if (content.Layer != null)
                content.Layer.BackgroundColor = NSColor.Clear.CGColor;
        }
    }

    public void SetFrame(Window window, Rect frame)
    {
        if (window.Handler?.PlatformView is not NSWindow native)
            return;
        // MAUI's own size is set too, or it puts the window back to that on its next layout.
        window.Width = frame.Width;
        window.Height = frame.Height;
        var target = Unflip(frame, PrimaryHeight);
        if (native.Frame != target)
            native.SetFrame(target, true);
    }

    public void SetVisible(Window window, bool visible)
    {
        if (window.Handler?.PlatformView is not NSWindow native)
            return;
        native.IgnoresMouseEvents = !visible;
        if (visible)
        {
            native.AlphaValue = 1;
            native.OrderFrontRegardless();
        }
        else
        {
            native.AlphaValue = 0;
            native.OrderOut(null);
        }
    }
}
