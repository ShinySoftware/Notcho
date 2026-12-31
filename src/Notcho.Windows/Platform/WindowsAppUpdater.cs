using System.Runtime.InteropServices;
using Microsoft.Maui.ApplicationModel;
using Shiny;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Windows;

/// <summary>
/// Windows is told of a new release on the same terms as a Mac (stable, or betas too with previews on), and its update
/// window's button downloads the release's installer for this computer in the browser, for the person to run. Notcho
/// doesn't install it itself: the installer isn't signed, so Windows would warn about it either way, and the person
/// running it sees that warning where they expect to.
/// </summary>
[Singleton]
sealed class WindowsAppUpdater(ILauncher launcher) : IAppUpdater
{
    /// <summary>The installer's name in a release, as the release workflow and Notcho.iss name it.</summary>
    public string AssetName(string version) => $"Notcho-{version}-windows-{Architecture}-setup.exe";

    public bool OpensDownload => true;

    public async Task InstallAsync(AppRelease release, IProgress<double> progress, CancellationToken cancellationToken)
    {
        // The release was offered only because it carries this computer's installer, so its download is that file.
        if (!await launcher.OpenAsync(release.Download).ConfigureAwait(true))
            await launcher.OpenAsync(release.Page).ConfigureAwait(true);
        progress.Report(1);
    }

    /// <summary>arm64 on an ARM computer, else x64, which is all the releases are built for.</summary>
    static string Architecture => RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "x64";
}
