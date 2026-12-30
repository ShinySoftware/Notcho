using System.Diagnostics;
using AppKit;
using Foundation;
using Shiny;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>The pasteboard, Finder, the Trash, AirDrop and Gatekeeper.</summary>
[Singleton]
sealed class MacFileActions : IFileActions
{
    readonly MacFileActionsLocalized l;

    public MacFileActions(Notcho.MacOS.MacFileActionsLocalized l) => this.l = l;

    /// <summary>File URLs on the pasteboard, so ⌘V in Finder copies the files there.</summary>
    public void Copy(IReadOnlyList<string> paths)
    {
        var urls = paths.Select(p => (INSPasteboardWriting)NSUrl.CreateFileUrl(p, null)).ToArray();
        if (urls.Length == 0)
            return;

        var board = NSPasteboard.GeneralPasteboard;
        board.ClearContents();
        board.WriteObjects(urls);
    }

    public void Reveal(IReadOnlyList<string> paths)
        => NSWorkspace.SharedWorkspace.ActivateFileViewer(paths.Select(p => NSUrl.CreateFileUrl(p, null)).ToArray());

    public string FileManagerName => "Finder";

    /// <summary>Asks Finder to empty the Trash (Automation, asked for once): reading ~/.Trash needs Full Disk Access.</summary>
    public async Task<bool> EmptyTrashAsync()
        => await Run("/usr/bin/osascript", "-e", "tell application \"Finder\" to empty trash").ConfigureAwait(false) is { ExitCode: 0 };

    public void Open(string path)
        => NSWorkspace.SharedWorkspace.OpenUrl(NSUrl.CreateFileUrl(path, null));

    public bool CanTrash => true;

    /// <summary>
    /// Each path into the Trash through <c>NSFileManager.TrashItem</c>, as Finder's Move to Trash does (so Put Back works),
    /// one at a time off the main thread. Never deletes: what the Trash won't take (another user's, a disk without one) is
    /// left where it is and listed.
    /// </summary>
    public Task<TrashResult> MoveToTrashAsync(IReadOnlyList<string> paths) => Task.Run(() =>
    {
        var left = new List<string>();
        var moved = 0;
        foreach (var path in paths)
        {
            var there = File.Exists(path) || Directory.Exists(path);
            var url = NSUrl.CreateFileUrl(path, null);
            var trashed = there && NSFileManager.DefaultManager.TrashItem(url, out _, out _);
            if (trashed)
                moved++;
            else
                left.Add(path);
        }
        return new TrashResult(moved, left);
    });

    public string? ShareName => "AirDrop";

    public string ShareSymbol => "dot.radiowaves.left.and.right";

    public void Share(IReadOnlyList<string> paths)
    {
        var items = paths.Select(p => (NSObject)NSUrl.CreateFileUrl(p, null)).ToArray();
        var service = NSSharingService.GetSharingService(NSSharingServiceName.SendViaAirDrop);
        if (items.Length > 0 && service != null && service.CanPerformWithItems(items))
        {
            NSApplication.SharedApplication.Activate();
            service.PerformWithItems(items);
        }
    }

    public bool CanRemoveQuarantine(string path)
        => path.EndsWith(".app", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(path, "Contents", "Info.plist"));

    /// <remarks>
    /// <para>
    /// What "Open Anyway" in Privacy &amp; Security does for one launch, made to stick: the quarantine flag
    /// is what sends a downloaded app to Gatekeeper, so with it gone (from every file in the bundle) the
    /// app opens like one built here. An app whose signature is broken or missing still won't run on Apple
    /// silicon - that's the "is damaged" message - so it's re-signed ad hoc, after clearing the extended
    /// attributes codesign refuses to sign over. A valid signature is left alone: re-signing would change
    /// who the app is to the keychain and to privacy permissions.
    /// </para>
    /// <para>
    /// An app the user can't write to (one installed for all users) is done again as an administrator,
    /// which asks for their password.
    /// </para>
    /// </remarks>
    public async Task<string> RemoveQuarantineAsync(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var result = await Run("/bin/sh", "-c", TrustScript, "sh", path).ConfigureAwait(false)
            ?? throw new InvalidOperationException(this.l.ShellNotStarted);

        if (result.ExitCode != 0 && result.Error.Contains("Permission denied", StringComparison.Ordinal))
        {
            result = await Run(
                "/usr/bin/osascript",
                "-e", "on run argv",
                "-e", "do shell script \"/bin/sh -c \" & quoted form of item 1 of argv & \" sh \" & quoted form of item 2 of argv with administrator privileges",
                "-e", "end run",
                TrustScript, path).ConfigureAwait(false)
                ?? throw new InvalidOperationException(this.l.PromptNotShown);
            if (result.Error.Contains("(-128)", StringComparison.Ordinal))
                throw new InvalidOperationException(this.l.Cancelled);
        }

        if (result.ExitCode != 0)
        {
            // macOS guards apps against changes by other apps unless allowed under App Management.
            if (result.Error.Contains("Operation not permitted", StringComparison.Ordinal))
                throw new InvalidOperationException(this.l.AppManagement);
            var detail = result.Error.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
            throw new InvalidOperationException(detail ?? this.l.NotChangedFormat(name));
        }

        var quarantined = result.Output.Contains("quarantined", StringComparison.Ordinal);
        var resigned = result.Output.Contains("resigned", StringComparison.Ordinal);
        return (quarantined, resigned) switch
        {
            (true, true) => this.l.TrustedResignedFormat(name),
            (true, false) => this.l.TrustedFormat(name),
            (false, true) => this.l.ResignedFormat(name),
            _ => this.l.NothingToDoFormat(name)
        };
    }

    // $1 the app. Prints "quarantined" when it was, and "resigned" when its signature had to be replaced.
    const string TrustScript = """
        app="$1"
        /usr/bin/xattr -p com.apple.quarantine "$app" >/dev/null 2>&1 && echo quarantined
        /usr/bin/xattr -dr com.apple.quarantine "$app" || exit 1
        /usr/bin/codesign --verify --deep --strict "$app" >/dev/null 2>&1 && exit 0
        /usr/bin/xattr -cr "$app" || exit 1
        /usr/bin/codesign --force --deep --sign - "$app" || exit 1
        echo resigned
        """;

    static async Task<(int ExitCode, string Output, string Error)?> Run(string file, params string[] args)
    {
        try
        {
            var info = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var arg in args)
                info.ArgumentList.Add(arg);

            using var process = Process.Start(info);
            if (process == null)
                return null;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync().ConfigureAwait(false);
            return (process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
        }
        catch
        {
            return null;
        }
    }
}
