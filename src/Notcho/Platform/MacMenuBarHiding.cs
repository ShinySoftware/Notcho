using System.Runtime.InteropServices;
using Foundation;
using ObjCRuntime;
using Shiny;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// macOS's "Automatically hide and show the menu bar", for the plate to take the menu bar's place: read from the global
/// <c>_HIHideMenuBar</c> setting, and changed through System Events (its dock preferences' <c>autohide menu bar</c>), as
/// System Settings would, so every app hears of it at once. That needs the Automation permission for System Events, asked
/// the first time.
/// </summary>
[Singleton]
sealed class MacMenuBarHiding(Notcho.MacOS.MacMenuBarHidingLocalized l) : IMenuBarHiding
{
    const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    /// <summary>The value of <c>kCFPreferencesAnyApplication</c>: the global domain.</summary>
    const string Global = "kCFPreferencesAnyApplication";
    /// <summary>AppleScript's "not allowed to send Apple events": the Automation permission was refused.</summary>
    const int NotPermitted = -1743;

    [DllImport(CoreFoundationLib)]
    static extern IntPtr CFPreferencesCopyAppValue(IntPtr key, IntPtr applicationId);

    [DllImport(CoreFoundationLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool CFPreferencesAppSynchronize(IntPtr applicationId);

    public bool HidesItself
    {
        get
        {
            using var app = new NSString(Global);
            using var name = new NSString("_HIHideMenuBar");
            // Another app's setting: synchronised first, or what's read may be what was cached at the last read.
            CFPreferencesAppSynchronize(app.Handle);
            var value = CFPreferencesCopyAppValue(name.Handle, app.Handle);
            if (value == IntPtr.Zero)
                return false;
            using var number = Runtime.GetNSObject<NSNumber>(value, owns: true);
            return number?.BoolValue ?? false;
        }
    }

    /// <summary>
    /// Asked twice before giving up: System Events quits when it's been idle, and the first ask that starts it again can fail
    /// while it does.
    /// </summary>
    public void SetHidesItself(bool hides)
    {
        try
        {
            this.Ask(hides);
        }
        catch (InvalidOperationException ex) when (ex.Message != l.AllowSystemEvents)
        {
            Thread.Sleep(500);
            this.Ask(hides);
        }
    }

    void Ask(bool hides)
    {
        using var script = new NSAppleScript($"with timeout of 10 seconds\ntell application \"System Events\" to tell dock preferences to set autohide menu bar to {(hides ? "true" : "false")}\nend timeout");
        using var result = script.ExecuteAndReturnError(out var error);
        if (error == null)
            return;
        using var key = new NSString("NSAppleScriptErrorNumber");
        if (error.ObjectForKey(key) is NSNumber { Int32Value: NotPermitted })
            throw new InvalidOperationException(l.AllowSystemEvents);
        using var message = new NSString("NSAppleScriptErrorMessage");
        using var number = new NSString("NSAppleScriptErrorNumber");
        throw new InvalidOperationException(l.UnchangedFormat($"{error.ObjectForKey(message)} ({error.ObjectForKey(number)})"));
    }
}
