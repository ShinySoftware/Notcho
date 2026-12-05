using System.Diagnostics;
using System.Runtime.InteropServices;
using AppKit;
using Foundation;
using ObjCRuntime;
using Shiny;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.MacOS;

/// <summary>
/// The desktop's icons and the Dock, by the settings a person would change with <c>defaults</c>: Finder's
/// <c>CreateDesktop</c> and the Dock's <c>autohide</c>. Each takes effect when its app starts again, so Finder
/// (which reopens its windows) and the Dock are relaunched after a change.
/// </summary>
/// <remarks>
/// Light and dark mode go through SkyLight, the window server's framework, the way System Settings' own
/// Appearance buttons do: <c>SLSSetAppearanceThemeLegacy</c> and its Auto switch. It's private, but needs no
/// permission. Where those calls aren't there, System Events is asked through AppleScript instead, which needs
/// the Automation permission the first time (and can't put Auto back).
/// <para>
/// Focus has no API an app may call, nor any way to read it without Full Disk Access. Shortcuts can set it, so
/// it's the user's own two shortcuts, run with the <c>shortcuts</c> tool: <see cref="FocusOnShortcut"/> and
/// <see cref="FocusOffShortcut"/>, each with a Set Focus action. Their names are fixed, so there's nothing to pick.
/// </para>
/// </remarks>
[Singleton]
sealed class MacPresentationDesktop : IPresentationDesktop
{
    const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    const string SkyLightLib = "/System/Library/PrivateFrameworks/SkyLight.framework/SkyLight";
    const string Finder = "com.apple.finder";
    /// <summary>The value of <c>kCFPreferencesAnyApplication</c>: the global domain.</summary>
    const string Global = "kCFPreferencesAnyApplication";
    /// <summary>AppleScript's "not allowed to send Apple events": the Automation permission was refused.</summary>
    const int NotPermitted = -1743;
    const string Dock = "com.apple.dock";
    const string ShortcutsTool = "/usr/bin/shortcuts";
    public const string FocusOnShortcut = "Notcho Focus On";
    public const string FocusOffShortcut = "Notcho Focus Off";

    readonly MacPresentationDesktopLocalized l;

    public MacPresentationDesktop(Notcho.MacOS.MacPresentationDesktopLocalized l) => this.l = l;

    [DllImport(CoreFoundationLib)]
    static extern IntPtr CFPreferencesCopyAppValue(IntPtr key, IntPtr applicationId);

    [DllImport(CoreFoundationLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool CFPreferencesAppSynchronize(IntPtr applicationId);

    [DllImport(SkyLightLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool SLSGetAppearanceThemeLegacy();

    [DllImport(SkyLightLib)]
    static extern void SLSSetAppearanceThemeLegacy([MarshalAs(UnmanagedType.I1)] bool dark);

    [DllImport(SkyLightLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool SLSGetAppearanceThemeSwitchesAutomatically();

    [DllImport(SkyLightLib)]
    static extern void SLSSetAppearanceThemeSwitchesAutomatically([MarshalAs(UnmanagedType.I1)] bool automatic);

    /// <summary>SkyLight has all four appearance calls on this macOS.</summary>
    static readonly Lazy<bool> HasSkyLight = new(() =>
    {
        if (!NativeLibrary.TryLoad(SkyLightLib, out var library))
            return false;
        string[] names = ["SLSGetAppearanceThemeLegacy", "SLSSetAppearanceThemeLegacy", "SLSGetAppearanceThemeSwitchesAutomatically", "SLSSetAppearanceThemeSwitchesAutomatically"];
        return names.All(n => NativeLibrary.TryGetExport(library, n, out _));
    });

    public bool CanHideIcons => true;

    public bool CanHideDock => true;

    public string DockName => "Dock";

    // Finder shows the icons unless told not to; the Dock stays put unless told to hide.
    public bool IconsHidden => !ReadBool(Finder, "CreateDesktop", true);

    public bool DockHidden => ReadBool(Dock, "autohide", false);

    public void SetIconsHidden(bool hidden)
    {
        if (hidden)
            this.Run("/usr/bin/defaults", "write", Finder, "CreateDesktop", "-bool", "false");
        else
            this.Run("/usr/bin/defaults", "delete", Finder, "CreateDesktop");
        this.Run("/usr/bin/killall", "Finder");
    }

    public void SetDockHidden(bool hidden)
    {
        this.Run("/usr/bin/defaults", "write", Dock, "autohide", "-bool", hidden ? "true" : "false");
        this.Run("/usr/bin/killall", "Dock");
    }

    public bool CanSetAppearance => true;

    public DesktopAppearance? Appearance
    {
        get
        {
            if (HasSkyLight.Value)
                return SLSGetAppearanceThemeSwitchesAutomatically() ? DesktopAppearance.Auto : SLSGetAppearanceThemeLegacy() ? DesktopAppearance.Dark : DesktopAppearance.Light;
            if (ReadBool(Global, "AppleInterfaceStyleSwitchesAutomatically", false))
                return DesktopAppearance.Auto;
            return ReadString(Global, "AppleInterfaceStyle") == "Dark" ? DesktopAppearance.Dark : DesktopAppearance.Light;
        }
    }

    public void SetAppearance(DesktopAppearance appearance)
    {
        if (HasSkyLight.Value)
        {
            if (appearance == DesktopAppearance.Auto)
            {
                SLSSetAppearanceThemeSwitchesAutomatically(true);
                return;
            }
            // Auto left on would turn it back at sunset or sunrise.
            if (SLSGetAppearanceThemeSwitchesAutomatically())
                SLSSetAppearanceThemeSwitchesAutomatically(false);
            SLSSetAppearanceThemeLegacy(appearance == DesktopAppearance.Dark);
            return;
        }

        // System Events has no Auto: what it showed is the nearest thing.
        var dark = appearance == DesktopAppearance.Dark || (appearance == DesktopAppearance.Auto && this.Appearance == DesktopAppearance.Dark);
        using var script = new NSAppleScript($"with timeout of 10 seconds\ntell application \"System Events\" to tell appearance preferences to set dark mode to {(dark ? "true" : "false")}\nend timeout");
        using var result = script.ExecuteAndReturnError(out var error);
        if (error == null)
            return;
        using var key = new NSString("NSAppleScriptErrorNumber");
        if (error.ObjectForKey(key) is NSNumber { Int32Value: NotPermitted })
            throw new InvalidOperationException(this.l.AllowSystemEvents);
        throw new InvalidOperationException(this.l.AppearanceUnchanged);
    }

    public DesktopFocus FocusKind => File.Exists(ShortcutsTool) ? DesktopFocus.Focus : DesktopFocus.None;

    // macOS keeps a Focus's state where only Full Disk Access can read it.
    public bool? FocusOn => null;

    public IReadOnlyList<string> FocusShortcutsMissing
    {
        get
        {
            var made = Shortcuts();
            return new[] { FocusOnShortcut, FocusOffShortcut }.Where(name => !made.Contains(name)).ToList();
        }
    }

    public void MakeFocusShortcut(string name)
    {
        using var url = new NSUrl("shortcuts://create-shortcut?name=" + Uri.EscapeDataString(name));
        NSWorkspace.SharedWorkspace.OpenUrl(url);
    }

    public void SetFocus(bool on)
    {
        var name = on ? FocusOnShortcut : FocusOffShortcut;
        // Asked first: "shortcuts run" of a missing shortcut only says it couldn't find it, in English.
        if (!Shortcuts().Contains(name))
            throw new InvalidOperationException(this.l.MakeShortcutFormat(name));
        this.Run(ShortcutsTool, TimeSpan.FromSeconds(30), "run", name);
    }

    /// <summary>The names of the user's shortcuts.</summary>
    static HashSet<string> Shortcuts()
    {
        var info = new ProcessStartInfo(ShortcutsTool) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        info.ArgumentList.Add("list");
        using var process = Process.Start(info);
        if (process == null)
            return [];
        // Both streams read alongside the wait, so neither fills up and the timeout holds.
        var output = process.StandardOutput.ReadToEndAsync();
        _ = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(5000))
        {
            process.Kill();
            return [];
        }
        return output.GetAwaiter().GetResult().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
    }

    static string? ReadString(string domain, string key)
    {
        using var app = new NSString(domain);
        using var name = new NSString(key);
        CFPreferencesAppSynchronize(app.Handle);
        var value = CFPreferencesCopyAppValue(name.Handle, app.Handle);
        if (value == IntPtr.Zero)
            return null;
        using var text = Runtime.GetNSObject<NSObject>(value, owns: true);
        return (text as NSString)?.ToString();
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
    void Run(string file, params string[] args) => this.Run(file, TimeSpan.FromSeconds(5), args);

    void Run(string file, TimeSpan timeout, params string[] args)
    {
        var info = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true };
        foreach (var arg in args)
            info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new InvalidOperationException(this.l.CouldntRunFormat(Path.GetFileName(file)));
        // Both streams read alongside the wait, so neither fills up and the timeout holds.
        var errorRead = process.StandardError.ReadToEndAsync();
        _ = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(timeout))
        {
            process.Kill();
            throw new InvalidOperationException(this.l.DidntFinishFormat(Path.GetFileName(file)));
        }
        var error = errorRead.GetAwaiter().GetResult();
        // "defaults delete" of a setting that isn't there, and killall of an app that isn't running, are fine.
        var harmless = args.FirstOrDefault() == "delete" || Path.GetFileName(file) == "killall";
        if (process.ExitCode != 0 && !harmless)
            throw new InvalidOperationException(this.l.ToolFailedFormat(Path.GetFileName(file), error.Trim()));
    }
}
