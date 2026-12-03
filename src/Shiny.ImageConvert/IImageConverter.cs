namespace Shiny.ImageConvert;

public interface IImageConverter
{
    /// <summary>
    /// True when this platform can write the format.
    /// </summary>
    bool CanEncode(ImageFormat format);

    /// <summary>
    /// True when this platform can read the format.
    /// </summary>
    bool CanDecode(ImageFormat format);

    /// <summary>
    /// Reads the format and dimensions without decoding the pixels.
    /// </summary>
    Task<ImageInfo> GetInfoAsync(Stream input, CancellationToken cancellationToken = default);

    /// <summary>
    /// Decodes <paramref name="input"/>, applies orientation and resizing, and encodes it to <paramref name="output"/>.
    /// </summary>
    /// <returns>Information about the image that was written</returns>
    Task<ImageInfo> ConvertAsync(Stream input, Stream output, ImageConvertOptions options, CancellationToken cancellationToken = default);


    /// <summary>
    /// True when <see cref="WriteMetadataAsync"/> / <see cref="StripMetadataAsync"/> support the format on this platform.
    /// </summary>
    bool CanWriteMetadata(ImageFormat format);

    /// <summary>
    /// Reads EXIF, GPS, XMP, IPTC and format specific metadata.
    /// </summary>
    Task<ImageMetadata> GetMetadataAsync(Stream input, CancellationToken cancellationToken = default);

    /// <summary>
    /// Copies <paramref name="input"/> to <paramref name="output"/> with updated metadata. The pixels are not re-encoded.
    /// Null properties keep their existing value, empty strings remove the tag.
    /// </summary>
    Task WriteMetadataAsync(Stream input, Stream output, ImageMetadata metadata, CancellationToken cancellationToken = default);

    /// <summary>
    /// Copies <paramref name="input"/> to <paramref name="output"/> with all EXIF/GPS metadata removed. The pixels are not re-encoded.
    /// JPEG / PNG / WebP also lose XMP, IPTC and comments, and keep their orientation (the pixels aren't rotated) and
    /// colour profile.
    /// </summary>
    Task StripMetadataAsync(Stream input, Stream output, CancellationToken cancellationToken = default);
}
