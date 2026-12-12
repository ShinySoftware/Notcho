using System.Diagnostics;
using AppKit;
using Foundation;
using Shiny;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// macOS's Focus. It has no API an app may call, nor any way to read it without Full Disk Access. Shortcuts can set it,
/// so it's the user's own two shortcuts, run with the <c>shortcuts</c> tool: <see cref="OnShortcut"/> and
/// <see cref="OffShortcut"/>, each with a Set Focus action. Their names are fixed, so there's nothing to pick, and every
/// feature that turns Focus on (presentation mode, the Timer's work phases) shares them.
/// </summary>
[Singleton]
sealed class MacFocusMode : IFocusMode
{
    const string ShortcutsTool = "/usr/bin/shortcuts";
    public const string OnShortcut = "Notcho Focus On";
    public const string OffShortcut = "Notcho Focus Off";

    readonly MacFocusModeLocalized l;

    public MacFocusMode(Notcho.MacOS.MacFocusModeLocalized l) => this.l = l;

    public DesktopFocus Kind => File.Exists(ShortcutsTool) ? DesktopFocus.Focus : DesktopFocus.None;

    // macOS keeps a Focus's state where only Full Disk Access can read it.
    public bool? IsOn => null;

    public IReadOnlyList<string> ShortcutsMissing
    {
        get
        {
            var made = Shortcuts();
            return new[] { OnShortcut, OffShortcut }.Where(name => !made.Contains(name)).ToList();
        }
    }

    public void MakeShortcut(string name)
    {
        using var url = new NSUrl("shortcuts://create-shortcut?name=" + Uri.EscapeDataString(name));
        NSWorkspace.SharedWorkspace.OpenUrl(url);
    }

    public void Set(bool on)
    {
        var name = on ? OnShortcut : OffShortcut;
        // Asked first: "shortcuts run" of a missing shortcut only says it couldn't find it, in English.
        if (!Shortcuts().Contains(name))
            throw new InvalidOperationException(this.l.MakeShortcutFormat(name));
        this.Run(TimeSpan.FromSeconds(30), "run", name);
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

    /// <summary>Runs the shortcuts tool to the end. Throws with what it said when it fails, for whoever asked to show.</summary>
    void Run(TimeSpan timeout, params string[] args)
    {
        var info = new ProcessStartInfo(ShortcutsTool) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true };
        foreach (var arg in args)
            info.ArgumentList.Add(arg);
        var tool = Path.GetFileName(ShortcutsTool);
        using var process = Process.Start(info) ?? throw new InvalidOperationException(this.l.CouldntRunFormat(tool));
        // Both streams read alongside the wait, so neither fills up and the timeout holds.
        var errorRead = process.StandardError.ReadToEndAsync();
        _ = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(timeout))
        {
            process.Kill();
            throw new InvalidOperationException(this.l.DidntFinishFormat(tool));
        }
        var error = errorRead.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
            throw new InvalidOperationException(this.l.ToolFailedFormat(tool, error.Trim()));
    }
}
