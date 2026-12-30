using System.Runtime.InteropServices;
using AppKit;
using CoreAnimation;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Platform;
using static Notcho.MacOS.MacAx;

namespace Notcho.MacOS;

/// <summary>
/// Dividers that hide status items on macOS 27, where status items are no longer windows: two status items of Notcho's (the
/// always hidden divider, then the hidden divider, which draws the arrow at its right end), and a divider hides what's left of it by
/// growing to fill exactly the room left of it, so macOS drops every item beyond. The items themselves are read through
/// Accessibility (each app's <c>AXExtrasMenuBar</c>), pictured from a capture of the menu bar, and pressed with
/// <c>AXPress</c> or, for the system's own (which have no actions), a click posted at their centre.
/// </summary>
/// <remarks>
/// <para>What was measured on macOS 27.2, which this is built on:</para>
/// <list type="bullet">
/// <item>Status items aren't windows any more: the window list has one <c>Menubar</c> window (the Window Server's, layer 24)
/// and a <c>MenuBarAgent</c> one, so finding items by their windows finds nothing.</item>
/// <item>Accessibility still lists them, each app's <c>AXExtrasMenuBar</c> a child per item with its place and size. Apps'
/// own have <c>AXPress</c>; the system's (clock, Wi-Fi, battery, Control Center) are <c>com.apple.MenuBarAgent</c>'s and have
/// no actions. Titles and descriptions are mostly empty, so the picture tells them apart.</item>
/// <item>An item macOS has dropped is gone from Accessibility altogether, so a hidden item is shown, pressed and hidden again.</item>
/// <item>A divider stretched far (5000 pt) is dropped itself and moves nothing, but one sized to the room left of it, less a few
/// points, takes that room and macOS drops every item left of it.</item>
/// <item>New status items go in on the left, and <c>autosaveName</c> keeps where the person ⌘-drags them.</item>
/// <item>Once anything is dropped, <c>MenuBarAgent</c> adds its own "Show Hidden Menu Bar Items" chevron (18 pt) left of the
/// rest, so the room left free includes it (44 pt in all), and the tab leaves it out.</item>
/// <item><c>CGWindowListCreateImage</c> of the menu bar's strip still gives each shown item's picture, under Screen
/// Recording.</item>
/// </list>
/// </remarks>
[Singleton]
sealed class MacMenuBar : IMenuBarExtras, IDisposable
{
    const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    const string AccessibilitySettings = "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility";
    /// <summary>The hidden divider's length while it's only the arrow.</summary>
    const double ArrowLength = 22;
    /// <summary>Left over when the always hidden divider's room is worked out before the items move (see RoomOnceShown).</summary>
    const double RoomToSpare = 24;
    /// <summary>A divider's length while it's only a line between items.</summary>
    const double LineLength = 14;
    /// <summary>The always hidden divider's length while it's out of sight: as little room as it can take and stay placed.</summary>
    const double SlimLength = 4;
    /// <summary>
    /// Taken off the room a hiding divider fills: one that doesn't fit is dropped itself, and hides nothing. Once it hides
    /// anything macOS puts its own "Show Hidden Menu Bar Items" chevron left of it (18 pt and its padding), so that much
    /// is left free, and a few points more.
    /// </summary>
    const double Margin = 44;
    /// <summary>A hiding divider whose window starts this far past the room's edge didn't fit, and was dropped.</summary>
    const double DroppedSlack = 40;
    /// <summary>A status item's menu is a window at the pop up menu level.</summary>
    const int PopUpMenuLevel = 101;
    const string HiddenName = "NotchoMenuBarHidden";
    const string AlwaysHiddenName = "NotchoMenuBarAlwaysHidden";
    const string KeeperName = "NotchoMenuBarKeeper";
    /// <summary>The keeper's length: as little as macOS will lay out.</summary>
    const double KeeperLength = 1;
    const string SpacingKey = "NSStatusItemSpacing";
    const string PaddingKey = "NSStatusItemSelectionPadding";
    /// <summary>Apps whose items are the system's: named "macOS".</summary>
    static readonly HashSet<string> SystemApps = ["com.apple.MenuBarAgent", "com.apple.systemuiserver", "com.apple.controlcenter"];


    [DllImport(CoreFoundationLib)]
    static extern IntPtr CFPreferencesCopyValue(IntPtr key, IntPtr application, IntPtr user, IntPtr host);

    [DllImport(CoreFoundationLib)]
    static extern void CFPreferencesSetValue(IntPtr key, IntPtr value, IntPtr application, IntPtr user, IntPtr host);

    [DllImport(CoreFoundationLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool CFPreferencesSynchronize(IntPtr application, IntPtr user, IntPtr host);

    [DllImport(CoreGraphicsLib)]
    static extern IntPtr CGWindowListCopyWindowInfo(uint option, uint relativeToWindow);

    // Deprecated since macOS 14, and still there in 27: ScreenCaptureKit's screenshot is asynchronous and slower for a strip
    // this small.
    [DllImport(CoreGraphicsLib)]
    static extern IntPtr CGWindowListCreateImage(CGRect bounds, uint listOption, uint windowId, uint imageOption);

    [DllImport(CoreGraphicsLib)]
    static extern IntPtr CGWindowListCreateImageFromArray(CGRect bounds, IntPtr windowArray, uint imageOption);

    [DllImport(CoreFoundationLib)]
    static extern IntPtr CFArrayCreate(IntPtr allocator, IntPtr[] values, nint count, IntPtr callbacks);

    [DllImport(CoreGraphicsLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool CGPreflightScreenCaptureAccess();

    [DllImport(CoreGraphicsLib)]
    static extern int CGWarpMouseCursorPosition(CGPoint point);

    static readonly NSString LayerKey = new("kCGWindowLayer");

    readonly MacMenuBarLocalized l;
    readonly CGEventSource source = new(CGEventSourceStateID.HidSystem);
    /// <summary>Every item seen, by id: the hidden ones are remembered from when they were last on screen.</summary>
    readonly Dictionary<string, Seen> seen = [];
    /// <summary>Each app's icon, by bundle id (or pid), as a PNG.</summary>
    readonly Dictionary<string, byte[]?> icons = [];
    readonly List<NSObject> observers = [];
    /// <summary>The hidden divider draws the arrow.</summary>
    bool showArrow;
    /// <summary>The arrow, at the hidden divider's right end.</summary>
    NSImageView? arrowView;
    NSStatusItem? hidden;
    /// <summary>An invisible item always hidden, so macOS's overflow chevron never comes and goes (see SetEnabled).</summary>
    NSStatusItem? keeper;
    NSStatusItem? alwaysHidden;
    NSTimer? fitTimer;
    /// <summary>The cover a slide is running under, while it runs.</summary>
    NSWindow? slide;
    /// <summary>The strip as it looks with nothing shown, and where it was pictured: what a slide's cover shows.</summary>
    CGImage? bare;
    CGRect? bareRegion;
    int bareToken;
    /// <summary>The menu bar is pictured under the cover a frame after it's up, settled after this, and slid this long.</summary>
    static readonly TimeSpan SlideFrame = TimeSpan.FromMilliseconds(20);
    static readonly TimeSpan SlideSettle = TimeSpan.FromMilliseconds(280);
    /// <summary>How long before the dividers move the arrow is hidden while hiding, so macOS has drawn it gone.</summary>
    static readonly TimeSpan ArrowHideAhead = TimeSpan.FromMilliseconds(80);
    /// <summary>How long after hiding the empty strip is pictured for the next slide.</summary>
    static readonly TimeSpan BareAfter = TimeSpan.FromMilliseconds(1200);
    static readonly TimeSpan SlideDuration = TimeSpan.FromMilliseconds(240);
    /// <summary>Watches for ⌘-drags in the menu bar (a global monitor: they happen in other apps' items).</summary>
    NSObject? dragMonitor;
    bool dragging;
    IReadOnlyList<MenuBarExtra> items = [];
    string itemsKey = "";
    /// <summary>Where the front app's menus end, on the display the dividers are on; 0 until known.</summary>
    double menusEnd;
    Task? refreshing;
    bool refreshAgain;
    /// <summary>A refresh asked for pictures since the last one took them.</summary>
    bool picturesWanted;

    /// <summary>An item as last seen on screen.</summary>
    sealed record Seen(string Id, int Pid, string AppKey, string AppName, string? Label, MenuBarSection Section, double X, double Width, byte[]? Picture, bool OnScreen);

    /// <summary>An item read from Accessibility just now.</summary>
    sealed record Raw(int Pid, string AppKey, string AppName, int Ordinal, string? Label, CGRect Frame, bool CanPress);

    readonly ILogger logger;

    public MacMenuBar(Notcho.MacOS.MacMenuBarLocalized l, ILogger<MacMenuBar> logger)
    {
        this.l = l;
        this.logger = logger;
    }

    public bool IsTrusted => AXIsProcessTrusted();

    public void RequestTrust()
    {
        using var key = new NSString("AXTrustedCheckOptionPrompt");
        using var options = NSDictionary.FromObjectAndKey(NSNumber.FromBoolean(true), key);
        AXIsProcessTrustedWithOptions(options.Handle);
        var url = NSUrl.FromString(AccessibilitySettings);
        if (url != null)
            NSWorkspace.SharedWorkspace.OpenUrl(url);
    }

    public bool IsEnabled => this.hidden != null;

    public MenuBarReveal Reveal { get; private set; }

    public IReadOnlyList<MenuBarExtra> Items => this.items;

    public event EventHandler? Changed;
    public event EventHandler<MenuBarReveal>? RevealRequested;
    public event EventHandler<bool>? OpenRequested;

    public void SetEnabled(bool enabled, bool arrow)
    {
        if (!enabled)
        {
            this.Remove();
            return;
        }
        this.showArrow = arrow;
        var bar = NSStatusBar.SystemStatusBar;
        // New status items go in on the left, so made right to left: on the first run every item the user had is right of
        // both, and shown. After that, each autosave name keeps where the user ⌘-dragged it.
        if (this.hidden == null)
        {
            this.hidden = bar.CreateStatusItem((nfloat)ArrowLength);
            this.hidden.AutosaveName = HiddenName;
            var button = this.hidden.Button;
            // Clicks are taken by a view over the button rather than the button itself, so there's no pressed highlight:
            // macOS would draw it across the whole divider, which while items are hidden reaches the notch.
            // The arrow in a view of its own, held to the button's right edge: drawn into the button's picture instead, macOS
            // stretches it across the menu bar while it animates the divider's length.
            this.arrowView = new NSImageView(new CGRect(button.Bounds.Width - ArrowLength, 0, ArrowLength, button.Bounds.Height))
            {
                AutoresizingMask = NSViewResizingMask.MinXMargin | NSViewResizingMask.HeightSizable,
                ImageScaling = NSImageScale.None
            };
            button.AddSubview(this.arrowView);
            button.AddSubview(new ClickView(button.Bounds, this.ArrowClicked) { AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable });
        }
        if (this.alwaysHidden == null)
        {
            this.alwaysHidden = bar.CreateStatusItem((nfloat)LineLength);
            this.alwaysHidden.AutosaveName = AlwaysHiddenName;
            this.alwaysHidden.Button.ToolTip = this.l.AlwaysHiddenTip;
        }
        if (this.keeper == null)
        {
            // Invisible, and made last so it starts out leftmost, left of both dividers, where something always hides it:
            // so macOS's own "Show Hidden Menu Bar Items" chevron stays put by the notch instead of being taken away when
            // the hidden items are shown and brought back in from the right, across every item, when they're hidden again.
            this.keeper = bar.CreateStatusItem((nfloat)KeeperLength);
            this.keeper.AutosaveName = KeeperName;
        }
        this.hidden.Button.ToolTip = arrow ? this.l.ArrowTip : this.l.HiddenTip;
        if (this.fitTimer == null)
            this.Start();
        this.Apply();
    }

    void Start()
    {
        // The room a divider fills changes with the front app's menus, the displays, and the items right of it.
        this.fitTimer = NSTimer.CreateRepeatingScheduledTimer(TimeSpan.FromSeconds(2), _ => this.Fit());
        var workspace = NSWorkspace.SharedWorkspace.NotificationCenter;
        this.observers.Add(workspace.AddObserver(NSWorkspace.DidActivateApplicationNotification, _ => this.FrontAppChanged()));
        this.observers.Add(workspace.AddObserver(NSWorkspace.DidTerminateApplicationNotification, n => { _ = this.RefreshAsync(); }));
        this.observers.Add(NSNotificationCenter.DefaultCenter.AddObserver(NSApplication.DidChangeScreenParametersNotification, _ => this.Fit()));
        // A ⌘-drag in the menu bar shows everything while it lasts, so there's somewhere to drop an item left of the arrow
        // or past the faint line: while items are hidden, the divider fills all the room up to the arrow.
        this.dragMonitor = NSEvent.AddGlobalMonitorForEventsMatchingMask(NSEventMask.LeftMouseDragged | NSEventMask.LeftMouseUp, this.OnMouse);
        this.FrontAppChanged();
    }

    /// <summary>A ⌘-drag in the menu bar asks for everything to be shown, and its drop asks again, so hiding waits from there.</summary>
    void OnMouse(NSEvent e)
    {
        if (e.Type == NSEventType.LeftMouseDragged)
        {
            if (this.dragging || !e.ModifierFlags.HasFlag(NSEventModifierMask.CommandKeyMask) || !PointerInMenuBar())
                return;
            this.dragging = true;
            this.RevealRequested?.Invoke(this, MenuBarReveal.All);
            return;
        }
        if (!this.dragging)
            return;
        this.dragging = false;
        this.RevealRequested?.Invoke(this, MenuBarReveal.All);
        // Where the item landed: seen once macOS has laid the menu bar out again.
        NSTimer.CreateScheduledTimer(TimeSpan.FromMilliseconds(500), n => { _ = this.RefreshAsync(); });
    }

    void Remove()
    {
        var bar = NSStatusBar.SystemStatusBar;
        foreach (var item in new[] { this.hidden, this.alwaysHidden, this.keeper }.OfType<NSStatusItem>())
            bar.RemoveStatusItem(item);
        this.hidden = this.alwaysHidden = this.keeper = null;
        this.arrowView = null;
        this.slide?.Close();
        this.slide = null;
        this.fitTimer?.Invalidate();
        this.fitTimer = null;
        if (this.dragMonitor != null)
            NSEvent.RemoveMonitor(this.dragMonitor);
        this.dragMonitor = null;
        this.dragging = false;
        foreach (var observer in this.observers)
        {
            NSWorkspace.SharedWorkspace.NotificationCenter.RemoveObserver(observer);
            NSNotificationCenter.DefaultCenter.RemoveObserver(observer);
        }
        this.observers.Clear();
        this.Reveal = MenuBarReveal.None;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetReveal(MenuBarReveal reveal, bool animate = false)
    {
        if (!this.IsEnabled || reveal == this.Reveal)
            return;
        // A slide still running ends where it was going: the next one starts from the menu bar as it really is.
        this.slide?.Close();
        this.slide = null;
        this.arrowView?.Hidden = !this.showArrow;
        // Slid only with a picture of the empty strip taken where the strip still is; otherwise at once.
        if (animate && this.SlideRegion() is { } region && this.bare != null && this.bareRegion is { } pictured && Near(pictured, region))
        {
            _ = this.SlideAsync(reveal, region);
            return;
        }
        this.Switch(reveal);
    }

    /// <summary>The dividers moved for what's to be shown, at once.</summary>
    void Switch(MenuBarReveal reveal)
    {
        var from = this.Reveal;
        // Where the leftmost shown item will be, before it gets there: the look's capsule follows at once rather than
        // once it's measured again.
        if (this.LeftmostOnce(reveal, from) is { } leftmost)
            this.ItemsLeftHint?.Invoke(leftmost);
        this.Reveal = reveal;
        this.Apply(from);
        // A divider's room is measured from where it stands, which only settles once macOS has laid the menu bar out
        // again for the other one's new length: measured again then.
        NSTimer.CreateScheduledTimer(TimeSpan.FromMilliseconds(80), n => this.Fit());
        this.Changed?.Invoke(this, EventArgs.Empty);
        // What was hidden is on screen a moment from now: seen then, with its picture.
        NSTimer.CreateScheduledTimer(TimeSpan.FromMilliseconds(400), n => { _ = this.RefreshAsync(); });
        if (reveal == MenuBarReveal.None)
            this.PictureBareSoon();
    }

    /// <summary>The look behind the menu bar changed: the picture of the empty strip is taken again at the next hide.</summary>
    internal void ForgetBare()
    {
        this.bare?.Dispose();
        this.bare = null;
        this.bareRegion = null;
        if (this.Reveal == MenuBarReveal.None)
            this.PictureBareSoon();
    }

    static bool Near(CGRect a, CGRect b)
        => Math.Abs(a.X - b.X) < 2 && Math.Abs(a.Width - b.Width) < 2 && Math.Abs(a.Y - b.Y) < 2 && Math.Abs(a.Height - b.Height) < 2;

    /// <summary>
    /// The strip the hidden items come and go in, between the room's edge (the notch, or the front app's menus) and the
    /// arrow, in AppKit's coordinates; null when it can't be shown sliding (no Screen Recording to picture it, or no arrow).
    /// </summary>
    CGRect? SlideRegion()
    {
        var window = this.hidden?.Button.Window;
        var screen = window?.Screen;
        if (window == null || screen == null || this.hidden == null || !this.showArrow || !CGPreflightScreenCaptureAccess())
            return null;
        var edge = Math.Max(screen.AuxiliaryTopRightArea is { } right && right.Width > 0 ? right.X : screen.Frame.X, this.menusEnd);
        // The arrow's view, where it is on screen: its left edge is where the strip ends, whatever the divider's length.
        var arrowLeft = this.arrowView is { } arrow ? window.ConvertRectToScreen(arrow.ConvertRectToView(arrow.Bounds, null)).X : window.Frame.GetMaxX() - ArrowLength;
        var bar = screen.Frame.GetMaxY() - screen.VisibleFrame.GetMaxY();
        if (arrowLeft - edge < 20 || bar < 10)
            return null;
        // The arrow too: while hiding, macOS moves the arrow's slot in from the right as the divider grows, so the real arrow
        // is out of sight under the cover, which shows it where it ends up.
        return new CGRect(edge, screen.Frame.GetMaxY() - bar, arrowLeft + ArrowLength - edge, bar);
    }

    /// <summary>
    /// macOS lays status items out from the right, so items behind a divider come and go at its far end, by the notch. To
    /// have them come out of the arrow instead (and go back into it), a cover showing the strip as it looks with nothing
    /// shown (<see cref="bare"/>) is laid over it in a window above the menu bar. Showing: the dividers move under the
    /// cover, and once macOS has laid the items out the cover draws back from the arrow to the notch, so they appear from
    /// the arrow outwards. Hiding: the cover sweeps in from the notch to the arrow, the dividers move under it, and it goes
    /// over a menu bar that now looks just like it. Nothing is pictured while it runs: pictures taken one after another
    /// put macOS's screen recording indicator in the menu bar.
    /// </summary>
    async Task SlideAsync(MenuBarReveal reveal, CGRect region)
    {
        if (this.bare is not { } bare)
        {
            this.Switch(reveal);
            return;
        }
        var showing = reveal > this.Reveal;
        var cover = Cover(region);
        this.slide = cover;
        var root = cover.ContentView!.Layer!;
        var strip = ImageLayer(bare, region.Size);
        var mask = new CALayer
        {
            BackgroundColor = new CGColor(0, 0, 0, 1),
            AnchorPoint = new CGPoint(0, 0.5),
            Bounds = new CGRect(0, 0, showing ? region.Width : 0, region.Height),
            Position = new CGPoint(0, region.Height / 2)
        };
        strip.Mask = mask;
        root.AddSublayer(strip);
        cover.Display();
        if (showing)
        {
            // Drawn before the menu bar changes under it; then the items laid out under it, then uncovered from the arrow.
            await Task.Delay(SlideFrame);
            this.Switch(reveal);
            await Task.Delay(SlideSettle);
            if (this.slide != cover)
                return;
            Sweep(mask, region.Width, 0, CAMediaTimingFunction.EaseOut);
            await Task.Delay(SlideDuration);
        }
        else
        {
            // Covered from the notch to the arrow, then the dividers moved under it (the arrow out of sight while macOS moves
            // its slot), then uncovered once laid out.
            Sweep(mask, 0, region.Width, CAMediaTimingFunction.EaseIn);
            await Task.Delay(SlideDuration);
            if (this.slide != cover)
                return;
            // Hidden a moment before the dividers move: macOS animates the slot with a picture of the item taken then.
            this.arrowView?.Hidden = true;
            await Task.Delay(ArrowHideAhead);
            if (this.slide != cover)
                return;
            this.Switch(reveal);
            await Task.Delay(SlideSettle);
            this.arrowView?.Hidden = !this.showArrow;
        }
        if (this.slide != cover)
            return;
        cover.Close();
        this.slide = null;
    }

    /// <summary>The cover's visible width, from one to the other.</summary>
    static void Sweep(CALayer mask, double from, double to, NSString timing)
    {
        mask.Bounds = new CGRect(0, 0, to, mask.Bounds.Height);
        var sweep = CABasicAnimation.FromKeyPath("bounds.size.width");
        sweep.From = NSNumber.FromDouble(from);
        sweep.To = NSNumber.FromDouble(to);
        sweep.Duration = SlideDuration.TotalSeconds;
        sweep.TimingFunction = CAMediaTimingFunction.FromName(timing);
        mask.AddAnimation(sweep, "sweep");
    }

    /// <summary>
    /// Pictures the strip as it looks with nothing shown, for the next slide: once things have settled after hiding (and
    /// at the start), while nothing else is going on, and only when there's no picture yet or the one there is is out of
    /// date (the strip moved, or the look changed: <see cref="ForgetBare"/>).
    /// </summary>
    void PictureBareSoon()
    {
        var token = ++this.bareToken;
        NSTimer.CreateScheduledTimer(BareAfter, n =>
        {
            if (token != this.bareToken || this.Reveal != MenuBarReveal.None || this.slide != null || this.IsInUse)
                return;
            var region = this.SlideRegion();
            // Kept while it's still right: one picture now and then, not one per hide.
            if (this.bare != null && region is { } now && this.bareRegion is { } then && Near(now, then))
                return;
            this.bare?.Dispose();
            this.bare = region is { } r ? PictureOf(r) : null;
            this.bareRegion = region;
        });
    }

    /// <summary>A click-through window over the menu bar, above its items and below Notcho's notch, for pictures of it.</summary>
    static NSWindow Cover(CGRect region)
    {
        var window = new UnconstrainedWindow(region)
        {
            // Above the menu bar's items, which are drawn in the menu bar itself.
            Level = NSWindowLevel.Status,
            IgnoresMouseEvents = true,
            HasShadow = false,
            BackgroundColor = NSColor.Clear,
            CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.Stationary | NSWindowCollectionBehavior.IgnoresCycle
        };
        window.IsOpaque = false;
        window.ReleaseWhenClosed(false);
        var view = new NSView(new CGRect(CGPoint.Empty, region.Size)) { WantsLayer = true };
        view.Layer!.MasksToBounds = true;
        window.ContentView = view;
        window.OrderFrontRegardless();
        // Under Notcho's notch, which reaches into the strip while it shows something and isn't in the pictures.
        foreach (var notch in NSApplication.SharedApplication.DangerousWindows.OfType<NSWindow>().Where(w => w != window && w.IsVisible && w.Level >= NSWindowLevel.Status))
            window.OrderWindow(NSWindowOrderingMode.Below, notch.WindowNumber);
        return window;
    }

    static CALayer ImageLayer(CGImage picture, CGSize size) => new()
    {
        Frame = new CGRect(CGPoint.Empty, size),
        Contents = picture,
        ContentsGravity = CALayer.GravityResize
    };

    /// <summary>
    /// The strip as it's seen, but for Notcho's own windows above the menu bar: its notch (wider than the camera while it
    /// shows something, so it reaches into the strip) and the slide's cover. The look drawn behind the menu bar stays in.
    /// AppKit's rectangle is turned into the display's coordinates, which run down from the top of the main display.
    /// </summary>
    static CGImage? PictureOf(CGRect region)
    {
        var top = NSScreen.Screens.FirstOrDefault()?.Frame.GetMaxY() ?? 0;
        var rect = new CGRect(region.X, top - region.GetMaxY(), region.Width, region.Height);
        var ids = WindowsToPicture();
        if (ids.Count == 0)
            return null;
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

    static readonly NSString NumberKey = new("kCGWindowNumber");
    static readonly NSString OwnerKey = new("kCGWindowOwnerPID");

    /// <summary>Every window on screen, front to back, but Notcho's own above the menu bar.</summary>
    static List<uint> WindowsToPicture()
    {
        var ids = new List<uint>();
        var handle = CGWindowListCopyWindowInfo(1, 0);
        if (handle == IntPtr.Zero)
            return ids;
        using var windows = Runtime.GetNSObject<NSArray>(handle, true);
        if (windows == null)
            return ids;
        var me = Environment.ProcessId;
        for (nuint i = 0; i < windows.Count; i++)
        {
            using var info = windows.GetItem<NSDictionary>(i);
            using var number = info?[NumberKey] as NSNumber;
            using var owner = info?[OwnerKey] as NSNumber;
            using var layer = info?[LayerKey] as NSNumber;
            var mineAbove = owner?.Int32Value == me && layer?.Int32Value > (int)NSWindowLevel.MainMenu;
            if (number != null && !mineAbove)
                ids.Add(number.UInt32Value);
        }
        return ids;
    }

    /// <summary>
    /// Each divider's look and length for what's shown now, both set at once so macOS lays the menu bar out once. Showing
    /// the hidden items from none, the always hidden divider's room can't be measured where it stands (it's off to the left
    /// until the hidden divider shrinks), so it's worked out from where the hidden items will go (<see cref="RoomOnceShown"/>).
    /// </summary>
    void Apply(MenuBarReveal from = MenuBarReveal.None)
    {
        if (this.hidden == null || this.alwaysHidden == null)
            return;
        var always = this.Reveal switch
        {
            MenuBarReveal.Hidden when from == MenuBarReveal.None => this.RoomOnceShown() ?? this.Room(this.alwaysHidden),
            MenuBarReveal.Hidden => this.Room(this.alwaysHidden),
            MenuBarReveal.All => LineLength,
            _ => SlimLength
        };
        this.SetLength(this.hidden, this.Reveal == MenuBarReveal.None ? this.Room(this.hidden) : this.HiddenThin);
        this.SetLength(this.alwaysHidden, always);
    }

    /// <summary>Where the leftmost shown item will start: the arrow, with nothing shown left of it; else where the hidden items will go.</summary>
    internal event Action<double>? ItemsLeftHint;

    double? LeftmostOnce(MenuBarReveal reveal, MenuBarReveal from)
    {
        var window = this.hidden?.Button.Window;
        if (window == null || this.hidden == null)
            return null;
        var padding = Math.Max(0, window.Frame.Width - this.hidden.Length);
        // As Accessibility frames the arrow: inside the window's padding, as wide as the arrow.
        var arrow = window.Frame.GetMaxX() - padding / 2 - ArrowLength;
        return reveal switch
        {
            MenuBarReveal.None => arrow,
            MenuBarReveal.Hidden when from == MenuBarReveal.None => arrow - this.HiddenItemsWidth(),
            _ => null
        };
    }

    /// <summary>The hidden items as they were last seen, each with the gap macOS leaves between items.</summary>
    double HiddenItemsWidth()
    {
        var onScreen = this.seen.Values.Where(v => v.OnScreen).OrderBy(v => v.X).ToList();
        var gaps = onScreen.Zip(onScreen.Skip(1), (a, b) => b.X - (a.X + a.Width)).Where(g => g is > 0 and < 40).Order().ToList();
        var gap = gaps.Count > 0 ? gaps[gaps.Count / 2] : 8;
        return this.seen.Values.Where(v => v.Section == MenuBarSection.Hidden).Sum(v => v.Width + gap);
    }

    /// <summary>
    /// The always hidden divider's room once the hidden items are shown: from the hidden divider's right edge (which stays
    /// put), less the arrow and the hidden items as they were last seen with the gaps between items, to the room's edge.
    /// Null when nothing's known to go by; the next fit puts any difference right.
    /// </summary>
    double? RoomOnceShown()
    {
        var hiddenWindow = this.hidden?.Button.Window;
        var alwaysWindow = this.alwaysHidden?.Button.Window;
        if (hiddenWindow == null || alwaysWindow == null || this.hidden == null || this.alwaysHidden == null)
            return null;
        var items = this.HiddenItemsWidth();
        var gap = 8;
        var hiddenPadding = Math.Max(0, hiddenWindow.Frame.Width - this.hidden.Length);
        var alwaysPadding = Math.Max(0, alwaysWindow.Frame.Width - this.alwaysHidden.Length);
        // On the generous side: too long, and macOS squeezes the items together until the next fit; too short only leaves
        // the empty stretch by the notch a little wider until then.
        var alwaysRight = hiddenWindow.Frame.GetMaxX() - (this.HiddenThin + hiddenPadding) - items - gap - RoomToSpare;
        var screen = hiddenWindow.Screen ?? NSScreen.MainScreen;
        var edge = Math.Max(screen?.AuxiliaryTopRightArea is { } right && right.Width > 0 ? right.X : screen?.Frame.X ?? 0, this.menusEnd);
        return Math.Max(LineLength, alwaysRight - edge - alwaysPadding - Margin);
    }

    /// <summary>The hidden divider's length while it hides nothing: room for the arrow, or for a line.</summary>
    double HiddenThin => this.showArrow ? ArrowLength : LineLength;

    /// <summary>
    /// A divider's length, and its picture drawn again to fit it. The hidden divider is the arrow: drawn at its right end,
    /// so it's still there, right of the notch, while the divider fills the room up to it. The always hidden divider is a
    /// faint line while everything's shown, and nothing otherwise.
    /// </summary>
    void SetLength(NSStatusItem divider, double length)
    {
        this.logger.LogDebug("Menu bar: {Divider} {Old:0} -> {Length:0}, window {Frame}, menus end {End:0}", divider == this.hidden ? "hidden" : "always", divider.Length, length, divider.Button.Window?.Frame, this.menusEnd);
        divider.Length = (nfloat)length;
        if (divider == this.alwaysHidden)
        {
            divider.Button.Image = this.Reveal == MenuBarReveal.All ? Symbol("poweron", 0.3) : null;
            return;
        }
        divider.Button.Image = this.showArrow || this.Reveal == MenuBarReveal.None ? null : Symbol("poweron", 0.6);
        if (this.arrowView == null)
            return;
        this.arrowView.Hidden = !this.showArrow;
        this.arrowView.Image = this.showArrow ? Symbol(this.Reveal == MenuBarReveal.None ? "chevron.left" : "chevron.right", 1, this.l.ArrowTip) : null;
    }

    /// <summary>
    /// The length that fills the room left of a divider: from the right edge of its window (which stays put as it grows
    /// left) to the notch's right edge, or the end of the front app's menus, whichever is further right.
    /// </summary>
    double Room(NSStatusItem divider)
    {
        var window = divider.Button.Window;
        if (window == null)
            return LineLength;
        var screen = window.Screen ?? NSScreen.MainScreen;
        var edge = Math.Max(screen?.AuxiliaryTopRightArea is { } right && right.Width > 0 ? right.X : screen?.Frame.X ?? 0, this.menusEnd);
        // The window is wider than the length by the button's padding on each side.
        var padding = Math.Max(0, window.Frame.Width - divider.Length);
        return Math.Max(LineLength, window.Frame.Right - edge - padding - Margin);
    }

    /// <summary>The hiding divider fills the room again when it's changed, and comes back thin when it didn't fit.</summary>
    void Fit()
    {
        var divider = this.Reveal switch
        {
            MenuBarReveal.None => this.hidden,
            MenuBarReveal.Hidden => this.alwaysHidden,
            _ => null
        };
        var window = divider?.Button.Window;
        if (divider == null || window == null)
            return;
        var screen = window.Screen ?? NSScreen.MainScreen;
        var edge = Math.Max(screen?.AuxiliaryTopRightArea is { } right && right.Width > 0 ? right.X : screen?.Frame.X ?? 0, this.menusEnd);
        if (window.Frame.X < edge - DroppedSlack || window.Screen == null)
        {
            // Dropped: thin again, so it's placed and measured, and fills the room on the next tick.
            this.SetLength(divider, divider == this.hidden ? this.HiddenThin : SlimLength);
            return;
        }
        var room = this.Room(divider);
        if (Math.Abs(room - divider.Length) > 2)
            this.SetLength(divider, room);
    }

    void FrontAppChanged()
    {
        var front = NSWorkspace.SharedWorkspace.FrontmostApplication;
        if (front == null)
            return;
        var pid = front.ProcessIdentifier;
        Task.Run(() =>
        {
            var end = MenusEnd(pid);
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                this.menusEnd = end;
                this.Fit();
            });
        });
    }

    /// <summary>Where an app's menus end across the menu bar (its last menu's right edge), or 0.</summary>
    static double MenusEnd(int pid) => MenuBarFrames(pid, extras: false).Select(f => (double)f.GetMaxX()).DefaultIfEmpty(0).Max();

    void ArrowClicked()
    {
        var current = NSApplication.SharedApplication.CurrentEvent;
        var right = current?.Type == NSEventType.RightMouseUp || current?.ModifierFlags.HasFlag(NSEventModifierMask.ControlKeyMask) == true;
        if (right)
        {
            this.ShowArrowMenu();
            return;
        }
        var all = current?.ModifierFlags.HasFlag(NSEventModifierMask.AlternateKeyMask) == true;
        var asked = all ? (this.Reveal == MenuBarReveal.All ? MenuBarReveal.None : MenuBarReveal.All)
            : this.Reveal == MenuBarReveal.None ? MenuBarReveal.Hidden : MenuBarReveal.None;
        this.RevealRequested?.Invoke(this, asked);
    }

    void ShowArrowMenu()
    {
        if (this.hidden == null)
            return;
        var menu = new NSMenu();
        var toggle = new NSMenuItem(this.Reveal == MenuBarReveal.None ? this.l.ShowHidden : this.l.HideItems, (_, _) =>
            this.RevealRequested?.Invoke(this, this.Reveal == MenuBarReveal.None ? MenuBarReveal.Hidden : MenuBarReveal.None));
        var all = new NSMenuItem(this.l.ShowAll, (_, _) => this.RevealRequested?.Invoke(this, MenuBarReveal.All));
        var notch = new NSMenuItem(this.l.OpenInNotch, (_, _) => this.OpenRequested?.Invoke(this, false));
        var settings = new NSMenuItem(this.l.Settings, (_, _) => this.OpenRequested?.Invoke(this, true));
        menu.AddItem(toggle);
        menu.AddItem(all);
        menu.AddItem(NSMenuItem.SeparatorItem);
        menu.AddItem(notch);
        menu.AddItem(settings);
        // Set for the click and taken away again, or every later click would open it rather than toggle.
        this.hidden.Menu = menu;
        this.hidden.Button.PerformClick(this.hidden.Button);
        this.hidden.Menu = null;
    }

    static NSImage? Symbol(string name, double alpha, string? description = null)
    {
        // The description is what VoiceOver says for the item.
        var image = NSImage.GetSystemSymbol(name, description);
        if (image == null)
            return null;
        image.Template = true;
        if (alpha >= 1)
            return image;
        // A faint line: drawn at the alpha into an image of its own, still a template so it follows the menu bar.
        var faint = new NSImage(image.Size);
        faint.LockFocus();
        image.Draw(new CGRect(CGPoint.Empty, image.Size), CGRect.Empty, NSCompositingOperation.SourceOver, (nfloat)alpha);
        faint.UnlockFocus();
        faint.Template = true;
        return faint;
    }

    public Task RefreshAsync(bool pictures = false)
    {
        if (!this.IsTrusted)
            return Task.CompletedTask;
        this.picturesWanted |= pictures;
        // One at a time: asked for while one is reading, it reads again once that's done, and the caller waits for both,
        // so what it gets back is from after it asked.
        if (this.refreshing is { } running)
        {
            this.refreshAgain = true;
            return running;
        }
        this.refreshing = this.RefreshLoopAsync();
        return this.refreshing;
    }

    async Task RefreshLoopAsync()
    {
        try
        {
            do
            {
                this.refreshAgain = false;
                await this.RefreshOnceAsync();
            }
            while (this.refreshAgain);
        }
        catch (Exception ex)
        {
            // Said rather than lost in a task no one waits on: the list would otherwise stay as it was without a word.
            this.logger.LogWarning(ex, "Menu bar: listing the items failed");
        }
        finally
        {
            this.refreshing = null;
        }
    }

    async Task RefreshOnceAsync()
    {
        var running = NSWorkspace.SharedWorkspace.RunningApplications
            .Where(a => a.ProcessIdentifier != Environment.ProcessId)
            .ToList();
        // One app running more than once (test runs start several Chromes) gives each copy a key of its own, or their
        // items would share ids.
        var shared = running
            .GroupBy(a => a.BundleIdentifier ?? "")
            .Where(g => g.Key.Length > 0 && g.Count() > 1)
            .Select(g => g.Key)
            .ToHashSet();
        var apps = running
            .Select(a => (Pid: a.ProcessIdentifier, Key: AppKeyOf(a, shared), Name: AppName(a)))
            .ToList();
        var raws = await Task.Run(() => ReadItems(apps));
        var pictures = this.picturesWanted;
        this.picturesWanted = false;
        var picture = pictures && CGPreflightScreenCaptureAccess() ? Capture(raws) : new Dictionary<Raw, byte[]>();
        this.Merge(raws, picture, apps.Select(a => a.Pid).ToHashSet());
    }

    /// <summary>
    /// The app's part of its items' ids: its bundle id, which stays the same from one run to the next, with the pid added
    /// while more than one copy of it runs (in <paramref name="shared"/>), and the pid alone for an app without one.
    /// </summary>
    static string AppKeyOf(NSRunningApplication app, HashSet<string> shared) => app.BundleIdentifier switch
    {
        null => $"pid{app.ProcessIdentifier}",
        var bundle when shared.Contains(bundle) => $"{bundle}@{app.ProcessIdentifier}",
        var bundle => bundle
    };

    static string AppName(NSRunningApplication app)
        => SystemApps.Contains(app.BundleIdentifier ?? "") ? "macOS" : app.LocalizedName ?? app.BundleIdentifier ?? $"{app.ProcessIdentifier}";

    /// <summary>Every app's status items, from Accessibility. Off the main thread: an app that's stuck answers late.</summary>
    static List<Raw> ReadItems(List<(int Pid, string Key, string Name)> apps)
    {
        var found = new List<Raw>();
        foreach (var (pid, key, name) in apps)
            found.AddRange(ReadApp(pid, key, name));
        return found;
    }

    static IEnumerable<Raw> ReadApp(int pid, string key, string name)
    {
        var app = AXUIElementCreateApplication(pid);
        if (app == IntPtr.Zero)
            return [];
        try
        {
            AXUIElementSetMessagingTimeout(app, MessagingTimeout);
            var bar = Copy(app, ExtrasMenuBar);
            if (bar == IntPtr.Zero)
                return [];
            try
            {
                // Numbered right to left, as the menu bar fills: an item added on the left leaves the others' numbers be.
                return WithChildren(bar, children => children
                    .Select(c => (Frame: FrameOf(c), Label: Text(c, Title) ?? Text(c, Description) ?? Text(c, Help), CanPress: CanPress(c)))
                    .Where(c => c.Frame.Width > 0)
                    // macOS 27's own "Show Hidden Menu Bar Items" chevron, which it puts in whenever items don't fit: the
                    // only item of the system's that says what it is. It's macOS's, not an item to hide or open.
                    .Where(c => !(key == SystemItemsOwner && c.Label != null))
                    .OrderByDescending(c => c.Frame.X)
                    .Select((c, i) => new Raw(pid, key, name, i, c.Label, c.Frame, c.CanPress))
                    .ToList());
            }
            finally
            {
                CFRelease(bar);
            }
        }
        finally
        {
            CFRelease(app);
        }
    }

    static string IdOf(string appKey, int ordinal) => $"{appKey}#{ordinal}";

    /// <summary>Folds what's on screen now into what's been seen: the rest is hidden, and remembered while its app runs.</summary>
    void Merge(List<Raw> raws, Dictionary<Raw, byte[]> pictures, HashSet<int> running)
    {
        var now = raws.Select(r =>
        {
            var id = IdOf(r.AppKey, r.Ordinal);
            this.seen.TryGetValue(id, out var before);
            var picture = pictures.TryGetValue(r, out var png) ? png : before?.Picture;
            return new Seen(id, r.Pid, r.AppKey, r.AppName, r.Label, this.SectionOf(r.Frame), r.Frame.X, r.Frame.Width, picture, true);
        })
        // Two items with one id would stop every refresh from here on, the list frozen as it was: the first is kept.
        .GroupBy(s => s.Id)
        .ToDictionary(g => g.Key, g => g.First());

        // Hidden items aren't in Accessibility at all: kept as they were last seen, while their app still runs. One shown
        // that's gone was taken out by its app.
        var remembered = this.seen.Values
            .Where(s => !now.ContainsKey(s.Id) && running.Contains(s.Pid) && s.Section != MenuBarSection.Shown)
            .Select(s => s with { OnScreen = false });

        this.seen.Clear();
        foreach (var s in now.Values.Concat(remembered))
            this.seen[s.Id] = s;

        var list = this.seen.Values
            .OrderBy(s => s.Section)
            .ThenByDescending(s => s.X)
            .Select(s =>
            {
                var picture = s.Picture ?? this.IconOf(s.AppKey, s.Pid);
                return new MenuBarExtra(s.Id, s.AppName, s.Label, s.Section, s.OnScreen, picture, s.Picture == null);
            })
            .ToList();
        var key = String.Join("|", list.Select(i => $"{i.Id},{i.Section},{i.IsOnScreen},{i.Label},{i.Picture?.Length}"));
        this.items = list;
        if (key == this.itemsKey)
            return;
        this.itemsKey = key;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Which side of the dividers a frame is on, by its centre.</summary>
    MenuBarSection SectionOf(CGRect frame)
    {
        var centre = frame.X + frame.Width / 2;
        var hiddenFrame = this.hidden?.Button.Window?.Frame;
        var alwaysFrame = this.alwaysHidden?.Button.Window?.Frame;
        if (hiddenFrame is not { } h || centre >= h.Right)
            return MenuBarSection.Shown;
        if (alwaysFrame is { } a && centre <= a.Right)
            return MenuBarSection.AlwaysHidden;
        return MenuBarSection.Hidden;
    }

    byte[]? IconOf(string appKey, int pid)
    {
        if (this.icons.TryGetValue(appKey, out var known))
            return known;
        var app = NSRunningApplication.GetRunningApplication(pid);
        var png = app?.Icon is { } icon ? Png(icon, 36) : null;
        this.icons[appKey] = png;
        return png;
    }

    static byte[]? Png(NSImage image, double size)
    {
        var rect = new CGRect(0, 0, size, size);
        using var cg = image.AsCGImage(ref rect, null, null);
        return cg == null ? null : PngOf(cg);
    }

    /// <summary>Each item's picture, cut from one capture of the menu bar's strip.</summary>
    static Dictionary<Raw, byte[]> Capture(List<Raw> raws)
    {
        var pictures = new Dictionary<Raw, byte[]>();
        if (raws.Count == 0)
            return pictures;
        var left = raws.Min(r => r.Frame.X);
        var right = raws.Max(r => r.Frame.Right);
        var top = raws.Min(r => r.Frame.Y);
        var bottom = raws.Max(r => r.Frame.Bottom);
        var strip = new CGRect(left, top, right - left, bottom - top);
        // kCGWindowListOptionOnScreenOnly, everything on screen: the menu bar as it's seen.
        var handle = CGWindowListCreateImage(strip, 1, 0, 0);
        if (handle == IntPtr.Zero)
            return pictures;
        using var image = Runtime.GetINativeObject<CGImage>(handle, true);
        if (image == null)
            return pictures;
        var scale = image.Width / strip.Width;
        foreach (var raw in raws)
        {
            var cut = new CGRect((raw.Frame.X - left) * scale, (raw.Frame.Y - top) * scale, raw.Frame.Width * scale, raw.Frame.Height * scale);
            using var part = image.WithImageInRect(cut);
            var png = part == null ? null : PngOf(part);
            if (png != null)
                pictures[raw] = png;
        }
        return pictures;
    }

    static byte[]? PngOf(CGImage image)
    {
        using var rep = new NSBitmapImageRep(image);
        return rep.RepresentationUsingTypeProperties(NSBitmapImageFileType.Png, new NSDictionary())?.ToArray();
    }

    public async Task<bool> PressAsync(string id)
    {
        if (!this.seen.TryGetValue(id, out var item) || !this.IsTrusted)
            return false;
        var needs = item.Section switch
        {
            MenuBarSection.AlwaysHidden => MenuBarReveal.All,
            MenuBarSection.Hidden => MenuBarReveal.Hidden,
            _ => MenuBarReveal.None
        };
        if (needs > this.Reveal)
        {
            this.SetReveal(needs);
            // macOS lays the menu bar out again a moment after a divider's length changes.
            await Task.Delay(450);
        }
        var pid = item.Pid;
        var raws = await Task.Run(() => ReadApp(pid, item.AppKey, item.AppName).ToList());
        var raw = raws.FirstOrDefault(r => IdOf(r.AppKey, r.Ordinal) == id);
        if (raw == null)
            return false;
        if (!raw.CanPress)
        {
            this.Click(raw.Frame);
            return true;
        }
        // A status item's menu is tracked in its app until it closes, and AXPress waits for that: off the main thread, and
        // its answer (a timeout) isn't waited for.
        _ = Task.Run(() => PressItem(pid, id));
        return true;
    }

    static void PressItem(int pid, string id)
    {
        var app = AXUIElementCreateApplication(pid);
        if (app == IntPtr.Zero)
            return;
        try
        {
            AXUIElementSetMessagingTimeout(app, MessagingTimeout);
            var bar = Copy(app, ExtrasMenuBar);
            if (bar == IntPtr.Zero)
                return;
            try
            {
                var appKey = id[..id.LastIndexOf('#')];
                WithChildren(bar, children =>
                {
                    var match = children
                        .Select(c => (Element: c, Frame: FrameOf(c)))
                        .Where(c => c.Frame.Width > 0)
                        .OrderByDescending(c => c.Frame.X)
                        .Select((c, i) => (c.Element, Id: IdOf(appKey, i)))
                        .FirstOrDefault(c => c.Id == id);
                    return match.Element == IntPtr.Zero ? -1 : AXUIElementPerformAction(match.Element, Press.Handle);
                });
            }
            finally
            {
                CFRelease(bar);
            }
        }
        finally
        {
            CFRelease(app);
        }
    }

    /// <summary>A click at a frame's centre, the pointer put back where it was.</summary>
    void Click(CGRect frame)
    {
        using var current = new CGEvent(this.source);
        var back = current.Location;
        var at = new CGPoint(frame.X + frame.Width / 2, frame.Y + frame.Height / 2);
        using var down = new CGEvent(this.source, CGEventType.LeftMouseDown, at, CGMouseButton.Left);
        using var up = new CGEvent(this.source, CGEventType.LeftMouseUp, at, CGMouseButton.Left);
        CGEvent.Post(down, CGEventTapLocation.HID);
        CGEvent.Post(up, CGEventTapLocation.HID);
        CGWarpMouseCursorPosition(back);
    }

    public bool IsInUse => PointerInMenuBar() || MenuOpen();

    static bool PointerInMenuBar()
    {
        var pointer = NSEvent.CurrentMouseLocation;
        var screen = NSScreen.Screens.FirstOrDefault(s => s.Frame.Contains(pointer));
        if (screen == null)
            return false;
        // The menu bar's thickness, or a usual one while it hides itself.
        // AppKit's y runs up, so the top edge is the frame's max Y (CGRect.Top is its min).
        var height = Math.Max(24, screen.Frame.GetMaxY() - screen.VisibleFrame.GetMaxY());
        return pointer.Y >= screen.Frame.GetMaxY() - height;
    }

    /// <summary>A menu is open somewhere: a window at the pop up menu level is on screen.</summary>
    static bool MenuOpen()
    {
        var handle = CGWindowListCopyWindowInfo(1, 0);
        if (handle == IntPtr.Zero)
            return false;
        using var windows = Runtime.GetNSObject<NSArray>(handle, true);
        if (windows == null)
            return false;
        for (nuint i = 0; i < windows.Count; i++)
        {
            using var info = windows.GetItem<NSDictionary>(i);
            using var layer = info?[LayerKey] as NSNumber;
            if (layer?.Int32Value == PopUpMenuLevel)
                return true;
        }
        return false;
    }

    public int? Spacing
    {
        get
        {
            using var key = new NSString(SpacingKey);
            var value = CFPreferencesCopyValue(key.Handle, AnyApplication, CurrentUser, CurrentHost);
            if (value == IntPtr.Zero)
                return null;
            using var number = Runtime.GetNSObject<NSNumber>(value, true);
            return number?.Int32Value;
        }
        set
        {
            // The gap between items and the padding round each when it's clicked, both read by apps as
            // they open.
            foreach (var name in new[] { SpacingKey, PaddingKey })
            {
                using var key = new NSString(name);
                using var number = value is { } n ? NSNumber.FromInt32(n) : null;
                CFPreferencesSetValue(key.Handle, number?.Handle ?? IntPtr.Zero, AnyApplication, CurrentUser, CurrentHost);
            }
            CFPreferencesSynchronize(AnyApplication, CurrentUser, CurrentHost);
        }
    }

    static readonly IntPtr CoreFoundationHandle = Dlfcn.dlopen(CoreFoundationLib, 0);
    static IntPtr AnyApplication => Dlfcn.GetIntPtr(CoreFoundationHandle, "kCFPreferencesAnyApplication");
    static IntPtr CurrentUser => Dlfcn.GetIntPtr(CoreFoundationHandle, "kCFPreferencesCurrentUser");
    static IntPtr CurrentHost => Dlfcn.GetIntPtr(CoreFoundationHandle, "kCFPreferencesCurrentHost");

    public void Dispose() => this.Remove();
}

/// <summary>
/// A borderless window AppKit leaves where it's put: windows are otherwise pushed down out of the menu bar's strip, and
/// these are meant to lie exactly over it.
/// </summary>
sealed class UnconstrainedWindow : NSWindow
{
    public UnconstrainedWindow(CGRect frame) : base(frame, NSWindowStyle.Borderless, NSBackingStore.Buffered, false)
    {
    }

    public override CGRect ConstrainFrameRect(CGRect frameRect, NSScreen? screen) => frameRect;
}

/// <summary>Takes a button's clicks itself, left or right, on the way up, so the button never shows itself pressed.</summary>
sealed class ClickView : NSView
{
    readonly Action clicked;

    public ClickView(CGRect frame, Action clicked) : base(frame) => this.clicked = clicked;

    public override bool AcceptsFirstMouse(NSEvent? theEvent) => true;

    public override void MouseDown(NSEvent theEvent) { }

    public override void MouseUp(NSEvent theEvent) => this.clicked();

    public override void RightMouseDown(NSEvent theEvent) { }

    public override void RightMouseUp(NSEvent theEvent) => this.clicked();
}
