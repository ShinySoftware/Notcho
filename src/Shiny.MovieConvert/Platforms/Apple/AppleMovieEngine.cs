using AudioToolbox;
using AVFoundation;
using CoreGraphics;
using CoreMedia;
using CoreVideo;
using Foundation;
using Shiny.MovieConvert.Internals;
using Shiny.MovieConvert.Mp4;

namespace Shiny.MovieConvert;

public partial class MovieConverter
{
    private static partial IMovieEngine? CreatePlatformEngine() => new AppleMovieEngine();
}


/// <summary>
/// AVAssetReader -> AVAssetWriter pipeline: hardware H.264 / HEVC, AAC audio, scaling, frame rate, trimming.
/// Reads and writes MP4 / MOV / M4V, and animated GIFs with ImageIO (see <see cref="AppleGif"/>).
/// </summary>
sealed class AppleMovieEngine : IMovieEngine
{
    public string Name => "AVFoundation";
    public bool IsAvailable => true;

    public bool CanRead(VideoContainer container) => container.IsIsoBmff() || container == VideoContainer.Gif;

    public bool CanConvert(VideoContainer input, VideoContainer output, MovieConvertOptions options)
        => (input.IsIsoBmff() || input == VideoContainer.Gif)
        && (output.IsIsoBmff() || output == VideoContainer.Gif)
        && options.VideoCodec is VideoCodec.Auto or VideoCodec.H264 or VideoCodec.Hevc
        && options.AudioCodec is AudioCodec.Auto or AudioCodec.Aac;

    public bool CanWriteMetadata(VideoContainer container) => container.IsIsoBmff();

    public Task<MovieInfo> GetInfoAsync(string path, CancellationToken cancellationToken)
        => Task.Run(() => ContainerSniffer.Detect(path) == VideoContainer.Gif ? AppleGif.ReadInfo(path) : Mp4Parser.ReadInfo(path), cancellationToken);

    public Task<MovieMetadata> GetMetadataAsync(string path, CancellationToken cancellationToken)
        => Task.Run(() => ContainerSniffer.Detect(path) == VideoContainer.Gif ? new MovieMetadata() : Mp4Parser.ReadMetadata(path), cancellationToken);

    public Task WriteMetadataAsync(string inputPath, string outputPath, MovieMetadata metadata, CancellationToken cancellationToken)
        => Task.Run(() => Mp4MetadataWriter.Write(inputPath, outputPath, metadata), cancellationToken);


    public async Task ConvertAsync(
        string inputPath,
        string outputPath,
        VideoContainer output,
        MovieInfo source,
        MovieConvertOptions options,
        MovieMetadata? metadata,
        IProgress<double>? progress,
        CancellationToken cancellationToken
    )
    {
        // GIFs go through ImageIO: a GIF of a movie, a GIF made again smaller, or a movie of a GIF
        if (output == VideoContainer.Gif)
        {
            await (source.Container == VideoContainer.Gif
                ? AppleGif.FromGifAsync(inputPath, outputPath, source, options, progress, cancellationToken)
                : AppleGif.FromMovieAsync(inputPath, outputPath, source, options, progress, cancellationToken)).ConfigureAwait(false);
            return;
        }
        if (source.Container == VideoContainer.Gif)
        {
            await AppleGif.ToMovieAsync(inputPath, outputPath, output, source, options, progress, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (File.Exists(outputPath))
            File.Delete(outputPath); // AVAssetWriter refuses to overwrite

        using var asset = AVUrlAsset.Create(NSUrl.FromFilename(inputPath));
        var videoTrack = asset.GetTracks(AVMediaTypes.Video).FirstOrDefault();
        var audioTrack = options.RemoveAudio ? null : asset.GetTracks(AVMediaTypes.Audio).FirstOrDefault();
        if (videoTrack == null && audioTrack == null)
            throw new MovieConvertException("The movie has no video or audio tracks AVFoundation can read");

        using var reader = AVAssetReader.FromAsset(asset, out var readerError)
            ?? throw new MovieConvertException($"Cannot read movie: {readerError?.LocalizedDescription}");

        var range = TimeRange(asset, options);
        reader.TimeRange = range;

        var fileType = output switch
        {
            VideoContainer.Mov => AVFileTypes.QuickTimeMovie,
            VideoContainer.M4v => AVFileTypes.AppleM4V,
            _ => AVFileTypes.Mpeg4
        };
        using var writer = AVAssetWriter.FromUrl(NSUrl.FromFilename(outputPath), fileType.GetConstant()!, out var writerError)
            ?? throw new MovieConvertException($"Cannot create output: {writerError?.LocalizedDescription}");
        writer.ShouldOptimizeForNetworkUse = true;

        var pumps = new List<(AVAssetReaderOutput Output, AVAssetWriterInput Input)>();

        // ---- video: composition output applies the track transform (upright frames) and frame rate ----
        if (videoTrack != null)
        {
            var oriented = videoTrack.PreferredTransform.TransformSize(videoTrack.NaturalSize);
            var orientedW = (int)Math.Abs(Math.Round(oriented.Width));
            var orientedH = (int)Math.Abs(Math.Round(oriented.Height));
            var (width, height) = SizeCalculator.Calculate(orientedW, orientedH, options);

            var composition = OperatingSystem.IsIOSVersionAtLeast(18) || OperatingSystem.IsMacCatalystVersionAtLeast(18) || OperatingSystem.IsMacOSVersionAtLeast(15)
                ? await AVMutableVideoComposition.CreateAsync(asset).ConfigureAwait(false)
                : CreateComposition(asset);
            var fps = options.FrameRate ?? (videoTrack.NominalFrameRate > 0 ? videoTrack.NominalFrameRate : 30);
            if (options.FrameRate != null && videoTrack.NominalFrameRate > 0)
                fps = Math.Min(fps, videoTrack.NominalFrameRate); // drop, never invent
            composition.FrameDuration = new CMTime(1000, (int)Math.Round(fps * 1000));
            if (options.FrameRate != null)
                composition.SourceTrackIdForFrameTiming = 0; // kCMPersistentTrackID_Invalid - otherwise frames keep the source timing and FrameDuration is ignored

            var readerVideo = AVAssetReaderVideoCompositionOutput.Create([videoTrack], new CVPixelBufferAttributes
            {
                PixelFormatType = CVPixelFormatType.CV420YpCbCr8BiPlanarVideoRange
            });
            readerVideo.VideoComposition = composition;
            readerVideo.AlwaysCopiesSampleData = false;

            var codec = options.VideoCodec == VideoCodec.Hevc ? AVVideoCodecType.Hevc : AVVideoCodecType.H264;
            var bitrate = options.VideoBitrate ?? SizeCalculator.Bitrate(width, height, fps, options.Quality, options.VideoCodec);
            var compression = new NSDictionary(
                AVVideo.AverageBitRateKey, NSNumber.FromInt32(bitrate),
                AVVideo.ExpectedSourceFrameRateKey, NSNumber.FromDouble(fps),
                AVVideo.MaxKeyFrameIntervalKey, NSNumber.FromInt32((int)Math.Round(fps * 2))
            );
            var settings = new NSDictionary(
                AVVideo.CodecKey, codec.GetConstant()!,
                AVVideo.WidthKey, NSNumber.FromInt32(width),
                AVVideo.HeightKey, NSNumber.FromInt32(height),
                AVVideo.ScalingModeKey, AVVideoScalingModeKey.ResizeAspect,
                AVVideo.CompressionPropertiesKey, compression
            );
            var writerVideo = new AVAssetWriterInput(AVMediaTypes.Video.GetConstant()!, new AVVideoSettingsCompressed(settings))
            {
                ExpectsMediaDataInRealTime = false
            };

            AddPair(reader, writer, readerVideo, writerVideo);
            pumps.Add((readerVideo, writerVideo));
        }

        // ---- audio: decode to PCM, re-encode AAC ----
        if (audioTrack != null)
        {
            var readerAudio = AVAssetReaderTrackOutput.Create(audioTrack, new AudioSettings { Format = AudioFormatType.LinearPCM });
            readerAudio.AlwaysCopiesSampleData = false;

            var channels = Math.Clamp(source.AudioChannels ?? 2, 1, 2);
            var sampleRate = source.AudioSampleRate is >= 8000 and <= 48000 ? source.AudioSampleRate.Value : 44100;
            var writerAudio = new AVAssetWriterInput(AVMediaTypes.Audio.GetConstant()!, new AudioSettings
            {
                Format = AudioFormatType.MPEG4AAC,
                NumberChannels = channels,
                SampleRate = sampleRate,
                EncoderBitRate = options.AudioBitrate ?? 128_000
            })
            {
                ExpectsMediaDataInRealTime = false
            };

            AddPair(reader, writer, readerAudio, writerAudio);
            pumps.Add((readerAudio, writerAudio));
        }

        if (!reader.StartReading())
            throw new MovieConvertException($"Cannot start reading: {reader.Error?.LocalizedDescription}");
        if (!writer.StartWriting())
            throw new MovieConvertException($"Cannot start writing: {writer.Error?.LocalizedDescription}");
        writer.StartSessionAtSourceTime(range.Start);

        var totalSeconds = range.Duration.Seconds;
        try
        {
            await Task.Run(() => Pump(reader, pumps, range.Start.Seconds, totalSeconds, progress, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            reader.CancelReading();
            writer.CancelWriting();
            throw;
        }

        if (reader.Status == AVAssetReaderStatus.Failed)
        {
            writer.CancelWriting();
            throw new MovieConvertException($"Reading failed: {reader.Error?.LocalizedDescription}");
        }

        try
        {
            await writer.FinishWritingAsync().ConfigureAwait(false);
            if (writer.Status != AVAssetWriterStatus.Completed)
                throw new MovieConvertException($"Writing failed: {writer.Error?.LocalizedDescription}");
        }
        finally
        {
            DeleteSafeSaveFiles(outputPath);
        }
    }


    // ShouldOptimizeForNetworkUse makes the writer go through a Foundation safe-save sibling ("<name>.sb-xxxxxxxx-XXXXXX")
    // that outlives the conversion (seen on the iOS simulator by the device tests)
    static void DeleteSafeSaveFiles(string outputPath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(outputPath))!;
        foreach (var file in Directory.EnumerateFiles(dir, Path.GetFileName(outputPath) + ".sb-*"))
        {
            try { File.Delete(file); } catch (IOException) { }
        }
    }


    [System.Runtime.Versioning.ObsoletedOSPlatform("ios18.0")]
    [System.Runtime.Versioning.ObsoletedOSPlatform("maccatalyst18.0")]
    [System.Runtime.Versioning.ObsoletedOSPlatform("macos15.0")]
    static AVMutableVideoComposition CreateComposition(AVAsset asset) => AVMutableVideoComposition.Create(asset);


    static void AddPair(AVAssetReader reader, AVAssetWriter writer, AVAssetReaderOutput output, AVAssetWriterInput input)
    {
        if (!reader.CanAddOutput(output))
            throw new MovieConvertException("AVFoundation cannot decode a track in this movie");
        if (!writer.CanAddInput(input))
            throw new MovieConvertException("AVFoundation rejected the output settings");

        reader.AddOutput(output);
        writer.AddInput(input);
    }


    /// <summary>
    /// Feeds every track interleaved on one thread - the writer stalls if one track runs too far ahead of another.
    /// </summary>
    static void Pump(
        AVAssetReader reader,
        List<(AVAssetReaderOutput Output, AVAssetWriterInput Input)> pumps,
        double startSeconds,
        double totalSeconds,
        IProgress<double>? progress,
        CancellationToken cancellationToken
    )
    {
        var done = new bool[pumps.Count];
        var lastReport = -1.0;

        while (done.Any(x => !x))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var worked = false;

            foreach (var i in Enumerable.Range(0, pumps.Count).Where(x => !done[x]))
            {
                var (output, input) = pumps[i];
                while (input.ReadyForMoreMediaData && !done[i])
                {
                    // A pool per sample: this thread has none of its own, so the autoreleased objects each one
                    // makes (sample buffers, NSStrings) would otherwise pile up for the whole conversion.
                    using (new NSAutoreleasePool())
                    {
                        using var sample = output.CopyNextSampleBuffer();
                        if (sample == null)
                        {
                            input.MarkAsFinished();
                            done[i] = true;
                        }
                        else
                        {
                            if (!input.AppendSampleBuffer(sample))
                                throw new MovieConvertException("Failed to append a sample to the output");

                            worked = true;
                            if (progress != null && totalSeconds > 0 && input.MediaType == AVMediaTypes.Video.GetConstant())
                            {
                                var value = Math.Clamp((sample.PresentationTimeStamp.Seconds - startSeconds) / totalSeconds, 0, 0.99);
                                if (value - lastReport >= 0.01)
                                {
                                    lastReport = value;
                                    progress.Report(value);
                                }
                            }
                        }
                    }
                }
            }

            if (reader.Status == AVAssetReaderStatus.Failed)
                return;

            if (!worked)
                Thread.Sleep(2);
        }
    }


    static CMTimeRange TimeRange(AVAsset asset, MovieConvertOptions options)
    {
        var duration = asset.Duration;
        var start = options.Start != null ? CMTime.FromSeconds(options.Start.Value.TotalSeconds, 600) : CMTime.Zero;
        var length = options.Duration != null
            ? CMTime.FromSeconds(options.Duration.Value.TotalSeconds, 600)
            : CMTime.Subtract(duration, start);

        return new CMTimeRange { Start = start, Duration = length };
    }
}
