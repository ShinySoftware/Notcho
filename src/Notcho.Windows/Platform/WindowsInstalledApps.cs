using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;
using Shiny;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Windows;

/// <summary>
/// The installed programs Settings ▸ Apps lists, read from the registry's Uninstall keys (the machine's 64-bit and 32-bit
/// views, and the user's) and sorted out by <see cref="WindowsUninstallKeys"/>. A program goes by its own uninstaller
/// (<c>UninstallString</c>, never the quiet one, so the person sees what it does), started through the shell so one that
/// needs an administrator asks as it would from Settings; the Uninstall chip then finds what it left in the app data.
/// </summary>
/// <remarks>Untried on a PC.</remarks>
[Singleton]
sealed class WindowsInstalledApps : IInstalledApps
{
    const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public bool RunsUninstallers => true;

    public IReadOnlyList<InstalledApp> List()
    {
        var keys = new List<UninstallKey>();
        keys.AddRange(Read(RegistryHive.LocalMachine, RegistryView.Registry64, "HKLM"));
        keys.AddRange(Read(RegistryHive.LocalMachine, RegistryView.Registry32, "HKLM32"));
        keys.AddRange(Read(RegistryHive.CurrentUser, RegistryView.Default, "HKCU"));
        return WindowsUninstallKeys.Read(keys);
    }

    public InstalledAppDetail Detail(InstalledApp app)
    {
        // Its own estimate where it gave one; otherwise the folder it's installed in, measured.
        var bytes = app.Bytes > 0 ? app.Bytes : app.Path is { } folder && Directory.Exists(folder) ? DiskSize.Of(folder) : -1;
        return new InstalledAppDetail(null, bytes, false);
    }

    public async Task<UninstallerOutcome> RunUninstallerAsync(InstalledApp app)
    {
        if (WindowsUninstallKeys.SplitCommand(app.UninstallCommand) is not { } command)
            return UninstallerOutcome.NotStarted;
        try
        {
            // Through the shell, so an uninstaller that needs an administrator asks for one (UAC), as Settings starts it.
            var info = new ProcessStartInfo(command.File, command.Arguments) { UseShellExecute = true };
            using var process = Process.Start(info);
            if (process == null)
                return UninstallerOutcome.NotStarted;
            await process.WaitForExitAsync().ConfigureAwait(false);
            return UninstallerOutcome.Ran;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            // Declined at the administrator's prompt (ERROR_CANCELLED), or the uninstaller isn't there.
            return UninstallerOutcome.NotStarted;
        }
    }

    /// <summary>Every key under one view's Uninstall key, with its values as they're stored.</summary>
    static IReadOnlyList<UninstallKey> Read(RegistryHive hive, RegistryView view, string name)
    {
        var keys = new List<UninstallKey>();
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var uninstall = root.OpenSubKey(UninstallPath);
            var names = uninstall?.GetSubKeyNames() ?? [];
            foreach (var program in names.Select(n => (Name: n, Key: Open(uninstall!, n))).Where(p => p.Key != null))
            {
                using var key = program.Key!;
                var values = key.GetValueNames().ToDictionary(v => v, v => key.GetValue(v), StringComparer.OrdinalIgnoreCase);
                keys.Add(new UninstallKey(name, program.Name, values));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // A view that can't be read lists nothing; the others still do.
        }
        return keys;
    }

    static RegistryKey? Open(RegistryKey parent, string name)
    {
        try
        {
            return parent.OpenSubKey(name);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }
}
