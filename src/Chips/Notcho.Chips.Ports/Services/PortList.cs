using System.Net;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// A port the Ports tab lists: one process's listener on it, however many of the local addresses (IPv4 and IPv6, loopback
/// and any) it's on.
/// </summary>
/// <param name="Project">The project folder found above <paramref name="Folder"/>, or null when none was.</param>
/// <param name="Folder">Where the process was started from (see <see cref="PortListener.Folder"/>).</param>
/// <param name="OnNetwork">It listens on every interface, so other computers on the network can reach it too.</param>
/// <param name="IsNotcho">It's Notcho's own process, which the tab never offers to stop.</param>
/// <param name="IsDevServer">It's among the ones people come to the tab for, listed first; the rest are folded under.</param>
sealed record PortRow(int Port, int Pid, string? ProcessName, string? Project, string? Folder, bool OnNetwork, bool IsMine, bool IsNotcho, bool IsDevServer);

/// <summary>
/// Turns what a head reads into the tab's rows: only what can be opened from this computer (loopback, or every
/// interface), one row per process and port, the user's own servers first, and within each part the ones started in a
/// project ahead of the rest, then by port.
/// </summary>
static class PortList
{
    /// <summary>Where the system hands out ports a program didn't ask for by number (IANA's dynamic range).</summary>
    public const int DynamicPorts = 49152;

    /// <summary>
    /// The rows, those in a project folder first, then by port. A dev server is the user's own process (not Notcho) on a port above 1024, either in a project
    /// folder or on a port someone picked (below the dynamic range): a helper app's own port picked at random goes under
    /// the fold with the system's.
    /// </summary>
    /// <param name="project">The project folder above a process's folder, or null (see <see cref="ProjectFolder.Find"/>).</param>
    /// <param name="ownPid">Notcho's own process id.</param>
    public static IReadOnlyList<PortRow> Arrange(IEnumerable<PortListener> listeners, Func<string?, string?> project, int ownPid)
        => listeners
            .Where(l => IsLocal(l.Address))
            .GroupBy(l => (l.Port, l.Pid))
            .Select(g =>
            {
                var first = g.First();
                var found = project(first.Folder);
                var notcho = first.Pid == ownPid;
                var dev = first.IsMine && !notcho && first.Port > 1024 && (found != null || first.Port < DynamicPorts);
                return new PortRow(first.Port, first.Pid, first.ProcessName, found, first.Folder, g.Any(l => IsAny(l.Address)), first.IsMine, notcho, dev);
            })
            // A server started in a project is what people open the tab for: those first, each part by port.
            .OrderBy(r => r.Project == null)
            .ThenBy(r => r.Port)
            .ThenBy(r => r.Pid)
            .ToList();

    /// <summary>Opened from this computer as <c>localhost</c>: a loopback address, or every interface.</summary>
    public static bool IsLocal(IPAddress address)
    {
        var plain = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return IPAddress.IsLoopback(plain) || IsAny(plain);
    }

    static bool IsAny(IPAddress address)
    {
        var plain = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return plain.Equals(IPAddress.Any) || plain.Equals(IPAddress.IPv6Any);
    }
}
