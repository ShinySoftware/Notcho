using SkiaSharp;
using Shiny.ImageConvert.Internals;
using Shiny.ImageConvert.Metadata;

namespace Shiny.ImageConvert;

/// <summary>
/// SkiaSharp-based converter. Uses the native OS codecs for HEIC/AVIF where Skia has no support.
/// </summary>
public partial class ImageConverter : IImageConverter
{
    readonly IPlatformImageCodec? platform;


    public ImageConverter()
    {
        this.platform = CreatePlatformCodec();
    }


    public bool CanEncode(ImageFormat format) => format switch
    {
        ImageFormat.Jpeg or ImageFormat.Png or ImageFormat.Webp or ImageFormat.Bmp or ImageFormat.Ico => true,
        _ => this.platform?.CanEncode(format) ?? false
    };


    public bool CanDecode(ImageFormat format) => format switch
    {
        ImageFormat.Jpeg or ImageFormat.Png or ImageFormat.Webp or ImageFormat.Gif or ImageFormat.Bmp or ImageFormat.Ico => true,
        _ => this.platform?.CanDecode(format) ?? false
    };


    /// <summary>Enough of the start of a file to tell an image's format by its magic bytes (an ISO-BMFF ftyp box included).</summary>
    const int SniffBytes = 4096;


    public async Task<ImageInfo> GetInfoAsync(Stream input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        // Only the header first: anything that isn't an image (a movie, a document) is turned away without being
        // read, rather than copied whole into memory to find out.
        var start = input.CanSeek ? input.Position : 0;
        var header = new byte[SniffBytes];
        var read = await input.ReadAtLeastAsync(header, SniffBytes, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        var format = ImageSniffer.Detect(header.AsSpan(0, read)) ?? throw new NotSupportedException("Unrecognised image format");

        // Can't go back to the start: it's read into memory after all, the header already taken first.
        using var buffered = input.CanSeek ? null : new MemoryStream();
        if (buffered != null)
        {
            buffered.Write(header, 0, read);
            await input.CopyToAsync(buffered, cancellationToken).ConfigureAwait(false);
            input = buffered;
            start = 0;
        }

        input.Position = start;
        var info = await Task.Run(() =>
        {
            // Skia reads what it needs from the stream itself (the header; every frame's for a GIF's count), never
            // a copy of the whole file. The codec owns the wrapper; the wrapper leaves the caller's stream open.
            using var codec = SKCodec.Create(new SKManagedStream(input, false));
            if (codec == null)
                return (ImageInfo?)null;

            var (w, h) = Swaps(codec.EncodedOrigin)
                ? (codec.Info.Height, codec.Info.Width)
                : (codec.Info.Width, codec.Info.Height);
            return new ImageInfo(format, w, h, codec.Info.AlphaType != SKAlphaType.Opaque, Math.Max(1, codec.FrameCount));
        }, cancellationToken).ConfigureAwait(false);
        if (info != null)
            return info;

        // Skia can't parse it (HEIC/AVIF): the platform reads its size from its header where it can, else decodes it.
        input.Position = start;
        if (this.platform?.Measure(input, format) is { } measured)
            return new ImageInfo(format, measured.Width, measured.Height, measured.HasAlpha, 1);

        input.Position = start;
        return this.GetInfo(await ReadAllAsync(input, cancellationToken).ConfigureAwait(false), format);
    }


    ImageInfo GetInfo(byte[] data, ImageFormat format)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(data));
        if (codec != null)
        {
            var (w, h) = Swaps(codec.EncodedOrigin)
                ? (codec.Info.Height, codec.Info.Width)
                : (codec.Info.Width, codec.Info.Height);

            return new ImageInfo(format, w, h, codec.Info.AlphaType != SKAlphaType.Opaque, Math.Max(1, codec.FrameCount));
        }

        // Skia can't parse it (HEIC/AVIF) - fall back to a native decode
        using var bitmap = this.DecodeWithPlatform(data, format);
        return new ImageInfo(format, bitmap.Width, bitmap.Height, bitmap.AlphaType != SKAlphaType.Opaque, 1);
    }


    public async Task<ImageInfo> ConvertAsync(Stream input, Stream output, ImageConvertOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        var data = await ReadAllAsync(input, cancellationToken).ConfigureAwait(false);
        var sourceFormat = ImageSniffer.Detect(data) ?? throw new NotSupportedException("Unrecognised image format");
        var targetFormat = options.Format ?? sourceFormat;

        if (!this.CanEncode(targetFormat))
            throw new NotSupportedException($"Encoding to {targetFormat} is not supported on this platform");

        cancellationToken.ThrowIfCancellationRequested();

        // encode into memory first so a failure never leaves a half-written output stream
        using var buffer = new MemoryStream();
        var info = await Task.Run(() =>
        {
            using var source = this.Decode(data, sourceFormat, options);
            cancellationToken.ThrowIfCancellationRequested();

            using var result = Render(source, options, targetFormat);
            cancellationToken.ThrowIfCancellationRequested();

            var resultInfo = new ImageInfo(targetFormat, result.Width, result.Height, result.AlphaType != SKAlphaType.Opaque, 1);
            this.Encode(result, targetFormat, options, data, buffer);
            return resultInfo;
        }, cancellationToken).ConfigureAwait(false);

        if (ExifContainer.CanEmbed(targetFormat))
        {
            var tiff = BuildConvertedExif(data, sourceFormat, options, info);
            if (tiff != null)
            {
                var withExif = ExifContainer.Embed(buffer.ToArray(), targetFormat, tiff, info.Width, info.Height, info.HasAlpha);
                await output.WriteAsync(withExif, cancellationToken).ConfigureAwait(false);
                return info;
            }
        }

        buffer.Position = 0;
        await buffer.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
        return info;
    }


    public bool CanWriteMetadata(ImageFormat format)
        => ExifContainer.CanEmbed(format) || (this.platform?.CanWriteMetadata(format) ?? false);


    public async Task<ImageMetadata> GetMetadataAsync(Stream input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        // MetadataExtractor seeks to the segments it reads: a file needn't be copied into memory for them.
        if (input.CanSeek)
            return await Task.Run(() => MetadataMapper.Read(input), cancellationToken).ConfigureAwait(false);

        var data = await ReadAllAsync(input, cancellationToken).ConfigureAwait(false);
        return MetadataMapper.Read(data);
    }


    public Task WriteMetadataAsync(Stream input, Stream output, ImageMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        return this.RewriteMetadata(input, output, metadata, cancellationToken);
    }


    public Task StripMetadataAsync(Stream input, Stream output, CancellationToken cancellationToken = default)
        => this.RewriteMetadata(input, output, null, cancellationToken);


    async Task RewriteMetadata(Stream input, Stream output, ImageMetadata? metadata, CancellationToken cancellationToken)
    {
        var data = await ReadAllAsync(input, cancellationToken).ConfigureAwait(false);
        var format = ImageSniffer.Detect(data) ?? throw new NotSupportedException("Unrecognised image format");

        byte[] result;
        if (ExifContainer.CanEmbed(format))
        {
            byte[]? tiff = null;
            var raw = ExifContainer.Extract(data, format);
            var exif = raw == null ? null : ExifData.Parse(raw);
            if (metadata != null)
            {
                exif ??= MetadataMapper.FromMetadata(new ImageMetadata());
                MetadataMapper.Apply(metadata, exif);
                tiff = exif.ToTiff();
            }
            else
            {
                // strip: XMP, IPTC and comments go too. The pixels aren't rotated, so the orientation stays or the
                // picture would show on its side
                data = ExifContainer.RemoveOther(data, format);
                if (exif?.GetInteger(exif.Ifd0, ExifData.TagOrientation) is int orientation and > 1 and <= 8)
                    tiff = MetadataMapper.FromMetadata(new ImageMetadata { Orientation = orientation }).ToTiff();
            }

            var (w, h, alpha) = Dimensions(data);
            result = ExifContainer.Embed(data, format, tiff, w, h, alpha);
        }
        else if (this.platform?.CanWriteMetadata(format) == true)
        {
            using var ms = new MemoryStream();
            this.platform.WriteMetadata(data, format, metadata, ms);
            result = ms.ToArray();
        }
        else
        {
            throw new NotSupportedException($"Writing metadata to {format} is not supported on this platform");
        }
        await output.WriteAsync(result, cancellationToken).ConfigureAwait(false);
    }


    static (int Width, int Height, bool HasAlpha) Dimensions(byte[] data)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(data));
        return codec == null
            ? (1, 1, false)
            : (codec.Info.Width, codec.Info.Height, codec.Info.AlphaType != SKAlphaType.Opaque);
    }


    /// <summary>
    /// The EXIF block to write into a converted JPEG/PNG/WebP, or null for none.
    /// </summary>
    static byte[]? BuildConvertedExif(byte[] source, ImageFormat sourceFormat, ImageConvertOptions options, ImageInfo output)
    {
        ExifData? exif = null;
        if (options.Metadata != MetadataMode.Strip)
        {
            // copy the raw block when we can - keeps every camera tag
            var raw = ExifContainer.Extract(source, sourceFormat);
            exif = raw == null ? null : ExifData.Parse(raw);

            if (exif == null)
            {
                // HEIC/AVIF etc: rebuild from what MetadataExtractor parsed
                var parsed = MetadataMapper.Read(source);
                if (parsed.Make != null || parsed.Model != null || parsed.DateTaken != null || parsed.HasLocation || parsed.Description != null || parsed.Artist != null || parsed.Copyright != null)
                    exif = MetadataMapper.FromMetadata(parsed with { Orientation = null });
            }

            if (exif != null)
            {
                if (options.AutoOrient)
                    exif.SetShort(exif.Ifd0, ExifData.TagOrientation, 1);

                if (exif.Exif.Any(x => x.Tag == ExifData.TagPixelXDimension))
                {
                    exif.SetLong(exif.Exif, ExifData.TagPixelXDimension, (uint)output.Width);
                    exif.SetLong(exif.Exif, ExifData.TagPixelYDimension, (uint)output.Height);
                }

                if (options.Metadata == MetadataMode.PreserveExceptLocation)
                    exif.Gps.Clear();
            }
        }

        if (options.MetadataOverrides != null)
        {
            exif ??= MetadataMapper.FromMetadata(new ImageMetadata());
            MetadataMapper.Apply(options.MetadataOverrides, exif);
        }
        return exif?.ToTiff();
    }


    SKBitmap Decode(byte[] data, ImageFormat format, ImageConvertOptions options)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(data));
        if (codec == null)
            return this.DecodeWithPlatform(data, format);

        var origin = options.AutoOrient ? codec.EncodedOrigin : SKEncodedOrigin.TopLeft;
        var (orientedW, orientedH) = Swaps(origin)
            ? (codec.Info.Height, codec.Info.Width)
            : (codec.Info.Width, codec.Info.Height);

        // JPEG (and a few others) can decode straight to 1/2, 1/4 or 1/8 size - much faster for big photos.
        // Only take a smaller size that is still at least as large as the source region we need.
        var plan = ResizeCalculator.Calculate(orientedW, orientedH, options);
        var needScale = Math.Max(
            plan.Destination.Width / plan.Source.Width,
            plan.Destination.Height / plan.Source.Height
        );
        var size = codec.Info.Size;
        if (needScale < 1)
        {
            var scaled = codec.GetScaledDimensions((float)needScale);
            if (scaled.Width > 0 && scaled.Width < size.Width && (float)scaled.Width / size.Width >= needScale)
                size = scaled;
        }

        var info = new SKImageInfo(size.Width, size.Height, SKImageInfo.PlatformColorType, codec.Info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul);
        var bitmap = new SKBitmap(info);
        var result = codec.GetPixels(info, bitmap.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            bitmap.Dispose();
            throw new InvalidOperationException($"Failed to decode {format} image: {result}");
        }

        if (origin == SKEncodedOrigin.TopLeft)
            return bitmap;

        using (bitmap)
            return Orient(bitmap, origin);
    }


    SKBitmap DecodeWithPlatform(byte[] data, ImageFormat format)
    {
        if (this.platform?.CanDecode(format) != true)
            throw new NotSupportedException($"Decoding {format} is not supported on this platform");

        return this.platform.Decode(data, format)
            ?? throw new InvalidOperationException($"Failed to decode {format} image");
    }


    static SKBitmap Render(SKBitmap source, ImageConvertOptions options, ImageFormat target)
    {
        var plan = ResizeCalculator.Calculate(source.Width, source.Height, options);
        var flatten = !target.SupportsTransparency() && source.AlphaType != SKAlphaType.Opaque;
        var pad = plan.Destination != new Internals.Rect(0, 0, plan.CanvasWidth, plan.CanvasHeight);

        if (plan.IsIdentity(source.Width, source.Height) && !flatten)
            return source.Copy();

        var alpha = target.SupportsTransparency() && (source.AlphaType != SKAlphaType.Opaque || (pad && (options.BackgroundColor >> 24) < 0xFF))
            ? SKAlphaType.Premul
            : SKAlphaType.Opaque;

        var info = new SKImageInfo(plan.CanvasWidth, plan.CanvasHeight, SKImageInfo.PlatformColorType, alpha);
        var output = new SKBitmap(info);
        using var canvas = new SKCanvas(output);

        if (flatten || pad || alpha == SKAlphaType.Opaque)
            canvas.Clear(new SKColor(options.BackgroundColor));
        else
            canvas.Clear(SKColors.Transparent);

        using var image = SKImage.FromBitmap(source);
        var src = new SKRect(plan.Source.X, plan.Source.Y, plan.Source.X + plan.Source.Width, plan.Source.Y + plan.Source.Height);
        var dest = new SKRect(plan.Destination.X, plan.Destination.Y, plan.Destination.X + plan.Destination.Width, plan.Destination.Y + plan.Destination.Height);
        var sampling = dest.Width < src.Width || dest.Height < src.Height
            ? new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear) // mipmaps avoid aliasing on big reductions
            : new SKSamplingOptions(SKCubicResampler.Mitchell);

        canvas.DrawImage(image, src, dest, sampling);
        canvas.Flush();
        return output;
    }


    void Encode(SKBitmap bitmap, ImageFormat format, ImageConvertOptions options, byte[] source, Stream output)
    {
        using var pixmap = bitmap.PeekPixels();
        switch (format)
        {
            case ImageFormat.Jpeg:
                WriteData(pixmap.Encode(new SKJpegEncoderOptions(options.Quality, SKJpegEncoderDownsample.Downsample420, SKJpegEncoderAlphaOption.Ignore)), output, format);
                break;

            case ImageFormat.Png:
                WriteData(pixmap.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.AllFilters, 9)), output, format);
                break;

            case ImageFormat.Webp:
                var webp = options.Lossless
                    ? new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossless, 100)
                    : new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossy, options.Quality);
                WriteData(pixmap.Encode(webp), output, format);
                break;

            case ImageFormat.Bmp:
                BmpEncoder.Encode(bitmap, output);
                break;

            case ImageFormat.Ico:
                IcoEncoder.Encode(pixmap, output);
                break;

            default:
                if (this.platform?.CanEncode(format) != true)
                    throw new NotSupportedException($"Encoding to {format} is not supported on this platform");

                var metadata = options.Metadata == MetadataMode.Strip && options.MetadataOverrides == null
                    ? null
                    : new PlatformMetadata(
                        options.Metadata == MetadataMode.Strip ? null : source,
                        options.Metadata == MetadataMode.PreserveExceptLocation,
                        options.AutoOrient,
                        options.MetadataOverrides
                    );
                this.platform.Encode(bitmap, format, options.Quality, metadata, output);
                break;
        }
    }


    static void WriteData(SKData? data, Stream output, ImageFormat format)
    {
        if (data == null)
            throw new InvalidOperationException($"Failed to encode {format} image");

        using (data)
            data.SaveTo(output);
    }


    static bool Swaps(SKEncodedOrigin origin)
        => origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;


    internal static SKBitmap Orient(SKBitmap bitmap, SKEncodedOrigin origin)
    {
        var (w, h) = Swaps(origin) ? (bitmap.Height, bitmap.Width) : (bitmap.Width, bitmap.Height);
        var rotated = new SKBitmap(new SKImageInfo(w, h, bitmap.ColorType, bitmap.AlphaType));
        using var canvas = new SKCanvas(rotated);

        switch (origin)
        {
            case SKEncodedOrigin.TopRight:      // mirrored horizontally
                canvas.Translate(w, 0);
                canvas.Scale(-1, 1);
                break;

            case SKEncodedOrigin.BottomRight:   // rotated 180
                canvas.Translate(w, h);
                canvas.RotateDegrees(180);
                break;

            case SKEncodedOrigin.BottomLeft:    // mirrored vertically
                canvas.Translate(0, h);
                canvas.Scale(1, -1);
                break;

            case SKEncodedOrigin.LeftTop:       // mirrored horizontally + rotated 270 CW
                canvas.Scale(-1, 1);
                canvas.RotateDegrees(90);
                break;

            case SKEncodedOrigin.RightTop:      // rotated 90 CW
                canvas.Translate(w, 0);
                canvas.RotateDegrees(90);
                break;

            case SKEncodedOrigin.RightBottom:   // mirrored horizontally + rotated 90 CW
                canvas.Translate(w, h);
                canvas.RotateDegrees(90);
                canvas.Scale(-1, 1);
                break;

            case SKEncodedOrigin.LeftBottom:    // rotated 270 CW
                canvas.Translate(0, h);
                canvas.RotateDegrees(270);
                break;
        }
        canvas.DrawBitmap(bitmap, 0, 0, SKSamplingOptions.Default);
        canvas.Flush();
        return rotated;
    }


    static async Task<byte[]> ReadAllAsync(Stream input, CancellationToken cancellationToken)
    {
        if (input is MemoryStream ms && ms.TryGetBuffer(out var segment) && ms.Position == 0)
            return segment.Count == segment.Array!.Length ? segment.Array : segment.ToArray();

        if (input.CanSeek)
        {
            // Its length is known: one array of exactly that, rather than a growing MemoryStream and a ToArray copy
            // (two to three times the file on the large object heap).
            var length = input.Length - input.Position;
            if (length > Array.MaxLength)
                throw new NotSupportedException($"The image is too large to read ({length:N0} bytes)");
            var data = new byte[length];
            await input.ReadExactlyAsync(data, cancellationToken).ConfigureAwait(false);
            return data;
        }

        using var copy = new MemoryStream();
        await input.CopyToAsync(copy, cancellationToken).ConfigureAwait(false);
        return copy.ToArray();
    }


    private static partial IPlatformImageCodec? CreatePlatformCodec();
}
