using System.Buffers.Binary;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// Which processors a Mac executable runs on, read from the first bytes of its file: a universal (fat) header lists each
/// slice's processor, a thin one names its own. Plain byte work, so it's tested against fixtures and the Mac's head reads
/// only a page of each app's executable to fill in the Apps list's Intel-only filter.
/// </summary>
public static class MachOHeader
{
    const uint FatMagic = 0xCAFEBABE;
    const uint FatMagic64 = 0xCAFEBABF;
    const uint Magic32 = 0xFEEDFACE;
    const uint Magic64 = 0xFEEDFACF;
    const uint Cigam32 = 0xCEFAEDFE;
    const uint Cigam64 = 0xCFFAEDFE;

    const int CpuArchAbi64 = 0x01000000;
    const int CpuTypeX86 = 7;
    const int CpuTypeArm = 12;

    /// <summary>
    /// More slices than this isn't a universal binary: a Java class file starts with the same four bytes, followed by its
    /// version where the slice count would be.
    /// </summary>
    const uint MostSlices = 16;

    /// <summary>How many bytes <see cref="Read(ReadOnlySpan{byte})"/> needs to see every slice of a universal binary.</summary>
    public const int BytesNeeded = 8 + (int)MostSlices * 32;

    /// <summary>Reads the start of the executable at <paramref name="path"/>; <see cref="AppArchitecture.Unknown"/> when it can't.</summary>
    public static AppArchitecture ReadFile(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            var buffer = new byte[BytesNeeded];
            var read = file.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            return Read(buffer.AsSpan(0, read));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return AppArchitecture.Unknown;
        }
    }

    /// <summary>Which processors the executable whose first bytes are <paramref name="bytes"/> runs on.</summary>
    public static AppArchitecture Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 8)
            return AppArchitecture.Unknown;
        var magic = BinaryPrimitives.ReadUInt32BigEndian(bytes);
        return magic switch
        {
            FatMagic => Fat(bytes, 20),
            FatMagic64 => Fat(bytes, 32),
            // A thin file's header is in the processor's own byte order: little-endian for both Intel and Apple silicon.
            Cigam32 or Cigam64 => Of([BinaryPrimitives.ReadInt32LittleEndian(bytes[4..])]),
            Magic32 or Magic64 => Of([BinaryPrimitives.ReadInt32BigEndian(bytes[4..])]),
            _ => AppArchitecture.Unknown
        };
    }

    /// <summary>A universal header, always big-endian: a count, then a record of <paramref name="size"/> bytes per slice, its processor first.</summary>
    static AppArchitecture Fat(ReadOnlySpan<byte> bytes, int size)
    {
        var count = BinaryPrimitives.ReadUInt32BigEndian(bytes[4..]);
        if (count == 0 || count > MostSlices || bytes.Length < 8 + count * size)
            return AppArchitecture.Unknown;
        var types = new List<int>((int)count);
        for (var i = 0; i < count; i++)
            types.Add(BinaryPrimitives.ReadInt32BigEndian(bytes.Slice(8 + i * size, 4)));
        return Of(types);
    }

    static AppArchitecture Of(IReadOnlyList<int> cpuTypes)
    {
        var arm = cpuTypes.Any(t => (t & ~CpuArchAbi64) == CpuTypeArm && (t & CpuArchAbi64) != 0);
        var intel = cpuTypes.Any(t => (t & ~CpuArchAbi64) == CpuTypeX86);
        return (arm, intel) switch
        {
            (true, true) => AppArchitecture.Universal,
            (true, false) => AppArchitecture.AppleSilicon,
            (false, true) => AppArchitecture.Intel,
            _ => AppArchitecture.Unknown
        };
    }
}
