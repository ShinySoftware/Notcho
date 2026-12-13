using System.Reflection;
using System.Text.Json;
using Shiny;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// New releases, from the repo's GitHub releases (public, no token needed). Checked at launch and once an
/// hour after (the app starts at login and can run for weeks), or on demand from Settings.
/// </summary>
/// <remarks>
/// Prereleases (6.1.0-beta1) count only for someone who asked for previews (<see cref="AppSettings.UpdatePreviews"/>);
/// everyone else is offered releases alone. A release is only offered when it carries this head's download (see
/// <see cref="IAppUpdater.AssetName"/>), so a release still being built isn't. Without an
/// <see cref="IAppUpdater"/> (Windows, Linux) nothing is ever checked.
/// </remarks>
[Singleton]
public sealed class UpdateService
{
    const string ReleasesUrl = "https://api.github.com/repos/ShinySoftware/Notcho/releases?per_page=20";
    static readonly TimeSpan CheckEvery = TimeSpan.FromHours(1);

    readonly AppSettings settings;
    readonly IAppUpdater? updater;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(20) };
    ITimer? timer;
    /// <summary>The check in flight, so a click on Check for Updates during the hourly one waits on it.</summary>
    Task<bool>? checking;
    /// <summary>The release last announced through <see cref="Found"/>, so an hourly check doesn't ask twice.</summary>
    string? announced;

    public UpdateService(AppSettings settings, IEnumerable<IAppUpdater> updaters, IDispatcher dispatcher, TimeProvider time)
    {
        this.settings = settings;
        this.updater = updaters.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.time = time;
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

    /// <summary><see cref="Available"/> or <see cref="IsInstalling"/> changed.</summary>
    public event EventHandler? Changed;

    /// <summary>A newer release turned up that the user hasn't said not to show again. Raised once per release.</summary>
    public event EventHandler<AppRelease>? Found;

    /// <summary>Checks now, then once an hour. Does nothing where there's no updater.</summary>
    public void Start()
    {
        if (this.updater == null || this.timer != null)
            return;
        this.timer = this.time.CreateTimer(_ => this.dispatcher.Dispatch(() => _ = this.CheckAsync()), null, TimeSpan.Zero, CheckEvery);
    }

    /// <summary>"Don't show again": no more asking about this release. A newer one asks again.</summary>
    public void Skip(AppRelease release) => this.settings.SkippedUpdate = release.Version;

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
        try
        {
            var available = await this.FetchAvailableAsync(updater).ConfigureAwait(true);
            if (available?.Version != this.Available?.Version)
            {
                this.Available = available;
                this.Changed?.Invoke(this, EventArgs.Empty);
            }

            if (available != null && available.Version != this.announced && available.Version != this.settings.SkippedUpdate)
            {
                this.announced = available.Version;
                this.Found?.Invoke(this, available);
            }
            return true;
        }
        catch
        {
            // Offline, rate limited or GitHub having a moment: the next hour's check will do.
            return false;
        }
    }

    /// <summary>Installs <see cref="Available"/>. On success the app quits and restarts as the new version.</summary>
    /// <exception cref="Exception">The install failed; the message is fit to show.</exception>
    public async Task InstallAsync(IProgress<double> progress, CancellationToken cancellationToken = default)
    {
        if (this.updater == null || this.Available is not { } release || this.IsInstalling)
            return;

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

        return new AppRelease(
            version,
            r.GetProperty("name").GetString() is { Length: > 0 } name ? name : $"Notcho {version}",
            Tidy(r.GetProperty("body").GetString() ?? ""),
            r.GetProperty("published_at").GetDateTimeOffset(),
            r.GetProperty("prerelease").GetBoolean(),
            new Uri(r.GetProperty("html_url").GetString()!),
            new Uri(download)
        );
    }

    /// <summary>
    /// The notes without GitHub's "**Full Changelog**: compare link" line, which is all the releases before 4.0
    /// had: a link to a diff means nothing in the update window.
    /// </summary>
    internal static string Tidy(string notes)
        => String.Join('\n', notes.ReplaceLineEndings("\n").Split('\n').Where(line => !line.TrimStart().StartsWith("**Full Changelog**", StringComparison.Ordinal))).Trim();
}
