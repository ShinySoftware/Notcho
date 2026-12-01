namespace Shiny.MovieConvert;

/// <summary>
/// Movie tags. When writing, a null property leaves the existing value untouched and an empty string removes it.
/// </summary>
public record MovieMetadata
{
    public string? Title { get; init; }
    public string? Artist { get; init; }
    public string? Album { get; init; }
    public string? Comment { get; init; }
    public string? Description { get; init; }
    public string? Copyright { get; init; }
    public string? Genre { get; init; }

    /// <summary>Recording device manufacturer (Apple QuickTime make)</summary>
    public string? Make { get; init; }

    /// <summary>Recording device model (Apple QuickTime model)</summary>
    public string? Model { get; init; }

    /// <summary>Encoding software</summary>
    public string? Encoder { get; init; }

    /// <summary>When the movie was recorded</summary>
    public DateTimeOffset? CreationDate { get; init; }

    public double? Latitude { get; init; }
    public double? Longitude { get; init; }

    /// <summary>Metres above sea level</summary>
    public double? Altitude { get; init; }

    /// <summary>Write only: remove the location.</summary>
    public bool RemoveLocation { get; init; }

    /// <summary>
    /// Every tag found, keyed by its container specific name (e.g. "©nam", "com.apple.quicktime.make", "title").
    /// Read only - ignored when writing.
    /// </summary>
    public IReadOnlyDictionary<string, string> Tags { get; init; } = new Dictionary<string, string>();


    public bool HasLocation => this.Latitude != null && this.Longitude != null;


    /// <summary>
    /// Copies the non-null values of <paramref name="update"/> over this instance.
    /// </summary>
    public MovieMetadata Merge(MovieMetadata? update)
    {
        if (update == null)
            return this;

        var result = this with
        {
            Title = Pick(update.Title, this.Title),
            Artist = Pick(update.Artist, this.Artist),
            Album = Pick(update.Album, this.Album),
            Comment = Pick(update.Comment, this.Comment),
            Description = Pick(update.Description, this.Description),
            Copyright = Pick(update.Copyright, this.Copyright),
            Genre = Pick(update.Genre, this.Genre),
            Make = Pick(update.Make, this.Make),
            Model = Pick(update.Model, this.Model),
            Encoder = Pick(update.Encoder, this.Encoder),
            CreationDate = update.CreationDate ?? this.CreationDate,
            Latitude = update.Latitude ?? this.Latitude,
            Longitude = update.Longitude ?? this.Longitude,
            Altitude = update.Altitude ?? this.Altitude,
            RemoveLocation = false
        };
        if (update.RemoveLocation)
            result = result with { Latitude = null, Longitude = null, Altitude = null };

        return result;
    }


    static string? Pick(string? update, string? existing) => update == null
        ? existing
        : update.Length == 0 ? null : update;
}
