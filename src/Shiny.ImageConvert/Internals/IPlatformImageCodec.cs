using SkiaSharp;

namespace Shiny.ImageConvert.Internals;

/// <summary>
/// Native OS codecs used for formats Skia can't handle (HEIC/AVIF decode, HEIC encode on Apple).
/// </summary>
interface IPlatformImageCodec
{
    bool CanDecode(ImageFormat format);
    bool CanEncode(ImageFormat format);

    /// <summary>
    /// Decodes to an upright (orientation already applied) bitmap.
    /// </summary>
    SKBitmap? Decode(byte[] data, ImageFormat format);

    /// <summary>
    /// The upright size, read from the header without decoding the pixels (or reading the whole file, for one on
    /// disk); null when it can't be told that way.
    /// </summary>
    (int Width, int Height, bool HasAlpha)? Measure(Stream input, ImageFormat format);

    /// <param name="metadata">Where to take metadata from, null to write none</param>
    void Encode(SKBitmap bitmap, ImageFormat format, int quality, PlatformMetadata? metadata, Stream output);

    bool CanWriteMetadata(ImageFormat format);

    /// <summary>
    /// Lossless metadata update. A null <paramref name="metadata"/> strips everything.
    /// </summary>
    void WriteMetadata(byte[] data, ImageFormat format, ImageMetadata? metadata, Stream output);
}


/// <param name="Source">The original encoded file to copy metadata from</param>
/// <param name="RemoveLocation">Drop GPS</param>
/// <param name="ResetOrientation">The pixels were rotated upright, so write orientation 1</param>
/// <param name="Overrides">Values written on top</param>
record PlatformMetadata(byte[]? Source, bool RemoveLocation, bool ResetOrientation, ImageMetadata? Overrides);
