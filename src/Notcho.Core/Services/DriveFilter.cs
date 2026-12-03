using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// Picks the drives a person thinks of as drives out of everything a platform has mounted. Each head
/// reads every mount it can see and passes the list through its own filter here; the filters only look
/// at what they're given, so they're tested on any platform.
/// </summary>
public static class DriveFilter
{
    static readonly SystemStatsServiceLocalized L = new(Strings.For<SystemStatsService>());

    /// <summary>
    /// macOS: the startup disk ("/", whose space is the whole APFS container's, purgeable space counted as
    /// available), then other disks, external drives, disk images and network shares - whatever Finder
    /// shows under Locations. Left out are the volumes macOS keeps to itself (VM, Preboot, Update, Recovery,
    /// the Data volume behind the startup disk), which it marks as not browsable, and the simulator and
    /// cryptex images mounted under /private.
    /// </summary>
    public static IReadOnlyList<VolumeReading> Mac(IEnumerable<VolumeReading> volumes)
        => volumes
            .Where(v => v.Total > 0 && v.Ready)
            .Where(v => v.Mount == "/" || (v.Browsable && v.Kind != VolumeKind.Other && !IsMacSystemMount(v.Mount)))
            .DistinctBy(v => v.Mount)
            .OrderBy(v => v.Mount == "/" ? 0 : 1)
            .ThenBy(v => v.Kind)
            .ThenBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    static bool IsMacSystemMount(string mount)
        => mount.StartsWith("/System/", StringComparison.Ordinal) ||
           mount.StartsWith("/private/", StringComparison.Ordinal) ||
           mount.StartsWith("/dev", StringComparison.Ordinal) ||
           mount.StartsWith("/Library/Developer/", StringComparison.Ordinal) ||
           mount.Contains("/Library/Developer/CoreDevice/", StringComparison.Ordinal);

    /// <summary>
    /// Windows: fixed and removable drives with media in them, by letter. Network drives, CD drives and RAM
    /// disks are left out, as is a card reader with no card.
    /// </summary>
    public static IReadOnlyList<VolumeReading> Windows(IEnumerable<VolumeReading> volumes)
        => volumes
            .Where(v => v.Kind is VolumeKind.Internal or VolumeKind.External)
            .Where(v => v.Ready && v.Total > 0)
            .DistinctBy(v => v.Mount, StringComparer.OrdinalIgnoreCase)
            .OrderBy(v => v.Mount, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>The kinds of file system that are only ever views onto memory, the kernel or other files.</summary>
    static readonly HashSet<string> LinuxPseudoFormats = new(StringComparer.Ordinal)
    {
        "tmpfs", "devtmpfs", "ramfs", "squashfs", "overlay", "erofs", "autofs", "proc", "sysfs", "devpts",
        "cgroup", "cgroup2", "securityfs", "debugfs", "tracefs", "pstore", "bpf", "configfs", "fusectl",
        "hugetlbfs", "mqueue", "binfmt_misc", "efivarfs", "nsfs", "rpc_pipefs", "selinuxfs", "iso9660", "udf"
    };

    /// <summary>The network file systems, which are kept although they're not a /dev device.</summary>
    public static readonly IReadOnlySet<string> LinuxNetworkFormats = new HashSet<string>(StringComparer.Ordinal)
    {
        "nfs", "nfs4", "cifs", "smb3", "smbfs", "fuse.sshfs", "9p", "afs", "ceph", "glusterfs", "fuse.rclone"
    };

    /// <summary>
    /// Linux: real file systems on real disks, and network shares. Left out are memory and kernel file
    /// systems (tmpfs, proc, cgroup), snap's squashfs images and other loop devices, container overlays,
    /// optical discs, and the boot partitions (/boot, /boot/efi, /efi), which nobody keeps files on. A disk
    /// mounted more than once (btrfs subvolumes, bind mounts) shows once, at its shortest mount: "/" rather
    /// than "/home" on the same disk.
    /// </summary>
    public static IReadOnlyList<VolumeReading> Linux(IEnumerable<VolumeReading> volumes)
        => volumes
            .Where(v => v.Ready && v.Total > 0)
            .Where(v => IsLinuxCandidate(v.Device, v.Mount, v.Format))
            .GroupBy(v => v.Device, StringComparer.Ordinal)
            .Select(g => g.OrderBy(v => v.Mount.Length).ThenBy(v => v.Mount, StringComparer.Ordinal).First())
            .OrderBy(v => v.Mount == "/" ? 0 : 1)
            .ThenBy(v => v.Kind)
            .ThenBy(v => v.Mount, StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// Whether a mount could be a drive, from /proc/mounts alone: the head asks before reading a mount's
    /// space, so it never waits on a kernel file system, and <see cref="Linux"/> asks again of the readings.
    /// </summary>
    public static bool IsLinuxCandidate(string device, string mount, string format)
        => !LinuxPseudoFormats.Contains(format) &&
           (LinuxNetworkFormats.Contains(format) || IsLinuxDiskDevice(device)) &&
           !IsLinuxHiddenMount(mount);

    /// <summary>
    /// The mounts in /proc/mounts (or /proc/self/mounts): device, mount point and file system on each line,
    /// with spaces and other awkward characters written as octal escapes ("\040").
    /// </summary>
    public static IReadOnlyList<(string Device, string Mount, string Format)> ParseLinuxMounts(string text)
        => text
            .Split('\n')
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(fields => fields.Length >= 3)
            .Select(fields => (Unescape(fields[0]), Unescape(fields[1]), fields[2]))
            .ToList();

    /// <summary>Undoes the kernel's octal escapes in a mount line: "My\040Disk" is "My Disk".</summary>
    static string Unescape(string field)
    {
        if (!field.Contains('\\'))
            return field;

        var text = new System.Text.StringBuilder(field.Length);
        var i = 0;
        while (i < field.Length)
        {
            var escaped = field[i] == '\\' && IsOctal(field, i + 1);
            text.Append(escaped ? (char)Convert.ToInt32(field.Substring(i + 1, 3), 8) : field[i]);
            i += escaped ? 4 : 1;
        }
        return text.ToString();
    }

    static bool IsOctal(string field, int at)
        => at + 3 <= field.Length && field.Skip(at).Take(3).All(c => c is >= '0' and <= '7');

    static bool IsLinuxDiskDevice(string device)
        => device.StartsWith("/dev/", StringComparison.Ordinal) &&
           !device.StartsWith("/dev/loop", StringComparison.Ordinal) &&
           !device.StartsWith("/dev/zram", StringComparison.Ordinal) &&
           !device.StartsWith("/dev/ram", StringComparison.Ordinal);

    static bool IsLinuxHiddenMount(string mount)
        => mount is "/boot" or "/boot/efi" or "/efi" ||
           mount.StartsWith("/boot/", StringComparison.Ordinal) ||
           mount.StartsWith("/snap/", StringComparison.Ordinal) ||
           mount.StartsWith("/var/snap/", StringComparison.Ordinal) ||
           mount.StartsWith("/var/lib/", StringComparison.Ordinal) ||
           mount.StartsWith("/proc", StringComparison.Ordinal) ||
           mount.StartsWith("/sys", StringComparison.Ordinal) ||
           mount.StartsWith("/dev", StringComparison.Ordinal) ||
           (mount.StartsWith("/run/", StringComparison.Ordinal) && !mount.StartsWith("/run/media/", StringComparison.Ordinal));

    /// <summary>
    /// What kind of drive a Linux mount is: a network share by its file system, a removable disk by where
    /// desktops mount them (/media, /run/media), otherwise a disk inside the computer.
    /// </summary>
    public static VolumeKind LinuxKind(string mount, string format)
        => LinuxNetworkFormats.Contains(format) ? VolumeKind.Network
            : mount.StartsWith("/media/", StringComparison.Ordinal) || mount.StartsWith("/run/media/", StringComparison.Ordinal) ? VolumeKind.External
            : VolumeKind.Internal;

    /// <summary>
    /// "312 GB of 994 GB used, 682 GB free", in decimal units as the platforms' own disk tools and the
    /// label on the box count them.
    /// </summary>
    public static string Describe(VolumeReading volume)
        => L.UsedOfTotalFormat(Size(volume.Used), Size(volume.Total), Size(volume.Available));

    /// <summary>"682 GB free of 994 GB": the short form, for a row with little room beside the drive's name.</summary>
    public static string Free(VolumeReading volume)
        => L.FreeOfTotalFormat(Size(volume.Available), Size(volume.Total));

    /// <summary>A size in decimal units (1 GB is 1000³ bytes), whole numbers from GB up to 999 and one decimal under 10.</summary>
    public static string Size(ulong bytes)
    {
        string[] units = [L.UnitB, L.UnitKB, L.UnitMB, L.UnitGB, L.UnitTB, L.UnitPB];
        double value = bytes;
        var i = 0;
        while (value >= 999.5 && i < units.Length - 1)
        {
            value /= 1000;
            i++;
        }
        return i > 0 && value < 9.95 ? $"{value:0.0} {units[i]}" : $"{value:0} {units[i]}";
    }
}
