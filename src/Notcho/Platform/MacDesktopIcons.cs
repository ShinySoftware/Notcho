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
