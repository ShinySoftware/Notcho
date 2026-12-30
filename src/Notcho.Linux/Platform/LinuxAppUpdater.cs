using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Linux;

/// <summary>
/// Linux is told of a new release on the same terms as a Mac (stable, or betas too with previews on), and its update
/// window's button opens the release's page in the browser, where the .deb and the .rpm for this computer are, for the
/// person to install with their package manager. Notcho doesn't install it itself: that needs root, and which package
/// fits is the system's to say.
/// </summary>
[Singleton]
sealed class LinuxAppUpdater : IAppUpdater
{
    /// <summary>
    /// The .deb for this computer's architecture, as the release workflow names it: every release carries the .deb and
    /// the .rpm together, so a release with one has both, and is offered once it does.
    /// </summary>
    public string AssetName(string version) => $"Notcho-{version}-linux-{Architecture}.deb";

    public bool OpensDownload => true;

    public Task InstallAsync(AppRelease release, IProgress<double> progress, CancellationToken cancellationToken)
    {
        // The page rather than one file: it has both packages, and the person picks the one their system takes.
        Command.Start("xdg-open", release.Page.ToString());
        progress.Report(1);
        return Task.CompletedTask;
    }

    /// <summary>arm64 on an ARM computer, else x64, which is all the releases are built for.</summary>
    static string Architecture => RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "x64";
}
