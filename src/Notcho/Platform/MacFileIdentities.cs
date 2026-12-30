using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Notcho.Platform;
using Shiny;

namespace Notcho.MacOS;

/// <summary>
/// A file's device, inode, hard link count, APFS clone id and how many files share that clone, in one
/// <c>getattrlist</c> call that never follows a link. Two files with the same clone id are full clones (every block
/// shared), as <c>cp -c</c> or Finder's Duplicate make them; once one is changed it's given a clone id of its own. A
/// volume that doesn't keep clone ids (HFS+, FAT, a network share) answers without them, and its files are told apart by
/// inode alone.
/// </summary>
/// <remarks>
/// The reply is a <c>u_int32_t</c> length, the <c>attribute_set_t</c> of what was returned (asked for with
/// <c>ATTR_CMN_RETURNED_ATTRS</c>), then each returned attribute in bit order, group by group (common, file, then the
/// extended common ones), each 4-byte aligned, as <c>sys/attr.h</c> and getattrlist(2) set out.
/// </remarks>
[Singleton]
sealed unsafe partial class MacFileIdentities : IFileIdentities
{
    const string LibSystem = "/usr/lib/libSystem.dylib";

    const ushort BitmapCount = 5;
    const uint CommonDevice = 0x00000002;
    const uint CommonFileId = 0x02000000;
    const uint CommonReturned = 0x80000000;
    const uint FileLinkCount = 0x00000001;
    const uint ExtendedCloneId = 0x00000100;
    const uint ExtendedCloneCount = 0x00001000;
    const uint NoFollow = 0x00000001;
    const uint CommonExtended = 0x00000020;
    const int BufferSize = 128;

    /// <summary>The attributes asked for: <c>struct attrlist</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct AttrList
    {
        public ushort BitmapCount;
        public ushort Reserved;
        public uint Common;
        public uint Volume;
        public uint Directory;
        public uint File;
        public uint Extended;
    }

    [LibraryImport(LibSystem, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int getattrlist(string path, AttrList* list, byte* buffer, nuint size, uint options);

    public bool DetectsClones => true;

    public FileIdentity? Read(string path)
    {
        var list = new AttrList
        {
            BitmapCount = BitmapCount,
            Common = CommonReturned | CommonDevice | CommonFileId,
            File = FileLinkCount,
            Extended = ExtendedCloneId | ExtendedCloneCount
        };
        var buffer = stackalloc byte[BufferSize];
        if (getattrlist(path, &list, buffer, BufferSize, NoFollow | CommonExtended) != 0)
            return null;
        return Parse(new ReadOnlySpan<byte>(buffer, BufferSize));
    }

    /// <summary>Reads the reply: only what the volume returned is there, in order, so each is read only if it came.</summary>
    static FileIdentity? Parse(ReadOnlySpan<byte> reply)
    {
        var common = BinaryPrimitives.ReadUInt32LittleEndian(reply[4..]);
        var file = BinaryPrimitives.ReadUInt32LittleEndian(reply[16..]);
        var extended = BinaryPrimitives.ReadUInt32LittleEndian(reply[20..]);
        if ((common & CommonDevice) == 0 || (common & CommonFileId) == 0)
            return null;
        var at = 24;
        var device = BinaryPrimitives.ReadUInt32LittleEndian(reply[at..]);
        at += 4;
        var node = BinaryPrimitives.ReadUInt64LittleEndian(reply[at..]);
        at += 8;
        uint links = 0;
        if ((file & FileLinkCount) != 0)
        {
            links = BinaryPrimitives.ReadUInt32LittleEndian(reply[at..]);
            at += 4;
        }
        ulong stream = 0;
        if ((extended & ExtendedCloneId) != 0)
        {
            stream = BinaryPrimitives.ReadUInt64LittleEndian(reply[at..]);
            at += 8;
        }
        var shares = (extended & ExtendedCloneCount) != 0 ? BinaryPrimitives.ReadUInt32LittleEndian(reply[at..]) : 0;
        return new FileIdentity(device, node, links, stream, shares);
    }
}
