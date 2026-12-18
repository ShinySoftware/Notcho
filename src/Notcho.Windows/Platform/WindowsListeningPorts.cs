using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// Listening TCP sockets from the IP helper's table (<c>GetExtendedTcpTable</c> with
/// <c>TCP_TABLE_OWNER_PID_LISTENER</c>, IPv4 and IPv6), each with the pid that holds it; the process's name and
/// executable from <c>QueryFullProcessImageName</c>, and its working directory read out of its process parameters.
/// </summary>
/// <remarks>
/// Windows has no call for another process's working directory: it's read from the process's own memory (its PEB's
/// <c>ProcessParameters.CurrentDirectory</c>), which needs the right to read it, so only the user's own processes that
/// aren't elevated give one; for the rest the executable's folder stands in, which finds a project when the program was
/// built inside one (a .NET app under <c>bin</c>) and nothing for a shared runtime. Whether a process is the user's is
/// told by its session: the user's desktop session, rather than services' session 0.
/// </remarks>
[Singleton]
sealed unsafe partial class WindowsListeningPorts : IListeningPorts
{
    const int AfInet = 2;
    const int AfInet6 = 23;
    const int TcpTableOwnerPidListener = 3;
    const int ErrorInsufficientBuffer = 122;
    const int Ipv4RowSize = 24;
    const int Ipv6RowSize = 56;
    const uint ProcessQueryLimitedInformation = 0x1000;
    const uint ProcessQueryInformation = 0x400;
    const uint ProcessVmRead = 0x10;
    const int ProcessBasicInformation = 0;
    /// <summary>PEB.ProcessParameters, on a 64-bit process.</summary>
    const int PebProcessParameters = 0x20;
    /// <summary>RTL_USER_PROCESS_PARAMETERS.CurrentDirectory.DosPath, a UNICODE_STRING, on a 64-bit process.</summary>
    const int ParametersCurrentDirectory = 0x38;

    [LibraryImport("iphlpapi.dll")]
    private static partial uint GetExtendedTcpTable(byte* table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool order, int addressFamily, int tableClass, uint reserved);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int pid);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageName(nint process, uint flags, char* name, ref int size);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ProcessIdToSessionId(int pid, out uint session);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReadProcessMemory(nint process, nint address, void* buffer, nint size, out nint read);

    [LibraryImport("ntdll.dll")]
    private static partial int NtQueryInformationProcess(nint process, int infoClass, void* info, int size, out int returned);

    public IReadOnlyList<PortListener> Read()
    {
        ProcessIdToSessionId(Environment.ProcessId, out var mySession);
        var sockets = Table(AfInet, Ipv4RowSize, ReadIpv4).Concat(Table(AfInet6, Ipv6RowSize, ReadIpv6)).ToList();
        var processes = sockets.Select(s => s.Pid).Distinct().ToDictionary(pid => pid, pid => Describe(pid, mySession));
        return sockets
            .Select(s =>
            {
                var p = processes[s.Pid];
                return new PortListener(s.Address, s.Port, s.Pid, p.Name, p.Folder, p.Mine);
            })
            .ToList();
    }

    /// <summary>
    /// Windows has no signal to ask a program to finish up: a program with a window is asked to close it, as its close
    /// button would; one without (a console server) can only be ended.
    /// </summary>
    public StopRequest AskToStop(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.CloseMainWindow() ? StopRequest.Sent : StopRequest.Unsupported;
        }
        catch (ArgumentException)
        {
            return StopRequest.Gone;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return StopRequest.Unsupported;
        }
    }

    static List<(IPAddress Address, int Port, int Pid)> Table(int family, int rowSize, Func<IntPtr, (IPAddress, int, int)> read)
    {
        var size = 0;
        if (GetExtendedTcpTable(null, ref size, false, family, TcpTableOwnerPidListener, 0) != ErrorInsufficientBuffer || size <= 0)
            return [];
        // Room for a few opened since it was asked.
        size += 16 * rowSize;
        var buffer = new byte[size];
        fixed (byte* b = buffer)
        {
            if (GetExtendedTcpTable(b, ref size, false, family, TcpTableOwnerPidListener, 0) != 0)
                return [];
            var count = *(uint*)b;
            var rows = (int)Math.Min(count, (uint)((buffer.Length - 4) / rowSize));
            var first = (IntPtr)(b + 4);
            return Enumerable.Range(0, rows).Select(i => read(first + i * rowSize)).ToList();
        }
    }

    /// <summary>MIB_TCPROW_OWNER_PID: state, local address, local port, remote address, remote port, pid.</summary>
    static (IPAddress, int, int) ReadIpv4(IntPtr row)
    {
        var r = (byte*)row;
        return (new IPAddress(new ReadOnlySpan<byte>(r + 4, 4)), Port(r + 8), *(int*)(r + 20));
    }

    /// <summary>MIB_TCP6ROW_OWNER_PID: local address, scope, local port, remote address, scope, remote port, state, pid.</summary>
    static (IPAddress, int, int) ReadIpv6(IntPtr row)
    {
        var r = (byte*)row;
        return (new IPAddress(new ReadOnlySpan<byte>(r, 16)), Port(r + 20), *(int*)(r + 52));
    }

    /// <summary>The port is in network byte order in the DWORD's first two bytes.</summary>
    static int Port(byte* port) => (port[0] << 8) | port[1];

    static (string? Name, string? Folder, bool Mine) Describe(int pid, uint mySession)
    {
        var mine = ProcessIdToSessionId(pid, out var session) && session == mySession && session != 0;
        var executable = Executable(pid);
        var name = executable is null ? null : Path.GetFileNameWithoutExtension(executable);
        var folder = WorkingDirectory(pid) ?? (executable is null ? null : Path.GetDirectoryName(executable));
        return (name, folder, mine);
    }

    static string? Executable(int pid)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle == 0)
            return null;
        try
        {
            var buffer = stackalloc char[1024];
            var size = 1024;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? new string(buffer, 0, size) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>
    /// The working directory from the process's parameters, for a 64-bit Notcho reading a 64-bit process (any other is
    /// laid out differently, and reads as nonsense the existence check turns away). Null where it can't be read.
    /// </summary>
    static string? WorkingDirectory(int pid)
    {
        if (!Environment.Is64BitProcess)
            return null;
        var handle = OpenProcess(ProcessQueryInformation | ProcessVmRead, false, pid);
        if (handle == 0)
            return null;
        try
        {
            // PROCESS_BASIC_INFORMATION: ExitStatus, then PebBaseAddress at 8.
            var basic = stackalloc byte[48];
            if (NtQueryInformationProcess(handle, ProcessBasicInformation, basic, 48, out _) != 0)
                return null;
            var peb = *(nint*)(basic + 8);
            nint parameters;
            if (peb == 0 || !ReadProcessMemory(handle, peb + PebProcessParameters, &parameters, sizeof(nint), out _) || parameters == 0)
                return null;
            // UNICODE_STRING: Length in bytes, MaximumLength, then the buffer's address at 8.
            var unicode = stackalloc byte[16];
            if (!ReadProcessMemory(handle, parameters + ParametersCurrentDirectory, unicode, 16, out _))
                return null;
            var length = *(ushort*)unicode;
            var address = *(nint*)(unicode + 8);
            if (length == 0 || length > 2048 || address == 0)
                return null;
            var text = stackalloc char[length / 2];
            if (!ReadProcessMemory(handle, address, text, length, out _))
                return null;
            var path = new string(text, 0, length / 2);
            return Directory.Exists(path) ? path : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }
}
