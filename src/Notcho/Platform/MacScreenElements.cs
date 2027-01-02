using System.Diagnostics;
using System.Text;
using AppKit;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// The controls of the window in front on a Mac, read through Accessibility (<see cref="MacAx"/>): its focused window's
/// tree, walked depth first in the order the app lists it, keeping what can be used (buttons, fields, checkboxes,
/// menus, links, tabs, sliders) and text and pictures that say something; and used through the same Accessibility
/// (<see cref="Act"/>): pressed, focused, given text, picked from, scrolled, stepped, all as the app's own actions and
/// attributes, so the pointer never moves and no key is pressed. A password field is given by its role alone, never its
/// value, and is never typed into.
/// </summary>
/// <remarks>
/// An app that's slow to answer costs at most <see cref="Budget"/>: the walk stops there with what it has, and each
/// call waits no longer than <see cref="MacAx.MessagingTimeout"/>. Frames are Accessibility's, from the primary
/// display's top-left in points, which is how the screen tools measure the desktop. The last read's elements (and its
/// window) are held, retained, until the next read, so a step names one by its id.
/// </remarks>
[Singleton]
sealed class MacScreenElements : IScreenElements
{
    const string AccessibilitySettings = "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility";
    /// <summary>How deep the walk goes into a window's tree: past this it's layout, not controls.</summary>
    const int Deepest = 14;
    static readonly TimeSpan Budget = TimeSpan.FromSeconds(1.5);

    static readonly NSString FocusedWindow = new("AXFocusedWindow");
    static readonly NSString MainWindow = new("AXMainWindow");
    static readonly NSString Role = new("AXRole");
    static readonly NSString Subrole = new("AXSubrole");
    static readonly NSString Value = new("AXValue");
    static readonly NSString Enabled = new("AXEnabled");
    static readonly NSString Placeholder = new("AXPlaceholderValue");
    static readonly NSString FocusedKey = new("AXFocused");
    static readonly NSString Selected = new("AXSelected");
    static readonly NSString Parent = new("AXParent");
    static readonly NSString VerticalScrollBar = new("AXVerticalScrollBar");
    static readonly NSString HorizontalScrollBar = new("AXHorizontalScrollBar");
    static readonly NSString Contents = new("AXContents");
    /// <summary>How long an app has to carry out an action: pressing may open a sheet or a window before it answers.</summary>
    const float ActingTimeout = 1.5f;

    readonly Lock gate = new();
    Dictionary<string, IntPtr> kept = new(StringComparer.OrdinalIgnoreCase);
    IntPtr keptWindow;

    /// <summary>The roles that can be used, listed whether or not they say anything.</summary>
    static readonly HashSet<string> Usable =
    [
        "AXButton", "AXCheckBox", "AXRadioButton", "AXTextField", "AXTextArea", "AXSecureTextField", "AXComboBox",
        "AXPopUpButton", "AXMenuButton", "AXMenuItem", "AXMenuBarItem", "AXLink", "AXSlider", "AXIncrementor",
        "AXDisclosureTriangle", "AXTab", "AXSearchField", "AXColorWell", "AXDateField", "AXSwitch", "AXToggle"
    ];

    /// <summary>The roles listed only when they say something: what a person reads to find their way.</summary>
    static readonly HashSet<string> Telling = ["AXStaticText", "AXImage", "AXHeading", "AXCell", "AXRow"];

    public bool IsTrusted => MacAx.AXIsProcessTrusted();

    public void RequestTrust()
    {
        // The system's own prompt (once per app), then its settings at the list Notcho has to be ticked in.
        using var key = new NSString("AXTrustedCheckOptionPrompt");
        using var options = NSDictionary.FromObjectAndKey(NSNumber.FromBoolean(true), key);
        MacAx.AXIsProcessTrustedWithOptions(options.Handle);
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            var url = NSUrl.FromString(AccessibilitySettings);
            if (url != null)
                NSWorkspace.SharedWorkspace.OpenUrl(url);
        });
    }

    public IReadOnlyList<ScreenElement> Read(int processId, int most)
    {
        if (!this.IsTrusted || most <= 0)
            return [];
        return MacAx.WithApp<IReadOnlyList<ScreenElement>>(processId, [], app =>
        {
            var window = MacAx.Copy(app, FocusedWindow);
            if (window == IntPtr.Zero)
                window = MacAx.Copy(app, MainWindow);
            if (window == IntPtr.Zero)
                return [];
            var walk = new Walk(most, Stopwatch.StartNew());
            walk.Visit(window, 0);
            // The copy of the window is the one kept; each element kept was retained as it was found.
            this.Keep(window, walk.Handles);
            return walk.Found;
        });
    }

    /// <summary>Holds a read's window and elements for the steps after it, letting go of the last read's.</summary>
    void Keep(IntPtr window, Dictionary<string, IntPtr> handles)
    {
        Dictionary<string, IntPtr> old;
        IntPtr oldWindow;
        lock (this.gate)
        {
            old = this.kept;
            oldWindow = this.keptWindow;
            this.kept = handles;
            this.keptWindow = window;
        }
        foreach (var handle in old.Values)
            MacAx.CFRelease(handle);
        if (oldWindow != IntPtr.Zero)
            MacAx.CFRelease(oldWindow);
    }

    public bool CanAct => true;

    public bool CanTellFocus => true;

    static readonly NSString FocusedElement = new("AXFocusedUIElement");

    /// <summary>
    /// The control with the keyboard, asked of the whole system (<c>AXFocusedUIElement</c>), a password field by its role
    /// or subrole; with secure input on (a password field in front that the system keeps keys for) it's taken as one
    /// whatever it says.
    /// </summary>
    public ScreenFocus? Focused()
    {
        if (!this.IsTrusted)
            return null;
        var system = MacAx.AXUIElementCreateSystemWide();
        if (system == IntPtr.Zero)
            return null;
        try
        {
            MacAx.AXUIElementSetMessagingTimeout(system, MacAx.MessagingTimeout);
            var focused = MacAx.Copy(system, FocusedElement);
            if (focused == IntPtr.Zero)
                return null;
            try
            {
                if (MacAx.AXUIElementGetPid(focused, out var pid) != 0)
                    return null;
                var role = MacAx.Text(focused, Role);
                var subrole = MacAx.Text(focused, Subrole);
                var secure = role == "AXSecureTextField" || subrole == "AXSecureTextField" || IsSecureEventInputEnabled();
                var label = secure ? null : MacAx.Text(focused, MacAx.Title) ?? MacAx.Text(focused, MacAx.Description) ?? MacAx.Text(focused, Placeholder);
                using var app = NSRunningApplication.GetRunningApplication(pid);
                return new ScreenFocus(app?.LocalizedName ?? "", pid, role is { } r ? RoleName(r) : null, label, secure);
            }
            finally
            {
                MacAx.CFRelease(focused);
            }
        }
        finally
        {
            MacAx.CFRelease(system);
        }
    }

    /// <summary>
    /// The app whose window is at a point: Notcho's own when one of its windows that takes clicks is there (the notch, the
    /// panel, Settings; never its click-through overlays), else the front-most other window the window server has there,
    /// whatever its layer (a menu included).
    /// </summary>
    public (string App, int ProcessId)? AppAt(DrawPoint at)
    {
        if (OwnWindowAt(at))
            return ("Notcho", Environment.ProcessId);
        var window = MacWindowSnapper.OnScreen().FirstOrDefault(w => w.Pid != Environment.ProcessId && w.Bounds.Contains(new CGPoint(at.X, at.Y)));
        return window == null ? null : (window.App, window.Pid);
    }

    /// <summary>One of Notcho's own windows that takes clicks is at the point (in the desktop's points, y down).</summary>
    static bool OwnWindowAt(DrawPoint at)
    {
        var found = false;
        NSApplication.SharedApplication.InvokeOnMainThread(() =>
        {
            var primary = NSScreen.Screens.FirstOrDefault()?.Frame.Height ?? 0;
            var point = new CGPoint(at.X, primary - at.Y);
            found = NSApplication.SharedApplication.DangerousWindows.OfType<NSWindow>().Any(w => w.IsVisible && !w.IgnoresMouseEvents && w.Frame.Contains(point));
        });
        return found;
    }

    [System.Runtime.InteropServices.DllImport("/System/Library/Frameworks/Carbon.framework/Carbon")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.I1)]
    static extern bool IsSecureEventInputEnabled();

    public string? Act(string? id, ScreenAction action)
    {
        if (!this.IsTrusted)
            return "Notcho isn't allowed to use apps' controls: Accessibility is off for it.";
        lock (this.gate)
        {
            if (id == null)
                return action.Kind == ScreenActionKind.Scroll && this.keptWindow != IntPtr.Zero
                    ? Scroll(this.keptWindow, action, findInside: true)
                    : "Name a control by its id.";
            if (!this.kept.TryGetValue(id, out var element))
                return $"there's no {id} in the latest look.";
            MacAx.AXUIElementSetMessagingTimeout(element, ActingTimeout);
            return action.Kind switch
            {
                ScreenActionKind.Press => Press(element, id),
                ScreenActionKind.Focus => SetFocus(element) ? null : $"{id} can't take the focus.",
                ScreenActionKind.SetText => SetText(element, id, action.Text ?? ""),
                ScreenActionKind.Pick => Pick(element, id, action.Text ?? ""),
                ScreenActionKind.Scroll => Scroll(element, action, findInside: false),
                ScreenActionKind.Reveal => Perform(element, "AXScrollToVisible") ? null : $"{id} can't be scrolled into view.",
                ScreenActionKind.Increase => Repeat(element, "AXIncrement", action.Amount) ? null : $"{id} can't be stepped up.",
                ScreenActionKind.Decrease => Repeat(element, "AXDecrement", action.Amount) ? null : $"{id} can't be stepped down.",
                ScreenActionKind.ShowMenu => Perform(element, "AXShowMenu") ? null : $"{id} has no menu.",
                _ => "That can't be done."
            };
        }
    }

    // ── acting ──────────────────────────────────────────────────────────────────

    /// <summary>What a click does: the app's press, or for those that don't take one, picking or opening it.</summary>
    static string? Press(IntPtr element, string id)
    {
        foreach (var action in new[] { "AXPress", "AXPick", "AXConfirm", "AXOpen" })
        {
            var result = PerformResult(element, action);
            if (result == 0)
                return null;
            if (result != ActionUnsupported)
                return $"{id} didn't take the press (Accessibility error {result}).";
        }
        // A row or a cell is chosen rather than pressed.
        return Set(element, Selected, NSNumber.FromBoolean(true)) ? null : $"{id} can't be pressed.";
    }

    static bool SetFocus(IntPtr element) => Set(element, FocusedKey, NSNumber.FromBoolean(true));

    static string? SetText(IntPtr element, string id, string text)
    {
        var role = MacAx.Text(element, Role) ?? "";
        if (role == "AXSecureTextField" || MacAx.Text(element, Subrole) == "AXSecureTextField")
            return "it's a password field, which the Assistant never types into.";
        SetFocus(element);
        using var value = new NSString(text);
        return Set(element, Value, value) ? null : $"{id}'s text can't be set.";
    }

    /// <summary>
    /// An option picked: a combo box's text set to it; a pop-up's menu opened and its item pressed (closed again when it
    /// hasn't one); a list's, a table's, a tab group's or a radio group's child with that text chosen.
    /// </summary>
    static string? Pick(IntPtr element, string id, string option)
    {
        var role = MacAx.Text(element, Role) ?? "";
        if (role is "AXComboBox" && Settable(element, Value))
        {
            using var value = new NSString(option);
            return Set(element, Value, value) ? null : $"{id}'s text can't be set.";
        }
        if (role is "AXPopUpButton" or "AXMenuButton" or "AXMenuBarItem")
        {
            if (!Perform(element, "AXPress"))
                return $"{id}'s menu won't open.";
            Thread.Sleep(150);
            var items = MenuItems(element);
            try
            {
                if (Match(items, option) is { } item)
                    return Perform(item.Handle, "AXPress") ? null : $"\"{option}\" can't be picked.";
                Perform(element, "AXCancel");
                MacAx.WithChildren(element, children =>
                {
                    foreach (var menu in children.Where(c => MacAx.Text(c, Role) == "AXMenu"))
                        Perform(menu, "AXCancel");
                    return 0;
                });
                return $"{id} has no option \"{option}\". Its options: {String.Join(", ", items.Select(i => i.Title).Take(30))}.";
            }
            finally
            {
                foreach (var held in items)
                    MacAx.CFRelease(held.Handle);
            }
        }
        // A list or a group: the child that says it.
        var children = Titled(element, 0);
        try
        {
            if (Match(children, option) is not { } child)
                return $"{id} has no option \"{option}\".";
            var childRole = MacAx.Text(child.Handle, Role) ?? "";
            if (childRole is "AXRow" or "AXCell" or "AXStaticText" && Set(child.Handle, Selected, NSNumber.FromBoolean(true)))
                return null;
            return Press(child.Handle, id);
        }
        finally
        {
            foreach (var held in children)
                MacAx.CFRelease(held.Handle);
        }
    }

    /// <summary>The menu items of a pop-up's open menu, each retained, with its title.</summary>
    static List<(IntPtr Handle, string Title)> MenuItems(IntPtr popup)
    {
        var found = new List<(IntPtr, string)>();
        MacAx.WithChildren(popup, children =>
        {
            foreach (var menu in children.Where(c => MacAx.Text(c, Role) == "AXMenu"))
                MacAx.WithChildren(menu, items =>
                {
                    foreach (var item in items)
                    {
                        var title = MacAx.Text(item, MacAx.Title);
                        if (title != null)
                            found.Add((MacAx.CFRetain(item), title));
                    }
                    return 0;
                });
            return 0;
        });
        return found;
    }

    /// <summary>Descendants of a list or a group that say something, each retained, with what they say (three levels down at most).</summary>
    static List<(IntPtr Handle, string Title)> Titled(IntPtr element, int depth)
    {
        var found = new List<(IntPtr, string)>();
        if (depth > 3)
            return found;
        MacAx.WithChildren(element, children =>
        {
            foreach (var child in children.Take(500))
            {
                var title = MacAx.Text(child, MacAx.Title) ?? MacAx.Text(child, Value) ?? MacAx.Text(child, MacAx.Description);
                if (title != null)
                    found.Add((MacAx.CFRetain(child), title));
                else
                    found.AddRange(Titled(child, depth + 1));
            }
            return 0;
        });
        return found;
    }

    /// <summary>The option that says exactly what's asked (any case), else the first that starts with it.</summary>
    static (IntPtr Handle, string Title)? Match(List<(IntPtr Handle, string Title)> options, string wanted)
    {
        var exact = options.Where(o => String.Equals(o.Title.Trim(), wanted.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToList();
        if (exact.Count > 0)
            return exact[0];
        var start = options.Where(o => o.Title.Trim().StartsWith(wanted.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToList();
        return start.Count > 0 ? start[0] : null;
    }

    /// <summary>
    /// A scroll area moved by pages: the one the element is in (or, for the window, the first inside it), its scroll bar's
    /// value moved by as much of it as a page shows.
    /// </summary>
    static string? Scroll(IntPtr element, ScreenAction action, bool findInside)
    {
        var area = findInside ? FirstScrollArea(element, 0) : EnclosingScrollArea(element);
        if (area == IntPtr.Zero)
            return "there's nothing to scroll there.";
        try
        {
            var vertical = action.Direction is ScrollDirection.Up or ScrollDirection.Down;
            var bar = MacAx.Copy(area, vertical ? VerticalScrollBar : HorizontalScrollBar);
            if (bar == IntPtr.Zero)
                return vertical ? "it doesn't scroll up and down." : "it doesn't scroll sideways.";
            try
            {
                var now = Number(bar, Value) ?? 0;
                var page = PageFraction(area, vertical);
                var sign = action.Direction is ScrollDirection.Down or ScrollDirection.Right ? 1 : -1;
                var next = Math.Clamp(now + sign * page * Math.Max(1, action.Amount), 0, 1);
                return Set(bar, Value, NSNumber.FromDouble(next)) ? null : "it won't scroll.";
            }
            finally
            {
                MacAx.CFRelease(bar);
            }
        }
        finally
        {
            MacAx.CFRelease(area);
        }
    }

    /// <summary>How much of a scroll bar's range a page is: what's shown over what's hidden, or a tenth where it won't say.</summary>
    static double PageFraction(IntPtr area, bool vertical)
    {
        var shown = MacAx.FrameOf(area);
        var contents = MacAx.Copy(area, Contents);
        if (contents == IntPtr.Zero)
            return 0.1;
        try
        {
            var all = MacAx.WithChildren(area, children => children.Select(MacAx.FrameOf).OrderByDescending(f => vertical ? f.Height : f.Width).FirstOrDefault());
            var whole = vertical ? (double)all.Height : all.Width;
            var visible = vertical ? (double)shown.Height : shown.Width;
            return whole > visible + 1 ? Math.Clamp(visible * 0.9 / (whole - visible), 0.02, 1) : 1;
        }
        finally
        {
            MacAx.CFRelease(contents);
        }
    }

    /// <summary>The scroll area an element is in, retained; zero when it's in none.</summary>
    static IntPtr EnclosingScrollArea(IntPtr element)
    {
        var current = MacAx.CFRetain(element);
        for (var depth = 0; depth < 30 && current != IntPtr.Zero; depth++)
        {
            if (MacAx.Text(current, Role) == "AXScrollArea")
                return current;
            var parent = MacAx.Copy(current, Parent);
            MacAx.CFRelease(current);
            current = parent;
        }
        if (current != IntPtr.Zero)
            MacAx.CFRelease(current);
        return IntPtr.Zero;
    }

    /// <summary>The first scroll area inside a window, retained, widest first among siblings; zero when there's none.</summary>
    static IntPtr FirstScrollArea(IntPtr element, int depth)
    {
        if (depth > 8)
            return IntPtr.Zero;
        return MacAx.WithChildren(element, children =>
        {
            var areas = children.Where(c => MacAx.Text(c, Role) == "AXScrollArea").OrderByDescending(c => MacAx.FrameOf(c).Width * MacAx.FrameOf(c).Height).ToList();
            if (areas.Count > 0)
                return MacAx.CFRetain(areas[0]);
            foreach (var child in children)
            {
                var inside = FirstScrollArea(child, depth + 1);
                if (inside != IntPtr.Zero)
                    return inside;
            }
            return IntPtr.Zero;
        });
    }

    const int ActionUnsupported = -25206;

    static int PerformResult(IntPtr element, string action)
    {
        using var name = new NSString(action);
        return MacAx.AXUIElementPerformAction(element, name.Handle);
    }

    static bool Perform(IntPtr element, string action) => PerformResult(element, action) == 0;

    static bool Repeat(IntPtr element, string action, int times)
        => Enumerable.Range(0, Math.Max(1, times)).All(_ => Perform(element, action));

    static bool Set(IntPtr element, NSString attribute, NSObject value)
        => MacAx.AXUIElementSetAttributeValue(element, attribute.Handle, value.Handle) == 0;

    static bool Settable(IntPtr element, NSString attribute)
        => MacAx.AXUIElementIsAttributeSettable(element, attribute.Handle, out var settable) == 0 && settable;

    static double? Number(IntPtr element, NSString attribute)
    {
        var value = MacAx.Copy(element, attribute);
        if (value == IntPtr.Zero)
            return null;
        using var number = Runtime.GetNSObject(value, true) as NSNumber;
        return number?.DoubleValue;
    }

    /// <summary>One walk of a window's tree: what's been kept, numbered as it's found, until there are enough or the time's up.</summary>
    sealed class Walk(int most, Stopwatch clock)
    {
        public List<ScreenElement> Found { get; } = [];

        /// <summary>The element behind each control kept, retained, by its id.</summary>
        public Dictionary<string, IntPtr> Handles { get; } = new(StringComparer.OrdinalIgnoreCase);

        bool Done => this.Found.Count >= most || clock.Elapsed > Budget;

        public void Visit(IntPtr element, int depth)
        {
            if (this.Done)
                return;
            var role = MacAx.Text(element, Role) ?? "";
            if (depth > 0)
                this.Keep(element, role);
            // A control's insides (a field's text, a button's picture) aren't controls of their own.
            if (depth >= Deepest || Usable.Contains(role))
                return;
            MacAx.WithChildren(element, children =>
            {
                foreach (var child in children.TakeWhile(_ => !this.Done))
                    this.Visit(child, depth + 1);
                return 0;
            });
        }

        void Keep(IntPtr element, string role)
        {
            var subrole = MacAx.Text(element, Subrole);
            var secure = role == "AXSecureTextField" || subrole == "AXSecureTextField";
            var usable = Usable.Contains(role);
            if (!usable && !Telling.Contains(role))
                return;
            var frame = MacAx.FrameOf(element);
            if (frame.Width < 2 || frame.Height < 2)
                return;
            var label = MacAx.Text(element, MacAx.Title) ?? MacAx.Text(element, MacAx.Description) ?? MacAx.Text(element, Placeholder) ?? MacAx.Text(element, MacAx.Help);
            var value = secure ? null : MacAx.Text(element, Value);
            // Text says what it is in its value.
            if (role == "AXStaticText" && label == null)
            {
                label = value;
                value = null;
            }
            if (!usable && label == null)
                return;
            var id = $"e{this.Found.Count + 1}";
            this.Handles[id] = MacAx.CFRetain(element);
            this.Found.Add(new ScreenElement(
                id,
                RoleName(secure ? "AXSecureTextField" : role),
                secure ? null : label,
                value,
                new CaptureRect(frame.X, frame.Y, frame.Width, frame.Height),
                secure,
                IsEnabled(element)));
        }
    }

    /// <summary>A role in plain words: <c>AXPopUpButton</c> is "pop up button".</summary>
    static string RoleName(string role)
    {
        var name = role.StartsWith("AX", StringComparison.Ordinal) ? role[2..] : role;
        var words = new StringBuilder(name.Length + 4);
        foreach (var (letter, index) in name.Select((c, i) => (c, i)))
        {
            if (index > 0 && Char.IsUpper(letter))
                words.Append(' ');
            words.Append(Char.ToLowerInvariant(letter));
        }
        return words.Length > 0 ? words.ToString() : "element";
    }

    /// <summary>Whether it can be used now; one that doesn't say is taken as usable.</summary>
    static bool IsEnabled(IntPtr element)
    {
        var value = MacAx.Copy(element, Enabled);
        if (value == IntPtr.Zero)
            return true;
        using var answer = Runtime.GetNSObject(value, true);
        return (answer as NSNumber)?.BoolValue ?? true;
    }
}
