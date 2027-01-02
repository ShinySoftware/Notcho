using System.Runtime.InteropServices;
using AppKit;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// The menu bar's own icons and the Dock's apps on a Mac, through Accessibility: Control Center's status items (by their
/// identifiers, <c>com.apple.menuextra.battery</c> and the rest), the Dock's application items (their titles, where their
/// apps are and whether they run), an app's windows (its <c>AXWindows</c>, minimised ones too), raised with <c>AXRaise</c>,
/// and files opened with an app through the workspace, as a drop on its icon does. Frames are Accessibility's, the
/// displays' points from the primary's top left, as the side notches' are.
/// </summary>
[Singleton]
sealed class MacDesktopIcons : IDesktopIcons
{
    const string AccessibilitySettings = "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility";
    const string ControlCenter = "com.apple.controlcenter";
    const string Dock = "com.apple.dock";
    const string Finder = "com.apple.finder";

    static readonly NSString Identifier = new("AXIdentifier");
    static readonly NSString Subrole = new("AXSubrole");
    static readonly NSString Url = new("AXURL");
    static readonly NSString Running = new("AXIsApplicationRunning");
    static readonly NSString WindowsAttribute = new("AXWindows");
    static readonly NSString Minimized = new("AXMinimized");
    static readonly NSString Raise = new("AXRaise");
    const string ApplicationItem = "AXApplicationDockItem";

    public bool IsTrusted => MacAx.AXIsProcessTrusted();

    public void RequestTrust()
    {
        using var key = new NSString("AXTrustedCheckOptionPrompt");
        using var options = NSDictionary.FromObjectAndKey(NSNumber.FromBoolean(true), key);
        MacAx.AXIsProcessTrustedWithOptions(options.Handle);
        var url = NSUrl.FromString(AccessibilitySettings);
        if (url != null)
            NSWorkspace.SharedWorkspace.OpenUrl(url);
    }

    static int? PidOf(string bundleId) => NSRunningApplication.GetRunningApplications(bundleId).FirstOrDefault()?.ProcessIdentifier;

    public IReadOnlyList<MenuBarIcon> MenuBarIcons()
    {
        if (!this.IsTrusted || PidOf(ControlCenter) is not { } pid)
            return [];
        return MacAx.WithApp<IReadOnlyList<MenuBarIcon>>(pid, [], app =>
        {
            var bar = MacAx.Copy(app, MacAx.ExtrasMenuBar);
            if (bar == IntPtr.Zero)
                return [];
            try
            {
                return MacAx.WithChildren(bar, children => children
                    .Select(c => (Kind: HoverRules.MenuBarKind(MacAx.Text(c, Identifier)), Frame: MacAx.FrameOf(c)))
                    .Where(c => c.Kind != null && c.Frame.Width > 0)
                    .Select(c => new MenuBarIcon(c.Kind!.Value, ToRect(c.Frame)))
                    .ToList());
            }
            finally
            {
                MacAx.CFRelease(bar);
            }
        });
    }

    public IReadOnlyList<DockIcon> DockIcons()
    {
        if (!this.IsTrusted || PidOf(Dock) is not { } pid)
            return [];
        return MacAx.WithApp<IReadOnlyList<DockIcon>>(pid, [], app => MacAx.WithChildren(app, lists => lists
            .SelectMany(list => MacAx.WithChildren(list, items => items
                .Where(i => MacAx.Text(i, Subrole) == ApplicationItem)
                .Select(i => new DockIcon(MacAx.Text(i, MacAx.Title) ?? "", PathOf(i), ToRect(MacAx.FrameOf(i)), Flag(i, Running)))
                .Where(i => i.Frame.Width > 0)
                .ToList()))
            .ToList()));
    }

    /// <summary>A Dock item's app, from its <c>AXURL</c>; null when it has none.</summary>
    static string? PathOf(IntPtr item)
    {
        var value = MacAx.Copy(item, Url);
        if (value == IntPtr.Zero)
            return null;
        using var url = Runtime.GetNSObject<NSUrl>(value, true);
        return url?.Path?.TrimEnd('/');
    }

    static bool Flag(IntPtr element, NSString attribute)
    {
        var value = MacAx.Copy(element, attribute);
        if (value == IntPtr.Zero)
            return false;
        using var number = Runtime.GetNSObject<NSNumber>(value, true);
        return number?.BoolValue == true;
    }

    static NSRunningApplication? AppOf(DockIcon icon)
        => icon.AppPath == null ? null : NSWorkspace.SharedWorkspace.RunningApplications.FirstOrDefault(a => a.BundleUrl?.Path?.TrimEnd('/') == icon.AppPath);

    public IReadOnlyList<DockWindow> WindowsOf(DockIcon icon)
    {
        if (!this.IsTrusted || AppOf(icon) is not { } running)
            return [];
        return MacAx.WithApp<IReadOnlyList<DockWindow>>(running.ProcessIdentifier, [], app =>
        {
            var list = MacAx.Copy(app, WindowsAttribute);
            if (list == IntPtr.Zero)
                return [];
            try
            {
                return Enumerable.Range(0, (int)MacAx.CFArrayGetCount(list))
                    .Select(i => MacAx.CFArrayGetValueAtIndex(list, i))
                    .Select(w => new DockWindow(MacAx.Text(w, MacAx.Title) ?? "", Flag(w, Minimized)) { Handle = new Held(MacAx.CFRetain(w)) })
                    .ToList();
            }
            finally
            {
                MacAx.CFRelease(list);
            }
        });
    }

    public void Bring(DockIcon icon, DockWindow window)
    {
        if (window.Handle is Held { Element: var element } && element != IntPtr.Zero)
        {
            if (window.IsMinimized)
            {
                using var no = NSNumber.FromBoolean(false);
                MacAx.AXUIElementSetAttributeValue(element, Minimized.Handle, no.Handle);
            }
            MacAx.AXUIElementPerformAction(element, Raise.Handle);
        }
        AppOf(icon)?.Activate(NSApplicationActivationOptions.ActivateAllWindows);
    }

    public void OpenFiles(DockIcon icon, IReadOnlyList<string> paths)
    {
        if (icon.AppPath == null || paths.Count == 0)
            return;
        var urls = paths.Select(NSUrl.CreateFileUrl).ToArray();
        using var app = NSUrl.CreateFileUrl(icon.AppPath);
        using var configuration = NSWorkspaceOpenConfiguration.Create();
        NSWorkspace.SharedWorkspace.OpenUrls(urls, app, configuration, (_, _) => { });
    }

    [DllImport("/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices")]
    static extern int AXUIElementCopyElementAtPosition(IntPtr application, float x, float y, out IntPtr element);

    static readonly NSString Parent = new("AXParent");
    static readonly NSString Role = new("AXRole");
    const string FinderWindowsScript = """
        with timeout of 2 seconds
            tell application "Finder"
                set out to ""
                repeat with w in Finder windows
                    set b to bounds of w
                    try
                        set p to POSIX path of (target of w as alias)
                    on error
                        set p to ""
                    end try
                    set out to out & (item 1 of b) & "," & (item 2 of b) & "," & (item 3 of b) & "," & (item 4 of b) & tab & p & linefeed
                end repeat
                return out
            end tell
        end timeout
        """;

    /// <summary>
    /// The Finder's folder under the pointer: the element there (Accessibility), and if it's the Finder's, the window it's
    /// in matched by its frame among the Finder's windows and their folders (Apple events); over no window of its own, the
    /// desktop, which is the Desktop folder.
    /// </summary>
    public string? FolderAt(Point pointer)
    {
        if (!this.IsTrusted || PidOf(Finder) is not { } finder)
            return null;
        var wide = MacAx.AXUIElementCreateSystemWide();
        if (wide == IntPtr.Zero)
            return null;
        try
        {
            MacAx.AXUIElementSetMessagingTimeout(wide, MacAx.MessagingTimeout);
            if (AXUIElementCopyElementAtPosition(wide, (float)pointer.X, (float)pointer.Y, out var element) != 0 || element == IntPtr.Zero)
                return null;
            try
            {
                if (MacAx.AXUIElementGetPid(element, out var pid) != 0 || pid != finder)
                    return null;
                var window = WindowOf(element);
                if (window == null)
                    return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                return FinderFolders().FirstOrDefault(f => Math.Abs(f.Frame.X - window.Value.X) < 3 && Math.Abs(f.Frame.Y - window.Value.Y) < 3 && Math.Abs(f.Frame.Width - window.Value.Width) < 3).Folder;
            }
            finally
            {
                MacAx.CFRelease(element);
            }
        }
        finally
        {
            MacAx.CFRelease(wide);
        }
    }

    /// <summary>The frame of the window an element is in, walking up its parents; null when it's in none (the desktop).</summary>
    static Rect? WindowOf(IntPtr element)
    {
        var current = MacAx.CFRetain(element);
        for (var depth = 0; depth < 40 && current != IntPtr.Zero; depth++)
        {
            if (MacAx.Text(current, Role) == "AXWindow")
            {
                var frame = ToRect(MacAx.FrameOf(current));
                MacAx.CFRelease(current);
                return frame;
            }
            var parent = MacAx.Copy(current, Parent);
            MacAx.CFRelease(current);
            current = parent;
        }
        if (current != IntPtr.Zero)
            MacAx.CFRelease(current);
        return null;
    }

    /// <summary>Every Finder window's frame and folder, from the Finder itself.</summary>
    static IReadOnlyList<(Rect Frame, string? Folder)> FinderFolders()
    {
        using var script = new NSAppleScript(FinderWindowsScript);
        using var result = script.ExecuteAndReturnError(out var error);
        if (error != null || result?.StringValue is not { } text)
            return [];
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t', 2))
            .Where(parts => parts.Length == 2 && parts[1].Length > 0)
            .Select(parts => (Bounds: parts[0].Split(',').Select(n => Double.TryParse(n, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : Double.NaN).ToArray(), Folder: parts[1].Length > 1 ? parts[1].TrimEnd('/') : parts[1]))
            .Where(w => w.Bounds.Length == 4 && w.Bounds.All(Double.IsFinite))
            .Select(w => (new Rect(w.Bounds[0], w.Bounds[1], w.Bounds[2] - w.Bounds[0], w.Bounds[3] - w.Bounds[1]), (string?)w.Folder))
            .ToList();
    }

    static Rect ToRect(CGRect r) => new(r.X, r.Y, r.Width, r.Height);

    /// <summary>A window's element, kept until the listing that made it is let go of.</summary>
    sealed class Held(IntPtr element)
    {
        public IntPtr Element { get; } = element;

        ~Held()
        {
            if (this.Element != IntPtr.Zero)
                MacAx.CFRelease(this.Element);
        }
    }
}
