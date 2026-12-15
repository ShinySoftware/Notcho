using System.Diagnostics;
using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// The Restart Manager, which installers use to find what holds the files they replace, and which Explorer's "file is
/// open in" comes from: no elevation needed, and it names apps as Task Manager does. It's asked about files only, so a
/// folder (or a drive) is asked about through the files in it, up to <see cref="Limit"/>; each thing asked about gets
/// a session of its own, so each holder lists what of it it holds. Ejecting is left to Explorer.
/// </summary>
[Singleton]
sealed class WindowsFileHolders : IFileHolders
{
    const int Limit = 1000;
    const int ErrorMoreData = 234;

    public bool OwnProcessesOnly => false;

    public int? FolderFileLimit => Limit;

    public Task<IReadOnlyList<FileHolder>> FindAsync(IReadOnlyList<string> paths, bool volume, CancellationToken cancel)
        => Task.Run(() => Find(paths, cancel), cancel);

    static IReadOnlyList<FileHolder> Find(IReadOnlyList<string> paths, CancellationToken cancel)
    {
        var files = new List<OpenFile>();
        foreach (var path in paths)
        {
            cancel.ThrowIfCancellationRequested();
            var asked = Directory.Exists(path) ? FilesIn(path) : [path];
            files.AddRange(Holders(asked).Select(h => new OpenFile(h.Pid, h.Name, path, false)));
        }
        return FileHolding.Gather(files);
    }

    /// <summary>The first <see cref="Limit"/> files in a folder, those nearest the top first; links aren't followed.</summary>
    static string[] FilesIn(string folder)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint
        };
        return Directory.EnumerateFiles(folder, "*", options).Take(Limit).ToArray();
    }

    /// <summary>The processes with any of the files open: a session registered with them, and its list read.</summary>
    static List<(int Pid, string Name)> Holders(string[] files)
    {
        var found = new List<(int, string)>();
        if (files.Length == 0)
            return found;

        var key = new char[33];
        if (RmStartSession(out var session, 0, key) != 0)
            return found;
        try
        {
            if (RmRegisterResources(session, (uint)files.Length, files, 0, null, 0, null) != 0)
                return found;

            uint count = 0;
            uint reasons = 0;
            var result = RmGetList(session, out var needed, ref count, null, ref reasons);
            if (result == ErrorMoreData && needed > 0)
            {
                var infos = new RmProcessInfo[needed];
                count = needed;
                result = RmGetList(session, out needed, ref count, infos, ref reasons);
                if (result == 0)
                    found.AddRange(infos.Take((int)count).Select(i => (i.Process.ProcessId, NameOf(i))));
            }
        }
        finally
        {
            RmEndSession(session);
        }
        return found;
    }

    static string NameOf(RmProcessInfo info)
        => info.AppName is { Length: > 0 } name ? name : info.ServiceShortName ?? info.Process.ProcessId.ToString();

    /// <summary>Closes its main window, as clicking its X would, so it can ask to save. False with no window to close.</summary>
    public bool Quit(int pid)
    {
        if (pid == Environment.ProcessId)
            return false;
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.CloseMainWindow();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RmUniqueProcess
    {
        public int ProcessId;
        public System.Runtime.InteropServices.ComTypes.FILETIME StartTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct RmProcessInfo
    {
        public RmUniqueProcess Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string AppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string ServiceShortName;
        public int ApplicationType;
        public uint AppStatus;
        public uint SessionId;
        [MarshalAs(UnmanagedType.Bool)]
        public bool Restartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    static extern int RmStartSession(out uint session, int flags, char[] key);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    static extern int RmRegisterResources(uint session, uint fileCount, string[] files, uint appCount, RmUniqueProcess[]? apps, uint serviceCount, string[]? services);

    [DllImport("rstrtmgr.dll")]
    static extern int RmGetList(uint session, out uint needed, ref uint count, [In, Out] RmProcessInfo[]? infos, ref uint rebootReasons);

    [DllImport("rstrtmgr.dll")]
    static extern int RmEndSession(uint session);
}
