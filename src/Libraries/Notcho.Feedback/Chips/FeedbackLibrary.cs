using System.Reflection;
using Notcho.Pages;
using Notcho.Services;
using Shiny.Glint.Client;

namespace Notcho.Chips;

/// <summary>
/// Feedback and crash reports, sent to Glint by its client (<see cref="GlintClient"/>, from lib/): Settings ▸ Feedback to
/// write to Shiny Software, and errors and crashes as they happen while its switch is on. The client works out the
/// session (one per run of Notcho), the app and the computer itself; this chip says where to send, whether reports are on,
/// and starts and ends the session. No tab; Settings ▸ General ▸ About opens its page.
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
            o.InAppPrefixes.Add("Notcho");
            // Asked each time, so the switch in Settings ▸ Feedback takes effect at once.
            o.IsEnabled = () => sp.GetRequiredService<FeedbackSettings>().FeedbackSendReports;
        });
        chip.Settings<FeedbackSettings>();
        chip.SettingsPage<FeedbackPage>();
        // Early: crashes are heard from as soon as possible, and the last run's goes before anything else starts.
        chip.Lifecycle<FeedbackLifecycle>(StartPhase.Early);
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
