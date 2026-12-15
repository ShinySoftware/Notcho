using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// /proc, which needs no tool installed: each process's open descriptors, working folder and program are links to what
/// they are, read and matched against what was asked about. Another user's links can't be read, so only this user's
/// processes are seen. Disks are unmounted through udisks, as the file manager does.
/// </summary>
[Singleton]
sealed class LinuxFileHolders : IFileHolders
{
    const int SigTerm = 15;

    public bool OwnProcessesOnly => true;

    public int? FolderFileLimit => null;

    public Task<IReadOnlyList<FileHolder>> FindAsync(IReadOnlyList<string> paths, bool volume, CancellationToken cancel)
        => Task.Run(() => Find(paths, cancel), cancel);

    static IReadOnlyList<FileHolder> Find(IReadOnlyList<string> paths, CancellationToken cancel)
    {
        var self = Environment.ProcessId;
        var pids = Directory.EnumerateDirectories("/proc")
            .Select(d => Int32.TryParse(Path.GetFileName(d), out var pid) ? pid : 0)
            .Where(pid => pid > 0);

        var files = new List<OpenFile>();
        foreach (var pid in pids)
        {
            cancel.ThrowIfCancellationRequested();
            files.AddRange(Opened(pid).Where(f => paths.Any(p => FileHolding.Holds(p, f.Path, StringComparison.Ordinal))));
        }
        return FileHolding.Gather(files.OrderBy(f => f.Pid == self ? 1 : 0));
    }

    /// <summary>Everything one process has open; nothing for one that has gone, or isn't ours to read.</summary>
    static List<OpenFile> Opened(int pid)
    {
        var dir = $"/proc/{pid}";
        var name = ReadText($"{dir}/comm")?.Trim() ?? pid.ToString();
        var found = new List<OpenFile>();

        if (Link($"{dir}/cwd") is { } cwd)
            found.Add(new OpenFile(pid, name, cwd, true));
        if (Link($"{dir}/exe") is { } exe)
            found.Add(new OpenFile(pid, name, exe, false));
        try
        {
            found.AddRange(Directory.EnumerateFileSystemEntries($"{dir}/fd")
                .Select(Link)
                .Where(target => target != null && target.StartsWith('/'))
                .Select(target => new OpenFile(pid, name, target!, false)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Another user's, or gone since it was listed.
        }
        return found;
    }

    static string? Link(string path)
    {
        try
        {
            return File.ResolveLinkTarget(path, false)?.FullName is { } target ? Deleted(target) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>A file deleted while open still holds its disk; the kernel marks its link " (deleted)".</summary>
    static string Deleted(string target)
        => target.EndsWith(" (deleted)", StringComparison.Ordinal) ? target[..^" (deleted)".Length] : target;

    static string? ReadText(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public bool Quit(int pid) => pid != Environment.ProcessId && kill(pid, SigTerm) == 0;

    /// <summary>A disk with a device udisks can unmount: one plugged in, not a network share (unmounted by its own tool).</summary>
    public bool CanEject(VolumeReading volume)
        => volume.Kind == VolumeKind.External && volume.Device.StartsWith("/dev/", StringComparison.Ordinal);

    public Task<bool> EjectAsync(VolumeReading volume)
        => Task.Run(() => Command.Read(TimeSpan.FromSeconds(15), "udisksctl", "unmount", "--block-device", volume.Device, "--no-user-interaction") != null);

    [DllImport("libc", SetLastError = true)]
    static extern int kill(int pid, int sig);
}
