using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Notcho.Platform;

/// <summary>
/// What a file takes on its disk, and who it is there: the space allocated to it (not its length, which a sparse, compressed
/// or cloned file overstates and a file only in the cloud has none of), the disk it's on, its number on that disk and how
/// many names it has. A file with more than one name (a hard link) is the same space each time, so it's counted once by
/// <see cref="Device"/> and <see cref="Id"/>.
/// </summary>
/// <param name="Allocated">The bytes allocated to it on its disk.</param>
/// <param name="Device">The disk it's on: a Unix device number, Windows' volume serial number.</param>
/// <param name="Id">Its number on that disk: a Unix inode, Windows' file index; 0 where it wasn't read.</param>
/// <param name="Links">How many names it has; 1 where that wasn't read.</param>
public readonly record struct FileMeasure(long Allocated, ulong Device, ulong Id, uint Links);

/// <summary>
/// Reads <see cref="FileMeasure"/> for a path, the same call on every head: <c>lstat</c> on a Mac and Linux (its
/// <c>st_blocks</c> times 512, which is APFS's allocated size, and its device and inode), and on Windows
/// <c>GetCompressedFileSizeW</c> (what a compressed or sparse file really takes) with the file's volume and index from
/// <c>GetFileInformationByHandle</c>. Never follows a link: <c>lstat</c> reads the link itself, and Windows opens a reparse
/// point as itself. Null where it can't be read (gone, not allowed, a system without the call), so the caller falls back
/// to the length it has.
/// </summary>
/// <remarks>
/// .NET has no allocated size of its own, so this is plain <see cref="LibraryImportAttribute"/> calls with the system's
/// own structure read at fixed offsets: Darwin's 64-bit-inode <c>struct stat</c>, and Linux's for x64 and arm64, which
/// differ. Safe to call from many threads at once.
/// </remarks>
public static partial class FileAllocation
{
    /// <summary>Large enough for every <c>struct stat</c> read here (Darwin's and x64 Linux's are 144 bytes, arm64 Linux's 128).</summary>
    const int StatBuffer = 256;

    /// <summary>Set once a call isn't there (an old C library), so it isn't tried for every file of a scan.</summary>
    static volatile bool unavailable;

    /// <summary>The measure of <paramref name="path"/>, or null where it can't be read.</summary>
    public static FileMeasure? Read(string path)
    {
        if (unavailable)
            return null;
        try
        {
            if (OperatingSystem.IsWindows())
                return ReadWindows(path);
            if (OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst())
                return ReadDarwin(path);
            if (OperatingSystem.IsLinux())
                return ReadLinux(path);
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            unavailable = true;
        }
        return null;
    }

    static unsafe FileMeasure? ReadDarwin(string path)
    {
        var buffer = stackalloc byte[StatBuffer];
        // Intel Macs keep the 32-bit-inode lstat under the plain name; Apple silicon has only the 64-bit one.
        var result = RuntimeInformation.ProcessArchitecture == Architecture.X64 ? DarwinLstatInode64(path, buffer) : DarwinLstat(path, buffer);
        if (result != 0)
            return null;
        var stat = new ReadOnlySpan<byte>(buffer, StatBuffer);
        // struct stat (64-bit inodes): dev_t st_dev @0 (int32), mode_t st_mode @4, nlink_t st_nlink @6 (uint16),
        // ino_t st_ino @8, ... off_t st_size @96, blkcnt_t st_blocks @104.
        var device = (ulong)(uint)BinaryPrimitives.ReadInt32LittleEndian(stat);
        var links = BinaryPrimitives.ReadUInt16LittleEndian(stat[6..]);
        var inode = BinaryPrimitives.ReadUInt64LittleEndian(stat[8..]);
        var blocks = BinaryPrimitives.ReadInt64LittleEndian(stat[104..]);
        return new FileMeasure(blocks * 512, device, inode, links);
    }

    static unsafe FileMeasure? ReadLinux(string path)
    {
        var buffer = stackalloc byte[StatBuffer];
        if (LinuxLstat(path, buffer) != 0)
            return null;
        var stat = new ReadOnlySpan<byte>(buffer, StatBuffer);
        var device = BinaryPrimitives.ReadUInt64LittleEndian(stat);
        var inode = BinaryPrimitives.ReadUInt64LittleEndian(stat[8..]);
        // x64: st_nlink @16 (uint64), st_blocks @64. arm64 (the generic layout): st_mode @16, st_nlink @20 (uint32), st_blocks @64.
        var links = RuntimeInformation.ProcessArchitecture == Architecture.X64
            ? (uint)Math.Min(BinaryPrimitives.ReadUInt64LittleEndian(stat[16..]), UInt32.MaxValue)
            : BinaryPrimitives.ReadUInt32LittleEndian(stat[20..]);
        var blocks = BinaryPrimitives.ReadInt64LittleEndian(stat[64..]);
        return new FileMeasure(blocks * 512, device, inode, links);
    }

    static FileMeasure? ReadWindows(string path)
    {
        var low = GetCompressedFileSize(path, out var high);
        if (low == UInt32.MaxValue && Marshal.GetLastPInvokeError() != 0)
            return null;
        var allocated = ((long)high << 32) | low;

        // Its volume and index, for a file with more than one name: opened for its attributes only, as itself if it's a link.
        var handle = CreateFile(path, FileReadAttributes, ShareAll, 0, OpenExisting, BackupSemantics | OpenReparsePoint, 0);
        if (handle == -1)
            return new FileMeasure(allocated, 0, 0, 1);
        try
        {
            return GetFileInformationByHandle(handle, out var info)
                ? new FileMeasure(allocated, info.VolumeSerialNumber, ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow, Math.Max(1, info.NumberOfLinks))
                : new FileMeasure(allocated, 0, 0, 1);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [LibraryImport("libc", EntryPoint = "lstat", StringMarshalling = StringMarshalling.Utf8)]
    private static unsafe partial int DarwinLstat(string path, byte* buffer);

    [LibraryImport("libc", EntryPoint = "lstat$INODE64", StringMarshalling = StringMarshalling.Utf8)]
    private static unsafe partial int DarwinLstatInode64(string path, byte* buffer);

    [LibraryImport("libc", EntryPoint = "lstat", StringMarshalling = StringMarshalling.Utf8)]
    private static unsafe partial int LinuxLstat(string path, byte* buffer);

    const uint FileReadAttributes = 0x80;
    const uint ShareAll = 0x1 | 0x2 | 0x4;
    const uint OpenExisting = 3;
    const uint BackupSemantics = 0x02000000;
    const uint OpenReparsePoint = 0x00200000;

    /// <summary>BY_HANDLE_FILE_INFORMATION, its FILETIMEs read as one number each: packed to 4, as two DWORDs are.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public ulong CreationTime;
        public ulong LastAccessTime;
        public ulong LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetCompressedFileSizeW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial uint GetCompressedFileSize(string path, out uint high);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint CreateFile(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandle(nint handle, out ByHandleFileInformation info);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);
}
