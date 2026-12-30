using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Linux;

/// <summary>
/// Installs a release through the package manager that installed this copy: the release's .deb or .rpm (whichever
/// dpkg or rpm says owns the running program), downloaded and checked against the release's SHA256SUMS.txt (the
/// packages aren't signed, so the checksum is the check), then installed as root through pkexec, which asks for the
/// password in a window of polkit's own. Once it's in, the new version is started as this one quits.
/// </summary>
/// <remarks>
/// A copy no package manager owns (a build run from its output folder, files copied by hand) doesn't update itself
/// (<see cref="CanInstall"/>): a package would install another copy in /opt/notcho beside it. Asked once, with dpkg-query
/// and rpm, only for a program in /opt/notcho, where the packages put it.
/// </remarks>
[Singleton]
sealed class LinuxAppUpdater : IAppUpdater
{
    /// <summary>Where the packages put Notcho (installers/linux/nfpm.yaml).</summary>
    const string InstallFolder = "/opt/notcho/";

    readonly ReleaseDownload downloads;
    readonly IPlatformShell shell;
    readonly IDispatcher dispatcher;
    readonly ILogger<LinuxAppUpdater> logger;
    readonly LinuxAppUpdaterLocalized l;
    readonly LinuxPackageKind kind = InstalledBy();

    public LinuxAppUpdater(ReleaseDownload downloads, IPlatformShell shell, IDispatcher dispatcher, ILogger<LinuxAppUpdater> logger, Notcho.Linux.LinuxAppUpdaterLocalized l)
    {
        this.downloads = downloads;
        this.shell = shell;
        this.dispatcher = dispatcher;
        this.logger = logger;
        this.l = l;
    }

    public bool CanInstall => this.kind != LinuxPackageKind.None && ReleaseAssets.ArchName(RuntimeInformation.ProcessArchitecture) != null;

    public string AssetName(string version)
        => ReleaseAssets.LinuxPackage(version, RuntimeInformation.ProcessArchitecture, this.kind) ?? "";

    public async Task InstallAsync(AppRelease release, IProgress<double> progress, CancellationToken cancellationToken)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        // Asked before the download, so someone without pkexec isn't made to wait for a file that can't be installed.
        if (LinuxPackageInstall.FindOnPath("pkexec", path) == null)
            throw new InvalidOperationException(this.l.NoPkexec);

        var work = Directory.CreateTempSubdirectory("Notcho-update-").FullName;
        try
        {
            var package = await this.downloads.FetchAsync(release, this.AssetName(release.Version), work, progress, cancellationToken).ConfigureAwait(false);
            // Readable by apt's own unprivileged user, which otherwise warns that it read the file as root.
            File.SetUnixFileMode(work, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            File.SetUnixFileMode(package, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

            var command = LinuxPackageInstall.Command(this.kind, package, program => LinuxPackageInstall.FindOnPath(program, path))
                ?? throw new InvalidOperationException(this.l.NoPackageTool);
            await this.RunAsync(command.Program, command.Arguments).ConfigureAwait(false);
            this.Relaunch();
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { }
        }

        await this.dispatcher.DispatchAsync(this.shell.Quit).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs the package manager through pkexec to the end. Never cancelled once started: a package manager stopped
    /// halfway leaves its database for the person to mend.
    /// </summary>
    async Task RunAsync(string program, IReadOnlyList<string> arguments)
    {
        var info = new ProcessStartInfo(program) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);

        using var process = Start(info) ?? throw new InvalidOperationException(this.l.InstallerNotStarted);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().ConfigureAwait(false);
        await output.ConfigureAwait(false);
        var said = await error.ConfigureAwait(false);

        if (process.ExitCode == 0)
            return;
        this.logger.LogWarning("Installing the update with {Tool} stopped with {Code}: {Error}", arguments.FirstOrDefault(), process.ExitCode, said);
        if (LinuxPackageInstall.WasRefused(process.ExitCode))
            throw new InvalidOperationException(this.l.NotAllowed);
        throw new InvalidOperationException(this.l.InstallFailedFormat(process.ExitCode.ToString()));
    }

    /// <summary>
    /// Starts the new version once this process has gone, in a session of its own so it outlives this one: the
    /// package put it where this one is, so it's the same path.
    /// </summary>
    void Relaunch()
    {
        var program = Environment.ProcessPath ?? $"{InstallFolder}Notcho.Linux";
        var info = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
        foreach (var argument in new[] { "-c", RelaunchScript, "sh", Environment.ProcessId.ToString(), program })
            info.ArgumentList.Add(argument);
        using var relaunch = Start(info);
        if (relaunch == null)
            this.logger.LogWarning("Couldn't start the updated Notcho: it opens at the next login, or from the menu");
    }

    static Process? Start(ProcessStartInfo info)
    {
        try
        {
            return Process.Start(info);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Which package manager installed the running program, asked of dpkg first, then rpm.</summary>
    static LinuxPackageKind InstalledBy()
    {
        var program = Environment.ProcessPath;
        if (program == null || !program.StartsWith(InstallFolder, StringComparison.Ordinal))
            return LinuxPackageKind.None;

        var dpkg = Command.Read("dpkg-query", "-S", program);
        var rpm = dpkg == null ? Command.Read("rpm", "-qf", "--qf", "%{NAME}", program) : null;
        return ReleaseAssets.LinuxKind(dpkg, rpm);
    }

    // $1 this process, $2 the program to start once it's gone.
    const string RelaunchScript = """
        while kill -0 "$1" 2>/dev/null; do sleep 0.2; done
        if command -v setsid >/dev/null 2>&1; then
            setsid "$2" >/dev/null 2>&1 </dev/null &
        else
            "$2" >/dev/null 2>&1 </dev/null &
        fi
        """;
}
