using System.Runtime.InteropServices;
using AppKit;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// Drawing on the screen on a Mac: a borderless, non-activating panel over each display, just above the screen saver's
/// level (so over a slide show's window too) and on every Space, left in screen shares. While drawing it takes the mouse
/// and a drag draws the tool's shape on the display it started on; otherwise it ignores the mouse and what's drawn stays
/// on top. It never becomes the key window, so the app in front keeps the keyboard and stays in front. The ruler takes
/// drags the same way, but what it drags out is a measurement in the display's pixels, shown until the next drag or until
/// it stops and never kept.
/// </summary>
/// <remarks>
/// <para>
/// The panels are made the first time drawing starts (or keys and clicks are shown) and let go once nothing's drawn,
/// drawing has stopped and nothing's shown: each has a screen-sized backing store. A display plugged in, taken away or
/// changed lays them out again, and what was drawn goes, as it was drawn over a picture that's moved.
/// </para>
/// <para>
/// The pointer tools, a click's ring and the keys' pill move, so while any is there a timer looks where the pointer is
/// about once a frame and redraws only the part of each display that changed. The magnifier's loupe is a picture of the
/// screen under the panels (<c>CGWindowListCreateImage</c> of the windows below this one, so the loupe never shows
/// itself), which needs Screen Recording; the service doesn't start it without.
/// </para>
/// <para>
/// While the magnifier shows, a global scroll monitor zooms it (and with the left ⌥ held, sizes its lens; the right-hand
/// modifiers are tool keys, and ⌃ and scrolling is the system's own zoom). A monitor can only read a scroll, not take it,
/// and the panels let every scroll through as they let clicks through, so the app under the pointer scrolls too: most
/// slides don't. Pinned, it reads none, and the app below has every scroll to itself.
/// </para>
/// </remarks>
[Singleton]
sealed class MacScreenDrawing : IScreenDrawing
{
    const ushort EscapeKey = 53;
    const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    /// <summary>kCGWindowListOptionOnScreenBelowWindow: every window on screen under the one named.</summary>
    const uint BelowWindow = 4;
    /// <summary>kCGWindowImageBestResolution: the display's pixels, so the loupe is sharp on a Retina display.</summary>
    const uint BestResolution = 8;
    /// <summary>kCGWindowImageNominalResolution: the display's points, enough for a blur, which is shrunk to blocks anyway.</summary>
    const uint NominalResolution = 16;
    /// <summary>NX_DEVICELALTKEYMASK: the left ⌥ in a modifier flags' device bits, as against the right one.</summary>
    const ulong LeftOption = 0x20;

    // Deprecated since macOS 14 but still there (the menu bar's pictures use it too): ScreenCaptureKit's screenshot is
    // asynchronous and far too slow to follow the pointer every frame.
    [DllImport(CoreGraphicsLib)]
    static extern IntPtr CGWindowListCreateImage(CGRect bounds, uint listOption, uint windowId, uint imageOption);

    readonly List<DrawPanel> panels = [];
    readonly LaserTrail trail = new();
    /// <summary>Clicks still rippling: where (in Cocoa's screen coordinates) and when.</summary>
    readonly List<(CGPoint At, DateTimeOffset When)> ripples = [];
    NSObject? screensObserver;
    /// <summary>Esc pressed in whichever app is in front, while drawing: the panels never take the keyboard to hear it. Needs Accessibility.</summary>
    NSObject? escapeMonitor;
    /// <summary>Clicks in other apps, and in Notcho's own windows, while keys and clicks are shown.</summary>
    NSObject? clickMonitor;
    NSObject? localClickMonitor;
    /// <summary>About once a frame while something moves or fades: a pointer tool, a ripple, the pill.</summary>
    NSTimer? ticker;
    DrawTool? tool;
    DrawStyle style = DrawStyle.Default;
    bool showInput;
    /// <summary>The keys' pill: its text and when it was last shown.</summary>
    (string Text, DateTimeOffset When)? pill;
    /// <summary>The panel the laser's trail is on.</summary>
    DrawPanel? trailOn;
    /// <summary>A paired phone's pointer tool, where it points (in Cocoa's screen coordinates): shown in place of the mouse's.</summary>
    (DrawTool Tool, DrawStyle Style, CGPoint At)? remotePointer;
    /// <summary>The panel a paired phone's shape is being drawn on.</summary>
    DrawPanel? sketchOn;
    /// <summary>Scrolls in other apps, and in Notcho's own windows, while the magnifier shows: they zoom it or size its lens.</summary>
    NSObject? scrollMonitor;
    NSObject? localScrollMonitor;
    /// <summary>Right clicks in other apps, and in Notcho's own windows, while a pointer tool shows: they put it away.</summary>
    NSObject? rightClickMonitor;
    NSObject? localRightClickMonitor;
    /// <summary>Where the magnifier was left (in Cocoa's screen coordinates) while it's pinned; null while it follows the pointer.</summary>
    CGPoint? pinnedAt;
    /// <summary>When the magnifier last zoomed or changed size, for its readout to fade after.</summary>
    DateTimeOffset readoutAt = DateTimeOffset.MinValue;
    /// <summary>Finding the pointer: when it was pressed and how it looks, while its rings play.</summary>
    (DateTimeOffset From, DrawStyle Style)? locating;
    /// <summary>The audience's reactions floating up: when each came, its emoji, its own number and its display's id.</summary>
    readonly List<(DateTimeOffset From, string Glyph, int Seed, string? Display)> reactions = [];
    int reactionSeed;
    /// <summary>Every <see cref="DrawMarks.BlurRefresh"/> while a blur is on a display or being dragged: each takes a new picture.</summary>
    NSTimer? blurTicker;

    public event EventHandler? Drawn;

    public event EventHandler? StopRequested;

    public event EventHandler<DrawStyle>? Restyled;

    public void Start(DrawTool tool, DrawStyle style) => OnMain(() =>
    {
        var starting = this.tool == null;
        var pointer = tool.FollowsPointer();
        if (tool != DrawTool.Magnifier)
            this.pinnedAt = null;
        this.tool = tool;
        this.style = style.Clamped(tool);
        this.FollowScroll();
        this.FollowRightClick();
        if (this.panels.Count == 0)
            this.Layout();
        foreach (var panel in this.panels)
        {
            // What's drawn from here on is this drawing's, to go when it stops if the tool says.
            if (starting)
                panel.Canvas.Mark();
            // A pointer tool lets every click through to the app below.
            panel.Take(!pointer);
            panel.OrderFrontRegardless();
        }
        this.escapeMonitor ??= NSEvent.AddGlobalMonitorForEventsMatchingMask(NSEventMask.KeyDown, e =>
        {
            if (e.KeyCode == EscapeKey)
                this.RaiseStop();
        });
        if (pointer)
        {
            this.trail.Clear();
            this.Tick();
        }
        else
        {
            NSCursor.CrosshairCursor.Set();
        }
    });

    public void Stop(bool discard) => OnMain(() =>
    {
        this.tool = null;
        this.pinnedAt = null;
        this.readoutAt = DateTimeOffset.MinValue;
        this.FollowScroll();
        this.FollowRightClick();
        this.trail.Clear();
        if (discard)
            foreach (var panel in this.panels)
                panel.Canvas.Discard();
        this.FollowBlur();
        if (this.escapeMonitor is { } monitor)
            NSEvent.RemoveMonitor(monitor);
        this.escapeMonitor = null;
        foreach (var panel in this.panels)
            panel.Take(false);
        NSCursor.ArrowCursor.Set();
        this.Tick();
        this.DropIfIdle();
    });

    public void Clear() => OnMain(() =>
    {
        foreach (var panel in this.panels)
            panel.Canvas.Clear();
        this.FollowBlur();
        this.sketchOn = null;
        this.DropIfIdle();
    });

    public void Sketch(DrawShape? shape) => OnMain(() =>
    {
        if (shape is not { Points.Count: > 0 })
        {
            this.sketchOn?.Canvas.SetSketch(null);
            this.sketchOn = null;
            this.DropIfIdle();
            return;
        }
        if (this.panels.Count == 0)
            this.Layout();
        var first = Cocoa(shape.Points[0]);
        var panel = this.panels.FirstOrDefault(p => Contains(p.Frame, first)) ?? this.panels[0];
        if (this.sketchOn != panel)
            this.sketchOn?.Canvas.SetSketch(null);
        this.sketchOn = panel;
        panel.Canvas.SetSketch(shape with { Points = [.. shape.Points.Select(p => Local(panel.Frame, Cocoa(p)))] });
        panel.OrderFrontRegardless();
    });

    public void EndSketch(bool untilCleared) => OnMain(() =>
    {
        if (this.sketchOn?.Canvas.EndSketch(untilCleared) == true)
            this.RaiseDrawn();
        this.sketchOn = null;
        this.DropIfIdle();
    });

    public void LetGoSketches() => OnMain(() =>
    {
        foreach (var panel in this.panels)
            panel.Canvas.LetGo();
        this.DropIfIdle();
    });

    public void PointAt(DrawTool? tool, DrawStyle style, DrawPoint at) => OnMain(() =>
    {
        if (tool is not { } shown)
        {
            this.remotePointer = null;
            this.trail.Clear();
            this.Tick();
            this.DropIfIdle();
            return;
        }
        if (this.panels.Count == 0)
            this.Layout();
        foreach (var panel in this.panels)
            panel.OrderFrontRegardless();
        this.remotePointer = (shown, style.Clamped(shown), Cocoa(at));
        this.Tick();
    });

    public void Pin(bool pinned) => OnMain(() =>
    {
        if (this.tool != DrawTool.Magnifier)
            return;
        this.pinnedAt = pinned ? NSEvent.CurrentMouseLocation : null;
        this.FollowScroll();
        this.FollowRightClick();
        this.Tick();
    });

    public void React(string glyph, string? displayId) => OnMain(() =>
    {
        if (this.panels.Count == 0)
            this.Layout();
        foreach (var panel in this.panels)
            panel.OrderFrontRegardless();
        if (this.reactions.Count(x => x.Display == displayId) >= ReactionFloat.MaxShown)
            this.reactions.RemoveAt(this.reactions.FindIndex(x => x.Display == displayId));
        this.reactions.Add((DateTimeOffset.UtcNow, glyph, this.reactionSeed++, displayId));
        this.Tick();
    });

    /// <summary>The panel over the display named (as the notch names displays), or over the main display.</summary>
    DrawPanel? PanelFor(string? displayId)
    {
        var screens = NSScreen.Screens;
        if (screens.Length == 0)
            return null;
        var index = displayId == null ? -1 : Array.IndexOf(MacPlateWindows.DisplayIds(screens), displayId);
        var frame = screens[index >= 0 ? index : 0].Frame;
        return this.panels.FirstOrDefault(p => p.Frame == frame) ?? this.panels.FirstOrDefault();
    }

    public void Locate(DrawStyle style) => OnMain(() =>
    {
        if (this.panels.Count == 0)
            this.Layout();
        foreach (var panel in this.panels)
            panel.OrderFrontRegardless();
        this.locating = (DateTimeOffset.UtcNow, style.Clamped(DrawTool.Locate));
        this.Tick();
    });

    /// <summary>
    /// While a pointer tool shows and follows the pointer, a right click anywhere puts it away, as it does a drawing tool:
    /// the panels let every click through then, so only a monitor hears it. Another app's monitor can only listen, so that
    /// app has the click as well; one on Notcho's own windows is kept from them. A pinned magnifier leaves clicks, right
    /// ones too, to the app below.
    /// </summary>
    void FollowRightClick()
    {
        var wanted = this.tool is { } t && t.FollowsPointer() && this.pinnedAt == null;
        if (wanted && this.rightClickMonitor == null)
        {
            this.rightClickMonitor = NSEvent.AddGlobalMonitorForEventsMatchingMask(NSEventMask.RightMouseDown, _ => this.RaiseStop());
            this.localRightClickMonitor = NSEvent.AddLocalMonitorForEventsMatchingMask(NSEventMask.RightMouseDown, _ =>
            {
                this.RaiseStop();
                return null!;
            });
        }
        else if (!wanted && this.rightClickMonitor != null)
        {
            NSEvent.RemoveMonitor(this.rightClickMonitor);
            if (this.localRightClickMonitor is { } local)
                NSEvent.RemoveMonitor(local);
            this.rightClickMonitor = null;
            this.localRightClickMonitor = null;
        }
    }

    /// <summary>
    /// The blurs' timer runs while any display has a blur on it (or one being dragged), each blur taking a new picture of
    /// what's under it at every tick, so what changes there stays hidden; it stops once there are none.
    /// </summary>
    internal void FollowBlur()
    {
        var wanted = this.panels.Any(p => p.Canvas.HasBlur);
        if (wanted && this.blurTicker == null)
        {
            this.blurTicker = NSTimer.CreateRepeatingTimer(DrawMarks.BlurRefresh, _ => this.RefreshBlurs());
            NSRunLoop.Main.AddTimer(this.blurTicker, NSRunLoopMode.Common);
            this.RefreshBlurs();
        }
        else if (!wanted && this.blurTicker != null)
        {
            foreach (var panel in this.panels)
                panel.Canvas.ForgetBlurs();
            this.blurTicker.Invalidate();
            this.blurTicker.Dispose();
            this.blurTicker = null;
        }
    }

    void RefreshBlurs()
    {
        foreach (var panel in this.panels)
            panel.Canvas.RefreshBlurs(panel);
        this.FollowBlur();
    }

    /// <summary>The scroll monitors are there while the magnifier shows and follows the pointer, and gone otherwise.</summary>
    void FollowScroll()
    {
        var wanted = this.tool == DrawTool.Magnifier && this.pinnedAt == null;
        if (wanted && this.scrollMonitor == null)
        {
            this.scrollMonitor = NSEvent.AddGlobalMonitorForEventsMatchingMask(NSEventMask.ScrollWheel, this.Scrolled);
            this.localScrollMonitor = NSEvent.AddLocalMonitorForEventsMatchingMask(NSEventMask.ScrollWheel, e =>
            {
                this.Scrolled(e);
                return e;
            });
        }
        else if (!wanted && this.scrollMonitor != null)
        {
            NSEvent.RemoveMonitor(this.scrollMonitor);
            if (this.localScrollMonitor is { } local)
                NSEvent.RemoveMonitor(local);
            this.scrollMonitor = null;
            this.localScrollMonitor = null;
        }
    }

    /// <summary>A scroll while the magnifier follows the pointer: it zooms, or with the left ⌥ held, its lens grows or shrinks.</summary>
    void Scrolled(NSEvent e)
    {
        if (this.tool != DrawTool.Magnifier || this.pinnedAt != null)
            return;
        var notches = e.HasPreciseScrollingDeltas ? e.ScrollingDeltaY / PointerTools.PointsPerNotch : e.ScrollingDeltaY;
        var resize = ((ulong)e.ModifierFlags & LeftOption) != 0;
        var (zoom, lens) = PointerTools.Scrolled(this.style.Width, this.style.Lens, notches, resize);
        if (zoom == this.style.Width && lens == this.style.Lens)
            return;
        this.style = this.style with { Width = zoom, Lens = lens };
        this.readoutAt = DateTimeOffset.UtcNow;
        this.Tick();
        this.Restyled?.Invoke(this, this.style);
    }

    /// <summary>A point measured from the primary display's top-left (a phone's), in Cocoa's screen coordinates.</summary>
    static CGPoint Cocoa(DrawPoint p) => new(p.X, (NSScreen.Screens.FirstOrDefault()?.Frame.Height ?? 0) - p.Y);

    public void ShowInput(bool on) => OnMain(() =>
    {
        if (on == this.showInput)
            return;
        this.showInput = on;
        if (on)
        {
            if (this.panels.Count == 0)
                this.Layout();
            var mask = NSEventMask.LeftMouseDown | NSEventMask.RightMouseDown | NSEventMask.OtherMouseDown;
            this.clickMonitor = NSEvent.AddGlobalMonitorForEventsMatchingMask(mask, _ => this.Clicked());
            this.localClickMonitor = NSEvent.AddLocalMonitorForEventsMatchingMask(mask, e =>
            {
                this.Clicked();
                return e;
            });
            return;
        }
        if (this.clickMonitor is { } global)
            NSEvent.RemoveMonitor(global);
        if (this.localClickMonitor is { } local)
            NSEvent.RemoveMonitor(local);
        this.clickMonitor = null;
        this.localClickMonitor = null;
        this.ripples.Clear();
        this.pill = null;
        this.Tick();
        this.DropIfIdle();
    });

    public void ShowKeys(string text) => OnMain(() =>
    {
        if (!this.showInput)
            return;
        if (this.panels.Count == 0)
            this.Layout();
        this.pill = (text, DateTimeOffset.UtcNow);
        this.Tick();
    });

    /// <summary>What a drag draws (or the ruler measures) with now, read by the views as each drag starts; never a pointer tool, which doesn't drag.</summary>
    internal (DrawTool Tool, DrawStyle Style)? Pen => this.tool is { } t && !t.FollowsPointer() ? (t, this.style) : null;

    internal void RaiseDrawn() => this.Drawn?.Invoke(this, EventArgs.Empty);

    internal void RaiseStop() => this.StopRequested?.Invoke(this, EventArgs.Empty);

    void Clicked()
    {
        this.ripples.Add((NSEvent.CurrentMouseLocation, DateTimeOffset.UtcNow));
        this.Tick();
    }

    /// <summary>
    /// Follows the pointer and lets what's faded go: each panel is told what it shows now and redraws what changed. Keeps
    /// the timer going while anything still moves or fades, and stops it once nothing does.
    /// </summary>
    void Tick()
    {
        var now = DateTimeOffset.UtcNow;
        this.ripples.RemoveAll(r => InputEcho.Ripple(now - r.When) == null);
        if (this.pill is { } p && InputEcho.PillAlpha(now - p.When) <= 0)
            this.pill = null;

        // A phone pointing takes the mouse's place while it does; a pinned magnifier stays where it was left.
        var mouse = this.remotePointer?.At ?? this.pinnedAt ?? NSEvent.CurrentMouseLocation;
        var pointerTool = this.remotePointer?.Tool ?? (this.tool is { } t && t.FollowsPointer() ? t : (DrawTool?)null);
        var style = this.remotePointer?.Style ?? this.style;
        var readoutAlpha = this.remotePointer == null ? PointerTools.ReadoutAlpha(now - this.readoutAt) : 0;
        (string Text, double Alpha)? readout = pointerTool == DrawTool.Magnifier && readoutAlpha > 0 ? (PointerTools.ZoomLabel(style.Width), readoutAlpha) : null;
        var under = this.panels.FirstOrDefault(panel => Contains(panel.Frame, mouse));
        // The trail is in its display's points: it starts again on another display.
        if (under != this.trailOn)
            this.trail.Clear();
        this.trailOn = under;
        if (pointerTool == DrawTool.Laser && under != null)
            this.trail.Add(Local(under.Frame, mouse), now);
        var trail = this.trail.Visible(now);
        var loupe = pointerTool == DrawTool.Magnifier && under != null ? this.Loupe(under, mouse, style) : null;
        // Finding the pointer follows it (or the phone's dot) while its rings play, and is let go once they've played.
        var rings = this.locating is { } locate ? PointerLocate.At(now - locate.From, locate.Style.Width) : [];
        var played = this.locating != null && rings.Count == 0;
        if (played)
            this.locating = null;
        (DrawStyle Style, IReadOnlyList<(double Radius, double Alpha)> Rings)? found = this.locating is { } shown ? (shown.Style, rings) : null;
        // The reactions, each on its display, and gone once they've floated up.
        var hadReactions = this.reactions.Count > 0;
        this.reactions.RemoveAll(x => now - x.From >= ReactionFloat.Life);
        var floating = this.reactions
            .Select(x => (Panel: this.PanelFor(x.Display), x.From, x.Glyph, x.Seed))
            .Where(x => x.Panel != null)
            .Select(x => (x.Panel, x.Glyph, Float: ReactionFloat.At(now - x.From, x.Seed, x.Panel!.Frame.Width, x.Panel.Frame.Height)))
            .Where(x => x.Float != null)
            .ToList();
        var reactionsDone = hadReactions && this.reactions.Count == 0;

        foreach (var panel in this.panels)
        {
            var frame = panel.Frame;
            var here = panel == under;
            panel.Canvas.Show(new Live(
                here ? pointerTool : null,
                style,
                here ? Local(frame, mouse) : null,
                here ? trail : [],
                here ? loupe : null,
                here ? readout : null,
                [.. this.ripples.Where(r => Contains(frame, r.At)).Select(r => (Local(frame, r.At), InputEcho.Ripple(now - r.When)!.Value))],
                here && this.pill is { } pill ? (pill.Text, InputEcho.PillAlpha(now - pill.When)) : null,
                here ? found : null,
                [.. floating.Where(x => x.Panel == panel).Select(x => (x.Float!.Value.At, x.Glyph, x.Float.Value.Size, x.Float.Value.Alpha))]));
        }

        var moving = pointerTool != null || this.ripples.Count > 0 || this.pill != null || !this.trail.IsEmpty || this.locating != null || this.reactions.Count > 0;
        if (moving && this.ticker == null)
        {
            this.ticker = NSTimer.CreateRepeatingTimer(PointerTools.Frame, _ => this.Tick());
            // Common modes, so it keeps going while a menu is open or something's dragged.
            NSRunLoop.Main.AddTimer(this.ticker, NSRunLoopMode.Common);
        }
        else if (!moving && this.ticker != null)
        {
            this.ticker.Invalidate();
            this.ticker.Dispose();
            this.ticker = null;
        }
        if (played || reactionsDone)
            this.DropIfIdle();
    }

    /// <summary>
    /// The screen under the loupe on a panel's display, from the windows below the panel, so never the loupe itself: the
    /// picture, read at the display's own pixels and kept to whole ones, and where it goes on the panel.
    /// </summary>
    (CGImage Image, CGRect Frame)? Loupe(DrawPanel panel, CGPoint mouse, DrawStyle style)
    {
        // Core Graphics measures from the top-left of the main display, Cocoa from its bottom-left.
        var main = NSScreen.Screens[0].Frame;
        var at = new DrawPoint(mouse.X, main.Height - mouse.Y);
        var source = PointerTools.LoupeSource(at, style.Lens, style.Width, panel.BackingScaleFactor);
        var handle = CGWindowListCreateImage(new CGRect(source.X, source.Y, source.Width, source.Height), BelowWindow, (uint)panel.WindowNumber, BestResolution);
        if (handle == IntPtr.Zero)
            return null;
        var image = Runtime.GetINativeObject<CGImage>(handle, true)!;
        var frame = PointerTools.LoupeImage(source, at, Local(panel.Frame, mouse), style.Width);
        return (image, new CGRect(frame.X, frame.Y, frame.Width, frame.Height));
    }

    /// <summary>Lets the panels go once there's nothing on them and nothing to show.</summary>
    void DropIfIdle()
    {
        if (this.tool == null && !this.showInput && this.remotePointer == null && this.sketchOn == null && this.locating == null && this.reactions.Count == 0 && this.panels.All(p => p.Canvas.IsEmpty))
            this.Drop();
    }

    /// <summary>A panel over each display, drawing or not as now.</summary>
    void Layout()
    {
        this.Drop();
        this.screensObserver ??= NSNotificationCenter.DefaultCenter.AddObserver(NSApplication.DidChangeScreenParametersNotification, _ =>
        {
            if (this.panels.Count == 0)
                return;
            this.Layout();
            foreach (var panel in this.panels)
                panel.Take(this.tool is { } t && !t.FollowsPointer());
        });
        foreach (var screen in NSScreen.Screens)
        {
            var panel = new DrawPanel(this, screen);
            this.panels.Add(panel);
            panel.OrderFrontRegardless();
        }
    }

    /// <summary>Closed and let go, not just hidden; the next start makes its own.</summary>
    void Drop()
    {
        foreach (var panel in this.panels)
        {
            panel.OrderOut(null);
            panel.Close();
            panel.Dispose();
        }
        this.panels.Clear();
        this.FollowBlur();
        this.sketchOn = null;
        if (this.screensObserver is { } observer && this.tool == null && !this.showInput)
        {
            NSNotificationCenter.DefaultCenter.RemoveObserver(observer);
            this.screensObserver = null;
        }
    }

    /// <summary>A point in Cocoa's screen coordinates is on a display (its top edge too, where the menu bar is).</summary>
    static bool Contains(CGRect frame, CGPoint p) => p.X >= frame.X && p.X < frame.Right && p.Y >= frame.Y && p.Y <= frame.Bottom;

    /// <summary>A point in Cocoa's screen coordinates on a panel, measured from its top-left as <see cref="DrawPoint"/> is.</summary>
    static DrawPoint Local(CGRect frame, CGPoint p) => new(p.X - frame.X, frame.Bottom - p.Y);

    static void OnMain(Action action)
    {
        if (NSThread.IsMain)
            action();
        else
            NSApplication.SharedApplication.BeginInvokeOnMainThread(action);
    }

    /// <summary>
    /// What moves on one display now, in its points: the pointer tool on it (null when the pointer's elsewhere) and where
    /// the pointer is, the laser's trail, the loupe's picture, the clicks rippling, and the keys' pill with its alpha.
    /// </summary>
    sealed record Live(
        DrawTool? Tool,
        DrawStyle Style,
        DrawPoint? Pointer,
        IReadOnlyList<(DrawPoint Point, double Fade)> Trail,
        (CGImage Image, CGRect Frame)? Loupe,
        (string Text, double Alpha)? Readout,
        IReadOnlyList<(DrawPoint At, (double Radius, double Alpha) Ring)> Ripples,
        (string Text, double Alpha)? Pill,
        (DrawStyle Style, IReadOnlyList<(double Radius, double Alpha)> Rings)? Locate,
        IReadOnlyList<(DrawPoint At, string Glyph, double Size, double Alpha)> Reactions)
    {
        public static readonly Live None = new(null, DrawStyle.Default, null, [], null, null, [], null, null, []);
    }

    /// <summary>A see-through panel covering one display that never becomes key, so it never takes the keyboard.</summary>
    sealed class DrawPanel : NSPanel
    {
        public DrawPanel(MacScreenDrawing owner, NSScreen screen)
            : base(screen.Frame, NSWindowStyle.Borderless | NSWindowStyle.NonactivatingPanel, NSBackingStore.Buffered, false)
        {
            this.IsOpaque = false;
            this.BackgroundColor = NSColor.Clear;
            this.HasShadow = false;
            // Over the slide show's audience window, which is at the screen saver's level.
            this.Level = NSWindowLevel.ScreenSaver + 1;
            this.IgnoresMouseEvents = true;
            this.AcceptsMouseMovedEvents = false;
            this.HidesOnDeactivate = false;
            this.BecomesKeyOnlyIfNeeded = true;
            this.ReleaseWhenClosed(false);
            this.CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.FullScreenAuxiliary | NSWindowCollectionBehavior.Stationary | NSWindowCollectionBehavior.IgnoresCycle;
            this.Canvas = new DrawView(owner, new CGRect(CGPoint.Empty, screen.Frame.Size));
            this.ContentView = this.Canvas;
        }

        public DrawView Canvas { get; }

        /// <summary>Takes the mouse to draw, or lets it through.</summary>
        public void Take(bool drawing)
        {
            this.IgnoresMouseEvents = !drawing;
            this.Canvas.Drawing = drawing;
        }

        public override bool CanBecomeKeyWindow => false;

        public override bool CanBecomeMainWindow => false;
    }

    /// <summary>What's drawn on one display, the shape being dragged out, the pointer turned into shapes, and what moves.</summary>
    sealed class DrawView : NSView
    {
        readonly MacScreenDrawing owner;
        readonly List<DrawShape> shapes = [];
        /// <summary>The drag in progress: its tool and style as it started, and its points (two for anything but the pen).</summary>
        (DrawTool Tool, DrawStyle Style, List<DrawPoint> Points)? dragging;
        /// <summary>The ruler's last measurement, left to be read once the mouse is let go: until the next drag or the ruler stops.</summary>
        DrawShape? measured;
        bool drawing;
        Live live = Live.None;
        /// <summary>The part of the view what moves covered when last drawn, to be drawn over again once it's moved.</summary>
        CGRect? liveArea;

        public DrawView(MacScreenDrawing owner, CGRect frame) : base(frame)
        {
            this.owner = owner;
            this.AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable;
        }

        /// <summary>Measured from the top-left, as <see cref="DrawPoint"/> is.</summary>
        public override bool IsFlipped => true;

        /// <summary>The first click on a display counts at once: the panel never becomes key to be clicked into.</summary>
        public override bool AcceptsFirstMouse(NSEvent? theEvent) => true;

        public bool IsEmpty => this.shapes.Count == 0 && this.held.Count == 0 && this.sketch == null;

        /// <summary>A phone's shapes that stay only while it holds its tool.</summary>
        readonly List<DrawShape> held = [];

        public void LetGo()
        {
            this.held.Clear();
            this.NeedsDisplay = true;
        }

        /// <summary>A paired phone's shape being drawn now, in this view's points.</summary>
        DrawShape? sketch;

        public void SetSketch(DrawShape? shape)
        {
            this.sketch = shape;
            this.NeedsDisplay = true;
        }

        /// <summary>The phone's finger lifted: its shape stays, until cleared or while held, if it's a shape at all; true when it did.</summary>
        public bool EndSketch(bool untilCleared)
        {
            var kept = this.sketch is { } s && DrawGeometry.IsShape(s.Tool, s.Points[0], s.Points[^1]);
            if (kept)
                (untilCleared ? this.shapes : this.held).Add(this.sketch!);
            this.SetSketch(null);
            return kept;
        }

        /// <summary>Taking the mouse: the view is washed with a colour too faint to see, as the window server sends clicks on clear pixels to the window below.</summary>
        public bool Drawing
        {
            get => this.drawing;
            set
            {
                this.drawing = value;
                if (!value)
                {
                    this.dragging = null;
                    this.measured = null;
                }
                this.Window?.InvalidateCursorRectsForView(this);
                this.NeedsDisplay = true;
            }
        }

        /// <summary>
        /// What moves on this display now. Only the part that changed is drawn again: where it was and where it is, or the
        /// whole display when the spotlight comes or goes, as it dims all of it.
        /// </summary>
        public void Show(Live next)
        {
            var wasDimmed = this.live.Tool == DrawTool.Spotlight;
            var dimmed = next.Tool == DrawTool.Spotlight;
            var oldLoupe = this.live.Loupe?.Image;
            this.live = next;
            if (!ReferenceEquals(oldLoupe, next.Loupe?.Image))
                oldLoupe?.Dispose();
            var area = this.LiveArea();
            if (wasDimmed != dimmed)
                this.NeedsDisplay = true;
            else if (Union(this.liveArea, area) is { } dirty)
                this.SetNeedsDisplayInRect(dirty);
            this.liveArea = area;
        }

        /// <summary>The part of the view what moves covers now, or null when nothing does.</summary>
        CGRect? LiveArea()
        {
            var l = this.live;
            CGRect? area = null;
            if (l.Pointer is { } p)
            {
                var reach = l.Tool switch
                {
                    DrawTool.Spotlight => l.Style.Width,
                    DrawTool.Magnifier => l.Style.Lens + 8,
                    // The dot's glow.
                    _ => l.Style.Width * 2
                };
                area = Union(area, Around(p, reach));
            }
            foreach (var (point, _) in l.Trail)
                area = Union(area, Around(point, l.Style.Width * 2));
            foreach (var (at, ring) in l.Ripples)
                area = Union(area, Around(at, ring.Radius + 6));
            if (l.Pointer is { } centre && l.Locate is { } locate)
                area = Union(area, Around(centre, PointerLocate.Reach(locate.Style.Width)));
            foreach (var reaction in l.Reactions)
                area = Union(area, Around(reaction.At, reaction.Size * 0.7));
            if (l.Pill is { } pill)
            {
                var (label, frame) = this.PillFrame(pill.Text, pill.Alpha);
                label.Dispose();
                area = Union(area, frame.Inset(-8, -8));
            }
            return area;
        }

        static CGRect Around(DrawPoint p, double r) => new(p.X - r - 4, p.Y - r - 4, (r + 4) * 2, (r + 4) * 2);

        static CGRect? Union(CGRect? a, CGRect? b) => a is { } x ? (b is { } y ? x.UnionWith(y) : x) : b;

        /// <summary>Where this drawing's shapes start: those before it were kept by earlier tools.</summary>
        int mark;

        public void Mark() => this.mark = this.shapes.Count;

        /// <summary>Takes away what was drawn since <see cref="Mark"/>.</summary>
        public void Discard()
        {
            if (this.mark < this.shapes.Count)
                this.shapes.RemoveRange(this.mark, this.shapes.Count - this.mark);
            this.dragging = null;
            this.NeedsDisplay = true;
        }

        public void Clear()
        {
            this.mark = 0;
            this.shapes.Clear();
            this.held.Clear();
            this.sketch = null;
            this.dragging = null;
            this.measured = null;
            this.NeedsDisplay = true;
        }

        public override void ResetCursorRects()
        {
            if (this.drawing)
                this.AddCursorRect(this.Bounds, NSCursor.CrosshairCursor);
        }

        public override void RightMouseDown(NSEvent theEvent)
        {
            this.dragging = null;
            this.owner.RaiseStop();
        }

        public override void MouseDown(NSEvent theEvent)
        {
            if (this.owner.Pen is not { } pen)
                return;
            NSCursor.CrosshairCursor.Set();
            var at = this.Local(theEvent);
            this.dragging = (pen.Tool, pen.Style, [at, at]);
            // A new measurement takes the last one's place.
            this.measured = null;
            this.NeedsDisplay = true;
            if (pen.Tool == DrawTool.Blur)
                this.owner.FollowBlur();
        }

        public override void MouseDragged(NSEvent theEvent)
        {
            if (this.dragging is not { } drag)
                return;
            var at = this.Local(theEvent);
            if (drag.Tool.IsFreehand())
            {
                if (DrawGeometry.Keeps(drag.Points[^1], at))
                    drag.Points.Add(at);
            }
            else
            {
                var shift = theEvent.ModifierFlags.HasFlag(NSEventModifierMask.ShiftKeyMask);
                drag.Points[1] = DrawGeometry.End(drag.Tool, drag.Points[0], at, shift);
            }
            this.NeedsDisplay = true;
        }

        public override void MouseUp(NSEvent theEvent)
        {
            if (this.dragging is not { } drag)
                return;
            this.dragging = null;
            this.NeedsDisplay = true;
            // A click with anything but the pen draws nothing.
            if (!DrawGeometry.IsShape(drag.Tool, drag.Points[0], drag.Points[^1]))
                return;
            var shape = new DrawShape(drag.Tool, drag.Style, drag.Points);
            // The ruler's measurement stays to be read, but it's never kept: nothing was drawn.
            if (drag.Tool == DrawTool.Ruler)
            {
                this.measured = shape;
                return;
            }
            this.shapes.Add(shape);
            this.owner.RaiseDrawn();
            if (shape.Tool == DrawTool.Blur)
                this.owner.FollowBlur();
        }

        CGPoint LocalPoint(NSEvent e) => this.ConvertPointFromView(e.LocationInWindow, null);

        DrawPoint Local(NSEvent e)
        {
            var p = this.LocalPoint(e);
            return new DrawPoint(p.X, p.Y);
        }

        public override void DrawRect(CGRect dirtyRect)
        {
            using var context = NSGraphicsContext.CurrentContext?.CGContext;
            if (context == null)
                return;
            if (this.drawing)
            {
                context.SetFillColor(new CGColor(0, 0, 0, (nfloat)0.004));
                context.FillRect(this.Bounds);
            }
            // Blurs under everything drawn, so a note over something hidden still reads.
            foreach (var blur in this.Blurs())
                this.DrawBlur(context, blur);
            var step = 0;
            foreach (var shape in this.shapes)
                Draw(context, shape, shape.Tool == DrawTool.Steps ? ++step : 0);
            if (this.dragging is { } drag && drag.Tool is not (DrawTool.Ruler or DrawTool.Blur))
                Draw(context, new DrawShape(drag.Tool, drag.Style, drag.Points), drag.Tool == DrawTool.Steps ? step + 1 : 0);
            foreach (var shape in this.held)
                Draw(context, shape);
            if (this.sketch is { } sketch)
                Draw(context, sketch);
            // The ruler over everything drawn, so what it measures never hides it.
            if (this.measured is { } measured)
                this.Ruler(context, measured);
            if (this.dragging is { Tool: DrawTool.Ruler } measuring)
                this.Ruler(context, new DrawShape(measuring.Tool, measuring.Style, measuring.Points));
            this.DrawLive(context);
        }

        /// <summary>What moves: the spotlight over everything else, the loupe or the laser, then the clicks and the keys.</summary>
        void DrawLive(CGContext context)
        {
            var l = this.live;
            if (l.Pointer is { } p)
            {
                switch (l.Tool)
                {
                    case DrawTool.Spotlight:
                        Spotlight(context, p, l.Style.Width, this.Bounds);
                        break;
                    case DrawTool.Magnifier:
                        Loupe(context, p, l.Style.Lens, l.Loupe, l.Readout);
                        break;
                }
            }
            if (l.Trail.Count > 0 || l.Tool == DrawTool.Laser)
                Laser(context, l.Trail, l.Tool == DrawTool.Laser ? l.Pointer : null, l.Style);
            foreach (var (at, ring) in l.Ripples)
                Ripple(context, at, ring.Radius, ring.Alpha);
            if (l.Pointer is { } centre && l.Locate is { } locate)
                Locate(context, centre, locate.Style.Colour, locate.Rings);
            foreach (var reaction in l.Reactions)
                React(context, reaction.At, reaction.Glyph, reaction.Size, reaction.Alpha);
            if (l.Pill is { } pill)
                this.Pill(context, pill.Text, pill.Alpha);
        }

        /// <summary>An audience's reaction, its emoji centred where it's floated to, at its alpha.</summary>
        static void React(CGContext context, DrawPoint at, string glyph, double size, double alpha)
        {
            using var text = new NSAttributedString(glyph, new NSStringAttributes { Font = NSFont.SystemFontOfSize((nfloat)size) });
            var measured = text.Size;
            context.SaveState();
            context.SetAlpha((nfloat)alpha);
            text.DrawAtPoint(new CGPoint(at.X - measured.Width / 2, at.Y - measured.Height / 2));
            context.RestoreState();
        }

        /// <summary>
        /// Finding the pointer: each ring in the tool's colour on a dark edge (so it reads on a light slide and a dark one),
        /// with a faint wash of the colour inside the widest, so the eye is drawn to it before it lands.
        /// </summary>
        static void Locate(CGContext context, DrawPoint at, Color colour, IReadOnlyList<(double Radius, double Alpha)> rings)
        {
            var (red, green, blue) = ((nfloat)colour.Red, (nfloat)colour.Green, (nfloat)colour.Blue);
            context.SaveState();
            if (rings.Count > 0)
            {
                var (outer, alpha) = rings[0];
                context.SetFillColor(new CGColor(red, green, blue, (nfloat)(0.12 * alpha)));
                context.FillEllipseInRect(new CGRect(at.X - outer, at.Y - outer, outer * 2, outer * 2));
            }
            foreach (var (radius, alpha) in rings)
            {
                var ring = new CGRect(at.X - radius, at.Y - radius, radius * 2, radius * 2);
                context.SetStrokeColor(new CGColor(0, 0, 0, (nfloat)(0.4 * alpha)));
                context.SetLineWidth((nfloat)(PointerLocate.Line + 3));
                context.StrokeEllipseInRect(ring);
                context.SetStrokeColor(new CGColor(red, green, blue, (nfloat)alpha));
                context.SetLineWidth((nfloat)PointerLocate.Line);
                context.StrokeEllipseInRect(ring);
            }
            context.RestoreState();
        }

        /// <summary>The display dimmed but for a soft circle on the pointer: clear inside, fading to the dim at its edge.</summary>
        static void Spotlight(CGContext context, DrawPoint at, double radius, CGRect bounds)
        {
            var dim = (nfloat)PointerTools.SpotlightDim;
            using var space = CGColorSpace.CreateDeviceRGB();
            using var gradient = new CGGradient(space, [0, 0, 0, 0, 0, 0, 0, dim], [0, 1]);
            var centre = new CGPoint(at.X, at.Y);
            context.SaveState();
            context.ClipToRect(bounds);
            // Past its end the dim goes on to the display's edges; inside its start nothing's drawn.
            context.DrawRadialGradient(gradient, centre, (nfloat)(radius * (1 - PointerTools.SpotlightFeather)), centre, (nfloat)radius, CGGradientDrawingOptions.DrawsAfterEndLocation);
            context.RestoreState();
        }

        /// <summary>
        /// The loupe: the screen under it enlarged in a circle of <paramref name="r"/>, with a white rim edged in a dark
        /// hairline (so it reads on a white slide and a black one) and a soft shadow, and the zoom's readout while it shows.
        /// </summary>
        static void Loupe(CGContext context, DrawPoint at, double r, (CGImage Image, CGRect Frame)? picture, (string Text, double Alpha)? readout)
        {
            var circle = new CGRect(at.X - r, at.Y - r, r * 2, r * 2);
            using var shadow = new CGColor(0, 0, 0, (nfloat)0.45);
            context.SaveState();
            context.SetShadow(new CGSize(0, 4), 14, shadow);
            context.SetFillColor(new CGColor((nfloat)0.12, (nfloat)0.12, (nfloat)0.12, 1));
            context.FillEllipseInRect(circle);
            context.RestoreState();
            if (picture is { } p)
            {
                context.SaveState();
                context.AddEllipseInRect(circle);
                context.Clip();
                // The view is flipped and a CGImage draws bottom up: turned over within its frame.
                context.TranslateCTM(p.Frame.X, p.Frame.Bottom);
                context.ScaleCTM(1, -1);
                context.InterpolationQuality = CGInterpolationQuality.High;
                context.DrawImage(new CGRect(0, 0, p.Frame.Width, p.Frame.Height), p.Image);
                context.RestoreState();
            }
            context.SaveState();
            context.SetStrokeColor(new CGColor(0, 0, 0, (nfloat)0.3));
            context.SetLineWidth(1);
            context.StrokeEllipseInRect(circle.Inset((nfloat)(-0.5), (nfloat)(-0.5)));
            context.SetStrokeColor(new CGColor(1, 1, 1, (nfloat)0.95));
            context.SetLineWidth(3);
            context.StrokeEllipseInRect(circle.Inset((nfloat)1.5, (nfloat)1.5));
            context.RestoreState();
            if (readout is { } shown)
                Readout(context, at, r, shown.Text, shown.Alpha);
        }

        /// <summary>The zoom's readout ("2.5×"): white on a dark capsule, inside the loupe just above its bottom edge.</summary>
        static void Readout(CGContext context, DrawPoint at, double r, string text, double alpha)
        {
            var attributes = new NSStringAttributes
            {
                Font = NSFont.MonospacedDigitSystemFontOfSize(13, NSFontWeight.Semibold),
                ForegroundColor = NSColor.White.ColorWithAlphaComponent((nfloat)alpha)
            };
            using var label = new NSAttributedString(text, attributes);
            var size = label.Size;
            var width = (double)size.Width + 16;
            var height = (double)size.Height + 6;
            var frame = new CGRect(at.X - width / 2, at.Y + r - 14 - height, width, height);
            context.SaveState();
            context.SetFillColor(new CGColor(0, 0, 0, (nfloat)(0.7 * alpha)));
            using (var path = CGPath.FromRoundedRect(frame, (nfloat)(height / 2), (nfloat)(height / 2)))
            {
                context.AddPath(path);
                context.FillPath();
            }
            context.RestoreState();
            label.DrawAtPoint(new CGPoint(frame.X + 8, frame.Y + 3));
        }

        /// <summary>The laser: its trail thinning and fading behind it, then the dot itself, glowing in its colour.</summary>
        static void Laser(CGContext context, IReadOnlyList<(DrawPoint Point, double Fade)> trail, DrawPoint? at, DrawStyle style)
        {
            var c = style.Colour;
            var dot = style.Width;
            context.SaveState();
            context.SetLineCap(CGLineCap.Round);
            for (var i = 1; i < trail.Count; i++)
            {
                var (from, _) = trail[i - 1];
                var (to, fade) = trail[i];
                context.SetStrokeColor(new CGColor((nfloat)c.Red, (nfloat)c.Green, (nfloat)c.Blue, (nfloat)(0.8 * fade)));
                context.SetLineWidth((nfloat)(dot * 0.6 * fade + 1));
                context.MoveTo((nfloat)from.X, (nfloat)from.Y);
                context.AddLineToPoint((nfloat)to.X, (nfloat)to.Y);
                context.StrokePath();
            }
            if (at is { } p)
            {
                using var glow = new CGColor((nfloat)c.Red, (nfloat)c.Green, (nfloat)c.Blue, 1);
                context.SetShadow(CGSize.Empty, (nfloat)(dot * 1.2), glow);
                context.SetFillColor(glow);
                context.FillEllipseInRect(new CGRect(p.X - dot / 2, p.Y - dot / 2, dot, dot));
                context.SetShadow(CGSize.Empty, 0, null);
                context.SetFillColor(new CGColor(1, 1, 1, (nfloat)0.85));
                context.FillEllipseInRect(new CGRect(p.X - dot / 6, p.Y - dot / 6, dot / 3, dot / 3));
            }
            context.RestoreState();
        }

        /// <summary>A click's ring: white with a dark edge, so it reads on a light slide and a dark one.</summary>
        static void Ripple(CGContext context, DrawPoint at, double radius, double alpha)
        {
            var ring = new CGRect(at.X - radius, at.Y - radius, radius * 2, radius * 2);
            context.SaveState();
            context.SetStrokeColor(new CGColor(0, 0, 0, (nfloat)(0.35 * alpha)));
            context.SetLineWidth(5);
            context.StrokeEllipseInRect(ring);
            context.SetStrokeColor(new CGColor(1, 1, 1, (nfloat)(0.95 * alpha)));
            context.SetLineWidth(3);
            context.StrokeEllipseInRect(ring);
            context.RestoreState();
        }

        /// <summary>The keys' pill, centred near the bottom of the display: its text and where it goes.</summary>
        (NSAttributedString Label, CGRect Frame) PillFrame(string text, double alpha)
        {
            var attributes = new NSStringAttributes
            {
                Font = NSFont.SystemFontOfSize(26, NSFontWeight.Semibold),
                ForegroundColor = NSColor.White.ColorWithAlphaComponent((nfloat)alpha)
            };
            var label = new NSAttributedString(text, attributes);
            var size = label.Size;
            var width = (double)size.Width + 40;
            var height = (double)size.Height + 18;
            var frame = new CGRect((this.Bounds.Width - width) / 2, this.Bounds.Height - InputEcho.PillBottom - height, width, height);
            return (label, frame);
        }

        void Pill(CGContext context, string text, double alpha)
        {
            var (label, frame) = this.PillFrame(text, alpha);
            using (label)
            {
                context.SaveState();
                context.SetFillColor(new CGColor(0, 0, 0, (nfloat)(0.78 * alpha)));
                using (var path = CGPath.FromRoundedRect(frame, (nfloat)(frame.Height / 2), (nfloat)(frame.Height / 2)))
                {
                    context.AddPath(path);
                    context.FillPath();
                }
                context.RestoreState();
                label.DrawAtPoint(new CGPoint(frame.X + 20, frame.Y + 9));
            }
        }

        /// <summary>
        /// The ruler: its line in the tool's colour with a bar across each end and ticks along it every round number of the
        /// display's pixels, the box the drag spans in a faint dashed line, and the readout just past its end. All with a dark
        /// halo, so it reads on a light slide and a dark one.
        /// </summary>
        void Ruler(CGContext context, DrawShape shape)
        {
            var from = shape.Points[0];
            var to = shape.Points[^1];
            var scale = (double)(this.Window?.BackingScaleFactor ?? 1);
            var reading = ScreenRuler.Measure(from, to, scale);
            var c = shape.Style.Colour;
            using var colour = new CGColor((nfloat)c.Red, (nfloat)c.Green, (nfloat)c.Blue, 1);
            using var faint = new CGColor((nfloat)c.Red, (nfloat)c.Green, (nfloat)c.Blue, (nfloat)0.6);
            using var halo = new CGColor(0, 0, 0, (nfloat)0.5);

            context.SaveState();
            context.SetShadow(CGSize.Empty, 2, halo);
            context.SetLineCap(CGLineCap.Butt);
            if (reading.Width >= 1 && reading.Height >= 1)
            {
                var box = DrawGeometry.Box(from, to);
                context.SetStrokeColor(faint);
                context.SetLineWidth(1);
                context.SetLineDash(0, [4, 3]);
                context.StrokeRect(new CGRect(box.X, box.Y, box.Width, box.Height));
                context.SetLineDash(0, null);
            }
            context.SetStrokeColor(colour);
            context.SetLineWidth((nfloat)shape.Style.Width);
            using (var line = new CGPath())
            {
                line.MoveToPoint((nfloat)from.X, (nfloat)from.Y);
                line.AddLineToPoint((nfloat)to.X, (nfloat)to.Y);
                foreach (var at in (ReadOnlySpan<double>)[0, reading.Points])
                {
                    var a = ScreenRuler.Along(from, to, at, -ScreenRuler.CapLength / 2);
                    var b = ScreenRuler.Along(from, to, at, ScreenRuler.CapLength / 2);
                    line.MoveToPoint((nfloat)a.X, (nfloat)a.Y);
                    line.AddLineToPoint((nfloat)b.X, (nfloat)b.Y);
                }
                context.AddPath(line);
                context.StrokePath();
            }
            context.SetLineWidth(1);
            using (var ticks = new CGPath())
            {
                foreach (var (at, major) in ScreenRuler.Ticks(reading.Points, scale))
                {
                    var a = ScreenRuler.Along(from, to, at, 0);
                    var b = ScreenRuler.Along(from, to, at, major ? ScreenRuler.MajorTickLength : ScreenRuler.TickLength);
                    ticks.MoveToPoint((nfloat)a.X, (nfloat)a.Y);
                    ticks.AddLineToPoint((nfloat)b.X, (nfloat)b.Y);
                }
                context.AddPath(ticks);
                context.StrokePath();
            }
            context.RestoreState();
            this.RulerReadout(context, from, to, reading);
        }

        /// <summary>The ruler's readout: the distance over the box and the angle, white on a dark rounded box past the line's end.</summary>
        void RulerReadout(CGContext context, DrawPoint from, DrawPoint to, RulerReading reading)
        {
            var (distance, detail) = ScreenRuler.Label(reading, "pt");
            using var top = new NSAttributedString(distance, new NSStringAttributes
            {
                Font = NSFont.MonospacedDigitSystemFontOfSize(15, NSFontWeight.Semibold),
                ForegroundColor = NSColor.White
            });
            using var bottom = new NSAttributedString(detail, new NSStringAttributes
            {
                Font = NSFont.MonospacedDigitSystemFontOfSize(11, NSFontWeight.Regular),
                ForegroundColor = NSColor.White.ColorWithAlphaComponent((nfloat)0.8)
            });
            var width = Math.Max((double)top.Size.Width, (double)bottom.Size.Width) + 20;
            var height = (double)top.Size.Height + (double)bottom.Size.Height + 12;
            var at = ScreenRuler.LabelAt(from, to, width, height, this.Bounds.Width, this.Bounds.Height);
            var frame = new CGRect(at.X, at.Y, width, height);
            context.SaveState();
            context.SetFillColor(new CGColor(0, 0, 0, (nfloat)0.78));
            using (var path = CGPath.FromRoundedRect(frame, 8, 8))
            {
                context.AddPath(path);
                context.FillPath();
            }
            context.RestoreState();
            top.DrawAtPoint(new CGPoint(frame.X + 10, frame.Y + 6));
            bottom.DrawAtPoint(new CGPoint(frame.X + 10, frame.Y + 6 + top.Size.Height));
        }

        /// <summary>The highlighter's stroke: one path in its see-through colour, so where it crosses itself is no darker.</summary>
        static void Highlight(CGContext context, DrawShape shape)
        {
            var c = shape.Style.Colour;
            var width = (nfloat)shape.Style.Width;
            var from = shape.Points[0];
            context.SaveState();
            using var ink = new CGColor((nfloat)c.Red, (nfloat)c.Green, (nfloat)c.Blue, (nfloat)DrawMarks.HighlighterAlpha);
            context.SetStrokeColor(ink);
            context.SetFillColor(ink);
            context.SetLineWidth(width);
            context.SetLineCap(CGLineCap.Round);
            context.SetLineJoin(CGLineJoin.Round);
            if (shape.Points.All(p => p == from))
            {
                context.FillEllipseInRect(new CGRect(from.X - width / 2, from.Y - width / 2, width, width));
            }
            else
            {
                using var path = new CGPath();
                path.MoveToPoint((nfloat)from.X, (nfloat)from.Y);
                foreach (var p in shape.Points.Skip(1))
                    path.AddLineToPoint((nfloat)p.X, (nfloat)p.Y);
                context.AddPath(path);
                context.StrokePath();
            }
            context.RestoreState();
        }

        /// <summary>A numbered badge: a disc in the tool's colour, ringed in white with a soft shadow, its number in black or white.</summary>
        static void Badge(CGContext context, DrawPoint at, DrawStyle style, int number)
        {
            var c = style.Colour;
            var r = style.Width;
            var disc = new CGRect(at.X - r, at.Y - r, r * 2, r * 2);
            context.SaveState();
            using (var shadow = new CGColor(0, 0, 0, (nfloat)0.4))
                context.SetShadow(new CGSize(0, 2), 5, shadow);
            context.SetFillColor(new CGColor((nfloat)c.Red, (nfloat)c.Green, (nfloat)c.Blue, 1));
            context.FillEllipseInRect(disc);
            context.SetShadow(CGSize.Empty, 0, null);
            context.SetStrokeColor(new CGColor(1, 1, 1, (nfloat)0.95));
            context.SetLineWidth((nfloat)Math.Max(2, r / 8));
            context.StrokeEllipseInRect(disc.Inset((nfloat)(r / 16), (nfloat)(r / 16)));
            context.RestoreState();
            var dark = DrawMarks.DarkInk(c);
            var attributes = new NSStringAttributes
            {
                Font = NSFont.MonospacedDigitSystemFontOfSize((nfloat)(r * (number > 9 ? 0.95 : 1.15)), NSFontWeight.Bold),
                ForegroundColor = dark ? NSColor.Black : NSColor.White
            };
            using var label = new NSAttributedString(Math.Max(1, number).ToString(System.Globalization.CultureInfo.InvariantCulture), attributes);
            var size = label.Size;
            label.DrawAtPoint(new CGPoint(at.X - size.Width / 2, at.Y - size.Height / 2));
        }

        /// <summary>
        /// The text tool's words on a rounded label in its colour, centred where it was put, a line at each new line, in
        /// black or white as reads best on the colour, with a soft shadow so the label stands off the slide.
        /// </summary>
        static void Label(CGContext context, DrawPoint at, DrawStyle style)
        {
            var lines = DrawMarks.Lines(style.Text);
            if (lines.Count == 0)
                return;
            var c = style.Colour;
            var attributes = new NSStringAttributes
            {
                Font = NSFont.SystemFontOfSize((nfloat)style.Width, NSFontWeight.Bold),
                ForegroundColor = DrawMarks.DarkInk(c) ? NSColor.Black : NSColor.White
            };
            var labels = lines.Select(line => new NSAttributedString(line.Length == 0 ? " " : line, attributes)).ToList();
            var width = labels.Max(l => (double)l.Size.Width);
            var lineHeight = labels.Max(l => (double)l.Size.Height);
            var (padAcross, padDown) = DrawMarks.LabelPadding(style.Width);
            var box = new CGRect(at.X - width / 2 - padAcross, at.Y - lineHeight * labels.Count / 2 - padDown, width + padAcross * 2, lineHeight * labels.Count + padDown * 2);
            context.SaveState();
            using (var shadow = new CGColor(0, 0, 0, (nfloat)0.4))
                context.SetShadow(new CGSize(0, 2), 8, shadow);
            context.SetFillColor(new CGColor((nfloat)c.Red, (nfloat)c.Green, (nfloat)c.Blue, 1));
            var corner = (nfloat)Math.Min(style.Width * 0.4, box.Height / 2);
            using (var path = CGPath.FromRoundedRect(box, corner, corner))
            {
                context.AddPath(path);
                context.FillPath();
            }
            context.RestoreState();
            for (var i = 0; i < labels.Count; i++)
            {
                var line = labels[i];
                line.DrawAtPoint(new CGPoint(at.X - line.Size.Width / 2, box.Y + padDown + lineHeight * i));
                line.Dispose();
            }
        }

        /// <summary>Each blur's picture of what's under it, pixelated, by the shape (kept by reference, as shapes may be alike).</summary>
        readonly Dictionary<DrawShape, CGImage> blurred = new(ReferenceEqualityComparer.Instance);

        /// <summary>The blurs on this display: those drawn, and the one being dragged out.</summary>
        IEnumerable<DrawShape> Blurs()
        {
            foreach (var shape in this.shapes.Where(s => s.Tool == DrawTool.Blur))
                yield return shape;
            if (this.dragging is { Tool: DrawTool.Blur } drag)
                yield return this.draggedBlur is { } shown && ReferenceEquals(shown.Points, drag.Points) ? shown : this.draggedBlur = new DrawShape(drag.Tool, drag.Style, drag.Points);
        }

        /// <summary>The blur being dragged out, as one shape for as long as the drag lasts, so its picture is kept between ticks.</summary>
        DrawShape? draggedBlur;

        /// <summary>A blur is on this display, or being dragged out.</summary>
        public bool HasBlur => this.dragging is { Tool: DrawTool.Blur } || this.shapes.Any(s => s.Tool == DrawTool.Blur);

        /// <summary>
        /// A new picture for each blur, from the windows below this panel (so never the blur itself), at the screen's own
        /// points, shrunk to <see cref="DrawMarks.Blocks"/> so each block is the average of what's under it; and the pictures
        /// of blurs gone let go of.
        /// </summary>
        public void RefreshBlurs(DrawPanel panel)
        {
            var blurs = this.ForgetBlurs();
            var main = NSScreen.Screens[0].Frame;
            var frame = panel.Frame;
            foreach (var blur in blurs.Where(b => DrawGeometry.Distance(b.Points[0], b.Points[^1]) >= DrawGeometry.MinDrag))
            {
                var box = DrawGeometry.Box(blur.Points[0], blur.Points[^1]);
                var area = new CGRect(frame.X + box.X, main.Height - frame.Bottom + box.Y, box.Width, box.Height);
                var handle = CGWindowListCreateImage(area, BelowWindow, (uint)panel.WindowNumber, NominalResolution);
                if (handle == IntPtr.Zero)
                    continue;
                using var full = Runtime.GetINativeObject<CGImage>(handle, true)!;
                var (across, down) = DrawMarks.Blocks(box.Width, box.Height, blur.Style.Width);
                using var space = CGColorSpace.CreateDeviceRGB();
                using var small = new CGBitmapContext(null, across, down, 8, across * 4, space, CGImageAlphaInfo.PremultipliedLast);
                small.InterpolationQuality = CGInterpolationQuality.High;
                small.DrawImage(new CGRect(0, 0, across, down), full);
                if (small.ToImage() is not { } picture)
                    continue;
                if (this.blurred.Remove(blur, out var old))
                    old.Dispose();
                this.blurred[blur] = picture;
                this.SetNeedsDisplayInRect(new CGRect(box.X - 2, box.Y - 2, box.Width + 4, box.Height + 4));
            }
        }

        /// <summary>Lets go of the pictures of blurs that are gone (cleared, discarded); the blurs still here.</summary>
        public List<DrawShape> ForgetBlurs()
        {
            var blurs = this.Blurs().ToList();
            foreach (var gone in this.blurred.Keys.Where(k => !blurs.Any(b => ReferenceEquals(b, k))).ToList())
            {
                this.blurred[gone].Dispose();
                this.blurred.Remove(gone);
            }
            return blurs;
        }

        /// <summary>A blur: its pixelated picture, blocks left square, or a grey veil until its first picture comes.</summary>
        void DrawBlur(CGContext context, DrawShape blur)
        {
            var box = DrawGeometry.Box(blur.Points[0], blur.Points[^1]);
            var rect = new CGRect(box.X, box.Y, box.Width, box.Height);
            context.SaveState();
            if (this.blurred.TryGetValue(blur, out var picture))
            {
                // The view is flipped and a CGImage draws bottom up: turned over within its box.
                context.TranslateCTM(rect.X, rect.Bottom);
                context.ScaleCTM(1, -1);
                context.InterpolationQuality = CGInterpolationQuality.None;
                context.DrawImage(new CGRect(0, 0, rect.Width, rect.Height), picture);
            }
            else
            {
                context.SetFillColor(new CGColor((nfloat)0.5, (nfloat)0.5, (nfloat)0.5, (nfloat)0.85));
                context.FillRect(rect);
            }
            context.RestoreState();
        }

        /// <summary>One shape, with a soft shadow under it so it reads on a light slide and a dark one.</summary>
        static void Draw(CGContext context, DrawShape shape, int number = 0)
        {
            var points = shape.Points;
            if (points.Count == 0 || shape.Tool == DrawTool.Blur)
                return;
            if (shape.Tool == DrawTool.Highlighter)
            {
                Highlight(context, shape);
                return;
            }
            if (shape.Tool == DrawTool.Steps)
            {
                Badge(context, points[^1], shape.Style, number);
                return;
            }
            if (shape.Tool == DrawTool.Text)
            {
                Label(context, points[^1], shape.Style);
                return;
            }
            var width = (nfloat)shape.Style.Width;
            using var colour = new CGColor((nfloat)shape.Style.Colour.Red, (nfloat)shape.Style.Colour.Green, (nfloat)shape.Style.Colour.Blue, (nfloat)shape.Style.Colour.Alpha);
            using var shadow = new CGColor(0, 0, 0, (nfloat)0.35);

            context.SaveState();
            context.SetShadow(new CGSize(0, 1), 3, shadow);
            context.SetStrokeColor(colour);
            context.SetFillColor(colour);
            context.SetLineWidth(width);
            context.SetLineCap(CGLineCap.Round);
            context.SetLineJoin(CGLineJoin.Round);

            var from = points[0];
            var to = points[^1];
            switch (shape.Tool)
            {
                case DrawTool.Pen when points.Count == 1 || points.All(p => p == from):
                    // A click: a dot the line's width across.
                    context.FillEllipseInRect(new CGRect(from.X - width / 2, from.Y - width / 2, width, width));
                    break;
                case DrawTool.Pen:
                    using (var path = new CGPath())
                    {
                        path.MoveToPoint((nfloat)from.X, (nfloat)from.Y);
                        foreach (var p in points.Skip(1))
                            path.AddLineToPoint((nfloat)p.X, (nfloat)p.Y);
                        context.AddPath(path);
                        context.StrokePath();
                    }
                    break;
                case DrawTool.Arrow:
                    if (DrawGeometry.Distance(from, to) < 1)
                        break;
                    var (left, right, end) = DrawGeometry.ArrowHead(from, to, shape.Style.Width);
                    using (var path = new CGPath())
                    {
                        path.MoveToPoint((nfloat)from.X, (nfloat)from.Y);
                        path.AddLineToPoint((nfloat)end.X, (nfloat)end.Y);
                        context.AddPath(path);
                        context.StrokePath();
                    }
                    using (var head = new CGPath())
                    {
                        head.MoveToPoint((nfloat)to.X, (nfloat)to.Y);
                        head.AddLineToPoint((nfloat)left.X, (nfloat)left.Y);
                        head.AddLineToPoint((nfloat)right.X, (nfloat)right.Y);
                        head.CloseSubpath();
                        context.AddPath(head);
                        context.DrawPath(CGPathDrawingMode.FillStroke);
                    }
                    break;
                case DrawTool.Circle:
                    var oval = DrawGeometry.Box(from, to);
                    context.StrokeEllipseInRect(new CGRect(oval.X, oval.Y, oval.Width, oval.Height));
                    break;
                case DrawTool.Rectangle:
                    var box = DrawGeometry.Box(from, to);
                    context.StrokeRect(new CGRect(box.X, box.Y, box.Width, box.Height));
                    break;
            }
            context.RestoreState();
        }
    }
}
