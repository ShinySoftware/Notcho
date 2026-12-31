using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// Opens an app by its name, an address or a file on Windows, for the Assistant's <c>screen_open</c>, through the shell as a
/// double-click would. An app by name is found as Start finds it: a shortcut in the Start menu named for it (exactly, else
/// starting with it), then an App Paths entry (<c>notepad</c>, <c>winword</c>), then the shell's own search of the path.
/// Nothing is put together into a command line.
/// </summary>
[Singleton]
sealed class WindowsAppLauncher : IAppLauncher
{
    public Task<string?> OpenAsync(string target, CancellationToken cancellationToken) => Task.Run(() => Open(target.Trim()), cancellationToken);

    static string? Open(string text)
    {
        if (text.Length == 0)
            return "Say what to open.";
        var isAddress = Uri.TryCreate(text, UriKind.Absolute, out var uri) && !uri.IsFile && uri.Scheme.Length > 1;
        var target = isAddress || File.Exists(text) || Directory.Exists(text) ? text : AppNamed(text) ?? text;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return null;
        }
        catch (Win32Exception)
        {
            return isAddress ? "Windows has nothing to open that address." : $"There's no app called {text} on this PC.";
        }
    }

    /// <summary>The Start menu's shortcut for an app by its name, else its App Paths program; null when neither has it.</summary>
    static string? AppNamed(string name)
    {
        var menus = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu)
        }.Where(Directory.Exists);
        var shortcuts = menus
            .SelectMany(m => Safe(() => Directory.EnumerateFiles(m, "*.lnk", SearchOption.AllDirectories).ToList()))
            .Select(p => (Path: p, Name: Path.GetFileNameWithoutExtension(p)))
            .Where(s => !s.Name.Contains("uninstall", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var exact = shortcuts.FirstOrDefault(s => String.Equals(s.Name, name, StringComparison.CurrentCultureIgnoreCase)).Path;
        if (exact != null)
            return exact;
        var start = shortcuts.Where(s => s.Name.StartsWith(name, StringComparison.CurrentCultureIgnoreCase)).OrderBy(s => s.Name.Length).FirstOrDefault().Path;
        if (start != null)
            return start;
        var program = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : name + ".exe";
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var key = hive.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\App Paths\{program}");
            if (key?.GetValue(null) is string path && File.Exists(path.Trim('"')))
                return path.Trim('"');
        }
        return null;
    }

    static List<string> Safe(Func<List<string>> list)
    {
        try
        {
            return list();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return [];
        }
    }
}
