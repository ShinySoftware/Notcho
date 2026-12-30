namespace Notcho.Platform;

/// <summary>Which processors an app's main executable runs on natively, read from its header.</summary>
public enum AppArchitecture
{
    /// <summary>It couldn't be read, or there's nothing to read (a program on Windows).</summary>
    Unknown,

    /// <summary>Intel only: it runs on Apple silicon through translation, which a later macOS may no longer have.</summary>
    Intel,

    /// <summary>Apple silicon only.</summary>
    AppleSilicon,

    /// <summary>Both: a universal app.</summary>
    Universal
}

/// <summary>An app or program installed on this computer, as the Apps part of the Clean tab lists it.</summary>
/// <param name="Id">What it's known by while it's listed: the bundle's path on a Mac, the Uninstall key's path on Windows.</param>
/// <param name="Name">Its name, as the system shows it.</param>
/// <param name="Version">Its version, or null where it doesn't say.</param>
/// <param name="BundleId">Its bundle identifier on a Mac, which its leftovers are named by; null elsewhere or when it has none.</param>
/// <param name="Publisher">Who published it, on Windows, which its leftovers are often filed under; null elsewhere.</param>
/// <param name="Path">The bundle on a Mac; where it's installed on Windows, or null where the program doesn't say.</param>
/// <param name="Bytes">How much room it takes, or -1 where that isn't known yet.</param>
/// <param name="LastOpened">When it was last opened, where the system keeps that (Spotlight on a Mac); null otherwise.</param>
/// <param name="Installed">When it was installed, where the system keeps that (Windows); null otherwise.</param>
/// <param name="Architecture">Which processors its main executable runs on, on a Mac.</param>
/// <param name="IsSystem">
/// Part of the system (Apple's own apps that the system protects, a Windows component): never offered, but still counted
/// as installed, so nothing of theirs is ever taken for another app's leftovers.
/// </param>
/// <param name="UninstallCommand">The program's own uninstaller's command line, on Windows.</param>
public sealed record InstalledApp(
    string Id,
    string Name,
    string? Version,
    string? BundleId,
    string? Publisher,
    string? Path,
    long Bytes,
    DateTimeOffset? LastOpened,
    DateTimeOffset? Installed,
    AppArchitecture Architecture,
    bool IsSystem,
    string? UninstallCommand = null);

/// <summary>More about one app, read when it's picked, as it's too slow to read for every app in the list.</summary>
/// <param name="TeamId">Its signer's team identifier on a Mac (its group containers start with it), or null.</param>
/// <param name="Bytes">Its size, measured, or -1.</param>
/// <param name="HasSystemExtensions">It carries a system extension or driver, which only a restart fully takes away.</param>
public sealed record InstalledAppDetail(string? TeamId, long Bytes, bool HasSystemExtensions);

/// <summary>What asking an app to quit came to.</summary>
public enum QuitOutcome
{
    /// <summary>It wasn't running, or it quit when asked.</summary>
    Quit,

    /// <summary>It was asked and is still running (a document waiting to be saved, or it refused): nothing more is done.</summary>
    StillRunning
}

/// <summary>What running a program's own uninstaller came to.</summary>
public enum UninstallerOutcome
{
    /// <summary>It ran and closed. Whether it took the program away is read again from the system afterwards.</summary>
    Ran,

    /// <summary>It was refused (the administrator's prompt was declined) or couldn't be started.</summary>
    NotStarted
}

/// <summary>What moving things to the Trash as an administrator came to.</summary>
public enum AdminTrashOutcome
{
    /// <summary>It ran; anything still where it was is in <see cref="AdminTrashResult.Left"/>.</summary>
    Done,

    /// <summary>The person declined the administrator's prompt: nothing was moved.</summary>
    Cancelled,

    /// <summary>It couldn't be done (no way to ask, or the script failed).</summary>
    Failed
}

/// <summary>What <see cref="IInstalledApps.TrashAsAdministratorAsync"/> did.</summary>
/// <param name="Left">The paths still where they were.</param>
/// <param name="Detail">Why it failed, for the log; never shown as it is.</param>
public sealed record AdminTrashResult(AdminTrashOutcome Outcome, IReadOnlyList<string> Left, string? Detail = null);

/// <summary>
/// The apps and programs installed on this computer, for the Apps part of the Clean tab: listing them, asking one to
/// quit, and the steps of taking one away that need the system. One per head that can: macOS (the bundles in the
/// Applications folders) and Windows (the programs in the registry's Uninstall keys). Linux has none: its package
/// managers own that. Finding an app's leftovers is the Uninstall chip's own rules, never the head's.
/// </summary>
public interface IInstalledApps
{
    /// <summary>
    /// Whether a program is taken away by running its own uninstaller (Windows), rather than by moving it to the Trash (macOS).
    /// </summary>
    bool RunsUninstallers { get; }

    /// <summary>Every app installed, system ones included (marked <see cref="InstalledApp.IsSystem"/>). Slow: off the UI thread.</summary>
    IReadOnlyList<InstalledApp> List();

    /// <summary>The team identifier, measured size and system extensions of one app. Slow: off the UI thread.</summary>
    InstalledAppDetail Detail(InstalledApp app) => new(null, app.Bytes, false);

    /// <summary>
    /// Every bundle identifier the system knows of anywhere on this computer (apps, their helpers, plug-ins), to tell an
    /// app that's gone from one that's elsewhere; null where that can't be told, and then no leftovers of apps already
    /// gone are offered at all. Slow: off the UI thread.
    /// </summary>
    IReadOnlySet<string>? KnownBundleIds() => null;

    /// <summary>
    /// Whether a launch agent's or daemon's property list names a program that's no longer on the disk: only then is it
    /// taken for the leftover of an app that's gone. False when it can't be read.
    /// </summary>
    bool ProgramMissing(string launchPlist) => false;

    /// <summary>
    /// Asks the app to quit, as its own Quit does, and waits up to <paramref name="wait"/> for it to go. Never forces it:
    /// an app with something to save may ask the person first, and one still running is left running.
    /// </summary>
    Task<QuitOutcome> QuitAsync(InstalledApp app, TimeSpan wait) => Task.FromResult(QuitOutcome.Quit);

    /// <summary>Runs the program's own uninstaller where the person can see it, and waits for it to close.</summary>
    Task<UninstallerOutcome> RunUninstallerAsync(InstalledApp app) => Task.FromResult(UninstallerOutcome.NotStarted);

    /// <summary>
    /// Moves what only an administrator may move (a launch daemon, a privileged helper, an app installed for every user)
    /// to the person's Trash, asking for the administrator's password once with <paramref name="prompt"/>. Never deletes.
    /// </summary>
    Task<AdminTrashResult> TrashAsAdministratorAsync(IReadOnlyList<string> paths, string prompt)
        => Task.FromResult(new AdminTrashResult(AdminTrashOutcome.Failed, paths));
}
