using System.Net;

namespace Notcho.Platform;

/// <summary>
/// A TCP socket waiting for connections, and the process holding it: what the Ports tab lists.
/// </summary>
/// <param name="Address">
/// The address it listens on: a loopback one (<c>127.0.0.1</c>, <c>::1</c>) or any (<c>0.0.0.0</c>, <c>::</c>) for the
/// listeners the tab shows, or a particular interface's.
/// </param>
/// <param name="Pid">The process holding it, or 0 where the system wouldn't say (another user's, on Linux).</param>
/// <param name="ProcessName">The process's name, or null where it couldn't be read.</param>
/// <param name="Folder">
/// Where the process was started from, to find its project by: its working directory where the head can read it, else
/// the folder its executable is in; null where neither could be read.
/// </param>
/// <param name="IsMine">Whether the process is the signed-in user's own, rather than the system's or another user's.</param>
public sealed record PortListener(IPAddress Address, int Port, int Pid, string? ProcessName, string? Folder, bool IsMine);

/// <summary>What asking a process to stop came to.</summary>
public enum StopRequest
{
    /// <summary>It was asked (a SIGTERM, a window asked to close) and may be on its way out.</summary>
    Sent,
    /// <summary>It had already gone.</summary>
    Gone,
    /// <summary>The system wouldn't let Notcho ask (another user's, or the system's own).</summary>
    Refused,
    /// <summary>The head has no gentle way to ask, so the only way left is to end it outright.</summary>
    Unsupported
}

/// <summary>
/// What's listening for TCP connections on this computer, by process, for the Ports tab. One per head that can read it:
/// libproc on a Mac, the TCP table on Windows, <c>/proc</c> on Linux. Only what the user may read is listed; another
/// user's processes may be missing, or listed without a name.
/// </summary>
public interface IListeningPorts
{
    /// <summary>Every listening TCP socket that can be read, IPv4 and IPv6, read afresh. Slow enough to call off the UI thread.</summary>
    IReadOnlyList<PortListener> Read();

    /// <summary>
    /// Asks a process to stop, letting it close up first (a SIGTERM, or its window asked to close), without waiting for
    /// it to go. The caller ends it outright if it's still there a few seconds later.
    /// </summary>
    StopRequest AskToStop(int pid);
}
