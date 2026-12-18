using System.Globalization;
using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// Listening TCP sockets from <c>/proc/net/tcp</c> and <c>tcp6</c> (state 0A), each socket's inode found among the
/// links in a process's <c>/proc/[pid]/fd</c>, and that process's name (<c>comm</c>) and working directory
/// (<c>cwd</c>). Only the user's own processes' descriptors can be read, so a socket of the system's or another user's
/// is listed by its port and owner alone, without a process.
/// </summary>
[Singleton]
sealed partial class LinuxListeningPorts : IListeningPorts
{
    const int SigTerm = 15;
    const int NoSuchProcess = 3;

    [LibraryImport("libc")]
    private static partial uint getuid();

    [LibraryImport("libc", SetLastError = true)]
    private static partial int kill(int pid, int signal);

    public IReadOnlyList<PortListener> Read()
    {
        var sockets = Listing("/proc/net/tcp").Concat(Listing("/proc/net/tcp6")).ToList();
        if (sockets.Count == 0)
            return [];
        var owners = Owners(sockets.Select(s => s.Inode).ToHashSet());
        var me = (int)getuid();
        return sockets
            .Select(s =>
            {
                var pid = owners.GetValueOrDefault(s.Inode);
                return pid > 0
                    ? new PortListener(s.Address, s.Port, pid, Name(pid), WorkingDirectory(pid), s.Uid == me)
                    : new PortListener(s.Address, s.Port, 0, null, null, s.Uid == me);
            })
            .ToList();
    }

    public StopRequest AskToStop(int pid)
    {
        if (kill(pid, SigTerm) == 0)
            return StopRequest.Sent;
        return Marshal.GetLastSystemError() == NoSuchProcess ? StopRequest.Gone : StopRequest.Refused;
    }

    static IReadOnlyList<ProcNetTcpListener> Listing(string path)
    {
        try
        {
            return ProcNetTcp.Parse(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // No IPv6 on this kernel, or /proc not mounted: nothing from this listing.
            return [];
        }
    }

    /// <summary>Which process holds each of these socket inodes, from the links in every readable <c>/proc/[pid]/fd</c>.</summary>
    static Dictionary<long, int> Owners(HashSet<long> inodes)
    {
        var owners = new Dictionary<long, int>();
        var pids = Directory.EnumerateDirectories("/proc")
            .Select(dir => Int32.TryParse(Path.GetFileName(dir), NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid) ? pid : 0)
            .Where(pid => pid > 0);
        foreach (var pid in pids)
        {
            foreach (var inode in SocketInodes(pid).Where(inodes.Contains))
                owners.TryAdd(inode, pid);
        }
        return owners;
    }

    static List<long> SocketInodes(int pid)
    {
        try
        {
            return Directory.EnumerateFileSystemEntries($"/proc/{pid}/fd")
                .Select(link => ProcNetTcp.SocketInode(new FileInfo(link).LinkTarget))
                .OfType<long>()
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Someone else's process, or one that ended while it was being read.
            return [];
        }
    }

    static string? Name(int pid)
    {
        try
        {
            return File.ReadAllText($"/proc/{pid}/comm").Trim() is { Length: > 0 } name ? name : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    static string? WorkingDirectory(int pid)
    {
        try
        {
            return new DirectoryInfo($"/proc/{pid}/cwd").LinkTarget;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
