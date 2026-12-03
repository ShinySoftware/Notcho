#if !IOS && !MACCATALYST && !ANDROID
using Shiny.MovieConvert.Ffmpeg;
#endif
using Shiny.MovieConvert.Internals;
using Shiny.MovieConvert.Mp4;

namespace Shiny.MovieConvert;

/// <summary>
/// Picks the best engine per job: the native OS transcoder first (AVFoundation on Apple, Media3 on Android), then ffmpeg
/// when it is installed. MP4/MOV info and tags are handled in managed code on every platform.
/// </summary>
public partial class MovieConverter : IMovieConverter
{
    readonly List<IMovieEngine> engines = [];


    public MovieConverter() : this(new FfmpegOptions()) { }


    public MovieConverter(FfmpegOptions ffmpegOptions)
    {
        if (CreatePlatformEngine() is { } native)
            this.engines.Add(native);

#if IOS || MACCATALYST || ANDROID
        _ = ffmpegOptions;
#else
        this.engines.Add(new FfmpegEngine(ffmpegOptions));
#endif
    }


    public bool CanConvert(VideoContainer input, VideoContainer output)
        => this.Engine(input, output, MovieConvertOptions.Default) != null;


    public bool CanWriteMetadata(VideoContainer container)
        => container != VideoContainer.Gif && (container.IsIsoBmff() || this.engines.Any(x => x.IsAvailable && x.CanWriteMetadata(container)));


    public async Task<MovieInfo> GetInfoAsync(string path, CancellationToken cancellationToken = default)
    {
        var container = Detect(path);
        if (container?.IsIsoBmff() == true)
        {
            try
            {
                return await Task.Run(() => Mp4Parser.ReadInfo(path), cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidDataException) when (this.Reader(container) != null)
            {
                // damaged / fragmented file - let a native engine or ffprobe have a go
            }
        }

        var engine = this.Reader(container) ?? throw Unsupported(container, "read");
        return await engine.GetInfoAsync(path, cancellationToken).ConfigureAwait(false);
    }


    public async Task<MovieMetadata> GetMetadataAsync(string path, CancellationToken cancellationToken = default)
    {
        var container = Detect(path);
        if (container?.IsIsoBmff() == true)
            return await Task.Run(() => Mp4Parser.ReadMetadata(path), cancellationToken).ConfigureAwait(false);

        // a GIF has no tags to read
        if (container == VideoContainer.Gif)
            return new MovieMetadata();

        var engine = this.Reader(container) ?? throw Unsupported(container, "read");
        return await engine.GetMetadataAsync(path, cancellationToken).ConfigureAwait(false);
    }


    public async Task WriteMetadataAsync(string inputPath, string outputPath, MovieMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        var container = Detect(inputPath);
        if (container?.IsIsoBmff() == true)
        {
            await Task.Run(() => Mp4MetadataWriter.Write(inputPath, outputPath, metadata), cancellationToken).ConfigureAwait(false);
            return;
        }

        if (container == VideoContainer.Gif)
            throw new NotSupportedException("A GIF has no tags to write");

        var engine = this.engines.FirstOrDefault(x => x.IsAvailable && container != null && x.CanWriteMetadata(container.Value))
            ?? throw Unsupported(container, "write metadata to");
        await engine.WriteMetadataAsync(inputPath, outputPath, metadata, cancellationToken).ConfigureAwait(false);
    }


    public async Task<MovieInfo> ConvertAsync(
        string inputPath,
        string outputPath,
        MovieConvertOptions? options = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        options ??= MovieConvertOptions.Default;
        options.Validate();

        if (!File.Exists(inputPath))
            throw new FileNotFoundException("Input movie not found", inputPath);

        var input = Detect(inputPath) ?? throw new NotSupportedException($"'{inputPath}' is not a recognised movie container");
        var output = options.Container ?? VideoContainerExtensions.ParseFromPath(outputPath);
        var engine = this.Engine(input, output, options) ?? throw new NotSupportedException(
            $"No engine on this device can convert {input} to {output}" +
            (OperatingSystem.IsIOS() || OperatingSystem.IsAndroid() || OperatingSystem.IsMacCatalyst()
                ? " - the native transcoder writes MP4/MOV/M4V only"
                : " - install ffmpeg or set FfmpegOptions.FfmpegPath")
        );

        var source = await this.GetInfoAsync(inputPath, cancellationToken).ConfigureAwait(false);

        MovieMetadata? metadata = null;
        if (options.PreserveMetadata)
        {
            try
            {
                metadata = await this.GetMetadataAsync(inputPath, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or MovieConvertException)
            {
                metadata = new MovieMetadata();
            }
        }
        if (options.MetadataOverrides != null)
            metadata = (metadata ?? new MovieMetadata()).Merge(options.MetadataOverrides);

        // the real output only appears when everything succeeded
        var temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(outputPath))!, "." + Path.GetFileNameWithoutExtension(outputPath) + ".partial" + output.GetFileExtension());
        try
        {
            await engine.ConvertAsync(inputPath, temp, output, source, options, metadata, progress, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            // same tags everywhere regardless of what the engine managed to write
            if (output.IsIsoBmff())
            {
                Mp4MetadataWriter.Write(temp, temp, ClearAll(metadata));
                EnsureBrand(temp, output);
            }

            File.Move(temp, outputPath, true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }

        progress?.Report(1);
        return await this.GetInfoAsync(outputPath, cancellationToken).ConfigureAwait(false);
    }


    // Media3 brands everything it writes "isom", so a requested .m4v came out as MP4 to every reader (caught by the
    // device tests). The major brand is 4 bytes in place - same size, nothing else moves.
    static void EnsureBrand(string path, VideoContainer container)
    {
        var brand = container switch
        {
            VideoContainer.M4v => "M4V "u8.ToArray(),
            VideoContainer.Mov => "qt  "u8.ToArray(),
            _ => null
        };
        if (brand == null || ContainerSniffer.Detect(path) == container)
            return;

        using var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite);
        Span<byte> header = stackalloc byte[8];
        if (fs.ReadAtLeast(header, 8, false) == 8 && header[4..].SequenceEqual("ftyp"u8))
            fs.Write(brand);
    }


    // write exactly this set: absent values become "" (remove)
    static MovieMetadata ClearAll(MovieMetadata? m) => new()
    {
        Title = m?.Title ?? "",
        Artist = m?.Artist ?? "",
        Album = m?.Album ?? "",
        Comment = m?.Comment ?? "",
        Description = m?.Description ?? "",
        Copyright = m?.Copyright ?? "",
        Genre = m?.Genre ?? "",
        Make = m?.Make ?? "",
        Model = m?.Model ?? "",
        Encoder = m?.Encoder ?? "",
        CreationDate = m?.CreationDate,
        Latitude = m?.Latitude,
        Longitude = m?.Longitude,
        Altitude = m?.Altitude,
        RemoveLocation = m?.HasLocation != true
    };


    IMovieEngine? Engine(VideoContainer input, VideoContainer output, MovieConvertOptions options)
        => this.engines.FirstOrDefault(x => x.IsAvailable && x.CanConvert(input, output, options));


    IMovieEngine? Reader(VideoContainer? container)
        => container == null ? null : this.engines.FirstOrDefault(x => x.IsAvailable && x.CanRead(container.Value));


    static VideoContainer? Detect(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Movie not found", path);

        return ContainerSniffer.Detect(path) ?? (VideoContainerExtensions.TryParseFromPath(path, out var c) ? c : null);
    }


    static NotSupportedException Unsupported(VideoContainer? container, string verb)
        => new($"Cannot {verb} {container?.ToString() ?? "this file"} on this device" +
               (OperatingSystem.IsIOS() || OperatingSystem.IsAndroid() || OperatingSystem.IsMacCatalyst() ? "" : " - install ffmpeg or set FfmpegOptions.FfmpegPath"));


    private static partial IMovieEngine? CreatePlatformEngine();
}
