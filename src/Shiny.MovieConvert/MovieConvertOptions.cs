namespace Shiny.MovieConvert;

public record MovieConvertOptions
{
    /// <summary>Output container. Null takes it from the output file extension.</summary>
    public VideoContainer? Container { get; init; }

    public VideoCodec VideoCodec { get; init; } = VideoCodec.Auto;

    /// <summary>
    /// Maximum output width. With only one of Width/Height set the other follows the aspect ratio; with both the video is
    /// fitted inside the box keeping its aspect ratio. Dimensions are rounded to even numbers as encoders require.
    /// </summary>
    public int? Width { get; init; }

    /// <summary>Maximum output height - see <see cref="Width"/>.</summary>
    public int? Height { get; init; }

    /// <summary>Allow the video to be enlarged. Off by default.</summary>
    public bool AllowUpscale { get; init; }

    /// <summary>
    /// Used when <see cref="VideoBitrate"/> is null. For a GIF, how many colours its palette may use where ffmpeg makes it
    /// (64, 128 or 256); ImageIO always picks its own.
    /// </summary>
    public VideoQuality Quality { get; init; } = VideoQuality.Medium;

    /// <summary>Target video bitrate in bits per second (e.g. 2_000_000 for 2 Mbps). Overrides <see cref="Quality"/>.</summary>
    public int? VideoBitrate { get; init; }

    /// <summary>
    /// Output frame rate. Null keeps the source rate, except for a GIF made from a movie, which gets
    /// <see cref="DefaultGifFrameRate"/>. Frames are dropped, never invented.
    /// </summary>
    public double? FrameRate { get; init; }

    public AudioCodec AudioCodec { get; init; } = AudioCodec.Auto;

    /// <summary>Audio bitrate in bits per second. Defaults to 128 kbps.</summary>
    public int? AudioBitrate { get; init; }

    public bool RemoveAudio { get; init; }

    /// <summary>Trim: where to start in the source.</summary>
    public TimeSpan? Start { get; init; }

    /// <summary>Trim: how much to keep from <see cref="Start"/>.</summary>
    public TimeSpan? Duration { get; init; }

    /// <summary>Copy the source title, date, location... to the output.</summary>
    public bool PreserveMetadata { get; init; } = true;

    /// <summary>Values written on top of (or instead of) the source metadata.</summary>
    public MovieMetadata? MetadataOverrides { get; init; }


    public static MovieConvertOptions Default { get; } = new();

    /// <summary>
    /// The frame rate of a GIF made from a movie without a <see cref="FrameRate"/>: a GIF stores every frame whole, so a
    /// movie's 30 or 60 frames a second would make it many times the size for motion few can tell apart.
    /// </summary>
    public const double DefaultGifFrameRate = 15;


    internal void Validate()
    {
        if (this.Width is <= 0)
            throw new ArgumentOutOfRangeException(nameof(this.Width), this.Width, "Width must be greater than 0");
        if (this.Height is <= 0)
            throw new ArgumentOutOfRangeException(nameof(this.Height), this.Height, "Height must be greater than 0");
        if (this.VideoBitrate is <= 0)
            throw new ArgumentOutOfRangeException(nameof(this.VideoBitrate), this.VideoBitrate, "VideoBitrate must be greater than 0");
        if (this.AudioBitrate is <= 0)
            throw new ArgumentOutOfRangeException(nameof(this.AudioBitrate), this.AudioBitrate, "AudioBitrate must be greater than 0");
        if (this.FrameRate is <= 0)
            throw new ArgumentOutOfRangeException(nameof(this.FrameRate), this.FrameRate, "FrameRate must be greater than 0");
        if (this.Start < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(this.Start), this.Start, "Start cannot be negative");
        if (this.Duration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(this.Duration), this.Duration, "Duration must be positive");
    }
}
