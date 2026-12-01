namespace Shiny.MovieConvert.Internals;

/// <summary>
/// A transcoding backend: native (AVFoundation / Media3) or ffmpeg.
/// </summary>
interface IMovieEngine
{
    string Name { get; }
    bool IsAvailable { get; }
    bool CanRead(VideoContainer container);
    bool CanConvert(VideoContainer input, VideoContainer output, MovieConvertOptions options);

    Task<MovieInfo> GetInfoAsync(string path, CancellationToken cancellationToken);
    Task<MovieMetadata> GetMetadataAsync(string path, CancellationToken cancellationToken);

    /// <param name="source">Info for the input (used for sizing and progress)</param>
    /// <param name="metadata">Final tags to write, null for none</param>
    Task ConvertAsync(
        string inputPath,
        string outputPath,
        VideoContainer output,
        MovieInfo source,
        MovieConvertOptions options,
        MovieMetadata? metadata,
        IProgress<double>? progress,
        CancellationToken cancellationToken
    );

    bool CanWriteMetadata(VideoContainer container);
    Task WriteMetadataAsync(string inputPath, string outputPath, MovieMetadata metadata, CancellationToken cancellationToken);
}
