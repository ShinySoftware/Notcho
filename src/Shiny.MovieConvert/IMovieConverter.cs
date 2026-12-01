namespace Shiny.MovieConvert;

public interface IMovieConverter
{
    /// <summary>
    /// True when some engine on this device can transcode between the containers (ffmpeg availability included).
    /// </summary>
    bool CanConvert(VideoContainer input, VideoContainer output);

    /// <summary>
    /// True when <see cref="WriteMetadataAsync"/> supports the container on this device.
    /// </summary>
    bool CanWriteMetadata(VideoContainer container);

    Task<MovieInfo> GetInfoAsync(string path, CancellationToken cancellationToken = default);

    /// <summary>
    /// Transcodes <paramref name="inputPath"/> to <paramref name="outputPath"/>. The output is only created when the
    /// conversion succeeds.
    /// </summary>
    /// <param name="progress">Reports 0.0 - 1.0</param>
    Task<MovieInfo> ConvertAsync(
        string inputPath,
        string outputPath,
        MovieConvertOptions? options = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default
    );

    Task<MovieMetadata> GetMetadataAsync(string path, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes tags without re-encoding. <paramref name="outputPath"/> may equal <paramref name="inputPath"/> to update in place.
    /// Null properties keep their existing value, empty strings remove the tag.
    /// </summary>
    Task WriteMetadataAsync(string inputPath, string outputPath, MovieMetadata metadata, CancellationToken cancellationToken = default);
}
