using System.Buffers.Binary;
using SkiaSharp;

namespace Shiny.ImageConvert.Internals;

/// <summary>
/// Writes an uncompressed 24-bit BMP. Skia has no BMP encoder.
/// </summary>
static class BmpEncoder
{
    public static void Encode(SKBitmap bitmap, Stream output)
    {
        using var bgr = bitmap.ColorType == SKColorType.Bgra8888 && bitmap.AlphaType == SKAlphaType.Opaque
            ? null
            : Convert(bitmap);

        var src = bgr ?? bitmap;
        var width = src.Width;
        var height = src.Height;
        var stride = (width * 3 + 3) & ~3;
        var imageSize = stride * height;

        Span<byte> header = stackalloc byte[54];
        header[0] = (byte)'B';
        header[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(header[2..], 54 + imageSize);
        BinaryPrimitives.WriteInt32LittleEndian(header[10..], 54);    // pixel data offset
        BinaryPrimitives.WriteInt32LittleEndian(header[14..], 40);    // BITMAPINFOHEADER
        BinaryPrimitives.WriteInt32LittleEndian(header[18..], width);
        BinaryPrimitives.WriteInt32LittleEndian(header[22..], height); // positive = bottom-up
        BinaryPrimitives.WriteInt16LittleEndian(header[26..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(header[28..], 24);
        BinaryPrimitives.WriteInt32LittleEndian(header[34..], imageSize);
        BinaryPrimitives.WriteInt32LittleEndian(header[38..], 2835);  // 72 DPI
        BinaryPrimitives.WriteInt32LittleEndian(header[42..], 2835);
        output.Write(header);

        var pixels = src.GetPixelSpan();
        var row = new byte[stride];
        for (var y = height - 1; y >= 0; y--)
        {
            var line = pixels.Slice(y * src.RowBytes, width * 4);
            for (var x = 0; x < width; x++)
            {
                row[x * 3] = line[x * 4];         // B
                row[x * 3 + 1] = line[x * 4 + 1]; // G
                row[x * 3 + 2] = line[x * 4 + 2]; // R
            }
            output.Write(row);
        }
    }


    static SKBitmap Convert(SKBitmap bitmap)
    {
        var info = new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var copy = new SKBitmap(info);
        if (!bitmap.CopyTo(copy, SKColorType.Bgra8888))
        {
            using var canvas = new SKCanvas(copy);
            canvas.DrawBitmap(bitmap, 0, 0, SKSamplingOptions.Default);
        }
        return copy;
    }
}
