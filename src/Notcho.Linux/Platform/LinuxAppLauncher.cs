using System.Diagnostics;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// Opens an app by its name, an address or a file on Linux, for the Assistant's <c>screen_open</c>. An address or a file
/// goes to <c>xdg-open</c>; an app by name is found among the desktop entries (the <c>applications</c> folders of the
/// XDG data directories, by their <c>Name</c> exactly, else starting with it, else the file's own name) and started with
/// <c>gio launch</c>, as the desktop's launcher would. Nothing is put together into a command line.
/// </summary>
[Singleton]
sealed class LinuxAppLauncher : IAppLauncher
{
    static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    public async Task<string?> OpenAsync(string target, CancellationToken cancellationToken)
    {
        var text = target.Trim();
        if (text.Length == 0)
            return "Say what to open.";
        var isAddress = Uri.TryCreate(text, UriKind.Absolute, out var uri) && !uri.IsFile && uri.Scheme.Length > 1;
        if (isAddress || File.Exists(text) || Directory.Exists(text))
            return await RunAsync("xdg-open", [text], cancellationToken).ConfigureAwait(false);
        if (Entry(text) is not { } entry)
            return $"There's no app called {text} on this computer.";
        return await RunAsync("gio", ["launch", entry], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The desktop entry for an app by its name; null when there's none that shows in the desktop's menus.</summary>
    static string? Entry(string name)
    {
        var home = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } set
            ? set
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        var dirs = (Environment.GetEnvironmentVariable("XDG_DATA_DIRS") is { Length: > 0 } list ? list : "/usr/local/share:/usr/share")
            .Split(':', StringSplitOptions.RemoveEmptyEntries)
            .Prepend(home)
            .Append("/var/lib/flatpak/exports/share")
            .Select(d => Path.Combine(d, "applications"))
            .Where(Directory.Exists)
            .Distinct();
        var entries = dirs
            .SelectMany(d => Directory.EnumerateFiles(d, "*.desktop", SearchOption.AllDirectories))
            .Select(path => (Path: path, Name: NameOf(path)))
            .Where(e => e.Name != null)
            .ToList();
        var exact = entries.FirstOrDefault(e => String.Equals(e.Name, name, StringComparison.CurrentCultureIgnoreCase)).Path;
        if (exact != null)
            return exact;
        var start = entries.Where(e => e.Name!.StartsWith(name, StringComparison.CurrentCultureIgnoreCase)).OrderBy(e => e.Name!.Length).FirstOrDefault().Path;
        if (start != null)
            return start;
        return entries.FirstOrDefault(e => Path.GetFileNameWithoutExtension(e.Path).Split('.').Last().Equals(name, StringComparison.OrdinalIgnoreCase)).Path;
    }

    /// <summary>An entry's name in the menus, in the person's language where it has one; null for one hidden from them.</summary>
    static string? NameOf(string path)
    {
        try
        {
            var lines = File.ReadLines(path).TakeWhile(l => !l.StartsWith('[') || l == "[Desktop Entry]").ToList();
            if (lines.Any(l => l is "NoDisplay=true" or "Hidden=true" || l.StartsWith("Type=") && l != "Type=Application"))
                return null;
            var language = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            var local = lines.FirstOrDefault(l => l.StartsWith($"Name[{language}]="));
            var plain = lines.FirstOrDefault(l => l.StartsWith("Name="));
            return (local ?? plain)?[((local ?? plain)!.IndexOf('=') + 1)..].Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    static async Task<string?> RunAsync(string program, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardError = true, UseShellExecute = false };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(start);
            if (process == null)
                return "It couldn't be opened.";
            using var within = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            within.CancelAfter(Wait);
            var error = await process.StandardError.ReadToEndAsync(within.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(within.Token).ConfigureAwait(false);
            return process.ExitCode == 0 ? null : $"It couldn't be opened: {error.Trim()}";
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return $"{program} isn't on this computer.";
        }
    }
}
