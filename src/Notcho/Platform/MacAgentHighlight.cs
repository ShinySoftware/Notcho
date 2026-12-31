using AppKit;
using CoreAnimation;
using CoreGraphics;
using Foundation;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// The Assistant's highlight on a Mac: a borderless window round what it's working in, a line with a soft glow of the
/// same colour inside it, that ignores the mouse; and over its top a small pill (a panel that never takes the keyboard
/// or brings Notcho forward) saying what it's doing, with Stop. Both above everything (a slide show at the screen
/// saver's level too), on every Space and over full screen apps, and asked to be left out of screenshots and shares, as
/// the edge light is; the Assistant's own pictures leave all of Notcho's windows out anyway.
/// </summary>
/// <remarks>
/// Drawn by Core Animation as a few layer properties set with implicit actions off, never an animation: the window
/// server would composite the display at its full rate for as long as one ran. Moving it or changing its state only
/// changes a frame and a path.
/// </remarks>
[Singleton]
sealed class MacAgentHighlight : IAgentHighlight
{
    /// <summary>Room round the target for the glow, in points.</summary>
    const double Margin = 10;
    const double PillHeight = 30;
    const double WindowCorner = 10;

    NSWindow? border;
    CAShapeLayer? line;
    PillPanel? pill;
    NSTextField? caption;
    NSButton? stop;
    NSButton? go;

    public event EventHandler? StopPressed;

    public event EventHandler? GoPressed;

    public void Show(HighlightTarget target, HighlightState state, Color colour, string caption, string stop, string? go = null) => OnMain(() =>
    {
        var screens = NSScreen.Screens;
        if (screens.Length == 0)
            return;
        var primaryHeight = screens[0].Frame.Height;
        var frame = target.Frame;
        // In AppKit's coordinates, from the bottom-left, with room for the glow.
        var outer = new CGRect(frame.X - Margin, primaryHeight - frame.Bottom - Margin, frame.Width + Margin * 2, frame.Height + Margin * 2);

        this.border ??= MakeBorder(out this.line);
        this.border.SetFrame(outer, true);
        this.Draw(target, state, colour, outer.Size);
        this.border.OrderFrontRegardless();

        this.pill ??= this.MakePill();
        this.caption!.StringValue = caption;
        this.stop!.Title = stop;
        this.go!.Title = go ?? "";
        this.go.Hidden = go == null;
        this.PlacePill(target, primaryHeight);
        this.pill.OrderFrontRegardless();
    });

    public void Hide() => OnMain(() =>
    {
        this.border?.OrderOut(null);
        this.pill?.OrderOut(null);
    });

    /// <summary>The line round the target and its glow, for the state: thin and dimmed while only looking.</summary>
    void Draw(HighlightTarget target, HighlightState state, Color colour, CGSize size)
    {
        if (this.line is not { } line)
            return;
        var (width, opacity, glow) = state switch
        {
            HighlightState.Looking => (2.0, 0.7f, 6.0),
            HighlightState.Acting => (3.0, 1f, 10.0),
            _ => (3.0, 0.9f, 8.0)
        };
        var tint = state switch
        {
            HighlightState.Waiting => new CGColor(1f, 0.72f, 0.1f, 1f),
            HighlightState.Paused => new CGColor(0.6f, 0.6f, 0.62f, 1f),
            _ => new CGColor((nfloat)colour.Red, (nfloat)colour.Green, (nfloat)colour.Blue, 1)
        };
        var box = new CGRect(Margin - width / 2, Margin - width / 2, size.Width - (Margin - width / 2) * 2, size.Height - (Margin - width / 2) * 2);
        var corner = target.IsWindow ? WindowCorner : 0;
        using var path = CGPath.FromRoundedRect(box, (nfloat)corner, (nfloat)corner);

        CATransaction.Begin();
        CATransaction.DisableActions = true;
        line.Frame = new CGRect(CGPoint.Empty, size);
        line.Path = path;
        line.StrokeColor = tint;
        line.ShadowColor = tint;
        line.LineWidth = (nfloat)width;
        line.ShadowRadius = (nfloat)glow;
        line.Opacity = opacity;
        CATransaction.Commit();
        tint.Dispose();
    }

    /// <summary>The pill at the top middle of the target, inside it (under the menu bar for a whole display).</summary>
    void PlacePill(HighlightTarget target, nfloat primaryHeight)
    {
        if (this.pill is not { } pill || this.caption is not { } caption || this.stop is not { } stop || this.go is not { } go)
            return;
        caption.SizeToFit();
        stop.SizeToFit();
        go.SizeToFit();
        var goWidth = go.Hidden ? 0 : go.Frame.Width + 4;
        var width = 14 + caption.Frame.Width + 10 + stop.Frame.Width + goWidth + 6;
        var frame = target.Frame;
        var top = primaryHeight - frame.Y;
        if (!target.IsWindow)
        {
            var screen = NSScreen.Screens.FirstOrDefault(s => s.Frame.Contains(new CGPoint(frame.X + frame.Width / 2, top - 1)));
            if (screen != null)
                top = screen.VisibleFrame.Bottom;
        }
        var x = frame.X + frame.Width / 2 - width / 2;
        var y = top - 8 - PillHeight;
        pill.SetFrame(new CGRect(x, y, width, PillHeight), true);
        caption.Frame = new CGRect(14, (PillHeight - caption.Frame.Height) / 2, caption.Frame.Width, caption.Frame.Height);
        stop.Frame = new CGRect(14 + caption.Frame.Width + 10, (PillHeight - stop.Frame.Height) / 2, stop.Frame.Width, stop.Frame.Height);
        go.Frame = new CGRect(stop.Frame.Right + 4, (PillHeight - go.Frame.Height) / 2, go.Frame.Width, go.Frame.Height);
    }

    static NSWindow MakeBorder(out CAShapeLayer line)
    {
        var window = new NSWindow(new CGRect(0, 0, 100, 100), NSWindowStyle.Borderless, NSBackingStore.Buffered, false)
        {
            IsOpaque = false,
            BackgroundColor = NSColor.Clear,
            HasShadow = false,
            Level = NSWindowLevel.ScreenSaver + 1,
            IgnoresMouseEvents = true,
            SharingType = NSWindowSharingType.None,
            CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.FullScreenAuxiliary | NSWindowCollectionBehavior.Stationary | NSWindowCollectionBehavior.IgnoresCycle
        };
        window.ReleaseWhenClosed(false);
        var view = new NSView(new CGRect(0, 0, 100, 100))
        {
            WantsLayer = true,
            AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable
        };
        line = new CAShapeLayer { FillColor = null, ShadowOffset = CGSize.Empty, ShadowOpacity = 1 };
        view.Layer!.AddSublayer(line);
        window.ContentView = view;
        return window;
    }

    PillPanel MakePill()
    {
        var panel = new PillPanel(new CGRect(0, 0, 200, PillHeight));
        var content = new NSView(new CGRect(0, 0, 200, PillHeight))
        {
            WantsLayer = true,
            AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable
        };
        content.Layer!.BackgroundColor = new CGColor(0.1f, 0.1f, 0.12f, 0.94f);
        content.Layer.CornerRadius = (nfloat)(PillHeight / 2);
        content.Layer.BorderColor = new CGColor(1, 1, 1, 0.14f);
        content.Layer.BorderWidth = 1;

        this.caption = NSTextField.CreateLabel("");
        this.caption.TextColor = NSColor.White;
        this.caption.Font = NSFont.SystemFontOfSize(12, NSFontWeight.Medium)!;
        this.caption.LineBreakMode = NSLineBreakMode.TruncatingTail;
        this.stop = new NSButton(new CGRect(0, 0, 60, 22)) { BezelStyle = NSBezelStyle.Rounded, ControlSize = NSControlSize.Small, Title = "" };
        this.stop.Font = NSFont.SystemFontOfSize(11, NSFontWeight.Medium)!;
        this.stop.Activated += (_, _) => this.StopPressed?.Invoke(this, EventArgs.Empty);
        // The confirmation's Now: the default button's look, so it reads as going ahead.
        this.go = new NSButton(new CGRect(0, 0, 60, 22)) { BezelStyle = NSBezelStyle.Rounded, ControlSize = NSControlSize.Small, Title = "", KeyEquivalent = "", Hidden = true };
        this.go.Font = NSFont.SystemFontOfSize(11, NSFontWeight.Semibold)!;
        this.go.BezelColor = NSColor.SystemOrange;
        this.go.Activated += (_, _) => this.GoPressed?.Invoke(this, EventArgs.Empty);
        content.AddSubview(this.caption);
        content.AddSubview(this.stop);
        content.AddSubview(this.go);
        panel.ContentView = content;
        return panel;
    }

    static void OnMain(Action action)
    {
        if (NSThread.IsMain)
            action();
        else
            NSApplication.SharedApplication.BeginInvokeOnMainThread(action);
    }

    /// <summary>
    /// The pill: a panel that takes a click on Stop without becoming the key window or bringing Notcho forward, so the app
    /// being worked in keeps the keyboard.
    /// </summary>
    sealed class PillPanel : NSPanel
    {
        public PillPanel(CGRect frame)
            : base(frame, NSWindowStyle.Borderless | NSWindowStyle.NonactivatingPanel, NSBackingStore.Buffered, false)
        {
            this.IsOpaque = false;
            this.BackgroundColor = NSColor.Clear;
            this.HasShadow = true;
            this.Level = NSWindowLevel.ScreenSaver + 1;
            this.FloatingPanel = true;
            this.HidesOnDeactivate = false;
            this.BecomesKeyOnlyIfNeeded = true;
            this.SharingType = NSWindowSharingType.None;
            this.CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.FullScreenAuxiliary | NSWindowCollectionBehavior.Stationary | NSWindowCollectionBehavior.IgnoresCycle;
            this.ReleaseWhenClosed(false);
        }

        public override bool CanBecomeKeyWindow => false;

        public override bool CanBecomeMainWindow => false;
    }
}
