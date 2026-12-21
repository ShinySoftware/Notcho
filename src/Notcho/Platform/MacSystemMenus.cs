using AppKit;
using CoreGraphics;
using Foundation;
using Microsoft.Extensions.Logging;
using Notcho.Platform;
using ObjCRuntime;
using Shiny;
using static Notcho.MacOS.MacAx;

namespace Notcho.MacOS;

/// <summary>
/// The front app's menus through Accessibility, for the top plate that covers them. Its titles and places are read when the app
/// changes and every few seconds after (apps change their menus as they go). A click on a title presses the real one
/// underneath, whose menu macOS draws above the plate; with no room for the titles, they're all copied into one menu.
/// </summary>
/// <remarks>
/// Clicks are caught by a panel of its own in front of the plate (<see cref="CatcherPanel"/>), because the plate's window
/// brings Notcho to the front when it's clicked, and an app that isn't in front has nothing selected to copy or cut.
/// </remarks>
[Singleton]
sealed class MacSystemMenus : ISystemMenus, IDisposable
{
    /// <summary>An app's menus are often filled in a moment after it comes to the front.</summary>
    static readonly TimeSpan Settled = TimeSpan.FromMilliseconds(700);
    static readonly TimeSpan ReadEvery = TimeSpan.FromSeconds(8);
    /// <summary>How long a menu takes to open at most; a press is sometimes lost, going from one menu to the next.</summary>
    static readonly TimeSpan OpensWithin = TimeSpan.FromMilliseconds(150);
    static readonly TimeSpan FollowEvery = TimeSpan.FromMilliseconds(60);
    static readonly NSString Selected = new("AXSelected");

    readonly IMenuBarExtras? bar;
    readonly ILogger<MacSystemMenus> logger;
    readonly Dictionary<string, CatcherPanel> panels = [];
    NSObject? activated;
    NSTimer? again;
    NSTimer? follow;
    int reading;
    int pid;
    /// <summary>The title whose menu is open, and the one the pointer moved to since.</summary>
    int open = -1;
    int over = -1;
    bool sawOpen;

    public MacSystemMenus(IEnumerable<IMenuBarExtras> bars, ILogger<MacSystemMenus> logger)
    {
        this.bar = bars.FirstOrDefault();
        this.logger = logger;
    }

    public bool IsTrusted => AXIsProcessTrusted();

    public void RequestTrust() => this.bar?.RequestTrust();

    public SystemMenuApp? App { get; private set; }

    public event EventHandler? Changed;
    public event EventHandler? Opening;

    public void Watch(bool on)
    {
        if (on == (this.activated != null))
            return;
        if (on)
        {
            this.activated = NSWorkspace.SharedWorkspace.NotificationCenter.AddObserver(NSWorkspace.DidActivateApplicationNotification, _ =>
            {
                this.Read();
                NSTimer.CreateScheduledTimer(Settled, _ => this.Read());
            });
            this.again = NSTimer.CreateRepeatingScheduledTimer(ReadEvery, _ => this.Read());
            this.Read();
            return;
        }
        NSWorkspace.SharedWorkspace.NotificationCenter.RemoveObserver(this.activated!);
        this.activated = null;
        this.again?.Invalidate();
        this.again = null;
    }

    /// <summary>The app whose menus are in the menu bar, which Notcho never is: it has none.</summary>
    static NSRunningApplication? Owner => NSWorkspace.SharedWorkspace.MenuBarOwningApplication;

    async void Read()
    {
        try
        {
            if (this.activated == null || Owner is not { } app || app.ProcessIdentifier == Environment.ProcessId)
                return;
            var token = ++this.reading;
            var owner = app.ProcessIdentifier;
            var name = app.LocalizedName ?? "";
            var icon = owner == this.pid && this.App?.Icon is { } known ? known : app.Icon is { } image ? Png(image) : null;
            var raws = this.IsTrusted ? await Task.Run(() => ReadMenus(owner)) : [];
            if (token != this.reading)
                return;
            this.pid = owner;
            this.Use(name, icon, raws);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "The front app's menus couldn't be read");
        }
    }

    /// <summary>Where the menu bar's first title starts, and what each adds to its text's width (from the menu bar's own).</summary>
    const double FirstTitle = 10;
    const double TitlePadding = 20;
    const double AppleWidth = 34;

    /// <summary>
    /// The titles where the menu bar would put them on the main display, for a menu bar that hides itself: while it's away
    /// the front app's titles have no size. The app's name is bold, as there.
    /// </summary>
    static IReadOnlyList<(string Title, CGRect Frame)> LaidOut(IReadOnlyList<(string Title, CGRect Frame)> raws)
    {
        var x = FirstTitle;
        var laid = new List<(string, CGRect)>();
        foreach (var (raw, i) in raws.Select((r, i) => (r, i)))
        {
            var width = i == 0 ? AppleWidth : Math.Ceiling(TextWidth(raw.Title, i == 1)) + TitlePadding;
            laid.Add((raw.Title, new CGRect(x, 0, width, 24)));
            x += width;
        }
        return laid;
    }

    static double TextWidth(string text, bool bold)
    {
        var font = bold ? NSFont.BoldSystemFontOfSize(NSFont.SystemFontSize) : NSFont.MenuBarFontOfSize(0);
        using var measured = new NSAttributedString(text, new NSStringAttributes { Font = font });
        return measured.Size.Width;
    }

    void Use(string name, byte[]? icon, IReadOnlyList<(string Title, CGRect Frame)> raws)
    {
        if (raws.Count > 0 && raws.All(r => r.Frame.Width <= 0))
            raws = LaidOut(raws);
        var screens = NSScreen.Screens;
        var top = screens.FirstOrDefault()?.Frame.GetMaxY() ?? 0;
        var first = raws.Count == 0 ? CGRect.Empty : raws[0].Frame;
        // Accessibility's y runs down from the top of the main display; AppKit's runs up.
        var middle = new CGPoint(first.GetMidX(), top - first.GetMidY());
        var at = raws.Count == 0 ? -1 : Array.FindIndex(screens, s => s.Frame.Contains(middle));
        // A menu bar that hides itself is above its display while it's away: the display it's over, along the top.
        if (at < 0 && raws.Count > 0)
            at = Array.FindIndex(screens, s => middle.X >= s.Frame.X && middle.X < s.Frame.GetMaxX() && middle.Y >= s.Frame.GetMaxY());
        var left = at < 0 ? 0 : screens[at].Frame.X;
        var menus = at < 0 ? [] : raws
            .Select((r, i) => new SystemMenu(i, r.Title, r.Frame.X - left, r.Frame.Width, i == 0, i == 1))
            .Where(m => m.Width > 0)
            .ToList();
        var next = new SystemMenuApp(name, icon, at < 0 ? null : MacPlateWindows.DisplayIds(screens)[at], at == 0, menus);
        if (this.App is { } was && was.Name == next.Name && was.DisplayId == next.DisplayId && was.Menus.SequenceEqual(next.Menus))
            return;
        this.App = next;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    static byte[]? Png(NSImage image)
    {
        var rect = new CGRect(0, 0, 36, 36);
        using var cg = image.AsCGImage(ref rect, null, null);
        if (cg == null)
            return null;
        using var rep = new NSBitmapImageRep(cg);
        return rep.RepresentationUsingTypeProperties(NSBitmapImageFileType.Png, new NSDictionary())?.ToArray();
    }

    static IReadOnlyList<(string Title, CGRect Frame)> ReadMenus(int pid)
        => InBar<IReadOnlyList<(string, CGRect)>>(pid, [], bar => WithChildren(bar, children => children.Select(c => (Text(c, Title) ?? "", FrameOf(c))).ToList()));

    static T InBar<T>(int pid, T fallback, Func<IntPtr, T> read) => WithApp(pid, fallback, app =>
    {
        var menuBar = Copy(app, MenuBarAttribute);
        if (menuBar == IntPtr.Zero)
            return fallback;
        try
        {
            return read(menuBar);
        }
        finally
        {
            CFRelease(menuBar);
        }
    });

    // ---------------------------------------------------------------------------------------------
    // The app's own menus
    // ---------------------------------------------------------------------------------------------

    public void Open(int index)
    {
        if (!this.IsTrusted || this.App?.Menus.Any(m => m.Index == index) != true)
            return;
        // Its own title closes an open menu; pressed as if to open it, it would come straight back.
        if (index == this.open && MacMenuBar.MenuOpen())
        {
            var owner = this.pid;
            _ = Task.Run(() => PressTitle(owner, index));
            return;
        }
        this.Opening?.Invoke(this, EventArgs.Empty);
        if (Owner is { Active: false } app)
            app.Activate(NSApplicationActivationOptions.Default);
        this.open = index;
        this.over = index;
        this.sawOpen = false;
        this.Press(index);
        this.ShowOpen();
        this.follow ??= NSTimer.CreateRepeatingScheduledTimer(FollowEvery, _ => this.Follow());
    }

    /// <summary>Presses a title, and once more if no menu came of it. Off the main thread: some apps answer only once it closes.</summary>
    void Press(int index, bool unlessSelected = false)
    {
        var owner = this.pid;
        _ = Task.Run(async () =>
        {
            // The app's own tracking may have moved along by itself, and pressing an open menu's title closes it.
            if (unlessSelected && IsSelected(owner, index))
                return;
            var answer = PressTitle(owner, index);
            await Task.Delay(OpensWithin);
            if (!MacMenuBar.MenuOpen())
            {
                var second = PressTitle(owner, index);
                this.logger.LogInformation("App menus: pressed title {Index} again, as nothing opened ({First}, then {Second})", index, answer, second);
            }
        });
    }

    static bool IsSelected(int pid, int index) => InBar(pid, false, bar => WithChildren(bar, c => index < c.Count && Flag(c[index], Selected)));

    static int PressTitle(int pid, int index)
        => InBar(pid, -1, bar => WithChildren(bar, c => index < c.Count ? AXUIElementPerformAction(c[index], MacAx.Press.Handle) : -1));

    /// <summary>While a menu is open, moving along to another title opens that one, as it does in the menu bar.</summary>
    void Follow()
    {
        var showing = MacMenuBar.MenuOpen();
        if (!showing)
        {
            if (this.sawOpen || ++this.missed > 10)
                this.StopFollowing();
            return;
        }
        this.sawOpen = true;
        this.missed = 0;
        var pointed = this.panels.Values.Select(p => p.TitleAt(NSEvent.CurrentMouseLocation)).FirstOrDefault(i => i >= 0, -1);
        if (pointed < 0 || pointed == this.open)
        {
            this.over = this.open;
            return;
        }
        // Rested on for one look first, so running along the titles doesn't press every one.
        if (pointed != this.over)
        {
            this.over = pointed;
            return;
        }
        this.open = pointed;
        this.ShowOpen();
        this.Press(pointed, unlessSelected: true);
    }

    int missed;

    void StopFollowing()
    {
        this.follow?.Invalidate();
        this.follow = null;
        this.missed = 0;
        this.open = -1;
        this.ShowOpen();
    }

    void ShowOpen()
    {
        foreach (var panel in this.panels.Values)
            panel.ShowOpen(this.open);
    }

    // ---------------------------------------------------------------------------------------------
    // A copy of them
    // ---------------------------------------------------------------------------------------------

    /// <summary>Every menu as one, each filled from the app's own as it's opened, and a pick pressing the app's.</summary>
    internal void OpenCopy(NSView under)
    {
        if (!this.IsTrusted)
        {
            this.RequestTrust();
            return;
        }
        this.Opening?.Invoke(this, EventArgs.Empty);
        if (this.App is not { Menus.Count: > 0 } app)
            return;
        using var menu = new NSMenu { AutoEnablesItems = false };
        foreach (var top in app.Menus)
        {
            var item = new NSMenuItem(top.IsSystem ? "Apple" : top.Title) { Submenu = this.Copied([top.Index]) };
            if (top.IsSystem)
                item.Image = NSImage.GetSystemSymbol("apple.logo", null);
            menu.AddItem(item);
        }
        menu.PopUpMenu(null, new CGPoint(0, -4), under);
    }

    NSMenu Copied(int[] path) => new() { AutoEnablesItems = false, Delegate = new Filler(this.pid, path, this) };

    /// <summary>An item as the app has it.</summary>
    sealed record Entry(int Index, string? Title, bool Enabled, string? Mark, string? Key, int Modifiers, bool HasMenu, bool IsAlternate);

    static readonly NSString Enabled = new("AXEnabled");
    static readonly NSString MarkChar = new("AXMenuItemMarkChar");
    static readonly NSString KeyChar = new("AXMenuItemCmdChar");
    static readonly NSString KeyModifiers = new("AXMenuItemCmdModifiers");
    static readonly NSString AlternateOf = new("AXMenuItemPrimaryUIElement");

    /// <summary>Does something with the item at the end of a path: a title's place in the bar, then an item's in its menu, and so on.</summary>
    static T At<T>(IntPtr from, ReadOnlySpan<int> path, T fallback, Func<IntPtr, T> read)
    {
        if (path.Length == 0)
            return read(from);
        var index = path[0];
        var rest = path[1..].ToArray();
        return WithChildren(from, children => index >= children.Count ? fallback
            : rest.Length == 0 ? read(children[index])
            // An item's one child is its menu, whose children are its items.
            : WithChildren(children[index], menus => menus.Count == 0 ? fallback : At(menus[0], rest, fallback, read)));
    }

    static IReadOnlyList<Entry> Items(int pid, int[] path) => InBar<IReadOnlyList<Entry>>(pid, [], bar => At<IReadOnlyList<Entry>>(bar, path, [], item =>
        WithChildren(item, menus => menus.Count == 0 ? [] : WithChildren(menus[0], items => items.Select(EntryOf).ToList()))));

    static Entry EntryOf(IntPtr item, int index)
    {
        var alternate = Copy(item, AlternateOf);
        if (alternate != IntPtr.Zero)
            CFRelease(alternate);
        return new Entry(index, Text(item, Title), Flag(item, Enabled), Text(item, MarkChar), Text(item, KeyChar), Number(item, KeyModifiers), WithChildren(item, c => c.Count > 0), alternate != IntPtr.Zero);
    }

    static bool Flag(IntPtr element, NSString attribute) => Number(element, attribute) != 0;

    static int Number(IntPtr element, NSString attribute)
    {
        var value = Copy(element, attribute);
        if (value == IntPtr.Zero)
            return 0;
        using var number = Runtime.GetNSObject<NSObject>(value, true);
        return number is NSNumber n ? n.Int32Value : 0;
    }

    /// <summary>Fills a copied menu from the app's own each time it opens, so ticks and what's greyed out are as they are now.</summary>
    sealed class Filler(int pid, int[] path, MacSystemMenus menus) : NSMenuDelegate
    {
        public override void NeedsUpdate(NSMenu menu)
        {
            menu.RemoveAllItems();
            var separated = true;
            foreach (var entry in Items(pid, path))
            {
                if (entry.Title == null)
                {
                    if (!separated)
                        menu.AddItem(NSMenuItem.SeparatorItem);
                    separated = true;
                }
                else
                {
                    separated = false;
                    menu.AddItem(this.ItemOf(entry));
                }
            }
        }

        NSMenuItem ItemOf(Entry entry)
        {
            int[] mine = [.. path, entry.Index];
            var item = new NSMenuItem(entry.Title!, (_, _) => Task.Run(() => InBar(pid, -1, bar => At(bar, mine, -1, i => AXUIElementPerformAction(i, MacAx.Press.Handle)))))
            {
                Enabled = entry.Enabled,
                State = entry.Mark == null ? NSCellStateValue.Off : NSCellStateValue.On
            };
            if (entry.Key is { Length: 1 } key)
            {
                item.KeyEquivalent = key.ToLowerInvariant();
                item.KeyEquivalentModifierMask = ModifiersOf(entry.Modifiers);
            }
            if (entry.IsAlternate)
                item.Alternate = true;
            if (entry.HasMenu)
                item.Submenu = menus.Copied(mine);
            return item;
        }

        /// <summary>Accessibility's modifiers: Shift 1, Option 2, Control 4, and 8 for no Command.</summary>
        static NSEventModifierMask ModifiersOf(int bits)
        {
            var mask = (bits & 8) == 0 ? NSEventModifierMask.CommandKeyMask : 0;
            if ((bits & 1) != 0)
                mask |= NSEventModifierMask.ShiftKeyMask;
            if ((bits & 2) != 0)
                mask |= NSEventModifierMask.AlternateKeyMask;
            if ((bits & 4) != 0)
                mask |= NSEventModifierMask.ControlKeyMask;
            return mask;
        }
    }

    /// <summary>What a copy of the menus would hold, for DevFlow: a menu's items, without opening anything.</summary>
    internal string Describe(int index) => String.Join(" | ", Items(this.pid, [index]).Select(e => e.Title == null ? "-" : $"{e.Title}{(e.Enabled ? "" : " (off)")}{(e.Mark == null ? "" : " ✓")}{(e.HasMenu ? " ▸" : "")}"));

    // ---------------------------------------------------------------------------------------------
    // The clicks
    // ---------------------------------------------------------------------------------------------

    public void Catch(string? displayId, Rect? frame, bool real, Action<bool>? pointerChanged)
    {
        var key = displayId ?? "";
        if (frame is not { } at)
        {
            if (this.panels.Remove(key, out var gone))
                gone.Dismiss();
            return;
        }
        var screens = NSScreen.Screens;
        var index = displayId == null ? 0 : Array.IndexOf(MacPlateWindows.DisplayIds(screens), displayId);
        if (index < 0 || index >= screens.Length)
            return;
        var screen = screens[index].Frame;
        if (!this.panels.TryGetValue(key, out var panel))
            this.panels[key] = panel = new CatcherPanel(this);
        // The titles' places along the display, from the widget's own left.
        var titles = real && this.App is { } app ? app.Menus.Select(m => (m.Index, X: m.X - at.X, m.Width)).ToList() : [];
        panel.Cover(new CGRect(screen.X + at.X, screen.GetMaxY() - at.Bottom, at.Width, at.Height), titles, pointerChanged);
        panel.ShowOpen(this.open);
    }

    public void Dispose()
    {
        this.Watch(false);
        this.follow?.Invalidate();
        foreach (var panel in this.panels.Values)
            panel.Dismiss();
        this.panels.Clear();
    }

    /// <summary>A panel over the widget that takes its clicks without bringing Notcho to the front, and lights up what the pointer's on.</summary>
    sealed class CatcherPanel : NSPanel
    {
        readonly CatcherView view;

        public CatcherPanel(MacSystemMenus menus)
            : base(CGRect.Empty, NSWindowStyle.Borderless | NSWindowStyle.NonactivatingPanel, NSBackingStore.Buffered, false)
        {
            this.ReleaseWhenClosed(false);
            this.IsOpaque = false;
            this.HasShadow = false;
            // Clicks on fully clear pixels go to the window below: washed with next to nothing.
            this.BackgroundColor = NSColor.FromWhite(1, 0.004f);
            this.HidesOnDeactivate = false;
            this.Level = NSWindowLevel.Status;
            this.CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.Stationary | NSWindowCollectionBehavior.IgnoresCycle;
            this.view = new CatcherView(menus);
            this.ContentView = this.view;
        }

        public override bool CanBecomeKeyWindow => false;
        public override bool CanBecomeMainWindow => false;

        // Never moved out of the menu bar, which is where it belongs.
        public override CGRect ConstrainFrameRect(CGRect frameRect, NSScreen? screen) => frameRect;

        public void Cover(CGRect frame, IReadOnlyList<(int Index, double X, double Width)> titles, Action<bool>? pointerChanged)
        {
            this.view.Titles = titles;
            this.view.PointerChanged = pointerChanged;
            this.SetFrame(frame, true);
            this.OrderFrontRegardless();
        }

        public void ShowOpen(int index) => this.view.ShowOpen(index);

        public int TitleAt(CGPoint onScreen) => this.Frame.Contains(onScreen) ? this.view.TitleAt(onScreen.X - this.Frame.X) : -1;

        public void Dismiss()
        {
            this.view.PointerChanged = null;
            this.OrderOut(null);
            this.Close();
        }
    }

    sealed class CatcherView : NSView
    {
        readonly MacSystemMenus menus;
        int over = -1;
        int open = -1;
        bool inside;

        public CatcherView(MacSystemMenus menus)
        {
            this.menus = menus;
            this.AddTrackingArea(new NSTrackingArea(CGRect.Empty,
                NSTrackingAreaOptions.MouseEnteredAndExited | NSTrackingAreaOptions.MouseMoved | NSTrackingAreaOptions.ActiveAlways | NSTrackingAreaOptions.InVisibleRect, this, null));
        }

        public IReadOnlyList<(int Index, double X, double Width)> Titles { get; set; } = [];

        public Action<bool>? PointerChanged { get; set; }

        public int TitleAt(double x)
        {
            foreach (var title in this.Titles.Where(t => x >= t.X && x < t.X + t.Width))
                return title.Index;
            return -1;
        }

        public void ShowOpen(int index)
        {
            this.open = index;
            this.NeedsDisplay = true;
        }

        public override bool AcceptsFirstMouse(NSEvent? theEvent) => true;

        public override void MouseEntered(NSEvent theEvent) => this.Point(theEvent, true);
        public override void MouseMoved(NSEvent theEvent) => this.Point(theEvent, true);
        public override void MouseExited(NSEvent theEvent) => this.Point(theEvent, false);

        void Point(NSEvent e, bool now)
        {
            this.over = now ? this.TitleAt(this.ConvertPointFromView(e.LocationInWindow, null).X) : -1;
            this.NeedsDisplay = true;
            if (now == this.inside)
                return;
            this.inside = now;
            this.PointerChanged?.Invoke(now);
        }

        public override void MouseDown(NSEvent theEvent)
        {
            if (this.Titles.Count == 0)
                this.menus.OpenCopy(this);
            else if (this.TitleAt(this.ConvertPointFromView(theEvent.LocationInWindow, null).X) is >= 0 and var index)
                this.menus.Open(index);
        }

        public override void DrawRect(CGRect dirtyRect)
        {
            var lit = this.open >= 0 ? this.open : this.over;
            var frames = this.Titles.Count == 0
                ? this.inside ? [this.Bounds] : Enumerable.Empty<CGRect>()
                : this.Titles.Where(t => t.Index == lit).Select(t => new CGRect(t.X, 0, t.Width, this.Bounds.Height));
            NSColor.FromWhite(1, 0.16f).SetFill();
            foreach (var frame in frames)
                NSBezierPath.FromRoundedRect(frame.Inset(1, 6), 7, 7).Fill();
        }
    }
}
