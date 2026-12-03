using AVFoundation;
using CoreGraphics;
using CoreMedia;
using CoreVideo;
using Foundation;
using ImageIO;
using Shiny.MovieConvert.Internals;
using CGImageProperties = ImageIO.CGImageProperties;

namespace Shiny.MovieConvert;

/// <summary>
/// Animated GIFs with ImageIO: one made from a movie's frames (AVAssetImageGenerator), one made again from another
/// (fewer frames a second, a smaller size), and an H.264 movie made from one (AVAssetWriter), which is usually a
/// small fraction of the GIF's size.
/// </summary>
static class AppleGif
{
    const string GifType = "com.compuserve.gif";

    public static MovieInfo ReadInfo(string path)
    {
        using var source = Open(path);
        var delays = Delays(source);
        using var properties = source.CopyProperties((NSDictionary?)null, 0);
        var width = (properties?[CGImageProperties.PixelWidth] as NSNumber)?.Int32Value ?? 0;
        var height = (properties?[CGImageProperties.PixelHeight] as NSNumber)?.Int32Value ?? 0;
        var seconds = delays.Sum();
        return new MovieInfo(
            VideoContainer.Gif,
            TimeSpan.FromSeconds(seconds),
            width,
            height,
            0,
            seconds > 0 ? Math.Round(delays.Count / seconds, 3) : 0,
            "gif",
            null,
            null,
            null,
            null,
            new FileInfo(path).Length
        );
    }


    /// <summary>A GIF of a movie: frames taken at even steps of the frame rate, scaled as they're taken.</summary>
    public static async Task FromMovieAsync(string inputPath, string outputPath, MovieInfo source, MovieConvertOptions options, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var (width, height) = SizeCalculator.Calculate(source.Width, source.Height, options);
        var fps = options.FrameRate ?? MovieConvertOptions.DefaultGifFrameRate;
        if (source.FrameRate > 0)
            fps = Math.Min(fps, source.FrameRate);

        var total = source.Duration.TotalSeconds;
        var start = Math.Clamp(options.Start?.TotalSeconds ?? 0, 0, total);
        var length = Math.Min(options.Duration?.TotalSeconds ?? total, total - start);
        var count = GifFrames.Count(length, fps);
        var half = CMTime.FromSeconds(0.5 / fps, 600);

        using var asset = AVUrlAsset.Create(NSUrl.FromFilename(inputPath));
        using var generator = new AVAssetImageGenerator(asset)
        {
            AppliesPreferredTrackTransform = true,
            MaximumSize = new CGSize(width, height),
            RequestedTimeToleranceBefore = half,
            RequestedTimeToleranceAfter = half
        };
        using var destination = CGImageDestination.Create(NSUrl.FromFilename(outputPath), GifType, count)
            ?? throw new MovieConvertException("ImageIO cannot write a GIF here");
        destination.SetProperties(LoopForever());

        // the last instant of the movie has no frame of its own: stay just inside it
        var last = Math.Max(0, total - 0.001);
        CGImage? previous = null;
        try
        {
            for (var i = 0; i < count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var at = Math.Min(start + i / fps, last);
                var frame = await GenerateAsync(generator, CMTime.FromSeconds(at, 600)).ConfigureAwait(false) ?? previous
                    ?? throw new MovieConvertException("AVFoundation couldn't read a frame of the movie");
                destination.AddImage(frame, FrameProperties(1 / fps));
                if (!ReferenceEquals(frame, previous))
                {
                    previous?.Dispose();
                    previous = frame;
                }
                progress?.Report(Math.Min(0.99, (i + 1) / (double)count));
            }
        }
        finally
        {
            previous?.Dispose();
        }

        if (!destination.Close())
            throw new MovieConvertException("ImageIO couldn't finish writing the GIF");
    }


    /// <summary>A GIF made again from another: the frames that fit the frame rate, each scaled to the size.</summary>
    public static Task FromGifAsync(string inputPath, string outputPath, MovieInfo source, MovieConvertOptions options, IProgress<double>? progress, CancellationToken cancellationToken) => Task.Run(() =>
    {
        using var input = Open(inputPath);
        var frames = GifFrames.Sample(Delays(input), options.FrameRate, options.Start, options.Duration);
        var (width, height) = SizeCalculator.Calculate(source.Width, source.Height, options);

        using var destination = CGImageDestination.Create(NSUrl.FromFilename(outputPath), GifType, frames.Count)
            ?? throw new MovieConvertException("ImageIO cannot write a GIF here");
        destination.SetProperties(LoopForever());
        for (var n = 0; n < frames.Count; n++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var frame = Frame(input, frames[n].Index, source, Math.Max(width, height));
            destination.AddImage(frame, FrameProperties(frames[n].Delay));
            progress?.Report(Math.Min(0.99, (n + 1) / (double)frames.Count));
        }

        if (!destination.Close())
            throw new MovieConvertException("ImageIO couldn't finish writing the GIF");
    }, cancellationToken);


    /// <summary>
    /// An H.264 (or HEVC) movie of a GIF: each kept frame drawn into a pixel buffer and shown for as long as the GIF
    /// shows it. No audio track.
    /// </summary>
    public static async Task ToMovieAsync(string inputPath, string outputPath, VideoContainer output, MovieInfo source, MovieConvertOptions options, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (File.Exists(outputPath))
            File.Delete(outputPath); // AVAssetWriter refuses to overwrite

        using var input = Open(inputPath);
        var frames = GifFrames.Sample(Delays(input), options.FrameRate, options.Start, options.Duration);
        var (width, height) = SizeCalculator.Calculate(source.Width, source.Height, options);
        var fps = frames.Count / Math.Max(0.01, frames.Sum(f => f.Delay));

        var fileType = output switch
        {
            VideoContainer.Mov => AVFileTypes.QuickTimeMovie,
            VideoContainer.M4v => AVFileTypes.AppleM4V,
            _ => AVFileTypes.Mpeg4
        };
        using var writer = AVAssetWriter.FromUrl(NSUrl.FromFilename(outputPath), fileType.GetConstant()!, out var writerError)
            ?? throw new MovieConvertException($"Cannot create output: {writerError?.LocalizedDescription}");

        var codec = options.VideoCodec == VideoCodec.Hevc ? AVVideoCodecType.Hevc : AVVideoCodecType.H264;
        var bitrate = options.VideoBitrate ?? SizeCalculator.Bitrate(width, height, fps, options.Quality, options.VideoCodec);
        var settings = new NSDictionary(
            AVVideo.CodecKey, codec.GetConstant()!,
            AVVideo.WidthKey, NSNumber.FromInt32(width),
            AVVideo.HeightKey, NSNumber.FromInt32(height),
            AVVideo.CompressionPropertiesKey, new NSDictionary(AVVideo.AverageBitRateKey, NSNumber.FromInt32(bitrate))
        );
        var video = new AVAssetWriterInput(AVMediaTypes.Video.GetConstant()!, new AVVideoSettingsCompressed(settings))
        {
            ExpectsMediaDataInRealTime = false
        };
        if (!writer.CanAddInput(video))
            throw new MovieConvertException("AVFoundation rejected the output settings");
        writer.AddInput(video);
        using var adaptor = new AVAssetWriterInputPixelBufferAdaptor(video, new CVPixelBufferAttributes
        {
            PixelFormatType = CVPixelFormatType.CV32BGRA,
            Width = width,
            Height = height
        });

        if (!writer.StartWriting())
            throw new MovieConvertException($"Cannot start writing: {writer.Error?.LocalizedDescription}");
        writer.StartSessionAtSourceTime(CMTime.Zero);

        var at = 0.0;
        try
        {
            for (var n = 0; n < frames.Count; n++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                while (!video.ReadyForMoreMediaData)
                    await Task.Delay(2, cancellationToken).ConfigureAwait(false);

                using var frame = Frame(input, frames[n].Index, source, Math.Max(width, height));
                using var pixels = Draw(frame, width, height, adaptor.PixelBufferPool);
                if (!adaptor.AppendPixelBufferWithPresentationTime(pixels, CMTime.FromSeconds(at, 600)))
                    throw new MovieConvertException($"Failed to append a frame: {writer.Error?.LocalizedDescription}");
                at += frames[n].Delay;
                progress?.Report(Math.Min(0.99, (n + 1) / (double)frames.Count));
            }
        }
        catch
        {
            writer.CancelWriting();
            throw;
        }

        video.MarkAsFinished();
        writer.EndSessionAtSourceTime(CMTime.FromSeconds(at, 600));
        await writer.FinishWritingAsync().ConfigureAwait(false);
        if (writer.Status != AVAssetWriterStatus.Completed)
            throw new MovieConvertException($"Writing failed: {writer.Error?.LocalizedDescription}");
    }


    static CGImageSource Open(string path)
    {
        var source = CGImageSource.FromUrl(NSUrl.FromFilename(path)) ?? throw new MovieConvertException("ImageIO cannot read this GIF");
        if (source.ImageCount > 0)
            return source;
        source.Dispose();
        throw new MovieConvertException("The GIF has no frames");
    }


    /// <summary>Each frame's delay in seconds, as players show it.</summary>
    static List<double> Delays(CGImageSource source)
    {
        var delays = new List<double>();
        for (var i = 0; i < (int)source.ImageCount; i++)
        {
            using var properties = source.CopyProperties((NSDictionary?)null, i);
            var gif = properties?[CGImageProperties.GIFDictionary] as NSDictionary;
            var delay = (gif?[CGImageProperties.GIFUnclampedDelayTime] as NSNumber)?.DoubleValue
                ?? (gif?[CGImageProperties.GIFDelayTime] as NSNumber)?.DoubleValue
                ?? 0;
            delays.Add(GifFrames.Normalise(delay));
        }
        return delays;
    }


    /// <summary>A frame whole (ImageIO composes a GIF's partial frames), scaled down to <paramref name="edge"/> when that's smaller.</summary>
    static CGImage Frame(CGImageSource source, int index, MovieInfo info, int edge)
    {
        var image = edge < Math.Max(info.Width, info.Height)
            ? source.CreateThumbnail(index, new CGImageThumbnailOptions { MaxPixelSize = edge, CreateThumbnailFromImageAlways = true })
            : source.CreateImage(index, new CGImageOptions());
        return image ?? throw new MovieConvertException($"ImageIO couldn't read frame {index + 1} of the GIF");
    }


    /// <summary>A frame drawn into a BGRA pixel buffer the size of the movie, on black (a GIF's transparency has nowhere to go).</summary>
    static CVPixelBuffer Draw(CGImage image, int width, int height, CVPixelBufferPool? pool)
    {
        var buffer = pool?.CreatePixelBuffer() ?? new CVPixelBuffer(width, height, CVPixelFormatType.CV32BGRA);
        buffer.Lock(CVPixelBufferLock.None);
        try
        {
            using var space = CGColorSpace.CreateDeviceRGB();
            using var context = new CGBitmapContext(buffer.BaseAddress, width, height, 8, buffer.BytesPerRow, space, CGBitmapFlags.PremultipliedFirst | CGBitmapFlags.ByteOrder32Little);
            var all = new CGRect(0, 0, width, height);
            context.SetFillColor(new CGColor(0, 0, 0, 1));
            context.FillRect(all);
            context.InterpolationQuality = CGInterpolationQuality.High;
            context.DrawImage(all, image);
        }
        finally
        {
            buffer.Unlock(CVPixelBufferLock.None);
        }
        return buffer;
    }


    static Task<CGImage?> GenerateAsync(AVAssetImageGenerator generator, CMTime time)
    {
        var done = new TaskCompletionSource<CGImage?>(TaskCreationOptions.RunContinuationsAsynchronously);
        // the image is only good for the handler: a retained copy outlives it
        generator.GenerateCGImageAsynchronously(time, (image, _, _) => done.TrySetResult(image?.Clone()));
        return done.Task;
    }


    static NSDictionary LoopForever()
        => new(CGImageProperties.GIFDictionary, new NSDictionary(CGImageProperties.GIFLoopCount, NSNumber.FromInt32(0)));


    static NSDictionary FrameProperties(double delay)
    {
        var seconds = NSNumber.FromDouble(Math.Round(delay, 3));
        return new NSDictionary(CGImageProperties.GIFDictionary, new NSDictionary(
            CGImageProperties.GIFDelayTime, seconds,
            CGImageProperties.GIFUnclampedDelayTime, seconds
        ));
    }
}
