namespace Shiny.ImageConvert;

/// <summary>
/// Common image metadata. When writing, a null property leaves the existing value in the file untouched and an
/// empty string removes it.
/// </summary>
public record ImageMetadata
{
    /// <summary>EXIF ImageDescription</summary>
    public string? Description { get; init; }
    public string? Artist { get; init; }
    public string? Copyright { get; init; }

    /// <summary>Camera manufacturer</summary>
    public string? Make { get; init; }

    /// <summary>Camera model</summary>
    public string? Model { get; init; }
    public string? Software { get; init; }

    /// <summary>EXIF DateTimeOriginal - when the photo was taken (camera local time)</summary>
    public DateTime? DateTaken { get; init; }

    /// <summary>EXIF orientation 1-8 (1 = upright)</summary>
    public int? Orientation { get; init; }

    public double? Latitude { get; init; }
    public double? Longitude { get; init; }

    /// <summary>Metres above (positive) or below (negative) sea level</summary>
    public double? Altitude { get; init; }

    // camera settings - read only, carried across conversions with the rest of the EXIF block

    public string? LensModel { get; init; }

    /// <summary>Exposure time in seconds</summary>
    public double? ExposureTime { get; init; }
    public double? FNumber { get; init; }
    public int? Iso { get; init; }

    /// <summary>Focal length in millimetres</summary>
    public double? FocalLength { get; init; }

    /// <summary>
    /// Write only: remove the GPS location from the file.
    /// </summary>
    public bool RemoveLocation { get; init; }

    /// <summary>
    /// Every tag found in the file keyed as "Directory/Tag" (e.g. "Exif IFD0/Make") with a human readable value.
    /// Read only - ignored when writing.
    /// </summary>
    public IReadOnlyDictionary<string, string> Tags { get; init; } = new Dictionary<string, string>();


    public bool HasLocation => this.Latitude != null && this.Longitude != null;
}
