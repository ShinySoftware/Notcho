using SkiaSharp;

namespace Notcho.Services;

/// <summary>A copied image's size, and a small copy of it for its card, made once when it's copied.</summary>
public static class ClipboardThumbnail
{
    /// <summary>
    /// The thumbnail covers this many pixels at least, either way: a card's picture area at twice its
    /// size in points, for Retina screens.
    /// </summary>
    public const int Width = 320;
    public const int Height = 220;

    /// <summary>The longest side a thumbnail gets, so a long thin screenshot stays a small file.</summary>
    const int MaxSide = 1000;

    /// <summary>
    /// An image this many pixels or more is passed over: 50 megapixels is past an 8K screen's screenshot (33), and a
    /// format that can't be decoded a strip at a time takes four bytes a pixel, so this keeps that under 200 MB.
    /// </summary>
    const long MaxPixels = 50_000_000;

    /// <summary>How many of the thumbnail's rows each strip of a big image is decoded for, a strip at a time.</summary>
    const int RowsPerStrip = 16;

    /// <summary>
    /// The image's size in pixels and a PNG of it shrunk to cover a card, or null when it can't be read.
    /// Slow for a big image: call it off the main thread.
    /// </summary>
    /// <remarks>
    /// No ImageIO thumbnail here (it'd decode at the smaller size on a Mac): this library is plain net11.0 for every
    /// head. Instead it decodes at a smaller scale where the format can (JPEG, WebP), else a strip of rows at a time
    /// where it can (PNG, JPEG), drawing each strip down as it goes, and only else the whole image at once.
    /// </remarks>
    public static (int Width, int Height, byte[] Png)? Create(byte[] encoded)
    {
        try
        {
            // Read from the caller's array, not a native copy of it (SKData.CreateCopy): the codec owns the wrapper.
            using var codec = SKCodec.Create(new SKManagedStream(new MemoryStream(encoded, false), true));
            if (codec == null)
                return null;

            var width = codec.Info.Width;
            var height = codec.Info.Height;
            if (width <= 0 || height <= 0 || (long)width * height >= MaxPixels)
                return null;

            var scale = Math.Min(1.0, Math.Max((double)Width / width, (double)Height / height));
            scale = Math.Min(scale, (double)MaxSide / Math.Max(width, height));
            var target = new SKSizeI(Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
            var alpha = codec.Info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul;

            using var small = new SKBitmap(new SKImageInfo(target.Width, target.Height, SKImageInfo.PlatformColorType, alpha));
            using (var canvas = new SKCanvas(small))
            {
                canvas.Clear(SKColors.Transparent);
                var drawn = DrawScaled(codec, canvas, target, scale, alpha)
                    || DrawInStrips(codec, canvas, target, alpha)
                    || DrawWhole(codec, canvas, target, alpha);
                if (!drawn)
                    return null;
                canvas.Flush();
            }

            using var pixmap = small.PeekPixels();
            using var png = pixmap.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.AllFilters, 6));
            return png == null ? null : (width, height, png.ToArray());
        }
        catch (Exception)
        {
            return null;
        }
    }

    static readonly SKSamplingOptions Sampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    /// <summary>Decoded no bigger than the thumbnail needs, where the format can do that as it decodes (JPEG, WebP).</summary>
    static bool DrawScaled(SKCodec codec, SKCanvas canvas, SKSizeI target, double scale, SKAlphaType alpha)
    {
        var decoded = codec.GetScaledDimensions((float)scale);
        var smaller = decoded.Width < codec.Info.Width && decoded.Width >= target.Width && decoded.Height >= target.Height;
        return smaller && Draw(codec, canvas, target, new SKImageInfo(decoded.Width, decoded.Height, SKImageInfo.PlatformColorType, alpha));
    }

    /// <summary>
    /// A strip of rows at a time (PNG, JPEG), each drawn down to its share of the thumbnail's rows, so only a strip
    /// is ever held rather than the whole image (a 50-megapixel PNG would be 200 MB).
    /// </summary>
    static bool DrawInStrips(SKCodec codec, SKCanvas canvas, SKSizeI target, SKAlphaType alpha)
    {
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKImageInfo.PlatformColorType, alpha);
        if (codec.StartScanlineDecode(info) != SKCodecResult.Success || codec.ScanlineOrder != SKCodecScanlineOrder.TopDown)
            return false;

        var stripRows = Math.Max(1, (int)Math.Ceiling((double)info.Height * RowsPerStrip / target.Height));
        using var strip = new SKBitmap(new SKImageInfo(info.Width, stripRows, info.ColorType, alpha));
        var top = 0;
        while (top < info.Height)
        {
            var rows = Math.Min(stripRows, info.Height - top);
            var read = codec.GetScanlines(strip.GetPixels(), rows, strip.RowBytes);
            if (read <= 0)
                return top > 0;

            using (var image = SKImage.FromBitmap(strip))
            {
                var y0 = (float)top * target.Height / info.Height;
                var y1 = (float)(top + read) * target.Height / info.Height;
                canvas.DrawImage(image, new SKRect(0, 0, info.Width, read), new SKRect(0, y0, target.Width, y1), Sampling);
            }
            top += read;
        }
        return true;
    }

    /// <summary>At full size, where neither works (an interlaced PNG, a GIF, a BMP).</summary>
    static bool DrawWhole(SKCodec codec, SKCanvas canvas, SKSizeI target, SKAlphaType alpha)
        => Draw(codec, canvas, target, new SKImageInfo(codec.Info.Width, codec.Info.Height, SKImageInfo.PlatformColorType, alpha));

    static bool Draw(SKCodec codec, SKCanvas canvas, SKSizeI target, SKImageInfo info)
    {
        using var bitmap = new SKBitmap(info);
        var result = codec.GetPixels(info, bitmap.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
            return false;

        using var image = SKImage.FromBitmap(bitmap);
        canvas.DrawImage(image, new SKRect(0, 0, target.Width, target.Height), Sampling);
        return true;
    }
}
