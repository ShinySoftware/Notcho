namespace Shiny.ImageConvert;

public record ImageConvertOptions
{
    /// <summary>
    /// The output format. When null the source format is kept, or for file conversions the output file extension decides.
    /// </summary>
    public ImageFormat? Format { get; init; }

    /// <summary>
    /// Compression quality from 0 (smallest) to 100 (best). Only used by lossy formats (JPEG, WebP, HEIC, AVIF).
    /// </summary>
    public int Quality { get; init; } = 85;

    /// <summary>
    /// Encode WebP losslessly instead of using <see cref="Quality"/>.
    /// </summary>
    public bool Lossless { get; init; }

    /// <summary>
    /// Target width in pixels. Set only one of <see cref="Width"/> / <see cref="Height"/> to scale proportionally.
    /// </summary>
    public int? Width { get; init; }

    /// <summary>
    /// Target height in pixels. Set only one of <see cref="Width"/> / <see cref="Height"/> to scale proportionally.
    /// </summary>
    public int? Height { get; init; }

    public ResizeMode ResizeMode { get; init; } = ResizeMode.Max;

    /// <summary>
    /// Allow the image to be enlarged when it is smaller than the requested size. Off by default.
    /// </summary>
    public bool AllowUpscale { get; init; }

    /// <summary>
    /// Rotate/flip the pixels to match the EXIF orientation so the output displays upright everywhere.
    /// </summary>
    public bool AutoOrient { get; init; } = true;

    /// <summary>
    /// ARGB colour used to flatten transparency for formats without alpha (JPEG, BMP) and to fill <see cref="ResizeMode.Pad"/> borders.
    /// Defaults to opaque white.
    /// </summary>
    public uint BackgroundColor { get; init; } = 0xFFFFFFFF;


    /// <summary>
    /// What to do with the source EXIF/GPS metadata. Defaults to <see cref="MetadataMode.Preserve"/>.
    /// </summary>
    public MetadataMode Metadata { get; init; } = MetadataMode.Preserve;

    /// <summary>
    /// Values written on top of the preserved metadata (or on their own when <see cref="Metadata"/> is <see cref="MetadataMode.Strip"/>).
    /// </summary>
    public ImageMetadata? MetadataOverrides { get; init; }


    public static ImageConvertOptions Default { get; } = new();


    internal void Validate()
    {
        if (this.Quality is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(this.Quality), this.Quality, "Quality must be between 0 and 100");

        if (this.Width is <= 0)
            throw new ArgumentOutOfRangeException(nameof(this.Width), this.Width, "Width must be greater than 0");

        if (this.Height is <= 0)
            throw new ArgumentOutOfRangeException(nameof(this.Height), this.Height, "Height must be greater than 0");
    }
}
