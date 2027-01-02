using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Notcho.Pages;
using Notcho.Platform;
using Notcho.Services;
using Shiny.Glint.Client;

namespace Notcho.Chips;

/// <summary>
/// Feedback, crash reports and usage data, sent to Glint by its client (<see cref="GlintClient"/>, from lib/): Settings ▸
/// Feedback to write to Shiny Software, errors and crashes as they happen, always (there's no switch), with the trail of
/// what led to them (<see cref="GlintBreadcrumbs"/>), and what Notcho's
/// <see cref="Usage"/> source says (screens, actions and timings) while Share usage data is on. The client works out the
/// session (one per run of Notcho), the app and the computer itself; this chip says where to send, and starts and ends the
/// session. No tab; Settings ▸ General ▸ About opens its page.
/// </summary>
public sealed class FeedbackLibrary : NotchoChip
{
    public const string ChipId = "feedback";

    public override string Id => ChipId;

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddStronglyTypedLocalizations();
        chip.Services.AddGlint((sp, o) =>
        {
            // The ingest key is given to the build (GLINT_INGEST_KEY), never kept in the repo. Reports go to the client's own
            // endpoint (glint.acrhome.ca) unless the build names another (GLINT_ENDPOINT).
            var metadata = typeof(FeedbackLibrary).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().ToList();
            o.ApiKey = metadata.FirstOrDefault(m => m.Key == "GlintIngestKey")?.Value;
            var other = metadata.FirstOrDefault(m => m.Key == "GlintEndpoint")?.Value;
            if (Uri.TryCreate(other, UriKind.Absolute, out var endpoint))
                o.Endpoint = endpoint;
            o.DataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Notcho", "Glint");
            o.Release = Release(sp.GetService<IAppInfo>());
            o.InAppPrefixes.Add("Notcho");
            // Usage: Notcho's own source, the switch asked each time, so it stops at once. The settings are found when
            // first asked, not here: the client is made before the chips' settings are loaded.
            var settings = new Lazy<FeedbackSettings>(sp.GetRequiredService<FeedbackSettings>);
            o.ActivitySources.Add(Usage.SourceName);
            o.IsUsageEnabled = () => settings.Value.FeedbackShareUsage;
            // The trail sent with an error or a crash, kept to what crash reports promise (GlintBreadcrumbs).
            GlintBreadcrumbs.Configure(o);
        });
        chip.Services.AddSingleton<ILoggerProvider, LogTemplates>();
        chip.Settings<FeedbackSettings>();
        chip.SettingsPage<FeedbackPage>();
        // Early: crashes are heard from as soon as possible, and the last run's goes before anything else starts.
        chip.Lifecycle<FeedbackLifecycle>(StartPhase.Early);
        chip.Lifecycle<BreadcrumbWatch>(StartPhase.Early);
        chip.Lifecycle<UsageWatch>();
    }

    /// <summary>
    /// The release reports are filed under, as Glint names one (<c>net.shiny.notch@5.3.0-beta1+412</c>) but from the
    /// whole tag the build was stamped with: the bundle's own version holds only the numbers, so without this a beta's
    /// reports would be filed under the release it leads to. Null (Glint's own) when the app wasn't stamped.
    /// </summary>
    static string? Release(IAppInfo? app)
    {
        var stamped = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (String.IsNullOrWhiteSpace(stamped) || app == null)
            return null;
        var version = stamped.Split('+')[0];
        try
        {
            var package = app.PackageName;
            var build = app.BuildString;
            return !String.IsNullOrWhiteSpace(build) && build != version ? $"{package}@{version}+{build}" : $"{package}@{version}";
        }
        catch (Exception)
        {
            // A head without AppInfo: Glint works the release out its own way.
            return null;
        }
    }
}

/// <summary>The run's session: begun at launch (with the last run's crash, if any) and ended at quit.</summary>
sealed class FeedbackLifecycle(GlintClient glint) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct)
    {
        glint.Start();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct) => glint.EndAsync(ct);
}

/// <summary>
/// Usage that no one feature says itself: a global key a feature watches itself used (by its owner, <c>key/Kvm.Next</c>) and
/// a Get started step done (<c>guide/&lt;step id&gt;</c>). A key counts once it comes up without another key pressed while it
/// was held, so a shortcut typed with it (⌥E) isn't counted as the feature. A binding's key (<c>Press.b-3</c>) is counted by
/// Notcho's presses as its action (<c>deck/&lt;action id&gt;</c>, from <c>key</c>), never here.
/// </summary>
sealed class UsageWatch(IEnumerable<IGlobalKey> keys, GuideMarks marks) : IChipLifecycle
{
    /// <summary>Owners whose key is down, and nothing else pressed since.</summary>
    readonly HashSet<string> held = [];

    public Task StartAsync(CancellationToken ct)
    {
        foreach (var key in keys)
            key.Changed += this.OnKey;
        marks.Marked += OnMarked;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        foreach (var key in keys)
            key.Changed -= this.OnKey;
        marks.Marked -= OnMarked;
        return Task.CompletedTask;
    }

    // Keys come on the main thread, one at a time.
    void OnKey(object? sender, GlobalKeyEventArgs e)
    {
        if (e.Event == GlobalKeyEvent.Down)
            this.held.Add(e.Owner);
        else if (e.Event == GlobalKeyEvent.OtherKey)
            this.held.Remove(e.Owner);
        else if (e.Event == GlobalKeyEvent.Up && this.held.Remove(e.Owner) && !e.Owner.StartsWith(Notcho.Services.Deck.PressBinding.OwnerPrefix, StringComparison.Ordinal))
            Usage.Action($"key/{e.Owner}");
    }

    static void OnMarked(object? sender, string stepId) => Usage.Action($"guide/{stepId}");
}
