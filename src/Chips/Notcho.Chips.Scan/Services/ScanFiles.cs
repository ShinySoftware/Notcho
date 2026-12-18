namespace Notcho.Services;

/// <summary>
/// What a phone's upload is, and the names scans are kept under. Pure, so it's tested: the phone sends whatever it likes,
/// so a file is a picture only if its first bytes say so, never by the name the phone gave it.
/// </summary>
public static class ScanFiles
{
    /// <summary>How many of a file's first bytes <see cref="ExtensionOf"/> needs.</summary>
    public const int HeaderLength = 16;

    /// <summary>
    /// The extension of the picture <paramref name="header"/> starts (JPEG, PNG, HEIC or WebP, which a phone's camera
    /// makes and the text recognisers read), or null for anything else.
    /// </summary>
    public static string? ExtensionOf(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
            return ".jpg";
        if (header.Length >= 8 && header[..8].SequenceEqual((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
            return ".png";
        if (header.Length >= 12 && header[..4].SequenceEqual("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8))
            return ".webp";
        if (header.Length >= 12 && header[4..8].SequenceEqual("ftyp"u8) && IsHeif(header[8..12]))
            return ".heic";
        return null;
    }

    /// <summary>The brands of HEIF pictures (an iPhone's photos), never a movie's.</summary>
    static bool IsHeif(ReadOnlySpan<byte> brand)
        => brand.SequenceEqual("heic"u8) || brand.SequenceEqual("heix"u8) || brand.SequenceEqual("mif1"u8) || brand.SequenceEqual("heim"u8) || brand.SequenceEqual("heis"u8);

    /// <summary>The picture at <paramref name="path"/>'s extension, or null when it isn't one (or can't be read).</summary>
    public static string? ExtensionOf(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            Span<byte> header = stackalloc byte[HeaderLength];
            var read = file.ReadAtLeast(header, HeaderLength, throwOnEndOfStream: false);
            return ExtensionOf(header[..read]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Where a scan taken at <paramref name="at"/> is kept in <paramref name="folder"/>: "Scan" and the time, as the
    /// Mirror names its photos, with a number after it when two come in the same second. The text read from it goes
    /// beside it under the same name, so a name is taken while any file has it, whatever its kind.
    /// </summary>
    public static string PathFor(string folder, DateTime at, string extension)
    {
        var name = $"Scan {at:yyyy-MM-dd HH.mm.ss}";
        var stem = name;
        var count = 1;
        while (Directory.EnumerateFiles(folder, stem + ".*").Any())
        {
            count++;
            stem = $"{name} {count}";
        }
        return Path.Combine(folder, stem + extension);
    }
}
