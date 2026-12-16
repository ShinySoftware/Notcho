using System.Runtime.InteropServices;
using AppKit;
using CoreAnimation;
using CoreGraphics;
using Foundation;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// The screen's decorations on a Mac: a borderless, click-through window for each decorated edge of each display, only
/// as deep as its pieces, holding a layer per piece whose picture is shared by every piece alike (a hundred red bulbs,
/// one picture). What falls is a layer per piece (at most <see cref="DecorFall.MaxCount"/> on a display) in a window
/// behind every app window.
/// </summary>
/// <remarks>
/// <para>
/// Nothing is animated by Core Animation: a running animation (an emitter's particles, a repeating opacity) has the
/// window server composite at the display's full rate, 60 or 120 times a second, whatever frame rate it's asked for, and
/// that cost more than everything else the decorations do. Instead a timer sets the layers' opacities (only as often
/// as the scene's <see cref="DecorScene.StripInterval"/>: a chase at each step, a twinkle eight times a second, a
/// steady string never) and the falling pieces' places (<see cref="FallFrames"/> times a second), with implicit
/// animations off, so the window server redraws a few small places a few times a second. A window that can't be seen
/// (covered, a display asleep, the screen locked) isn't touched, and with none to touch the timers stop.
/// </para>
/// <para>
/// The edges sit on the desktop, behind the windows, or always on top on the floating level, under the menu bar, the
/// notch and the Dock; on every Space but never over a full screen app (no <c>FullScreenAuxiliary</c>). Laid out again
/// when displays change. Holds still for Reduce Motion and Low Power Mode (<see cref="PrefersStill"/>).
/// </para>
/// </remarks>
[Singleton]
sealed class MacScreenDecor : IScreenDecor
{
    const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    /// <summary>kCGDesktopIconWindowLevelKey: the level Finder draws the desktop's icons at.</summary>
    const int DesktopIconWindowLevelKey = 18;
    /// <summary>How many times a second falling pieces move: smooth enough for snow, a sixth of a fast display's rate.</summary>
    const double FallFrames = 20;
    /// <summary>Opacity is set in steps this fine, so a twinkle too slow to see change between ticks isn't redrawn.</summary>
    const float OpacitySteps = 32;

    readonly List<Strip> strips = [];
    readonly List<Faller> falls = [];
    readonly Dictionary<DecorImage, CGImage> images = new(ReferenceEqualityComparer.Instance);
    readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    DecorScene? scene;
    NSTimer? stripTimer;
    NSTimer? fallTimer;
    NSObject? screensObserver;
    NSObject? motionObserver;
    NSObject? powerObserver;

    [DllImport(CoreGraphicsLib)]
    static extern int CGWindowLevelForKey(int key);

    public bool CanFall => true;

    /// <summary>Every screen, the one with the menu bar first, by the notch's ids.</summary>
    public IReadOnlyList<DecorDisplay> Displays
    {
        get
        {
            IReadOnlyList<DecorDisplay> found = [];
            void List()
            {
                var screens = NSScreen.Screens;
                var ids = MacPlateWindows.DisplayIds(screens);
                found = screens.Select((s, i) => new DecorDisplay(ids[i], s.LocalizedName, i == 0)).ToList();
            }
            // Settings asks on the main thread; AppKit's screens are read only there.
            if (NSThread.IsMain)
                List();
            else
                NSApplication.SharedApplication.InvokeOnMainThread(List);
            return found;
        }
    }

    /// <summary>The screens a scene goes on: those it picked that are connected, or the main one.</summary>
    static IReadOnlyList<NSScreen> ScreensFor(DecorScene? scene)
    {
        var screens = NSScreen.Screens;
        if (scene == null)
            return screens.Take(1).ToList();
        var ids = MacPlateWindows.DisplayIds(screens);
        var indexes = Enumerable.Range(0, screens.Length).ToList();
        return scene.On(indexes, i => ids[i], i => i == 0).Select(i => screens[i]).ToList();
    }

    public bool PrefersStill => NSWorkspace.SharedWorkspace.AccessibilityDisplayShouldReduceMotion || NSProcessInfo.ProcessInfo.LowPowerModeEnabled;

    event EventHandler? prefersStillChanged;

    public event EventHandler? PrefersStillChanged
    {
        add
        {
            this.prefersStillChanged += value;
            this.WatchMotion();
        }
        remove => this.prefersStillChanged -= value;
    }

    /// <summary>Reduce Motion and Low Power Mode, heard once anyone asks to be told.</summary>
    void WatchMotion() => OnMain(() =>
    {
        this.motionObserver ??= NSWorkspace.SharedWorkspace.NotificationCenter.AddObserver(new NSString("NSWorkspaceAccessibilityDisplayOptionsDidChangeNotification"), _ => this.prefersStillChanged?.Invoke(this, EventArgs.Empty));
        this.powerObserver ??= NSNotificationCenter.DefaultCenter.AddObserver(NSProcessInfo.PowerStateDidChangeNotification, _ => this.prefersStillChanged?.Invoke(this, EventArgs.Empty));
    });

    public void Show(DecorScene scene) => OnMain(() =>
    {
        this.scene = scene;
        this.screensObserver ??= NSNotificationCenter.DefaultCenter.AddObserver(NSApplication.DidChangeScreenParametersNotification, _ =>
        {
            if (this.scene is { } current)
                this.Layout(current);
        });
        this.Layout(scene);
    });

    public void Hide() => OnMain(() =>
    {
        this.scene = null;
        if (this.screensObserver is { } observer)
            NSNotificationCenter.DefaultCenter.RemoveObserver(observer);
        this.screensObserver = null;
        this.Clear();
    });

    double Seconds => this.clock.Elapsed.TotalSeconds;

    /// <summary>
    /// Made again from nothing: a change of scene is rare (a setting, the day), and making its few windows and layers
    /// costs less than working out what of the last one could stay. The pictures are painted again only if they're new.
    /// </summary>
    void Layout(DecorScene scene)
    {
        var kept = new HashSet<DecorImage>(ReferenceEqualityComparer.Instance);
        this.Clear(keepImages: true);
        var screens = ScreensFor(scene);
        var now = this.Seconds;
        foreach (var screen in screens)
        {
            var area = screen.VisibleFrame;
            var scale = screen.BackingScaleFactor;
            foreach (var strip in DecorLayout.Strips(scene, area.Width, area.Height))
            {
                // AppKit counts up from the bottom; the layout counts down from the area's top.
                var frame = new CGRect(area.X + strip.Frame.X, area.Bottom - strip.Frame.Y - strip.Frame.Height, strip.Frame.Width, strip.Frame.Height);
                var window = MakeWindow(frame, scene.OverWindows ? NSWindowLevel.Floating : DesktopLevel, scene.InShares);
                var root = window.ContentView!.Layer!;
                var blinking = new List<(CALayer Layer, DecorBlink Blink)>();
                foreach (var piece in strip.Pieces)
                {
                    var layer = this.Layer(piece, strip.Frame.Height, scale, kept, now);
                    root.AddSublayer(layer);
                    if (piece.Blink.Kind != DecorBlinkKind.Steady)
                        blinking.Add((layer, piece.Blink));
                }
                window.OrderFrontRegardless();
                this.strips.Add(new Strip(window, blinking, this.Watch(window)));
            }
            if (scene.Fall is { } fall)
                this.falls.Add(this.Fall(screen, fall, DesktopLevel, scene.InShares, this.images, kept, now, ends: null));
        }
        // Pictures the new scene doesn't use are let go of.
        foreach (var gone in this.images.Keys.Where(i => !kept.Contains(i)).ToList())
        {
            this.images[gone].Dispose();
            this.images.Remove(gone);
        }
        this.Schedule();
    }

    static NSWindowLevel DesktopLevel => (NSWindowLevel)(CGWindowLevelForKey(DesktopIconWindowLevelKey) + 1);

    /// <summary>A piece's layer, its picture shared. The layout counts down from the strip's top; a layer counts up from its bottom.</summary>
    CALayer Layer(DecorPiece piece, double stripHeight, nfloat scale, HashSet<DecorImage> kept, double now)
    {
        var image = piece.Image(scale);
        kept.Add(image);
        return new CALayer
        {
            Frame = new CGRect(piece.X, stripHeight - piece.Y - piece.Height, piece.Width, piece.Height),
            Contents = this.Picture(image, this.images),
            ContentsScale = scale,
            ContentsGravity = CALayer.GravityResize,
            Opacity = Stepped(piece.Blink.OpacityAt(now))
        };
    }

    static float Stepped(double opacity) => MathF.Round((float)opacity * OpacitySteps) / OpacitySteps;

    /// <summary>
    /// Pieces falling over the whole display, a layer each, its picture shared with the others of its kind; placed by
    /// the clock on each tick, so nothing is kept but the layers.
    /// </summary>
    Faller Fall(NSScreen screen, DecorFall fall, NSWindowLevel level, bool inShares, Dictionary<DecorImage, CGImage> pictures, HashSet<DecorImage> kept, double started, double? ends)
    {
        var window = MakeWindow(screen.Frame, level, inShares);
        var root = window.ContentView!.Layer!;
        var size = screen.Frame.Size;
        var scale = screen.BackingScaleFactor;
        var layers = Enumerable.Range(0, fall.CountFor(size.Width, size.Height)).Select(i =>
        {
            var sprite = fall.Flakes[i % fall.Flakes.Count];
            var image = sprite.Image(scale, DecorEdge.Top);
            kept.Add(image);
            var layer = new CALayer
            {
                Frame = new CGRect(0, -sprite.Height * 2, sprite.Width, sprite.Height),
                Contents = this.Picture(image, pictures),
                ContentsScale = scale,
                ContentsGravity = CALayer.GravityResize
            };
            root.AddSublayer(layer);
            return layer;
        }).ToList();
        window.OrderFrontRegardless();
        var faller = new Faller(window, layers, fall, size, started, ends, this.Watch(window));
        Place(faller, this.Seconds);
        return faller;
    }

    /// <summary>Every piece where the clock puts it; a burst's that has fallen is hidden.</summary>
    static void Place(Faller faller, double now)
    {
        var seconds = now - faller.Started;
        for (var i = 0; i < faller.Layers.Count; i++)
        {
            var at = faller.Fall.At(i, seconds, faller.Size.Width, faller.Size.Height);
            var layer = faller.Layers[i];
            var bounds = layer.Bounds;
            layer.Hidden = at.Opacity <= 0;
            // Counted down from the top in the fall, up from the bottom in the layer.
            layer.Position = new CGPoint(at.X + bounds.Width / 2, faller.Size.Height - at.Y - bounds.Height / 2);
        }
    }

    public void Burst(DecorFall burst) => OnMain(() =>
    {
        var screens = ScreensFor(this.scene);
        var now = this.Seconds;
        foreach (var screen in screens)
        {
            // Over the windows, under the menu bar and the notch, for as long as it takes to fall; its own pictures,
            // let go of with it.
            var pictures = new Dictionary<DecorImage, CGImage>(ReferenceEqualityComparer.Instance);
            var faller = this.Fall(screen, burst with { Once = true }, NSWindowLevel.Floating, this.scene?.InShares ?? false, pictures, [], now,
                ends: now + burst.Lasts(screen.Frame.Height).TotalSeconds);
            faller.Pictures = pictures;
            this.falls.Add(faller);
        }
        this.Schedule();
    });

    /// <summary>Tells the decorations when a window is covered or uncovered, so the timers run only while there's something to see.</summary>
    NSObject Watch(NSWindow window)
        => NSNotificationCenter.DefaultCenter.AddObserver(new NSString("NSWindowDidChangeOcclusionStateNotification"), _ => this.Schedule(), window);

    static bool Seen(NSWindow window) => window.OcclusionState.HasFlag(NSWindowOcclusionState.Visible);

    /// <summary>Starts or stops each timer by whether it has anything to change that can be seen.</summary>
    void Schedule()
    {
        var blinks = this.strips.Any(s => s.Blinking.Count > 0 && Seen(s.Window));
        var interval = this.scene?.StripInterval(64);
        if (blinks && interval is { } every)
        {
            if (this.stripTimer == null || Math.Abs(this.stripTimer.TimeInterval - every.TotalSeconds) > 0.001)
            {
                this.stripTimer?.Invalidate();
                this.stripTimer = Repeating(every.TotalSeconds, this.Blink);
            }
        }
        else
        {
            this.stripTimer?.Invalidate();
            this.stripTimer = null;
        }

        var falling = this.falls.Any(f => f.Ends != null || Seen(f.Window));
        if (falling)
        {
            this.fallTimer ??= Repeating(1 / FallFrames, this.Drop);
        }
        else
        {
            this.fallTimer?.Invalidate();
            this.fallTimer = null;
        }
    }

    static NSTimer Repeating(double seconds, Action tick)
    {
        var timer = NSTimer.CreateRepeatingScheduledTimer(seconds, _ => tick());
        // Let the system fire it alongside others, so it wakes nothing on its own.
        timer.Tolerance = seconds * 0.2;
        NSRunLoop.Current.AddTimer(timer, NSRunLoopMode.Common);
        return timer;
    }

    /// <summary>The blinking pieces' opacities, on the strips that can be seen, set only where they've changed.</summary>
    void Blink()
    {
        var now = this.Seconds;
        CATransaction.Begin();
        CATransaction.DisableActions = true;
        foreach (var strip in this.strips.Where(s => s.Blinking.Count > 0 && Seen(s.Window)))
        {
            foreach (var (layer, blink) in strip.Blinking)
            {
                var opacity = Stepped(blink.OpacityAt(now));
                if (layer.Opacity != opacity)
                    layer.Opacity = opacity;
            }
        }
        CATransaction.Commit();
    }

    /// <summary>The falling pieces moved, where they can be seen; a burst that's done is taken away.</summary>
    void Drop()
    {
        var now = this.Seconds;
        CATransaction.Begin();
        CATransaction.DisableActions = true;
        foreach (var faller in this.falls.Where(f => f.Ends != null || Seen(f.Window)))
            Place(faller, now);
        CATransaction.Commit();
        var done = this.falls.Where(f => f.Ends is { } ends && now > ends).ToList();
        foreach (var faller in done)
        {
            this.falls.Remove(faller);
            faller.Dispose();
        }
        if (done.Count > 0)
            this.Schedule();
    }

    /// <summary>One edge of one display: its window, the pieces in it that blink, and its occlusion observer.</summary>
    sealed record Strip(NSWindow Window, List<(CALayer Layer, DecorBlink Blink)> Blinking, NSObject Observer) : IDisposable
    {
        public void Dispose()
        {
            NSNotificationCenter.DefaultCenter.RemoveObserver(this.Observer);
            Close(this.Window);
        }
    }

    /// <summary>What falls on one display: its window, a layer a piece, and, for a burst, when it's done and its own pictures.</summary>
    sealed record Faller(NSWindow Window, List<CALayer> Layers, DecorFall Fall, CGSize Size, double Started, double? Ends, NSObject Observer) : IDisposable
    {
        public Dictionary<DecorImage, CGImage>? Pictures { get; set; }

        public void Dispose()
        {
            NSNotificationCenter.DefaultCenter.RemoveObserver(this.Observer);
            Close(this.Window);
            foreach (var picture in this.Pictures?.Values ?? Enumerable.Empty<CGImage>())
                picture.Dispose();
        }
    }

    /// <summary>A picture made once from the painted pixels, which are already in the order Core Graphics takes.</summary>
    CGImage Picture(DecorImage image, Dictionary<DecorImage, CGImage> pictures)
    {
        if (pictures.TryGetValue(image, out var made))
            return made;
        var bytes = MemoryMarshal.AsBytes(image.Pixels.AsSpan()).ToArray();
        using var provider = new CGDataProvider(bytes);
        using var space = CGColorSpace.CreateSrgb();
        made = new CGImage(image.Width, image.Height, 8, 32, image.Width * 4, space,
            CGBitmapFlags.ByteOrder32Little | (CGBitmapFlags)CGImageAlphaInfo.PremultipliedFirst, provider, null, false, CGColorRenderingIntent.Default);
        pictures[image] = made;
        return made;
    }

    static NSWindow MakeWindow(CGRect frame, NSWindowLevel level, bool inShares)
    {
        var window = new NSWindow(frame, NSWindowStyle.Borderless, NSBackingStore.Buffered, false)
        {
            IsOpaque = false,
            BackgroundColor = NSColor.Clear,
            HasShadow = false,
            Level = level,
            IgnoresMouseEvents = true,
            SharingType = inShares ? NSWindowSharingType.ReadOnly : NSWindowSharingType.None,
            // Every Space, but never over a full screen app: that's the one place they'd be in the way.
            CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.Stationary | NSWindowCollectionBehavior.IgnoresCycle
        };
        window.ReleaseWhenClosed(false);
        window.SetFrame(frame, false);
        window.ContentView = new NSView(new CGRect(CGPoint.Empty, frame.Size)) { WantsLayer = true };
        return window;
    }

    void Clear(bool keepImages = false)
    {
        this.stripTimer?.Invalidate();
        this.stripTimer = null;
        foreach (var strip in this.strips)
            strip.Dispose();
        this.strips.Clear();
        // A burst carries on falling through a change of scene; it goes when it's done.
        var scenery = this.falls.Where(f => f.Ends == null).ToList();
        foreach (var faller in scenery)
        {
            this.falls.Remove(faller);
            faller.Dispose();
        }
        if (this.falls.Count == 0)
        {
            this.fallTimer?.Invalidate();
            this.fallTimer = null;
        }
        if (!keepImages)
        {
            foreach (var image in this.images.Values)
                image.Dispose();
            this.images.Clear();
        }
    }

    /// <summary>Closed and let go, not just hidden.</summary>
    static void Close(NSWindow window)
    {
        window.OrderOut(null);
        window.Close();
        window.Dispose();
    }

    static void OnMain(Action action)
    {
        if (NSThread.IsMain)
            action();
        else
            NSApplication.SharedApplication.BeginInvokeOnMainThread(action);
    }
}
