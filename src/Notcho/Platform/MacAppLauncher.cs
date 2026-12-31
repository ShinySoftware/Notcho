using System.Diagnostics;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// Opens an app by its name, an address or a file on a Mac, for the Assistant's <c>screen_open</c>: <c>/usr/bin/open</c>,
/// given its arguments as a list (never a shell), with <c>-a</c> for an app by name, as Launch Services finds it.
/// </summary>
[Singleton]
sealed class MacAppLauncher : IAppLauncher
{
    static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    public async Task<string?> OpenAsync(string target, CancellationToken cancellationToken)
    {
        var text = target.Trim();
        if (text.Length == 0)
            return "Say what to open.";
        var start = new ProcessStartInfo("/usr/bin/open") { RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        var isAddress = Uri.TryCreate(text, UriKind.Absolute, out var uri) && !uri.IsFile && uri.Scheme.Length > 1;
        if (isAddress || File.Exists(text) || Directory.Exists(text))
        {
            start.ArgumentList.Add(text);
        }
        else
        {
            start.ArgumentList.Add("-a");
            start.ArgumentList.Add(text);
        }
        using var process = Process.Start(start);
        if (process == null)
            return "It couldn't be opened.";
        using var within = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        within.CancelAfter(Wait);
        var error = await process.StandardError.ReadToEndAsync(within.Token).ConfigureAwait(false);
        await process.WaitForExitAsync(within.Token).ConfigureAwait(false);
        if (process.ExitCode == 0)
            return null;
        return isAddress || start.ArgumentList[0] != "-a"
            ? $"It couldn't be opened: {error.Trim()}"
            : $"There's no app called {text} on this Mac.";
    }
}
