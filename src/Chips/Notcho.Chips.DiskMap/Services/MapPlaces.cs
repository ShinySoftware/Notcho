namespace Notcho.Services;

/// <summary>What kind of place a map is of: the home folder, a disk, or a folder picked.</summary>
public enum MapPlaceKind { Home, Disk, Folder }

/// <summary>Somewhere the map can be made of: where it's scanned from, and its name (a disk's own; the tab names the rest).</summary>
public sealed record MapPlace(MapPlaceKind Kind, string Path, string Name);

/// <summary>
/// The places offered to scan: the home folder, and the disks mounted that hold files (the startup disk, other disks,
/// external drives), each where its files really are. A Mac's startup disk is measured at its Data volume, which the
/// system's own read-only volume shows the same files from through firmlinks: measured from <c>/</c> they'd be met there and
/// counted on the wrong disk.
/// </summary>
public static class MapPlaces
{
    /// <summary>The home folder.</summary>
    public static MapPlace Home => new(MapPlaceKind.Home, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "");

    /// <summary>The disks mounted here that hold files, the startup disk first.</summary>
    public static IReadOnlyList<MapPlace> Disks()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return DriveInfo.GetDrives()
                    .Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady)
                    .Select(d => new MapPlace(MapPlaceKind.Disk, d.RootDirectory.FullName, WindowsName(d)))
                    .ToList();
            }
            if (OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst())
                return MacDisks();
            return LinuxDisks();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    static string WindowsName(DriveInfo drive)
    {
        var letter = drive.Name.TrimEnd('\\');
        return drive.VolumeLabel is { Length: > 0 } label ? $"{label} ({letter})" : letter;
    }

    static IReadOnlyList<MapPlace> MacDisks()
    {
        var data = DataVolume.TrimEnd('/');
        var places = new List<MapPlace> { new(MapPlaceKind.Disk, Directory.Exists(data) ? data : "/", StartupName()) };
        var volumes = new DirectoryInfo("/Volumes");
        // The startup disk is in /Volumes too, as a link to /: only real mounts are other disks. The system mounts its
        // Recovery volume there while it updates, which holds nothing of the person's.
        var others = volumes.Exists
            ? volumes.EnumerateDirectories().Where(v => v.LinkTarget == null && !v.Name.StartsWith('.') && v.Name != "Recovery").OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
            : Enumerable.Empty<DirectoryInfo>();
        places.AddRange(others.Select(v => new MapPlace(MapPlaceKind.Disk, v.FullName, v.Name)));
        return places;
    }

    /// <summary>The startup disk's name as the Finder shows it: the link to / in /Volumes.</summary>
    static string StartupName()
    {
        var volumes = new DirectoryInfo("/Volumes");
        var startup = volumes.Exists ? volumes.EnumerateDirectories().FirstOrDefault(v => v.LinkTarget == "/") : null;
        return startup?.Name ?? "/";
    }

    /// <summary>Where a Mac's Data volume is mounted, under the system's own volume.</summary>
    const string DataVolume = "/System/Volumes/Data/";

    static readonly Lazy<IReadOnlyList<string>> Firmlinks = new(ReadFirmlinks);

    /// <summary>
    /// A path as the rest of the system names it: a file on a Mac's Data volume under one of its firmlinks
    /// (<c>/System/Volumes/Data/Users/…</c>) is <c>/Users/…</c>, which is what the protected places, the Trash and the
    /// Finder know it by. Any other path is as it was.
    /// </summary>
    public static string AsShown(string path) => OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst() ? AsShown(path, Firmlinks.Value) : path;

    /// <summary><see cref="AsShown(string)"/> with the firmlinks given: each a path inside the Data volume, as <c>/usr/share/firmlinks</c> lists them.</summary>
    public static string AsShown(string path, IReadOnlyList<string> firmlinks)
    {
        if (!path.StartsWith(DataVolume, StringComparison.Ordinal))
            return path;
        var inside = path[DataVolume.Length..];
        return firmlinks.Any(f => inside == f || inside.StartsWith(f + "/", StringComparison.Ordinal)) ? "/" + inside : path;
    }

    /// <summary>The firmlinks' places inside the Data volume: the second column of each line of <c>/usr/share/firmlinks</c>.</summary>
    static IReadOnlyList<string> ReadFirmlinks()
    {
        try
        {
            return File.ReadLines("/usr/share/firmlinks")
                .Select(line => line.Split('\t'))
                .Where(parts => parts.Length == 2 && parts[1].Length > 0)
                .Select(parts => parts[1].Trim().TrimEnd('/'))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    static IReadOnlyList<MapPlace> LinuxDisks()
    {
        string[] mountedUnder = ["/media/", "/run/media/", "/mnt/"];
        var others = DriveInfo.GetDrives()
            .Where(d => d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable)
            .Where(d => mountedUnder.Any(m => d.RootDirectory.FullName.StartsWith(m, StringComparison.Ordinal)))
            .Select(d => new MapPlace(MapPlaceKind.Disk, d.RootDirectory.FullName, d.RootDirectory.Name));
        return [new MapPlace(MapPlaceKind.Disk, "/", "/"), .. others];
    }
}
