namespace Shiny.ImageConvert;

public enum ImageFormat
{
    Jpeg,
    Png,
    Webp,
    Gif,
    Bmp,
    Ico,
    Heic,
    Avif
}


public static class ImageFormatExtensions
{
    /// <summary>
    /// The usual file extension for the format, including the leading dot.
    /// </summary>
    public static string GetFileExtension(this ImageFormat format) => format switch
    {
        ImageFormat.Jpeg => ".jpg",
        ImageFormat.Png => ".png",
        ImageFormat.Webp => ".webp",
        ImageFormat.Gif => ".gif",
        ImageFormat.Bmp => ".bmp",
        ImageFormat.Ico => ".ico",
        ImageFormat.Heic => ".heic",
        ImageFormat.Avif => ".avif",
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };


    public static string GetMimeType(this ImageFormat format) => format switch
    {
        ImageFormat.Jpeg => "image/jpeg",
        ImageFormat.Png => "image/png",
        ImageFormat.Webp => "image/webp",
        ImageFormat.Gif => "image/gif",
        ImageFormat.Bmp => "image/bmp",
        ImageFormat.Ico => "image/x-icon",
        ImageFormat.Heic => "image/heic",
        ImageFormat.Avif => "image/avif",
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };


    /// <summary>
    /// True when the format discards detail and honours <see cref="ImageConvertOptions.Quality"/>.
    /// </summary>
    public static bool IsLossy(this ImageFormat format)
        => format is ImageFormat.Jpeg or ImageFormat.Webp or ImageFormat.Heic or ImageFormat.Avif;


    /// <summary>
    /// True when the format can store an alpha channel.
    /// </summary>
    public static bool SupportsTransparency(this ImageFormat format)
        => format is not (ImageFormat.Jpeg or ImageFormat.Bmp);


    /// <summary>
    /// Resolves a format from a file name, path or extension (".jpg", "photo.jpeg", "png").
    /// </summary>
    public static bool TryParseFromPath(string pathOrExtension, out ImageFormat format)
    {
        var ext = Path.GetExtension(pathOrExtension);
        if (String.IsNullOrEmpty(ext))
            ext = pathOrExtension;

        ImageFormat? result = ext.TrimStart('.').ToLowerInvariant() switch
        {
            "jpg" or "jpeg" or "jpe" or "jfif" => ImageFormat.Jpeg,
            "png" => ImageFormat.Png,
            "webp" => ImageFormat.Webp,
            "gif" => ImageFormat.Gif,
            "bmp" or "dib" => ImageFormat.Bmp,
            "ico" => ImageFormat.Ico,
            "heic" or "heif" or "hif" => ImageFormat.Heic,
            "avif" => ImageFormat.Avif,
            _ => null
        };
        format = result ?? default;
        return result != null;
    }


    public static ImageFormat ParseFromPath(string pathOrExtension)
        => TryParseFromPath(pathOrExtension, out var format)
            ? format
            : throw new NotSupportedException($"'{pathOrExtension}' is not a recognised image format");
}
