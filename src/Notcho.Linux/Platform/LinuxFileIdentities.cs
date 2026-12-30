using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// A file's device, inode and hard link count through <c>statx</c>, never following a link. <c>struct statx</c> has the
/// same layout on every architecture (that's what it was made for), so it's read at fixed offsets. Clones (a reflink
/// copy on Btrfs or XFS) can't be told from copies this way, so they're counted as copies.
/// </summary>
[Singleton]
sealed unsafe partial class LinuxFileIdentities : IFileIdentities
{
    const int AtCurrentDirectory = -100;
    const int AtNoFollow = 0x100;
    const uint WantBasics = 0x7ff;
    const int StatxSize = 256;
    const int NlinkAt = 16;
    const int InoAt = 32;
    const int DevMajorAt = 136;
    const int DevMinorAt = 140;

    [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int statx(int directory, string path, int flags, uint mask, byte* buffer);

    public bool DetectsClones => false;

    public FileIdentity? Read(string path)
    {
        var buffer = stackalloc byte[StatxSize];
        try
        {
            if (statx(AtCurrentDirectory, path, AtNoFollow, WantBasics, buffer) != 0)
                return null;
        }
        catch (EntryPointNotFoundException)
        {
            // A C library older than glibc 2.28: no statx, so every file holds its own space.
            return null;
        }
        var reply = new ReadOnlySpan<byte>(buffer, StatxSize);
        var device = ((ulong)BinaryPrimitives.ReadUInt32LittleEndian(reply[DevMajorAt..]) << 32) | BinaryPrimitives.ReadUInt32LittleEndian(reply[DevMinorAt..]);
        return new FileIdentity(device, BinaryPrimitives.ReadUInt64LittleEndian(reply[InoAt..]), BinaryPrimitives.ReadUInt32LittleEndian(reply[NlinkAt..]));
    }
}
