using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// A file's volume serial number, file id and hard link count from its handle (<c>GetFileInformationByHandle</c>), the
/// file opened for nothing but its attributes and shared every way, so it's never held from anyone. A link or junction
/// is never followed: the scan passes them over before asking. ReFS's block clones can't be told from copies this way,
/// so they're counted as copies.
/// </summary>
[Singleton]
sealed partial class WindowsFileIdentities : IFileIdentities
{
    const uint ReadAttributes = 0x80;
    const uint ShareAll = 0x1 | 0x2 | 0x4;
    const uint OpenExisting = 3;
    /// <summary>FILE_FLAG_OPEN_REPARSE_POINT and FILE_FLAG_BACKUP_SEMANTICS: the link itself, and a folder could be opened too.</summary>
    const uint OpenFlags = 0x00200000 | 0x02000000;

    /// <summary>BY_HANDLE_FILE_INFORMATION: its FILETIMEs are two DWORDs, so packed to 4 (52 bytes), not aligned to 8.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct FileInformation
    {
        public uint Attributes;
        public long Created;
        public long Accessed;
        public long Written;
        public uint VolumeSerialNumber;
        public uint SizeHigh;
        public uint SizeLow;
        public uint Links;
        public uint IndexHigh;
        public uint IndexLow;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation information);

    public bool DetectsClones => false;

    public FileIdentity? Read(string path)
    {
        using var handle = CreateFile(path, ReadAttributes, ShareAll, 0, OpenExisting, OpenFlags, 0);
        if (handle.IsInvalid || !GetFileInformationByHandle(handle, out var info))
            return null;
        return new FileIdentity(info.VolumeSerialNumber, ((ulong)info.IndexHigh << 32) | info.IndexLow, info.Links);
    }
}
