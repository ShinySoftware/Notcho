using SkiaSharp;

namespace Notcho.Share.Server;

/// <summary>
/// Small pictures of the shared folder's pictures (and a set's), for the page's grid and its rows: made here with
/// SkiaSharp, which every head ships, so a visitor's browser never has to fetch a whole photo to show a tile of it.
/// A few at a time (a page asks for a screenful at once), kept a while in memory by file, size and time, and never
/// written anywhere. What SkiaSharp can't read (a HEIC, a RAW) gets the kind's icon on the page instead.
/// </summary>
sealed class ShareThumbnails
{
    /// <summary>What's read for a thumbnail: the formats SkiaSharp decodes on every head.</summary>
    static readonly HashSet<string> Readable = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp" };

    /// <summary>A file bigger than this is passed over: reading it for a tile would cost more than the tile is worth.</summary>
    const long MostBytes = 200L * 1024 * 1024;

    /// <summary>
    /// A picture of this many pixels or more is passed over, a bound on the memory a crafted file can ask for; one
    /// that can only be decoded whole at full size is held to <see cref="MostWholePixels"/> (four bytes a pixel).
    /// </summary>
    const long MostPixels = 250_000_000;
    const long MostWholePixels = 50_000_000;

    /// <summary>The longest side a thumbnail gets, as a multiple of the size asked for, so a panorama stays a small file.</summary>
    const int MostStretch = 3;

    /// <summary>How much memory the made thumbnails may take, the least recently asked for going first.</summary>
    const long CacheBytes = 48L * 1024 * 1024;

    /// <summary>How many of the thumbnail's rows each strip of a big image is decoded for, a strip at a time.</summary>
    const int RowsPerStrip = 16;

    static readonly SKSamplingOptions Sampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    readonly SemaphoreSlim making = new(Math.Clamp(Environment.ProcessorCount / 2, 1, 4));
    readonly Lock gate = new();
    readonly Dictionary<string, LinkedListNode<(string Key, ShareThumbnail Thumbnail)>> cached = new(StringComparer.Ordinal);
    readonly LinkedList<(string Key, ShareThumbnail Thumbnail)> recent = new();
    long cachedBytes;

    /// <summary>Whether a thumbnail of a file of this name is made at all; the listing says so for each file.</summary>
    public static bool CanMake(string name) => Readable.Contains(Path.GetExtension(name));

    /// <summary>
    /// What the browser's copy of this thumbnail is known by: the file's length and time, and the size, so a file
    /// changed on the computer is fetched again.
    /// </summary>
    public static string ETagOf(FileInfo file, int size)
        => $"\"t{file.Length:x}-{file.LastWriteTimeUtc.Ticks:x}-{size}\"";

    /// <summary>
    /// A thumbnail covering a square of <paramref name="size"/> pixels, upright as the camera saw it; null when the
    /// file can't be read as a picture. Slow for a big picture, so it's made on the thread pool, a few at a time.
    /// </summary>
    public async Task<ShareThumbnail?> MakeAsync(FileInfo file, int size, CancellationToken cancellationToken)
    {
        if (!CanMake(file.Name) || file.Length > MostBytes)
            return null;

        var key = $"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}|{size}";
        var kept = this.Cached(key);
        if (kept != null)
            return kept;

        await this.making.WaitAsync(cancellationToken);
        try
        {
            // Asked for twice at once (a list and a grid), the second finds the first's.
            kept = this.Cached(key);
            if (kept != null)
                return kept;
            var made = await Task.Run(() => Make(file.FullName, size), cancellationToken);
            if (made != null)
                this.Keep(key, made);
            return made;
        }
        finally
        {
            this.making.Release();
        }
    }

    ShareThumbnail? Cached(string key)
    {
        lock (this.gate)
        {
            if (!this.cached.TryGetValue(key, out var node))
                return null;
            this.recent.Remove(node);
            this.recent.AddFirst(node);
            return node.Value.Thumbnail;
        }
    }

    void Keep(string key, ShareThumbnail thumbnail)
    {
        lock (this.gate)
        {
            if (this.cached.ContainsKey(key))
                return;
            this.cached[key] = this.recent.AddFirst((key, thumbnail));
            this.cachedBytes += thumbnail.Bytes.Length;
            while (this.cachedBytes > CacheBytes && this.recent.Last is { } oldest)
            {
                this.recent.RemoveLast();
                this.cached.Remove(oldest.Value.Key);
                this.cachedBytes -= oldest.Value.Thumbnail.Bytes.Length;
            }
        }
    }

    /// <summary>
    /// The picture at <paramref name="path"/> shrunk to cover a square of <paramref name="size"/>, as a JPEG (or a
    /// PNG where it's see-through), or null when it can't be read.
    /// </summary>
    /// <remarks>
    /// Decoded no bigger than needed where the format can (JPEG, WebP), else a strip of rows at a time where it can
    /// (PNG), drawing each strip down as it goes, and only else the whole picture at once (a GIF, a BMP).
    /// </remarks>
    internal static ShareThumbnail? Make(string path, int size)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, FileOptions.SequentialScan);
            using var codec = SKCodec.Create(new SKManagedStream(stream, false));
            if (codec == null)
                return null;

            var width = codec.Info.Width;
            var height = codec.Info.Height;
            if (width <= 0 || height <= 0 || (long)width * height >= MostPixels)
                return null;

            // Covering the square: the shorter side at the size asked for, the longer held to a few times that.
            var scale = Math.Min(1.0, (double)size / Math.Min(width, height));
            scale = Math.Min(scale, (double)size * MostStretch / Math.Max(width, height));
            var target = new SKSizeI(Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
            var opaque = codec.Info.AlphaType == SKAlphaType.Opaque;
            var alpha = opaque ? SKAlphaType.Opaque : SKAlphaType.Premul;

            using var small = new SKBitmap(new SKImageInfo(target.Width, target.Height, SKImageInfo.PlatformColorType, alpha));
            using (var canvas = new SKCanvas(small))
            {
                canvas.Clear(SKColors.Transparent);
                var drawn = DrawScaled(codec, canvas, target, scale, alpha)
                    || DrawInStrips(codec, canvas, target, alpha)
                    || ((long)width * height < MostWholePixels && DrawWhole(codec, canvas, target, alpha));
                if (!drawn)
                    return null;
                canvas.Flush();
            }

            using var upright = Upright(small, codec.EncodedOrigin);
            using var image = SKImage.FromBitmap(upright);
            using var encoded = opaque ? image.Encode(SKEncodedImageFormat.Jpeg, 82) : image.Encode(SKEncodedImageFormat.Png, 100);
            return encoded == null ? null : new ShareThumbnail(encoded.ToArray(), opaque ? "image/jpeg" : "image/png");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Decoded no bigger than the thumbnail needs, where the format can do that as it decodes (JPEG, WebP).</summary>
    static bool DrawScaled(SKCodec codec, SKCanvas canvas, SKSizeI target, double scale, SKAlphaType alpha)
    {
        var decoded = codec.GetScaledDimensions((float)scale);
        var smaller = decoded.Width < codec.Info.Width && decoded.Width >= target.Width && decoded.Height >= target.Height;
        return smaller && Draw(codec, canvas, target, new SKImageInfo(decoded.Width, decoded.Height, SKImageInfo.PlatformColorType, alpha));
    }

    /// <summary>A strip of rows at a time (PNG, JPEG), each drawn down to its share of the thumbnail's rows, so only a strip is held.</summary>
    static bool DrawInStrips(SKCodec codec, SKCanvas canvas, SKSizeI target, SKAlphaType alpha)
    {
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKImageInfo.PlatformColorType, alpha);
        if (codec.StartScanlineDecode(info) != SKCodecResult.Success || codec.ScanlineOrder != SKCodecScanlineOrder.TopDown)
            return false;

        var stripRows = Math.Max(1, (int)Math.Ceiling((double)info.Height * RowsPerStrip / target.Height));
        using var strip = new SKBitmap(new SKImageInfo(info.Width, stripRows, info.ColorType, alpha));
        var top = 0;
        while (top < info.Height)
        {
            var rows = Math.Min(stripRows, info.Height - top);
            var read = codec.GetScanlines(strip.GetPixels(), rows, strip.RowBytes);
            if (read <= 0)
                return top > 0;

            using (var image = SKImage.FromBitmap(strip))
            {
                var y0 = (float)top * target.Height / info.Height;
                var y1 = (float)(top + read) * target.Height / info.Height;
                canvas.DrawImage(image, new SKRect(0, 0, info.Width, read), new SKRect(0, y0, target.Width, y1), Sampling);
            }
            top += read;
        }
        return true;
    }

    /// <summary>At full size, where neither works (an interlaced PNG, a GIF, a BMP).</summary>
    static bool DrawWhole(SKCodec codec, SKCanvas canvas, SKSizeI target, SKAlphaType alpha)
        => Draw(codec, canvas, target, new SKImageInfo(codec.Info.Width, codec.Info.Height, SKImageInfo.PlatformColorType, alpha));

    static bool Draw(SKCodec codec, SKCanvas canvas, SKSizeI target, SKImageInfo info)
    {
        using var bitmap = new SKBitmap(info);
        var result = codec.GetPixels(info, bitmap.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
            return false;

        using var image = SKImage.FromBitmap(bitmap);
        canvas.DrawImage(image, new SKRect(0, 0, target.Width, target.Height), Sampling);
        return true;
    }

    /// <summary>
    /// The thumbnail turned as the file's EXIF orientation says (a phone's photo is stored sideways and marked so),
    /// as browsers show the photo itself; a copy either way, so the caller always has one to let go of.
    /// </summary>
    static SKBitmap Upright(SKBitmap bitmap, SKEncodedOrigin origin)
    {
        var sideways = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var width = sideways ? bitmap.Height : bitmap.Width;
        var height = sideways ? bitmap.Width : bitmap.Height;
        var turned = new SKBitmap(new SKImageInfo(width, height, bitmap.ColorType, bitmap.AlphaType));
        using var canvas = new SKCanvas(turned);
        canvas.Clear(SKColors.Transparent);
        canvas.SetMatrix(OriginMatrix(origin, bitmap.Width, bitmap.Height));
        using (var image = SKImage.FromBitmap(bitmap))
            canvas.DrawImage(image, 0, 0, Sampling);
        canvas.Flush();
        return turned;
    }

    /// <summary>What takes a picture of <paramref name="w"/> by <paramref name="h"/> stored at this origin to upright.</summary>
    internal static SKMatrix OriginMatrix(SKEncodedOrigin origin, int w, int h) => origin switch
    {
        SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
        SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
        SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
        _ => SKMatrix.Identity
    };
}

/// <summary>A made thumbnail: its bytes and what they are.</summary>
sealed record ShareThumbnail(byte[] Bytes, string ContentType);
