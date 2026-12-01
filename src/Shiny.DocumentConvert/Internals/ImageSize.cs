using System.Buffers.Binary;

namespace Shiny.DocumentConvert.Internals;

/// <summary>
/// Pixel dimensions from PNG, JPEG, GIF and BMP headers - enough to lay images out without an imaging library.
/// </summary>
static class ImageSize
{
    public static (int Width, int Height)? Read(byte[] d)
    {
        if (d.Length >= 24 && d[0] == 0x89 && d[1] == 'P' && d[2] == 'N' && d[3] == 'G')
            return ((int)BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(16)), (int)BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(20)));

        if (d.Length >= 10 && d[0] == 'G' && d[1] == 'I' && d[2] == 'F')
            return (BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(6)), BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(8)));

        if (d.Length >= 26 && d[0] == 'B' && d[1] == 'M')
            return (BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(18)), Math.Abs(BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(22))));

        if (d.Length >= 4 && d[0] == 0xFF && d[1] == 0xD8)
        {
            var pos = 2;
            while (pos + 9 < d.Length)
            {
                if (d[pos] != 0xFF)
                {
                    pos++;
                    continue;
                }
                var marker = d[pos + 1];
                var length = (d[pos + 2] << 8) | d[pos + 3];
                // SOF0-SOF15 except DHT(C4), JPG(C8), DAC(CC)
                if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                    return ((d[pos + 7] << 8) | d[pos + 8], (d[pos + 5] << 8) | d[pos + 6]);

                pos += 2 + length;
            }
        }
        return null;
    }


    public static string? DetectContentType(byte[] d)
    {
        if (d.Length >= 4 && d[0] == 0x89 && d[1] == 'P')
            return "image/png";
        if (d.Length >= 3 && d[0] == 0xFF && d[1] == 0xD8)
            return "image/jpeg";
        if (d.Length >= 3 && d[0] == 'G' && d[1] == 'I' && d[2] == 'F')
            return "image/gif";
        if (d.Length >= 2 && d[0] == 'B' && d[1] == 'M')
            return "image/bmp";
        return null;
    }


    /// <summary>
    /// Display size in points: explicit size, else natural size at 96 DPI, scaled down to fit <paramref name="maxWidth"/>.
    /// </summary>
    public static (double Width, double Height) Fit(ImageBlock image, double maxWidth)
    {
        var natural = Read(image.Data);
        var aspect = natural is { } n && n.Width > 0 ? (double)n.Height / n.Width : 0.75;

        double w, h;
        if (image.Width != null && image.Height != null)
            (w, h) = (image.Width.Value, image.Height.Value);
        else if (image.Width != null)
            (w, h) = (image.Width.Value, image.Width.Value * aspect);
        else if (image.Height != null)
            (w, h) = (image.Height.Value / aspect, image.Height.Value);
        else if (natural is { } nat)
            (w, h) = (nat.Width * 0.75, nat.Height * 0.75);
        else
            (w, h) = (maxWidth / 2, maxWidth / 2 * aspect);

        if (w > maxWidth)
            (w, h) = (maxWidth, h * maxWidth / w);

        return (w, h);
    }
}
