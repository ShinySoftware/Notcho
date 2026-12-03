using System.Diagnostics;
using System.Runtime.InteropServices;
using Foundation;
using ObjCRuntime;
using Shiny;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// The desktop's icons and the Dock, by the settings a person would change with <c>defaults</c>: Finder's
/// <c>CreateDesktop</c> and the Dock's <c>autohide</c>. Each takes effect when its app starts again, so Finder
/// (which reopens its windows) and the Dock are relaunched after a change.
/// </summary>
[Singleton]
sealed class MacPresentationDesktop : IPresentationDesktop
{
    const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    const string Finder = "com.apple.finder";
    const string Dock = "com.apple.dock";

    [DllImport(CoreFoundationLib)]
    static extern IntPtr CFPreferencesCopyAppValue(IntPtr key, IntPtr applicationId);

    [DllImport(CoreFoundationLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool CFPreferencesAppSynchronize(IntPtr applicationId);

    public bool CanHideIcons => true;

    public bool CanHideDock => true;

    public string DockName => "Dock";

    // Finder shows the icons unless told not to; the Dock stays put unless told to hide.
    public bool IconsHidden => !ReadBool(Finder, "CreateDesktop", true);

    public bool DockHidden => ReadBool(Dock, "autohide", false);

    public void SetIconsHidden(bool hidden)
    {
        if (hidden)
            Run("/usr/bin/defaults", "write", Finder, "CreateDesktop", "-bool", "false");
        else
            Run("/usr/bin/defaults", "delete", Finder, "CreateDesktop");
        Run("/usr/bin/killall", "Finder");
    }

    public void SetDockHidden(bool hidden)
    {
        Run("/usr/bin/defaults", "write", Dock, "autohide", "-bool", hidden ? "true" : "false");
        Run("/usr/bin/killall", "Dock");
    }

    static bool ReadBool(string domain, string key, bool fallback)
    {
        using var app = new NSString(domain);
        using var name = new NSString(key);
        // Another app's settings: synchronised first, or what's read may be what was cached at the last read.
        CFPreferencesAppSynchronize(app.Handle);
        var value = CFPreferencesCopyAppValue(name.Handle, app.Handle);
        if (value == IntPtr.Zero)
            return fallback;
        using var number = Runtime.GetNSObject<NSNumber>(value, owns: true);
        return number?.BoolValue ?? fallback;
    }

    /// <summary>Runs a system tool to the end. Throws with what it said when it fails, for the deck to show.</summary>
    static void Run(string file, params string[] args)
    {
        var info = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true };
        foreach (var arg in args)
            info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new InvalidOperationException($"Couldn't run {Path.GetFileName(file)}.");
        var error = process.StandardError.ReadToEnd();
        process.StandardOutput.ReadToEnd();
        if (!process.WaitForExit(5000))
        {
            process.Kill();
            throw new InvalidOperationException($"{Path.GetFileName(file)} didn't finish.");
        }
        // "defaults delete" of a setting that isn't there, and killall of an app that isn't running, are fine.
        var harmless = args.FirstOrDefault() == "delete" || Path.GetFileName(file) == "killall";
        if (process.ExitCode != 0 && !harmless)
            throw new InvalidOperationException($"{Path.GetFileName(file)} failed: {error.Trim()}");
    }
}
