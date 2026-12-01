namespace Shiny.ImageConvert;

/// <summary>
/// What happens to the source EXIF/GPS metadata during <see cref="IImageConverter.ConvertAsync"/>.
/// </summary>
public enum MetadataMode
{
    /// <summary>
    /// Copy EXIF (camera, date, GPS...) to the output when the output format can hold it (JPEG, PNG, WebP, HEIC on Apple).
    /// </summary>
    Preserve,

    /// <summary>
    /// Copy EXIF but remove the GPS location - useful before sharing or uploading.
    /// </summary>
    PreserveExceptLocation,

    /// <summary>
    /// Write no metadata at all.
    /// </summary>
    Strip
}
