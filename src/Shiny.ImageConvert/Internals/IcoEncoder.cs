using System.Buffers.Binary;
using SkiaSharp;

namespace Shiny.ImageConvert.Internals;

/// <summary>
/// Writes a single-image .ico with a PNG payload (supported by every OS since Windows Vista).
/// </summary>
static class IcoEncoder
{
    public static void Encode(SKPixmap pixmap, Stream output)
    {
        if (pixmap.Width > 256 || pixmap.Height > 256)
            throw new NotSupportedException("ICO images cannot be larger than 256x256 - set Width/Height to resize");

        using var png = pixmap.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("Failed to encode ICO payload");

        Span<byte> header = stackalloc byte[22];
        BinaryPrimitives.WriteUInt16LittleEndian(header[0..], 0);     // reserved
        BinaryPrimitives.WriteUInt16LittleEndian(header[2..], 1);     // type: icon
        BinaryPrimitives.WriteUInt16LittleEndian(header[4..], 1);     // image count
        header[6] = (byte)(pixmap.Width == 256 ? 0 : pixmap.Width);   // 0 means 256
        header[7] = (byte)(pixmap.Height == 256 ? 0 : pixmap.Height);
        header[8] = 0;                                                // palette size
        header[9] = 0;                                                // reserved
        BinaryPrimitives.WriteUInt16LittleEndian(header[10..], 1);    // colour planes
        BinaryPrimitives.WriteUInt16LittleEndian(header[12..], 32);   // bits per pixel
        BinaryPrimitives.WriteUInt32LittleEndian(header[14..], (uint)png.Size);
        BinaryPrimitives.WriteUInt32LittleEndian(header[18..], 22);   // payload offset

        output.Write(header);
        png.SaveTo(output);
    }
}
