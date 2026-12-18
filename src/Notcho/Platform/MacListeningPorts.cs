using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using Shiny;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// Listening TCP sockets through libproc, nothing shelled out: every pid, each one's descriptors, and each socket's
/// state, local address and port, with the process's name, owner and working directory. The kernel only lets the user
/// read their own processes' descriptors (unless Notcho runs as root), so the system's and other users' listeners are
/// left out rather than half shown.
/// </summary>
/// <remarks>
/// The structures are read at fixed offsets from <c>sys/proc_info.h</c> (checked with <c>offsetof</c> against the SDK):
/// they have kept their layout since they were added, as the system's own tools depend on it.
/// </remarks>
[Singleton]
sealed unsafe partial class MacListeningPorts : IListeningPorts
{
    const string LibSystem = "/usr/lib/libSystem.dylib";

    const int ProcPidListFds = 1;
    const int ProcPidTbsdInfo = 3;
    const int ProcPidVnodePathInfo = 9;
    const int ProcPidFdSocketInfo = 3;
    const int ProxFdTypeSocket = 2;
    const int ProcFdInfoSize = 8;
    const int SocketFdInfoSize = 792;
    const int BsdInfoSize = 136;
    const int VnodePathInfoSize = 2352;
    const int NameSize = 64;

    // struct socket_fdinfo: the socket_info at 24; in it soi_kind at 232 and the protocol's union at 240, which for TCP
    // is a tcp_sockinfo: its in_sockinfo (insi_lport at 4, insi_vflag at 24, insi_laddr at 48) then tcpsi_state at 80.
    const int SocketKind = 24 + 232;
    const int SocketProto = 24 + 240;
    const int LocalPort = SocketProto + 4;
    const int VersionFlag = SocketProto + 24;
    const int LocalAddress = SocketProto + 48;
    const int TcpState = SocketProto + 80;
    const int SockInfoTcp = 2;
    const int TcpListen = 1;
    const byte IpV4 = 1;
    const byte IpV6 = 2;
    /// <summary>proc_bsdinfo's pbi_uid.</summary>
    const int BsdUid = 20;
    /// <summary>proc_vnodepathinfo's pvi_cdir.vip_path: the working directory, MAXPATHLEN long.</summary>
    const int CwdPath = 152;
    const int MaxPath = 1024;
    const int SigTerm = 15;
    const int NoSuchProcess = 3;

    [LibraryImport(LibSystem)]
    private static partial int proc_listallpids(int* buffer, int bufferSize);

    [LibraryImport(LibSystem)]
    private static partial int proc_pidinfo(int pid, int flavor, ulong arg, byte* buffer, int bufferSize);

    [LibraryImport(LibSystem)]
    private static partial int proc_pidfdinfo(int pid, int fd, int flavor, byte* buffer, int bufferSize);

    [LibraryImport(LibSystem)]
    private static partial int proc_name(int pid, byte* buffer, uint size);

    [LibraryImport(LibSystem)]
    private static partial uint getuid();

    [LibraryImport(LibSystem, SetLastError = true)]
    private static partial int kill(int pid, int signal);

    public IReadOnlyList<PortListener> Read()
    {
        var me = getuid();
        return Pids()
            .Where(pid => pid > 0)
            .SelectMany(pid => Listeners(pid, me))
            .ToList();
    }

    public StopRequest AskToStop(int pid)
    {
        if (kill(pid, SigTerm) == 0)
            return StopRequest.Sent;
        return Marshal.GetLastSystemError() == NoSuchProcess ? StopRequest.Gone : StopRequest.Refused;
    }

    static int[] Pids()
    {
        var capacity = Math.Max(proc_listallpids(null, 0) + 64, 64);
        var pids = new int[capacity];
        int count;
        fixed (int* p = pids)
            count = proc_listallpids(p, pids.Length * sizeof(int));
        return pids[..Math.Clamp(count, 0, pids.Length)];
    }

    /// <summary>The process's listening TCP sockets; none when its descriptors can't be read (another user's).</summary>
    static List<PortListener> Listeners(int pid, uint me)
    {
        var sockets = Sockets(pid).Select(fd => Listening(pid, fd)).OfType<(IPAddress Address, int Port)>().ToList();
        if (sockets.Count == 0)
            return [];
        var name = Name(pid);
        var folder = WorkingDirectory(pid);
        var mine = Owner(pid) == me;
        return sockets.Select(s => new PortListener(s.Address, s.Port, pid, name, folder, mine)).ToList();
    }

    /// <summary>The process's descriptors that are sockets.</summary>
    static IEnumerable<int> Sockets(int pid)
    {
        var size = proc_pidinfo(pid, ProcPidListFds, 0, null, 0);
        if (size <= 0)
            return [];
        // Room for a few opened since it was asked.
        var buffer = new byte[size + 32 * ProcFdInfoSize];
        int read;
        fixed (byte* b = buffer)
            read = proc_pidinfo(pid, ProcPidListFds, 0, b, buffer.Length);
        var count = Math.Max(read, 0) / ProcFdInfoSize;
        // struct proc_fdinfo: proc_fd, then proc_fdtype.
        return Enumerable.Range(0, count)
            .Where(i => BitConverter.ToInt32(buffer, i * ProcFdInfoSize + 4) == ProxFdTypeSocket)
            .Select(i => BitConverter.ToInt32(buffer, i * ProcFdInfoSize))
            .ToList();
    }

    /// <summary>The address and port of a TCP socket in the listening state; null for any other socket.</summary>
    static (IPAddress Address, int Port)? Listening(int pid, int fd)
    {
        var info = stackalloc byte[SocketFdInfoSize];
        if (proc_pidfdinfo(pid, fd, ProcPidFdSocketInfo, info, SocketFdInfoSize) < SocketFdInfoSize ||
            *(int*)(info + SocketKind) != SockInfoTcp ||
            *(int*)(info + TcpState) != TcpListen)
            return null;

        // The port is in network byte order in the int's low two bytes.
        var port = (info[LocalPort] << 8) | info[LocalPort + 1];
        var flags = info[VersionFlag];
        // An IPv4 address sits in the last four of the sixteen bytes (in4in6_addr).
        IPAddress? address = (flags & IpV6) != 0 ? new IPAddress(new ReadOnlySpan<byte>(info + LocalAddress, 16))
            : (flags & IpV4) != 0 ? new IPAddress(new ReadOnlySpan<byte>(info + LocalAddress + 12, 4))
            : null;
        return address is null ? null : (address, port);
    }

    static string? Name(int pid)
    {
        var name = stackalloc byte[NameSize];
        var length = proc_name(pid, name, NameSize);
        return length > 0 ? Encoding.UTF8.GetString(name, length) : null;
    }

    static uint? Owner(int pid)
    {
        var info = stackalloc byte[BsdInfoSize];
        return proc_pidinfo(pid, ProcPidTbsdInfo, 0, info, BsdInfoSize) >= BsdInfoSize ? *(uint*)(info + BsdUid) : null;
    }

    static string? WorkingDirectory(int pid)
    {
        var info = new byte[VnodePathInfoSize];
        fixed (byte* b = info)
        {
            if (proc_pidinfo(pid, ProcPidVnodePathInfo, 0, b, VnodePathInfoSize) < VnodePathInfoSize)
                return null;
            var path = new ReadOnlySpan<byte>(b + CwdPath, MaxPath);
            var end = path.IndexOf((byte)0);
            var text = Encoding.UTF8.GetString(end < 0 ? path : path[..end]);
            return text.Length > 0 ? text : null;
        }
    }
}
