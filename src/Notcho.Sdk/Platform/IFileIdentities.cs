namespace Notcho.Platform;

/// <summary>
/// Which stored data a file's name points at, as the file system knows it: two names with the same
/// <see cref="Device"/> and <see cref="Node"/> are hard links to one file, and two files with the same
/// <see cref="Stream"/> are clones sharing every block. The duplicate finder reads it so a copy that already shares its
/// space is never counted as space to free.
/// </summary>
/// <param name="Device">The volume the file is on: the device id on a Mac or Linux, the volume's serial number on Windows.</param>
/// <param name="Node">The file on that volume: its inode on a Mac or Linux, its file id on Windows.</param>
/// <param name="Links">How many names the file has on its volume (its hard links), or 0 where that couldn't be read.</param>
/// <param name="Stream">
/// The data the file's blocks belong to, the same for every full clone of it (APFS's clone id), or 0 where the head can't
/// tell clones apart.
/// </param>
/// <param name="StreamShares">How many files (inodes, not names) share <see cref="Stream"/>, or 0 where that's unknown.</param>
public readonly record struct FileIdentity(ulong Device, ulong Node, uint Links, ulong Stream = 0, uint StreamShares = 0);

/// <summary>
/// Reads a file's <see cref="FileIdentity"/> without following a link: a head that can do it registers one (macOS through
/// <c>getattrlist</c>, Windows through the file's handle, Linux through <c>statx</c>). Without one, every file is taken
/// to hold its own space.
/// </summary>
public interface IFileIdentities
{
    /// <summary>
    /// Whether this head can tell a clone from a copy (<see cref="FileIdentity.Stream"/>). Where it can't, clones are
    /// counted as copies, and the duplicate finder says so.
    /// </summary>
    bool DetectsClones { get; }

    /// <summary>The file's identity, or null where it couldn't be read (gone, not allowed, not a file).</summary>
    FileIdentity? Read(string path);
}
