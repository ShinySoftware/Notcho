using Notcho.Services;

namespace Notcho.Platform;

/// <summary>
/// What a head does with a new release. Every head registers one, so every head is told of a new release on the same
/// terms (stable, or betas too with previews on): macOS installs it over itself, and Windows and Linux, whose installers
/// and packages aren't signed, open its download for the person to install (<see cref="OpensDownload"/>).
/// </summary>
public interface IAppUpdater
{
    /// <summary>
    /// The release asset this head takes, for a version: Notcho-1.2.0.zip. A release is offered only once it carries it,
    /// so one still being built isn't.
    /// </summary>
    string AssetName(string version);

    /// <summary>
    /// The release is downloaded in the browser for the person to install, rather than installed here: nothing installs
    /// by itself, and the update window's button says Download rather than Install and Restart.
    /// </summary>
    bool OpensDownload => false;

    /// <summary>
    /// Installs the release, then quits so it can start again as the new version; or, where <see cref="OpensDownload"/>,
    /// opens its download in the browser and returns. Throws, with a message fit to show, when it can't.
    /// </summary>
    /// <param name="progress">The download, from 0 to 1.</param>
    Task InstallAsync(AppRelease release, IProgress<double> progress, CancellationToken cancellationToken);
}
