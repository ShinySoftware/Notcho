using Microsoft.Extensions.Logging;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// Joins a meeting from its link: straight into the service's app where it has a link of its own and the app is there to
/// open it (Zoom's), else in the browser, which every service answers and most hand on to their app.
/// </summary>
[Singleton]
public sealed class MeetingJoin
{
    readonly ILauncher launcher;
    readonly ILogger logger;

    public MeetingJoin(ILauncher launcher, ILogger<MeetingJoin> logger)
    {
        this.launcher = launcher;
        this.logger = logger;
    }

    public void Join(MeetingLink link) => _ = this.JoinAsync(link);

    public async Task JoinAsync(MeetingLink link)
    {
        if (link.App is { } app && await this.TryOpenAppAsync(app).ConfigureAwait(true))
            return;
        try
        {
            await this.launcher.OpenAsync(link.Web).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't open the {Service} meeting", link.ServiceName);
        }
    }

    /// <summary>Opens the app's own link when the app is there; false when it isn't, or the platform can't tell.</summary>
    async Task<bool> TryOpenAppAsync(Uri app)
    {
        try
        {
            return await this.launcher.CanOpenAsync(app).ConfigureAwait(true) && await this.launcher.OpenAsync(app).ConfigureAwait(true);
        }
        catch
        {
            return false;
        }
    }
}
