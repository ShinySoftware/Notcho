using System.Globalization;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

public class DriveFilterTests
{
    const ulong GB = 1_000_000_000;

    static VolumeReading Mac(string mount, string name, ulong total, ulong available, bool browsable, VolumeKind kind = VolumeKind.Internal)
        => new(mount, name, "APFS", "", kind, browsable, true, total, available);

    static VolumeReading Linux(string device, string mount, string format, ulong total = 100 * GB, ulong available = 40 * GB)
        => new(mount, Path.GetFileName(mount), format, device, DriveFilter.LinuxKind(mount, format), true, true, total, available);

    [Fact]
    public void Mac_KeepsTheStartupDiskAndWhatFinderShows()
    {
        // As this Mac reported them, plus an external drive, a disk image and a share.
        var volumes = new[]
        {
            Mac("/", "Macintosh HD", 1995 * GB, 1162 * GB, true),
            Mac("/System/Volumes/VM", "VM", 1995 * GB, 1141 * GB, false),
            Mac("/System/Volumes/Preboot", "Preboot", 1995 * GB, 1141 * GB, false),
            Mac("/System/Volumes/Update", "Update", 1995 * GB, 1141 * GB, false),
            Mac("/System/Volumes/xarts", "xART", GB / 2, GB / 2, false),
            Mac("/System/Volumes/Data", "Data", 1995 * GB, 1141 * GB, false),
            Mac("/System/Volumes/Data/home", "home", 0, 0, false, VolumeKind.Network),
            Mac("/Volumes/Recovery", "Recovery", 1995 * GB, 1141 * GB, false),
            Mac("/private/var/run/com.apple.security.cryptexd/mnt/com.apple.iPhoneOS.SimulatorRuntime", "iOS Simulator", 19 * GB, GB / 2, false, VolumeKind.External),
            Mac("/Users/me/Library/Developer/CoreDevice/DeviceFS", "Devices", 1099 * GB, 1099 * GB, false, VolumeKind.External),
            Mac("/Volumes/Backup", "Backup", 4000 * GB, 1000 * GB, true, VolumeKind.External),
            Mac("/Volumes/Share", "Share", 8000 * GB, 2000 * GB, true, VolumeKind.Network),
            Mac("/Volumes/Installer", "Installer", GB / 4, 0, true, VolumeKind.External)
        };

        var drives = DriveFilter.Mac(volumes);

        Assert.Equal(["/", "/Volumes/Backup", "/Volumes/Installer", "/Volumes/Share"], drives.Select(d => d.Mount));
    }

    [Fact]
    public void Mac_StartupDiskCountsEvenIfNotMarkedBrowsable()
    {
        var drives = DriveFilter.Mac([Mac("/", "Macintosh HD", 500 * GB, 100 * GB, false)]);
        Assert.Single(drives);
    }

    [Fact]
    public void Mac_LeavesOutEmptyAndUnreadyVolumes()
    {
        var drives = DriveFilter.Mac(
        [
            Mac("/", "Macintosh HD", 500 * GB, 100 * GB, true),
            Mac("/Volumes/Empty", "Empty", 0, 0, true, VolumeKind.External),
            new VolumeReading("/Volumes/Card", "Card", "ExFAT", "", VolumeKind.External, true, false, 64 * GB, 10 * GB)
        ]);
        Assert.Equal(["/"], drives.Select(d => d.Mount));
    }

    [Fact]
    public void Windows_KeepsFixedAndRemovableDrivesWithMedia()
    {
        VolumeReading Drive(string letter, VolumeKind kind, bool ready = true, ulong total = 500 * GB)
            => new($"{letter}:\\", letter, "NTFS", $"{letter}:\\", kind, true, ready, ready ? total : 0, ready ? total / 2 : 0);

        var drives = DriveFilter.Windows(
        [
            Drive("D", VolumeKind.External),
            Drive("C", VolumeKind.Internal),
            Drive("E", VolumeKind.Other),
            Drive("F", VolumeKind.External, ready: false),
            Drive("Z", VolumeKind.Network),
            Drive("R", VolumeKind.Internal, total: 0)
        ]);

        Assert.Equal(["C:\\", "D:\\"], drives.Select(d => d.Mount));
    }

    [Fact]
    public void Linux_KeepsRealFileSystemsOnly()
    {
        var volumes = new[]
        {
            Linux("/dev/nvme0n1p2", "/", "ext4"),
            Linux("/dev/nvme0n1p1", "/boot/efi", "vfat", GB / 2, GB / 4),
            Linux("/dev/nvme0n1p3", "/boot", "ext4", 2 * GB, GB),
            Linux("tmpfs", "/run", "tmpfs"),
            Linux("tmpfs", "/dev/shm", "tmpfs"),
            Linux("tmpfs", "/tmp", "tmpfs"),
            Linux("udev", "/dev", "devtmpfs"),
            Linux("proc", "/proc", "proc"),
            Linux("sysfs", "/sys", "sysfs"),
            Linux("cgroup2", "/sys/fs/cgroup", "cgroup2"),
            Linux("/dev/loop3", "/snap/firefox/1234", "squashfs", 300_000_000, 0),
            Linux("/dev/loop4", "/snap/core22/1380", "squashfs", 80_000_000, 0),
            Linux("overlay", "/var/lib/docker/overlay2/abc/merged", "overlay"),
            Linux("/dev/sda1", "/media/me/USB STICK", "vfat", 32 * GB, 20 * GB),
            Linux("/dev/sdb1", "/run/media/me/Photos", "exfat", 1000 * GB, 300 * GB),
            Linux("/dev/sr0", "/media/me/CDROM", "iso9660", GB / 2, 0),
            Linux("nas:/export/media", "/mnt/nas", "nfs4", 8000 * GB, 2000 * GB),
            Linux("/dev/zram0", "/zram", "ext4"),
            Linux("portal", "/run/user/1000/doc", "fuse.portal")
        };

        var drives = DriveFilter.Linux(volumes);

        Assert.Equal(["/", "/media/me/USB STICK", "/run/media/me/Photos", "/mnt/nas"], drives.Select(d => d.Mount));
        Assert.Equal([VolumeKind.Internal, VolumeKind.External, VolumeKind.External, VolumeKind.Network], drives.Select(d => d.Kind));
    }

    [Fact]
    public void Linux_ShowsADiskMountedTwiceOnceAtItsShortestMount()
    {
        // btrfs subvolumes: the same device at /, /home and /var/log.
        var drives = DriveFilter.Linux(
        [
            Linux("/dev/sda2", "/home", "btrfs"),
            Linux("/dev/sda2", "/", "btrfs"),
            Linux("/dev/sda2", "/var/log", "btrfs"),
            Linux("/dev/sdb1", "/data", "xfs")
        ]);

        Assert.Equal(["/", "/data"], drives.Select(d => d.Mount));
    }

    [Fact]
    public void Linux_ParsesMountsWithEscapes()
    {
        const string mounts =
            "/dev/nvme0n1p2 / ext4 rw,relatime 0 0\n" +
            "tmpfs /run tmpfs rw,nosuid,nodev 0 0\n" +
            "/dev/sda1 /media/me/My\\040Disk vfat rw 0 0\n" +
            "\n";

        var parsed = DriveFilter.ParseLinuxMounts(mounts);

        Assert.Equal(3, parsed.Count);
        Assert.Equal(("/dev/sda1", "/media/me/My Disk", "vfat"), parsed[2]);
        Assert.True(DriveFilter.IsLinuxCandidate("/dev/sda1", "/media/me/My Disk", "vfat"));
        Assert.False(DriveFilter.IsLinuxCandidate("tmpfs", "/run", "tmpfs"));
        Assert.False(DriveFilter.IsLinuxCandidate("/dev/nvme0n1p1", "/boot/efi", "vfat"));
        Assert.True(DriveFilter.IsLinuxCandidate("server:/share", "/mnt/share", "nfs"));
    }

    [Fact]
    public void Describe_SaysUsedOfTotalAndFree()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            var drive = new VolumeReading("/", "Macintosh HD", "APFS", "", VolumeKind.Internal, true, true, 994 * GB, 682 * GB);
            Assert.Equal("312 GB of 994 GB used, 682 GB free", DriveFilter.Describe(drive));
            Assert.Equal(312d / 994, drive.UsedFraction, 6);
            Assert.Equal("682 GB free of 994 GB", DriveFilter.Free(drive));

            Assert.Equal("2.0 TB", DriveFilter.Size(1995 * GB));
            Assert.Equal("500 MB", DriveFilter.Size(500_000_000));
            Assert.Equal("0 B", DriveFilter.Size(0));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
