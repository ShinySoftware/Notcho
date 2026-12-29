using System.Diagnostics;
using System.Text;
using AppKit;
using Foundation;
using ObjCRuntime;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// The controls of the window in front on a Mac, read through Accessibility (<see cref="MacAx"/>): its focused window's
/// tree, walked depth first in the order the app lists it, keeping what can be used (buttons, fields, checkboxes,
/// menus, links, tabs, sliders) and text and pictures that say something. Read only: nothing is pressed. A password
/// field is given by its role alone, never its value.
/// </summary>
/// <remarks>
/// An app that's slow to answer costs at most <see cref="Budget"/>: the walk stops there with what it has, and each
/// call waits no longer than <see cref="MacAx.MessagingTimeout"/>. Frames are Accessibility's, from the primary
/// display's top-left in points, which is how the screen tools measure the desktop.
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
            try
            {
                var walk = new Walk(most, Stopwatch.StartNew());
                walk.Visit(window, 0);
                return walk.Found;
            }
            finally
            {
                MacAx.CFRelease(window);
            }
        });
    }

    /// <summary>One walk of a window's tree: what's been kept, numbered as it's found, until there are enough or the time's up.</summary>
    sealed class Walk(int most, Stopwatch clock)
    {
        public List<ScreenElement> Found { get; } = [];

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
            this.Found.Add(new ScreenElement(
                $"e{this.Found.Count + 1}",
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
