using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Chips;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// New releases, from the repo's GitHub releases (public, no token needed). Checked at launch and every half hour after
/// (the app starts at login and can run for weeks) until one is found, then not again this run: there's nothing newer
/// to find until that one is installed. Settings can check by hand at any time.
/// </summary>
/// <remarks>
/// <para>
/// Prereleases (6.1.0-beta1) count only for someone who asked for previews (<see cref="AppSettings.UpdatePreviews"/>);
/// everyone else is offered releases alone. A release is only offered when it carries this head's download (see
/// <see cref="IAppUpdater.AssetName"/>), so a release still being built isn't. Every head has an updater (macOS's
/// zip, Windows' installer, Linux's .deb or .rpm); one that can't update this copy (<see cref="IAppUpdater.CanInstall"/>:
/// a build run from its output folder, a Linux copy no package manager installed) leaves nothing to check with, and
/// Settings shows no updates.
/// </para>
/// <para>
/// With <see cref="AppSettings.UpdateAutomatically"/> on, a release found isn't shown: it installs by itself (and
/// restarts) once nothing is going on that a restart would cut short, as every running chip's
/// <see cref="IUpdateBlocker"/> says, looked at once a minute. A release skipped with "Don't show again" is left
/// alone; one whose install fails is shown as usual, to install by hand.
/// </para>
/// </remarks>
[Singleton]
public sealed class UpdateService
{
    const string ReleasesUrl = "https://api.github.com/repos/ShinySoftware/Notcho/releases?per_page=20";
    static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(30);
    /// <summary>How often a waiting automatic update looks again at what's going on; also how long it waits at first.</summary>
    static readonly TimeSpan IdleCheckEvery = TimeSpan.FromMinutes(1);

    readonly AppSettings settings;
    readonly IAppUpdater? updater;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly ChipRegistry chips;
    readonly ILogger<UpdateService> logger;
    readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(20) };
    /// <summary>The half-hourly check while nothing has been found; null once something has, or before <see cref="Start"/>.</summary>
    ITimer? checks;
    /// <summary>The once-a-minute look at what's going on, while an automatic update waits for it to end.</summary>
    ITimer? waiting;
    bool started;
    /// <summary>The check in flight, so a click on Check for Updates during the timed one waits on it.</summary>
    Task<bool>? checking;
    /// <summary>The release last announced through <see cref="Found"/>, so a later check doesn't ask twice.</summary>
    string? announced;
    /// <summary>A release whose automatic install failed: it's shown instead, and not tried again by itself this run.</summary>
    string? autoFailed;

    public UpdateService(AppSettings settings, IEnumerable<IAppUpdater> updaters, IDispatcher dispatcher, TimeProvider time, ChipRegistry chips, ILogger<UpdateService> logger)
    {
        this.settings = settings;
        this.updater = updaters.FirstOrDefault(u => u.CanInstall);
        this.dispatcher = dispatcher;
        this.time = time;
        this.chips = chips;
        this.logger = logger;
        // GitHub's API turns away requests without one.
        this.http.DefaultRequestHeaders.UserAgent.ParseAdd("Notcho");
        this.http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public bool IsSupported => this.updater != null;

    /// <summary>Opens the release notes and Install in their window. Set by the app, which owns the windows.</summary>
    public Action<AppRelease>? ShowRelease { get; set; }

    /// <summary>
    /// The running version. A release build is stamped with its whole tag (1.2.0-beta2) as the
    /// informational version; the bundle's own version can only hold the numbers.
    /// </summary>
    public string CurrentVersion { get; } =
        Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion is { Length: > 0 } v
            ? v.Split('+')[0]
            : AppInfo.VersionString;

    /// <summary>A newer release than this one, or null.</summary>
    public AppRelease? Available { get; private set; }

    public bool IsInstalling { get; private set; }

    /// <summary>
    /// Why the automatic update of <see cref="Available"/> is waiting ("A timer is running"), for Settings to say; null
    /// when it isn't waiting on anything (off, nothing to install, or about to).
    /// </summary>
    public string? WaitingOn { get; private set; }

    /// <summary><see cref="Available"/>, <see cref="IsInstalling"/> or <see cref="WaitingOn"/> changed.</summary>
    public event EventHandler? Changed;

    /// <summary>A newer release turned up that the user hasn't said not to show again. Raised once per release.</summary>
    public event EventHandler<AppRelease>? Found;

    /// <summary>Checks now, then every half hour until a release is found. Does nothing where there's no updater.</summary>
    public void Start()
    {
        if (this.updater == null || this.started)
            return;
        this.started = true;
        this.ScheduleChecks(TimeSpan.Zero);
    }

    /// <summary>"Don't show again": no more asking about this release, nor installing it by itself. A newer one asks again.</summary>
    public void Skip(AppRelease release)
    {
        this.settings.SkippedUpdate = release.Version;
        this.ConsiderAutoInstall();
    }

    /// <summary>Asks GitHub for a newer release, updating <see cref="Available"/>.</summary>
    /// <returns>False when GitHub couldn't be reached (offline, rate limited), or there's nothing to check with.</returns>
    public Task<bool> CheckAsync()
    {
        if (this.updater == null || this.IsInstalling)
            return Task.FromResult(false);

        if (this.checking is { IsCompleted: false } running)
            return running;
        return this.checking = this.CheckCoreAsync(this.updater);
    }

    async Task<bool> CheckCoreAsync(IAppUpdater updater)
    {
        AppRelease? available;
        try
        {
            available = await this.FetchAvailableAsync(updater).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // Offline, rate limited or GitHub having a moment: the next check will do.
            this.logger.LogWarning(ex, "Couldn't check GitHub for a new release");
            return false;
        }

        if (available?.Version != this.Available?.Version)
        {
            this.Available = available;
            this.Changed?.Invoke(this, EventArgs.Empty);
        }

        if (available == null)
        {
            // Nothing (or no longer anything: previews turned off): the half-hourly checks carry on, or start again.
            if (this.started && this.checks == null)
                this.ScheduleChecks(CheckEvery);
        }
        else
        {
            this.logger.LogInformation("Notcho {Version} is available (running {Current})", available.Version, this.CurrentVersion);
            this.StopChecks();
            var isNew = available.Version != this.announced && available.Version != this.settings.SkippedUpdate;
            this.announced = available.Version;
            if (isNew && !this.InstallsByItself(available))
                this.Found?.Invoke(this, available);
        }
        this.ConsiderAutoInstall();
        return true;
    }

    /// <summary>
    /// Looks again at whether <see cref="Available"/> should install by itself: called after a check, when the setting is
    /// turned on or off, and once a minute while it waits. Installs once every chip's blocker says nothing is going on.
    /// </summary>
    public void ConsiderAutoInstall()
    {
        if (this.Available is not { } release || !this.InstallsByItself(release) || this.IsInstalling)
        {
            this.StopWaiting();
            this.SetWaitingOn(null);
            return;
        }

        // Never at once: a check at launch finds it before the chips have said what's going on, and a restart the
        // moment Notcho starts (or the setting is turned on) would come as a surprise.
        if (this.waiting == null)
        {
            this.waiting = this.time.CreateTimer(_ => this.dispatcher.Dispatch(this.LookAgain), null, IdleCheckEvery, IdleCheckEvery);
            return;
        }
        this.LookAgain();
    }

    /// <summary>The waiting timer's tick: installs now if nothing is going on, or says what is.</summary>
    void LookAgain()
    {
        if (this.Available is not { } release || !this.InstallsByItself(release) || this.IsInstalling)
        {
            this.StopWaiting();
            this.SetWaitingOn(null);
            return;
        }

        var blocking = this.Blocking();
        this.SetWaitingOn(blocking);
        if (blocking != null)
            return;

        this.StopWaiting();
        _ = this.AutoInstallAsync(release);
    }

    async Task AutoInstallAsync(AppRelease release)
    {
        this.logger.LogInformation("Installing Notcho {Version} by itself: nothing is going on", release.Version);
        try
        {
            await this.InstallAsync(new Progress<double>(_ => { })).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // Shown instead, to install by hand (where the failure is said), and not tried again by itself this run.
            this.logger.LogError(ex, "Notcho {Version} didn't install by itself", release.Version);
            this.autoFailed = release.Version;
            this.announced = release.Version;
            this.Found?.Invoke(this, release);
        }
    }

    /// <summary>The first thing going on that an automatic update has to wait for, from every running chip; null for none.</summary>
    string? Blocking()
    {
        try
        {
            return this.chips.UpdateBlockers().Select(b => b.Blocking).FirstOrDefault(reason => reason != null);
        }
        catch (Exception ex)
        {
            // A blocker that can't say is taken as busy: better a late update than one in the middle of something.
            this.logger.LogWarning(ex, "Couldn't tell whether an automatic update can install");
            return "";
        }
    }

    /// <summary>Whether this release is to install by itself: the setting's on, it wasn't skipped, and it hasn't failed.</summary>
    bool InstallsByItself(AppRelease release)
        => this.settings.UpdateAutomatically && release.Version != this.settings.SkippedUpdate && release.Version != this.autoFailed;

    void SetWaitingOn(string? reason)
    {
        if (reason == this.WaitingOn)
            return;
        this.WaitingOn = reason;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    void ScheduleChecks(TimeSpan first)
        => this.checks = this.time.CreateTimer(_ => this.dispatcher.Dispatch(() => _ = this.CheckAsync()), null, first, CheckEvery);

    void StopChecks()
    {
        this.checks?.Dispose();
        this.checks = null;
    }

    void StopWaiting()
    {
        this.waiting?.Dispose();
        this.waiting = null;
    }

    /// <summary>Installs <see cref="Available"/>. On success the app quits and restarts as the new version.</summary>
    /// <exception cref="Exception">The install failed; the message is fit to show.</exception>
    public async Task InstallAsync(IProgress<double> progress, CancellationToken cancellationToken = default)
    {
        if (this.updater == null || this.Available is not { } release || this.IsInstalling)
            return;

        this.StopWaiting();
        this.WaitingOn = null;
        this.IsInstalling = true;
        this.Changed?.Invoke(this, EventArgs.Empty);
        try
        {
            await this.updater.InstallAsync(release, progress, cancellationToken).ConfigureAwait(true);
        }
        finally
        {
            this.IsInstalling = false;
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    async Task<AppRelease?> FetchAvailableAsync(IAppUpdater updater)
    {
        using var doc = JsonDocument.Parse(await this.http.GetStringAsync(ReleasesUrl).ConfigureAwait(true));
        return ToOffer(doc.RootElement, updater, this.CurrentVersion, this.settings.UpdatePreviews);
    }

    /// <summary>
    /// The release to offer someone on <paramref name="currentVersion"/>, from GitHub's list of releases: the newest one
    /// carrying this head's download, when it's newer than what's running; otherwise null. Apart from the network so the
    /// choice can be tested against a real list.
    /// </summary>
    /// <param name="previews">Prereleases are offered too: the person asked for previews.</param>
    internal static AppRelease? ToOffer(JsonElement releases, IAppUpdater updater, string currentVersion, bool previews)
    {
        var newest = Newest(releases, updater, currentVersion, previews);
        return newest != null && ReleaseVersion.Compare(newest.Version, currentVersion) > 0 ? newest : null;
    }

    /// <summary>
    /// The newest published release carrying this head's download (a release still being built has none yet), with the
    /// notes of every release someone on <paramref name="currentVersion"/> missed on the way to it; null when there's none.
    /// </summary>
    internal static AppRelease? Newest(JsonElement list, IAppUpdater updater, string currentVersion, bool previews)
    {
        // Without previews, someone on one (from before, or turned off since) is offered the next release, not another preview.
        var releases = list.EnumerateArray()
            .Where(r => !r.GetProperty("draft").GetBoolean() && r.GetProperty("tag_name").GetString() is { Length: > 0 })
            .Select(r => Parse(r, updater))
            .OfType<AppRelease>()
            .Where(r => ReleaseVersion.Compare(r.Version, "0") != null)
            .Where(r => previews || !r.IsPrerelease)
            .ToList();

        var newest = releases.Aggregate((AppRelease?)null, (best, r) => best == null || ReleaseVersion.Compare(r.Version, best.Version) > 0 ? r : best);
        if (newest == null)
            return null;

        var missed = releases
            .Where(r => r == newest || (!r.IsPrerelease && ReleaseVersion.Compare(r.Version, currentVersion) > 0 && ReleaseVersion.Compare(r.Version, newest.Version) < 0))
            .OrderByDescending(r => r.Version, Comparer<string>.Create((a, b) => ReleaseVersion.Compare(a, b) ?? 0))
            .Select(r => new ReleaseNotes(r.Version, r.Headline, r.Notes, r.PublishedAt))
            .ToList();
        return newest with { Missed = missed };
    }

    static AppRelease? Parse(JsonElement r, IAppUpdater updater)
    {
        var version = r.GetProperty("tag_name").GetString()!.TrimStart('v', 'V');
        var assetName = updater.AssetName(version);
        var download = r.GetProperty("assets").EnumerateArray()
            .Where(a => a.GetProperty("name").GetString() == assetName)
            .Select(a => a.GetProperty("browser_download_url").GetString())
            .FirstOrDefault();
        if (download == null)
            return null;

        var checksums = r.GetProperty("assets").EnumerateArray()
            .Where(a => a.GetProperty("name").GetString() == ReleaseAssets.ChecksumsName)
            .Select(a => a.GetProperty("browser_download_url").GetString())
            .FirstOrDefault();

        return new AppRelease(
            version,
            r.GetProperty("name").GetString() is { Length: > 0 } name ? name : $"Notcho {version}",
            Tidy(r.GetProperty("body").GetString() ?? ""),
            r.GetProperty("published_at").GetDateTimeOffset(),
            r.GetProperty("prerelease").GetBoolean(),
            new Uri(r.GetProperty("html_url").GetString()!),
            new Uri(download),
            checksums == null ? null : new Uri(checksums)
        );
    }

    /// <summary>
    /// The notes without GitHub's "**Full Changelog**: compare link" line, which is all the releases before 4.0
    /// had: a link to a diff means nothing in the update window.
    /// </summary>
    internal static string Tidy(string notes)
        => String.Join('\n', notes.ReplaceLineEndings("\n").Split('\n').Where(line => !line.TrimStart().StartsWith("**Full Changelog**", StringComparison.Ordinal))).Trim();
}
