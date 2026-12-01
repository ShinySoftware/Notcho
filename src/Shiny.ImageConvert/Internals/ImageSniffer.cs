using System.Text;

namespace Shiny.ImageConvert.Internals;

/// <summary>
/// Detects the encoded format from the leading bytes, independent of what the decoder supports.
/// </summary>
static class ImageSniffer
{
    public static ImageFormat? Detect(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
            return ImageFormat.Jpeg;

        if (header.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
            return ImageFormat.Png;

        if (header.StartsWith("GIF87a"u8) || header.StartsWith("GIF89a"u8))
            return ImageFormat.Gif;

        if (header.StartsWith("BM"u8))
            return ImageFormat.Bmp;

        if (header.Length >= 4 && header[0] == 0 && header[1] == 0 && header[2] == 1 && header[3] == 0)
            return ImageFormat.Ico;

        if (header.Length >= 12 && header.StartsWith("RIFF"u8) && header.Slice(8, 4).SequenceEqual("WEBP"u8))
            return ImageFormat.Webp;

        // ISO base media file: [size]['ftyp'][major brand][minor version][compatible brands...]
        if (header.Length >= 12 && header.Slice(4, 4).SequenceEqual("ftyp"u8))
        {
            var boxSize = (int)Math.Min(header.Length, (header[0] << 24) | (header[1] << 16) | (header[2] << 8) | header[3]);
            for (var i = 8; i + 4 <= boxSize; i += 4)
            {
                if (i == 12)
                    continue; // minor version, not a brand

                var brand = Encoding.ASCII.GetString(header.Slice(i, 4));
                switch (brand)
                {
                    case "avif":
                    case "avis":
                        return ImageFormat.Avif;

                    case "heic":
                    case "heix":
                    case "hevc":
                    case "hevx":
                    case "heim":
                    case "heis":
                    case "mif1":
                    case "msf1":
                        // mif1 is generic HEIF; keep scanning in case an avif brand follows
                        if (brand is "mif1" or "msf1" && HasBrand(header, boxSize, "avif"))
                            return ImageFormat.Avif;
                        return ImageFormat.Heic;
                }
            }
        }
        return null;
    }


    static bool HasBrand(ReadOnlySpan<byte> header, int boxSize, string brand)
    {
        var target = Encoding.ASCII.GetBytes(brand);
        for (var i = 16; i + 4 <= boxSize; i += 4)
        {
            if (header.Slice(i, 4).SequenceEqual(target))
                return true;
        }
        return false;
    }
}
