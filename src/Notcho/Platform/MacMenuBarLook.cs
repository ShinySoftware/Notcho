using System.Runtime.InteropServices;
using AppKit;
using CoreAnimation;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
using Shiny;
using Notcho.Platform;
using static Notcho.MacOS.MacAx;

namespace Notcho.MacOS;

/// <summary>
/// Colours behind the menu bar on macOS 27: a borderless, click-through window per display at the menu bar's own level,
/// which macOS draws the menu bar's text and items over (one level lower and the menu bar's backdrop covers it; one
/// higher and it covers the text). Each window holds the look's pieces: a shadow, the colour or gradient (layers) or
/// macOS's glass (an <see cref="NSGlassEffectView"/> per piece), and a border over them. The shadow falls past the menu
/// bar's bottom edge, which is why the window is taller than the menu bar.
/// </summary>
/// <remarks>
/// The windows join every Space but aren't full-screen auxiliaries, so a full-screen app's Space has none, as it has no
/// menu bar to colour. A display whose menu bar hides itself has none either. The menu bar's text colour is read from a
/// status item of Notcho's (its effective appearance is the menu bar's), which is all that says whether macOS draws the
/// text light or dark: it decides from the wallpaper, and nothing drawn behind the menu bar changes it.
/// <para>
/// Clear covers the menu bar's backdrop with the wallpaper's strip under it: a capture of the desktop picture's windows
/// alone when Screen Recording is allowed (so a moving or changing wallpaper is right), otherwise the wallpaper's file,
/// laid out as macOS lays it out. It's taken again as the Space or the wallpaper changes and on the text check.
/// </para>
/// <para>
/// The fitted shape measures the front app's menus and the status items through Accessibility (<see cref="MacAx"/>), again
/// when the front app changes and every couple of seconds for the items, and draws again only when they've moved.
/// </para>
/// </remarks>
[Singleton]
sealed class MacMenuBarLook : IMenuBarLook, IDisposable
{
    /// <summary>Room below the menu bar for the shadow.</summary>
    const double ShadowRoom = 14;
    /// <summary>A pill's inset from the display's edges and from the menu bar's top and bottom.</summary>
    const double SideInset = 6;
    const double EdgeInset = 3;
    /// <summary>The gap a split leaves either side of the camera notch.</summary>
    const double NotchGap = 8;
    /// <summary>Room a fitted pill leaves either side of what it holds.</summary>
    const double FitPadding = 12;
    /// <summary>Notcho's own hidden divider is as wide as the room it hides: only its arrow, at its right end, counts.</summary>
    const double ArrowWidth = 26;
    const double BorderWidth = 1;
    const string ProbeName = "NotchoMenuBarLookProbe";
    static readonly TimeSpan TextCheck = TimeSpan.FromSeconds(3);
    static readonly TimeSpan FitCheck = TimeSpan.FromSeconds(2);

    const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    /// <summary>kCGDesktopWindowLevelKey and kCGDesktopIconWindowLevelKey: the wallpaper is drawn below the desktop's icons.</summary>
    const int DesktopLevelKey = 2;
    const int DesktopIconLevelKey = 18;

    [DllImport(CoreGraphicsLib)]
    static extern int CGWindowLevelForKey(int key);

    [DllImport(CoreGraphicsLib)]
    static extern IntPtr CGWindowListCopyWindowInfo(uint option, uint relativeToWindow);

    // Deprecated since macOS 14 and still there: ScreenCaptureKit's screenshot is asynchronous and slow for a strip.
    [DllImport(CoreGraphicsLib)]
    static extern IntPtr CGWindowListCreateImageFromArray(CGRect bounds, IntPtr windowArray, uint imageOption);

    [DllImport(CoreGraphicsLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool CGPreflightScreenCaptureAccess();

    [DllImport(CoreFoundationLib)]
    static extern IntPtr CFArrayCreate(IntPtr allocator, IntPtr[] values, nint count, IntPtr callbacks);

    [DllImport(CoreFoundationLib)]
    static extern void CFRelease(IntPtr handle);

    static readonly NSString NumberKey = new("kCGWindowNumber");
    static readonly NSString LayerKey = new("kCGWindowLayer");
    // NSWorkspaceDesktopImageScalingKey and NSWorkspaceDesktopImageAllowClippingKey: their values are their names.
    static readonly NSString ScalingKey = new("NSWorkspaceDesktopImageScalingKey");
    static readonly NSString ClippingKey = new("NSWorkspaceDesktopImageAllowClippingKey");

    readonly List<(NSWindow Window, NSScreen Screen, double Bar)> windows = [];
    readonly List<NSObject> observers = [];
    /// <summary>The displays and menu bars the windows were made for.</summary>
    string screensKey = "";
    NSStatusItem? probe;
    NSTimer? textTimer;
    NSTimer? fitTimer;
    MenuBarLook? look;
    /// <summary>What the fitted shape holds, in global coordinates (x across the main display): null until measured.</summary>
    Fitted? fitted;
    bool measuring;
    bool measureAgain;
    /// <summary>Counts the hints told: a measure that started before the last one is out of date.</summary>
    int generation;
    /// <summary>The apps seen with status items while they ran (Notcho among them): all a quick measure asks.</summary>
    HashSet<int> withItems = [];
    int quickMeasures;
    /// <summary>Every this many checks (and the first), every app is asked, so a new app's items are found.</summary>
    const int FullEvery = 5;

    /// <summary>The front app's menus from left to right, and where the status items start.</summary>
    sealed record Fitted(double MenusLeft, double MenusRight, double ItemsLeft, double MainLeft, double MainRight);

    readonly IMenuBarExtras? bar;

    public MacMenuBarLook(IEnumerable<IMenuBarExtras> bars)
    {
        // The hidden items shown or hidden, or moved: the fitted shape follows at once rather than on its next check.
        this.bar = bars.FirstOrDefault();
        this.bar?.Changed += (_, _) => this.MeasureSoon();
        if (this.bar is MacMenuBar mac)
            mac.ItemsLeftHint += this.ItemsLeftSoon;
    }

    public bool? TextIsLight { get; private set; }

    public event EventHandler? TextChanged;

    /// <summary>Where the status items will start, told before they get there: drawn now, measured properly after.</summary>
    void ItemsLeftSoon(double itemsLeft)
    {
        if (this.fitted == null || this.look?.Shape != MenuBarShape.Fit)
            return;
        this.fitted = this.fitted with { ItemsLeft = itemsLeft };
        // A measure already reading is from before this: what it finds is dropped, and it's read again.
        this.generation++;
        this.Layout();
    }

    /// <summary>Measures again as macOS lays the menu bar out after a change: straight after, and once it's surely settled.</summary>
    void MeasureSoon()
    {
        if (this.fitTimer == null)
            return;
        NSTimer.CreateScheduledTimer(TimeSpan.FromMilliseconds(60), n => this.Measure());
        NSTimer.CreateScheduledTimer(TimeSpan.FromMilliseconds(350), n => this.Measure());
    }

    public void Show(MenuBarLook? look)
    {
        this.look = look;
        // The menu bar's hiding keeps a picture of the empty strip for its slide, which shows the look.
        (this.bar as MacMenuBar)?.ForgetBare();
        if (look == null)
        {
            this.Stop();
            return;
        }
        if (this.probe == null)
            this.Start();
        this.FollowFit();
        this.Layout();
    }

    void Start()
    {
        this.observers.Add(NSNotificationCenter.DefaultCenter.AddObserver(NSApplication.DidChangeScreenParametersNotification, _ => this.Layout()));
        // Clear shows the wallpaper, which can differ from Space to Space.
        this.observers.Add(NSWorkspace.SharedWorkspace.NotificationCenter.AddObserver(NSWorkspace.ActiveSpaceDidChangeNotification, _ => this.LayoutIfClear()));
        // A status item that takes no room, only for its appearance: the menu bar's.
        this.probe = NSStatusBar.SystemStatusBar.CreateStatusItem((nfloat)0);
        this.probe.AutosaveName = ProbeName;
        this.textTimer = NSTimer.CreateRepeatingScheduledTimer(TextCheck, _ =>
        {
            this.CheckText();
            // A new wallpaper, or one that changes by itself: taken again.
            this.LayoutIfClear();
        });
        this.CheckText();
    }

    void Stop()
    {
        foreach (var (window, _, _) in this.windows)
            window.Close();
        this.windows.Clear();
        this.screensKey = "";
        foreach (var observer in this.observers)
        {
            NSNotificationCenter.DefaultCenter.RemoveObserver(observer);
            NSWorkspace.SharedWorkspace.NotificationCenter.RemoveObserver(observer);
        }
        this.observers.Clear();
        this.textTimer?.Invalidate();
        this.textTimer = null;
        this.fitTimer?.Invalidate();
        this.fitTimer = null;
        this.fitted = null;
        if (this.probe != null)
            NSStatusBar.SystemStatusBar.RemoveStatusItem(this.probe);
        this.probe = null;
    }

    void LayoutIfClear()
    {
        if (this.look?.Clear == true)
            this.Layout();
    }

    void CheckText()
    {
        var appearance = this.probe?.Button.EffectiveAppearance;
        if (appearance == null)
            return;
        var best = appearance.FindBestMatch([NSAppearance.NameDarkAqua, NSAppearance.NameAqua]);
        bool? light = best == null ? null : best == NSAppearance.NameDarkAqua;
        if (light == this.TextIsLight)
            return;
        this.TextIsLight = light;
        this.TextChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Measuring while the shape is fitted (and Accessibility allows it): when the front app changes, and every so often.</summary>
    void FollowFit()
    {
        var wanted = this.look?.Shape == MenuBarShape.Fit;
        if (!wanted)
        {
            this.fitTimer?.Invalidate();
            this.fitTimer = null;
            this.fitted = null;
            return;
        }
        if (this.fitTimer != null)
            return;
        this.fitTimer = NSTimer.CreateRepeatingScheduledTimer(FitCheck, _ => this.Measure());
        this.observers.Add(NSWorkspace.SharedWorkspace.NotificationCenter.AddObserver(NSWorkspace.DidActivateApplicationNotification, _ => this.Measure()));
        this.Measure();
    }

    /// <summary>
    /// Measures the menus and the status items. Most apps have no status items, and one that's stuck costs a timeout, so a
    /// quick measure asks only the apps last seen with items (and the system's); every few checks, and the first time, all
    /// of them, which is when a new app's items are found.
    /// </summary>
    void Measure()
    {
        if (!AXIsProcessTrusted())
            return;
        // Asked while one is reading: read again once it's done, so what's drawn is from after the change.
        if (this.measuring)
        {
            this.measureAgain = true;
            return;
        }
        var front = NSWorkspace.SharedWorkspace.FrontmostApplication?.ProcessIdentifier;
        var full = this.withItems.Count == 0 || ++this.quickMeasures >= FullEvery;
        if (full)
            this.quickMeasures = 0;
        // Hidden items aren't in Accessibility, so an app whose items are all hidden is only found while they're shown: once
        // found it's kept until it quits.
        var known = this.withItems.ToHashSet();
        var apps = NSWorkspace.SharedWorkspace.RunningApplications
            .Select(a => (Pid: a.ProcessIdentifier, System: a.BundleIdentifier == SystemItemsOwner))
            .Where(a => full || a.System || known.Contains(a.Pid))
            .ToList();
        var me = Environment.ProcessId;
        var main = NSScreen.Screens.FirstOrDefault()?.Frame ?? CGRect.Empty;
        var started = this.generation;
        this.measuring = true;
        Task.Run(() =>
        {
            var menus = front is { } pid ? MenuBarFrames(pid, extras: false) : [];
            // Each status item's left edge, and macOS's overflow chevron (tucked against the notch, often under Notcho's)
            // left out.
            var all = apps
                .SelectMany(a => MenuBarFrames(a.Pid, extras: true, skipLabelled: a.System).Select(f => (a.Pid, Frame: f)))
                .ToList();
            // Notcho's own dividers: a thin one is the arrow or the faint line, and counts as it is; a wide one is empty but
            // for the arrow at its right end, and counts only when it's the arrow (no thin one of Notcho's showing); the
            // slim, out of sight one never does.
            var mine = all.Where(i => i.Pid == me && i.Frame.Width >= 10).Select(i => i.Frame).ToList();
            var thin = mine.Where(f => f.Width < 40).ToList();
            var own = thin.Count > 0 ? thin.Select(f => (double)f.X) : mine.Select(f => (double)f.GetMaxX() - ArrowWidth);
            var items = all.Where(i => i.Pid != me).Select(i => (double)i.Frame.X).Concat(own).ToList();
            var owners = all.Select(i => i.Pid).ToHashSet();
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                this.measuring = false;
                if (this.measureAgain || started != this.generation)
                {
                    this.measureAgain = false;
                    NSTimer.CreateScheduledTimer(TimeSpan.Zero, n => this.Measure());
                }
                if (started != this.generation)
                    return;
                var running = apps.Select(a => a.Pid).ToHashSet();
                this.withItems.UnionWith(owners);
                if (full)
                    this.withItems.RemoveWhere(p => !running.Contains(p));
                // A front app with no menus of its own (Notcho, while its Settings is open) leaves the last app's menus.
                var (menusLeft, menusRight) = menus.Count > 0
                    ? (menus.Min(f => (double)f.X), menus.Max(f => (double)f.GetMaxX()))
                    : (this.fitted?.MenusLeft ?? 0, this.fitted?.MenusRight ?? 0);
                Fitted? measured = items.Count == 0 || menusRight <= menusLeft
                    ? null
                    : new Fitted(menusLeft, menusRight, items.Min(), main.X, main.GetMaxX());
                if (Same(measured, this.fitted))
                    return;
                this.fitted = measured;
                if (this.look?.Shape == MenuBarShape.Fit)
                    this.Layout();
            });
        });
    }

    static bool Same(Fitted? a, Fitted? b)
        => a == null || b == null
            ? a == b
            : Math.Abs(a.MenusLeft - b.MenusLeft) < 1 && Math.Abs(a.MenusRight - b.MenusRight) < 1 && Math.Abs(a.ItemsLeft - b.ItemsLeft) < 1;

    /// <summary>
    /// A window for every display with a menu bar showing, made again only when the displays changed; otherwise the windows
    /// stay and only what's in them is drawn again, so a colour being picked doesn't flicker.
    /// </summary>
    void Layout()
    {
        if (this.look is not { } look)
            return;
        var bars = NSScreen.Screens
            .Select(screen => (Screen: screen, Bar: (double)(screen.Frame.GetMaxY() - screen.VisibleFrame.GetMaxY())))
            // The menu bar's thickness: nothing when it hides itself.
            .Where(s => s.Bar >= 10)
            .ToList();
        var key = String.Join("|", bars.Select(b => $"{b.Screen.Frame}/{b.Bar}"));
        if (key != this.screensKey)
        {
            foreach (var (window, _, _) in this.windows)
                window.Close();
            this.windows.Clear();
            this.windows.AddRange(bars.Select(b => (Window(b.Screen, b.Bar), b.Screen, b.Bar)));
            this.screensKey = key;
        }
        foreach (var (window, screen, bar) in this.windows)
            Draw(window, screen, bar, look, this.fitted);
        this.ShowUncovered();
    }

    readonly HashSet<string> covered = [];

    /// <summary>A top plate covers the whole menu bar on this display (null for the main one), or no longer does: its look goes meanwhile.</summary>
    public void Cover(string? displayId, bool covers)
    {
        var main = MacPlateWindows.DisplayIds(NSScreen.Screens).FirstOrDefault() ?? "";
        var id = displayId ?? main;
        var was = this.IsCovered;
        if (covers ? this.covered.Add(id) : this.covered.Remove(id))
            this.ShowUncovered();
        if (this.IsCovered != was)
            this.CoveredChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The display with the menu bar (the first, as <see cref="MacPlateWindows.DisplayIds"/> lists them) is covered.</summary>
    public bool IsCovered => MacPlateWindows.DisplayIds(NSScreen.Screens).FirstOrDefault() is { } main && this.covered.Contains(main);

    public event EventHandler? CoveredChanged;

    void ShowUncovered()
    {
        var screens = NSScreen.Screens;
        var ids = MacPlateWindows.DisplayIds(screens);
        foreach (var (window, screen, _) in this.windows)
        {
            var index = Array.FindIndex(screens, s => s.Frame == screen.Frame);
            window.AlphaValue = index >= 0 && this.covered.Contains(ids[index]) ? 0 : 1;
        }
    }

    static NSWindow Window(NSScreen screen, double bar)
    {
        var frame = screen.Frame;
        var rect = new CGRect(frame.X, frame.GetMaxY() - bar - ShadowRoom, frame.Width, bar + ShadowRoom);
        var window = new UnconstrainedWindow(rect)
        {
            Level = NSWindowLevel.MainMenu,
            IgnoresMouseEvents = true,
            HasShadow = false,
            BackgroundColor = NSColor.Clear,
            CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.Stationary | NSWindowCollectionBehavior.IgnoresCycle
        };
        window.IsOpaque = false;
        // Closed when the displays change, and let go of by the list, not by closing.
        window.ReleaseWhenClosed(false);
        window.OrderFrontRegardless();
        return window;
    }

    /// <summary>The look's pieces in a window, in place of whatever it showed.</summary>
    static void Draw(NSWindow window, NSScreen screen, double bar, MenuBarLook look, Fitted? fitted)
    {
        var size = window.Frame.Size;
        var bounds = new CGRect(CGPoint.Empty, size);
        var view = new NSView(bounds) { WantsLayer = true };
        // The menu bar's strip, at the top of the window (AppKit's y runs up).
        var strip = new CGRect(0, ShadowRoom, size.Width, bar);
        if (look.Clear)
        {
            if (Wallpaper(screen, bar) is { } layer)
            {
                layer.Frame = strip;
                view.Layer!.AddSublayer(layer);
            }
            window.ContentView = view;
            return;
        }
        var parts = Parts(screen, strip, look.Shape, fitted).ToList();
        foreach (var part in parts)
            AddFill(view, part, look);
        if (look.Border is { } border)
        {
            // Over the glass, which is a view of its own: so in a view of its own too, added last.
            var over = new NSView(bounds) { WantsLayer = true };
            foreach (var part in parts)
                over.Layer!.AddSublayer(BorderLayer(part, border));
            view.AddSubview(over);
        }
        window.ContentView = view;
    }

    /// <summary>
    /// The wallpaper under the display's menu bar, as a layer the strip's size: captured when Screen Recording allows it,
    /// else drawn from the wallpaper's file. Null when neither can be had, and the menu bar is left as macOS draws it.
    /// </summary>
    static CALayer? Wallpaper(NSScreen screen, double bar)
    {
        var frame = screen.Frame;
        if (CGPreflightScreenCaptureAccess() && Captured(frame, bar) is { } picture)
            return new CALayer { Contents = picture, ContentsGravity = CALayer.GravityResize };
        return FromFile(screen, bar);
    }

    /// <summary>The desktop picture's windows alone, over the strip: what's on screen, without the menu bar's backdrop.</summary>
    static CGImage? Captured(CGRect frame, double bar)
    {
        var ids = DesktopPictureWindows();
        if (ids.Count == 0)
            return null;
        // The display's coordinates run down from the top of the main display.
        var top = NSScreen.Screens.FirstOrDefault()?.Frame.GetMaxY() ?? 0;
        var rect = new CGRect(frame.X, top - frame.GetMaxY(), frame.Width, bar);
        var values = ids.Select(id => (IntPtr)id).ToArray();
        var array = CFArrayCreate(IntPtr.Zero, values, values.Length, IntPtr.Zero);
        if (array == IntPtr.Zero)
            return null;
        try
        {
            var handle = CGWindowListCreateImageFromArray(rect, array, 0);
            return handle == IntPtr.Zero ? null : Runtime.GetINativeObject<CGImage>(handle, true);
        }
        finally
        {
            CFRelease(array);
        }
    }

    /// <summary>The windows on screen at the wallpaper's level: below the desktop's icons, which the strip never shows.</summary>
    static List<uint> DesktopPictureWindows()
    {
        var ids = new List<uint>();
        var below = CGWindowLevelForKey(DesktopIconLevelKey);
        var desktop = CGWindowLevelForKey(DesktopLevelKey);
        var handle = CGWindowListCopyWindowInfo(1, 0);
        if (handle == IntPtr.Zero)
            return ids;
        using var windows = Runtime.GetNSObject<NSArray>(handle, true);
        if (windows == null)
            return ids;
        for (nuint i = 0; i < windows.Count; i++)
        {
            using var info = windows.GetItem<NSDictionary>(i);
            using var number = info?[NumberKey] as NSNumber;
            using var layer = info?[LayerKey] as NSNumber;
            var level = layer?.Int32Value ?? 0;
            if (number != null && level >= desktop && level < below)
                ids.Add(number.UInt32Value);
        }
        return ids;
    }

    /// <summary>
    /// The wallpaper's file laid out as macOS lays it on the display (filled and cropped, fitted, stretched or centred), as
    /// a layer the display's size, its top in the strip. A moving wallpaper's file is its still.
    /// </summary>
    static CALayer? FromFile(NSScreen screen, double bar)
    {
        var url = NSWorkspace.SharedWorkspace.DesktopImageUrl(screen);
        var image = url == null ? null : new NSImage(url);
        var rect = new CGRect(CGPoint.Empty, screen.Frame.Size);
        var picture = image?.AsCGImage(ref rect, null, null);
        if (picture == null)
            return null;
        var options = NSWorkspace.SharedWorkspace.DesktopImageOptions(screen);
        var scaling = (options?[ScalingKey] as NSNumber)?.Int32Value ?? (int)NSImageScale.ProportionallyUpOrDown;
        var clipping = (options?[ClippingKey] as NSNumber)?.BoolValue ?? true;
        var gravity = (NSImageScale)scaling switch
        {
            NSImageScale.AxesIndependently => CALayer.GravityResize,
            NSImageScale.None => CALayer.GravityCenter,
            _ => clipping ? CALayer.GravityResizeAspectFill : CALayer.GravityResizeAspect
        };
        var holder = new CALayer { MasksToBounds = true };
        var size = screen.Frame.Size;
        // AppKit's y runs up: the display's top is at the strip's top.
        holder.AddSublayer(new CALayer
        {
            Frame = new CGRect(0, bar - size.Height, size.Width, size.Height),
            Contents = picture,
            ContentsGravity = gravity
        });
        return holder;
    }

    /// <summary>The rectangles the look is cut into, with their corner radius, in the window's coordinates.</summary>
    static IEnumerable<(CGRect Rect, double Radius)> Parts(NSScreen screen, CGRect strip, MenuBarShape shape, Fitted? fitted)
    {
        if (shape == MenuBarShape.Full)
        {
            yield return (strip, 0);
            yield break;
        }
        var pill = strip.Inset((nfloat)SideInset, (nfloat)EdgeInset);
        var radius = pill.Height / 2;
        var left = screen.AuxiliaryTopLeftArea;
        var right = screen.AuxiliaryTopRightArea;
        var hasNotch = left.Width > 0 && right.Width > 0;
        // Either side of the camera: the areas macOS leaves left and right of it, in the screen's coordinates.
        var notchLeft = hasNotch ? left.GetMaxX() - screen.Frame.X - NotchGap : pill.GetMaxX();
        var notchRight = hasNotch ? right.X - screen.Frame.X + NotchGap : pill.X;

        if (shape == MenuBarShape.Fit && fitted != null)
        {
            // Measured on the main display: the menus sit as far from a display's left edge on every one, and the status
            // items as far from its right edge.
            var menusLeft = Math.Max(pill.X, fitted.MenusLeft - fitted.MainLeft - FitPadding);
            var menusRight = Math.Min(notchLeft, fitted.MenusRight - fitted.MainLeft + FitPadding);
            var itemsLeft = Math.Max(notchRight, screen.Frame.Width - (fitted.MainRight - fitted.ItemsLeft) - FitPadding);
            if (menusRight > menusLeft + radius)
                yield return (new CGRect(menusLeft, pill.Y, menusRight - menusLeft, pill.Height), radius);
            if (pill.GetMaxX() > itemsLeft + radius)
                yield return (new CGRect(itemsLeft, pill.Y, pill.GetMaxX() - itemsLeft, pill.Height), radius);
            yield break;
        }
        if (shape == MenuBarShape.Rounded || !hasNotch)
        {
            yield return (pill, radius);
            yield break;
        }
        yield return (new CGRect(pill.X, pill.Y, notchLeft - pill.X, pill.Height), radius);
        yield return (new CGRect(notchRight, pill.Y, pill.GetMaxX() - notchRight, pill.Height), radius);
    }

    /// <summary>A piece's shadow and fill: macOS's glass, tinted, or the colour or gradient.</summary>
    static void AddFill(NSView view, (CGRect Rect, double Radius) part, MenuBarLook look)
    {
        var root = view.Layer!;
        var path = CGPath.FromRoundedRect(part.Rect, (nfloat)part.Radius, (nfloat)part.Radius);
        if (look.Shadow)
        {
            // A shape of its own under the fill, cut away inside it, so a see-through fill doesn't show its shadow through it.
            var shadow = new CAShapeLayer
            {
                Path = path,
                FillColor = CGColorFrom(Colors.Black, 1),
                ShadowColor = CGColorFrom(Colors.Black, 1),
                ShadowOpacity = 0.45f,
                ShadowRadius = 6,
                ShadowOffset = new CGSize(0, -3),
                ShadowPath = path,
                Mask = new CAShapeLayer { Path = OutsideOf(path, root.Bounds), FillColor = CGColorFrom(Colors.Black, 1), FillRule = CAShapeLayer.FillRuleEvenOdd }
            };
            root.AddSublayer(shadow);
        }
        if (look.Glass && OperatingSystem.IsMacOSVersionAtLeast(26))
        {
            var tint = NSColor.FromRgba((nfloat)look.From.Red, (nfloat)look.From.Green, (nfloat)look.From.Blue, (nfloat)(look.From.Alpha * look.Opacity));
            // The glass's own tint is faint: the colour is laid inside it too, at the opacity, for a smoked glass.
            var inside = new NSView(new CGRect(CGPoint.Empty, part.Rect.Size)) { WantsLayer = true };
            inside.Layer!.BackgroundColor = CGColorFrom(look.From, look.Opacity);
            inside.Layer.CornerRadius = (nfloat)part.Radius;
            var glass = new NSGlassEffectView
            {
                Frame = part.Rect,
                CornerRadius = (nfloat)part.Radius,
                TintColor = tint,
                ContentView = inside
            };
            view.AddSubview(glass);
            return;
        }
        root.AddSublayer(new CAGradientLayer
        {
            Frame = root.Bounds,
            Colors = [CGColorFrom(look.From, look.Opacity), CGColorFrom(look.To, look.Opacity)],
            StartPoint = new CGPoint(0, 0.5),
            EndPoint = new CGPoint(1, 0.5),
            Mask = new CAShapeLayer { Path = path, FillColor = CGColorFrom(Colors.Black, 1) }
        });
    }

    /// <summary>A border drawn inside the piece, so a full-width bar's isn't half off the display.</summary>
    static CAShapeLayer BorderLayer((CGRect Rect, double Radius) part, Color border)
    {
        var inset = part.Rect.Inset((nfloat)(BorderWidth / 2), (nfloat)(BorderWidth / 2));
        var radius = Math.Max(0, part.Radius - BorderWidth / 2);
        return new CAShapeLayer
        {
            Path = CGPath.FromRoundedRect(inset, (nfloat)radius, (nfloat)radius),
            FillColor = null,
            StrokeColor = CGColorFrom(border, 1),
            LineWidth = (nfloat)BorderWidth
        };
    }

    /// <summary>Everything in the bounds but the path (even-odd): where a shadow may show.</summary>
    static CGPath OutsideOf(CGPath path, CGRect bounds)
    {
        var outside = new CGPath();
        outside.AddRect(bounds);
        outside.AddPath(path);
        return outside;
    }

    static CGColor CGColorFrom(Color color, double opacity)
        => new((nfloat)color.Red, (nfloat)color.Green, (nfloat)color.Blue, (nfloat)(color.Alpha * opacity));

    public void Dispose() => this.Stop();
}
