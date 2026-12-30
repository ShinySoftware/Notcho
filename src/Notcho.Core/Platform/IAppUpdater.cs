using Notcho.Services;

namespace Notcho.Platform;

/// <summary>
/// Installs a new release. Every head registers one (macOS swaps in the signed bundle, Windows runs the installer,
/// Linux hands the .deb or .rpm to its package manager); without one that <see cref="CanInstall"/>, the app never
/// checks for updates.
/// </summary>
public interface IAppUpdater
{
    /// <summary>
    /// Whether this copy can update itself: false for one the head's release didn't install (a build run from its
    /// output folder, a Linux copy no package manager owns), which would otherwise be offered a download that lands
    /// somewhere else. Asked once, as the update service starts.
    /// </summary>
    bool CanInstall => true;

    /// <summary>
    /// The release asset this head installs, for a version: Notcho-1.2.0.zip, Notcho-1.2.0-windows-x64-setup.exe or
    /// Notcho-1.2.0-linux-x64.deb.
    /// </summary>
    string AssetName(string version);

    /// <summary>
    /// Downloads, checks and installs the release, then quits so it can start again as the new version.
    /// Throws, with a message fit to show, when it can't.
    /// </summary>
    /// <param name="progress">The download, from 0 to 1.</param>
    Task InstallAsync(AppRelease release, IProgress<double> progress, CancellationToken cancellationToken);
}
