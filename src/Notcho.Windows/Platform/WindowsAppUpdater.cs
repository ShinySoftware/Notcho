using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Windows;

/// <summary>
/// Installs a release by running its installer (installers/windows/Notcho.iss, Inno Setup) over this copy: the setup
/// file for this process's architecture, downloaded and checked against the release's SHA256SUMS.txt (the installer
/// isn't code-signed, so the checksum is the check), then run silently, Notcho quitting for it and the installer opening
/// the new version once it's in.
/// </summary>
/// <remarks>
/// Only a copy the installer put in place updates itself (<see cref="CanInstall"/>: its uninstaller is beside the exe),
/// since the installer always installs into %LOCALAPPDATA%\Programs\Notcho; a build run from its output folder would
/// be left as it was while another copy appeared. The installer is per user, so no administrator is asked for. Untried
/// on a PC at the time of writing: the Windows head can't be built on a Mac.
/// </remarks>
[Singleton]
sealed class WindowsAppUpdater : IAppUpdater
{
    readonly ReleaseDownload downloads;
    readonly IPlatformShell shell;
    readonly WindowsAppUpdaterLocalized l;

    public WindowsAppUpdater(ReleaseDownload downloads, IPlatformShell shell, Notcho.Windows.WindowsAppUpdaterLocalized l)
    {
        this.downloads = downloads;
        this.shell = shell;
        this.l = l;
        // The installer an earlier update ran from is still in the temporary folder: it can't delete itself.
        _ = Task.Run(ReleaseDownload.TidyOldDownloads);
    }

    public bool CanInstall { get; } = IsInstalled();

    public string AssetName(string version)
        => ReleaseAssets.WindowsInstaller(version, RuntimeInformation.ProcessArchitecture) ?? "";

    public async Task InstallAsync(AppRelease release, IProgress<double> progress, CancellationToken cancellationToken)
    {
        // Left behind on success: the installer runs from it after Notcho has quit. A later start tidies it away.
        var work = Directory.CreateTempSubdirectory("Notcho-update-").FullName;
        try
        {
            var setup = await this.downloads.FetchAsync(release, this.AssetName(release.Version), work, progress, cancellationToken).ConfigureAwait(false);
            var info = new ProcessStartInfo(setup) { UseShellExecute = false, WorkingDirectory = work };
            foreach (var argument in ReleaseAssets.WindowsInstallerArguments(Path.Combine(work, "install.log")))
                info.ArgumentList.Add(argument);

            using var installer = Start(info) ?? throw new InvalidOperationException(this.l.InstallerNotStarted);
        }
        catch
        {
            try { Directory.Delete(work, true); } catch { }
            throw;
        }

        // The installer closes whatever still holds Notcho's files, but quitting first is kinder than being closed.
        await MainThread.InvokeOnMainThreadAsync(this.shell.Quit);
    }

    /// <summary>The installer started, or null when Windows wouldn't start it (blocked by policy, or not a program).</summary>
    static Process? Start(ProcessStartInfo info)
    {
        try
        {
            return Process.Start(info);
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether the installer put this copy here: Inno Setup leaves its uninstaller (unins000.exe) beside the program it
    /// installed, and nothing else does.
    /// </summary>
    static bool IsInstalled()
    {
        var folder = Path.GetDirectoryName(Environment.ProcessPath);
        if (folder == null || ReleaseAssets.ArchName(RuntimeInformation.ProcessArchitecture) == null)
            return false;
        try
        {
            return Directory.EnumerateFiles(folder, "unins*.exe").Any();
        }
        catch
        {
            return false;
        }
    }
}
