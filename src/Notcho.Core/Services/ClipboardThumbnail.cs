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

    /// <summary>An image this many pixels or more is passed over: decoding it would take gigabytes.</summary>
    const long MaxPixels = 120_000_000;

    /// <summary>
    /// The image's size in pixels and a PNG of it shrunk to cover a card, or null when it can't be read.
    /// Slow for a big image: call it off the main thread.
    /// </summary>
    public static (int Width, int Height, byte[] Png)? Create(byte[] encoded)
    {
        try
        {
            using var data = SKData.CreateCopy(encoded);
            using var codec = SKCodec.Create(data);
            if (codec == null)
                return null;

            var width = codec.Info.Width;
            var height = codec.Info.Height;
            if (width <= 0 || height <= 0 || (long)width * height >= MaxPixels)
                return null;

            var scale = Math.Min(1.0, Math.Max((double)Width / width, (double)Height / height));
            scale = Math.Min(scale, (double)MaxSide / Math.Max(width, height));
            var target = new SKSizeI(Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));

            // Decoded no bigger than the thumbnail needs, where the format can do that as it decodes (JPEG, WebP),
            // so a big screenshot isn't held whole in memory; at full size where it can't, or would come out too small.
            var decoded = codec.GetScaledDimensions((float)scale);
            if (decoded.Width < target.Width || decoded.Height < target.Height)
                decoded = new SKSizeI(width, height);

            var alpha = codec.Info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul;
            using var full = new SKBitmap(new SKImageInfo(decoded.Width, decoded.Height, SKImageInfo.PlatformColorType, alpha));
            var result = codec.GetPixels(full.Info, full.GetPixels());
            if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
                return null;

            using var small = new SKBitmap(new SKImageInfo(target.Width, target.Height, SKImageInfo.PlatformColorType, alpha));
            using (var canvas = new SKCanvas(small))
            using (var image = SKImage.FromBitmap(full))
            {
                canvas.Clear(SKColors.Transparent);
                canvas.DrawImage(image, new SKRect(0, 0, target.Width, target.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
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
}
