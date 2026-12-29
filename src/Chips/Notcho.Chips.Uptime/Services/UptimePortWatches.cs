using System.Globalization;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// Uptime's side of <see cref="IPortWatches"/>: a port on this computer watched as a port watch on <c>localhost</c>,
/// checked every minute (a dev server is looked at more often than a site), so Ports can offer Watch on a row without
/// knowing Uptime.
/// </summary>
[Singleton]
public sealed class UptimePortWatches : IPortWatches
{
    readonly UptimeService uptime;

    public UptimePortWatches(UptimeService uptime) => this.uptime = uptime;

    public bool IsWatched(int port) => this.uptime.WatchesLocalPort(port);

    public bool Watch(int port, string name)
    {
        if (port is <= 0 or >= 65536)
            return false;
        if (this.IsWatched(port))
            return true;
        return this.uptime.Add("localhost:" + port.ToString(CultureInfo.InvariantCulture), name, 1, UptimeKind.Tcp);
    }
}
