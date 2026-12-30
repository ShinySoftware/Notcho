using System.Collections.Concurrent;
using System.IO.Enumeration;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// Measures a folder or a disk into a <see cref="MapNode"/> tree: every file by the space allocated to it
/// (<see cref="FileAllocation"/>, its length where that can't be read), a file with more than one name counted once by its
/// disk and number, links never followed, and nothing on another disk mounted inside it. The folders at the top two levels
/// are measured at once on the thread pool, as one of them (a Library, a node_modules) is often most of it. A folder the
/// system won't open counts as one that can't be read, with nothing guessed for it.
/// </summary>
/// <remarks>Plain file work, and the measure is given, so tests run it on a temporary folder with a measure of their own.</remarks>
public sealed class MapScanner
{
    /// <summary>The levels of folders measured side by side: the top's folders, and theirs.</summary>
    const int ParallelDepth = 2;

    static readonly EnumerationOptions OneLevel = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = false,
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false
    };

    readonly Func<string, FileMeasure?> measure;
    readonly ConcurrentDictionary<(ulong Device, ulong Id), byte> linked = new();
    long files;
    long folders;
    long bytes;
    int unreadable;

    /// <param name="measure">Measures a path without following it; <see cref="FileAllocation.Read"/> unless given.</param>
    public MapScanner(Func<string, FileMeasure?>? measure = null) => this.measure = measure ?? FileAllocation.Read;

    /// <summary>Files measured so far, for the progress shown.</summary>
    public long Files => Interlocked.Read(ref this.files);

    /// <summary>Folders opened so far.</summary>
    public long Folders => Interlocked.Read(ref this.folders);

    /// <summary>Bytes counted so far.</summary>
    public long Bytes => Interlocked.Read(ref this.bytes);

    /// <summary>Folders that couldn't be read so far.</summary>
    public int Unreadable => Volatile.Read(ref this.unreadable);

    /// <summary>Measures <paramref name="path"/> and everything in it; throws <see cref="OperationCanceledException"/> when stopped.</summary>
    public MapNode Scan(string path, CancellationToken token)
    {
        var root = MapNode.Root(path);
        var device = this.measure(path)?.Device;
        this.Fill(root, path, device, MapKinds.IsApp(root.Name), 0, token);
        return root;
    }

    void Fill(MapNode folder, string path, ulong? device, bool inApp, int depth, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Interlocked.Increment(ref this.folders);
        var entries = Entries(path);
        if (entries == null)
        {
            folder.MarkUnreadable();
            Interlocked.Increment(ref this.unreadable);
            return;
        }

        // A link (a symbolic link, a junction) is never followed, nor counted: what it points to is counted where it is.
        var kept = entries.Where(e => !e.IsLink).ToList();
        var subfolders = kept
            .Where(e => e.IsFolder)
            .Select(e => (Path: System.IO.Path.Join(path, e.Name), Node: MapNode.Folder(e.Name, folder)))
            .Where(s => this.OnDevice(s.Path, device))
            .ToList();
        var fileNodes = kept
            .Where(e => !e.IsFolder)
            .Select(e => this.File(folder, path, e, inApp))
            .OfType<MapNode>()
            .ToList();

        if (depth < ParallelDepth && subfolders.Count > 1)
        {
            var options = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = Environment.ProcessorCount };
            Parallel.ForEach(subfolders, options, s => this.Fill(s.Node, s.Path, device, inApp || MapKinds.IsApp(s.Node.Name), depth + 1, token));
        }
        else
        {
            foreach (var (subPath, node) in subfolders)
                this.Fill(node, subPath, device, inApp || MapKinds.IsApp(node.Name), depth + 1, token);
        }
        folder.Settle(subfolders.Select(s => s.Node).ToList(), fileNodes);
    }

    /// <summary>A file's node, or null for a second name of a file already counted.</summary>
    MapNode? File(MapNode folder, string path, Entry entry, bool inApp)
    {
        var measured = this.measure(System.IO.Path.Join(path, entry.Name));
        if (measured is { Links: > 1, Id: not 0 } m && !this.linked.TryAdd((m.Device, m.Id), 0))
            return null;
        var size = measured?.Allocated ?? entry.Length;
        Interlocked.Increment(ref this.files);
        Interlocked.Add(ref this.bytes, size);
        return MapNode.File(entry.Name, folder, size, inApp ? MapKind.Apps : MapKinds.Of(entry.Name));
    }

    /// <summary>Whether a folder is on the disk the scan started on: another disk mounted inside it isn't measured.</summary>
    bool OnDevice(string path, ulong? device)
    {
        if (device is not { } expected)
            return true;
        var measured = this.measure(path);
        return measured is not { } m || m.Device == expected;
    }

    /// <summary>A folder's entries, or null when it can't be opened.</summary>
    static List<Entry>? Entries(string path)
    {
        try
        {
            return new FileSystemEnumerable<Entry>(path, (ref FileSystemEntry e) => new Entry(
                e.FileName.ToString(),
                e.IsDirectory,
                e.Length,
                (e.Attributes & FileAttributes.ReparsePoint) != 0), OneLevel).ToList();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return null;
        }
    }

    readonly record struct Entry(string Name, bool IsFolder, long Length, bool IsLink);
}
