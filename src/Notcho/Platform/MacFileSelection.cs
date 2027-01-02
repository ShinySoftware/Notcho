using AppKit;
using Foundation;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// What's picked in the Finder, asked through Apple events only while the Finder is the app in front (the first time, macOS
/// asks whether Notcho may control it: Automation, beside the Trash it's already asked to empty). The script hands back each
/// path on a line of its own, one call at a time, off the main thread.
/// </summary>
[Singleton]
sealed class MacFileSelection : IFileSelection
{
    const string Finder = "com.apple.finder";
    const string Script = """
        with timeout of 3 seconds
            tell application "Finder"
                set out to ""
                repeat with picked in (get selection as alias list)
                    set out to out & (POSIX path of picked) & linefeed
                end repeat
                return out
            end tell
        end timeout
        """;

    readonly SemaphoreSlim one = new(1, 1);

    public string FileManager => "Finder";

    public async Task<IReadOnlyList<string>> PickedAsync(CancellationToken cancellationToken)
    {
        if (NSWorkspace.SharedWorkspace.FrontmostApplication?.BundleIdentifier != Finder)
            return [];
        await this.one.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run<IReadOnlyList<string>>(() =>
            {
                using var script = new NSAppleScript(Script);
                using var result = script.ExecuteAndReturnError(out var error);
                if (error != null || result?.StringValue is not { } text)
                    return [];
                return text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(p => p.Length > 1 ? p.TrimEnd('/') : p)
                    .ToList();
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this.one.Release();
        }
    }
}
