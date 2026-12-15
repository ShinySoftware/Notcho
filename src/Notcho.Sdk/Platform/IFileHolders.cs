namespace Notcho.Platform;

/// <summary>
/// Which programs have a file, a folder or a disk open: what stops a file being deleted on Windows, and a disk being
/// ejected anywhere. In Use asks it, and quits what it finds. A head without a way to ask has none, and In Use is hidden.
/// </summary>
public interface IFileHolders
{
    /// <summary>
    /// Only this user's own programs can be seen (macOS, Linux): the system's own may hold a disk too, unseen. The tab
    /// says so.
    /// </summary>
    bool OwnProcessesOnly { get; }

    /// <summary>
    /// A folder is asked about file by file, up to this many files (Windows, whose Restart Manager is asked about files
    /// only); null where a folder is asked about whole.
    /// </summary>
    int? FolderFileLimit { get; }

    /// <summary>
    /// The programs with any of <paramref name="paths"/> open, or something in them: a file, a folder (and what's in it),
    /// or a disk's mount, which <paramref name="volume"/> says it is. Slow (a second or two), so called off the main thread.
    /// </summary>
    Task<IReadOnlyList<FileHolder>> FindAsync(IReadOnlyList<string> paths, bool volume, CancellationToken cancel);

    /// <summary>
    /// Asks a program to quit, as its own Quit would, so it can save first. False when it couldn't be asked (it has gone,
    /// or isn't ours, or has no window to close on Windows): force quit is then the way.
    /// </summary>
    bool Quit(int pid);

    /// <summary>The disk can be ejected from here: a disk plugged in, a disk image or a network share.</summary>
    bool CanEject(VolumeReading volume) => false;

    /// <summary>Ejects the disk. False when it couldn't be, most often because something still has it open.</summary>
    Task<bool> EjectAsync(VolumeReading volume) => Task.FromResult(false);
}

/// <summary>A program with something open.</summary>
/// <param name="Name">What it's called: the app's own name where the platform says, else its process name.</param>
/// <param name="Paths">What it has open, each once, in the order the platform listed them.</param>
/// <param name="WorkingFolder">
/// It's working in the folder (a terminal that has gone into the disk) rather than only having files in it open: quitting
/// what's in the terminal isn't enough, the terminal has to leave.
/// </param>
public sealed record FileHolder(int Pid, string Name, IReadOnlyList<string> Paths, bool WorkingFolder);

/// <summary>One thing a process has open, as the platform lists it.</summary>
/// <param name="WorkingFolder">It's the process's working folder, not a file it opened.</param>
public readonly record struct OpenFile(int Pid, string Name, string Path, bool WorkingFolder);

/// <summary>
/// The arithmetic the heads share: whether an open path is in what was asked about, the open files grouped into one
/// holder per process, and lsof's machine-readable output read. Here, so it's tested once.
/// </summary>
public static class FileHolding
{
    /// <summary>
    /// <paramref name="open"/> is <paramref name="target"/> or inside it. A folder holds what's under it, not what only
    /// starts with its name ("/Volumes/Disk 2" isn't in "/Volumes/Disk").
    /// </summary>
    public static bool Holds(string target, string open, StringComparison comparison)
    {
        var root = target.Length > 1 ? target.TrimEnd('/', '\\') : target;
        if (open.Equals(root, comparison))
            return true;
        if (!open.StartsWith(root, comparison))
            return false;
        // The root itself ("/", "C:\") ends in its separator already.
        var last = root[^1];
        return last is '/' or '\\' || (open.Length > root.Length && open[root.Length] is '/' or '\\');
    }

    /// <summary>One holder per process, in the order they were first seen, each path listed once.</summary>
    public static IReadOnlyList<FileHolder> Gather(IEnumerable<OpenFile> files)
        => files
            .GroupBy(f => f.Pid)
            .Select(g => new FileHolder(
                g.Key,
                g.First().Name,
                g.Select(f => f.Path).Distinct(StringComparer.Ordinal).ToList(),
                g.Any(f => f.WorkingFolder)))
            .ToList();

    /// <summary>
    /// lsof's <c>-F pcfn</c> output: a <c>p</c> line starts a process, its <c>c</c> line names it, then each file is an
    /// <c>f</c> line (its descriptor, or <c>cwd</c>, <c>txt</c>) and an <c>n</c> line (its path). Anything else is passed
    /// over.
    /// </summary>
    public static IEnumerable<OpenFile> ParseLsof(string output)
    {
        var pid = 0;
        var name = "";
        var descriptor = "";
        foreach (var line in output.Split('\n').Where(l => l.Length > 1))
        {
            var value = line[1..].TrimEnd('\r');
            switch (line[0])
            {
                case 'p':
                    pid = Int32.TryParse(value, out var p) ? p : 0;
                    name = "";
                    break;
                case 'c':
                    name = value;
                    break;
                case 'f':
                    descriptor = value;
                    break;
                case 'n' when pid > 0 && value.StartsWith('/'):
                    yield return new OpenFile(pid, name, value, descriptor == "cwd");
                    break;
            }
        }
    }
}
