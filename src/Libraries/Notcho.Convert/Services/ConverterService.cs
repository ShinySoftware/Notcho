using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.DocumentConvert;
using Shiny.ImageConvert;
using Shiny.MovieConvert;
using ImageFormat = Shiny.ImageConvert.ImageFormat;

namespace Notcho.Services;

public enum ConvertKind
{
    Image,
    Document,
    Movie,
    Unknown
}

public enum ConvertState
{
    /// <summary>Being looked at: what it is, and what it can become.</summary>
    Reading,
    Ready,
    Converting,
    Done,
    Failed,
    /// <summary>Nothing here can read it.</summary>
    Unsupported
}

/// <summary>
/// How big the result is: the original size, no wider or taller than a size, or a share of the original's
/// size (for a picture or movie already smaller than the sizes). The aspect ratio is always kept.
/// </summary>
public enum ConvertSize
{
    Original,
    Large,
    Medium,
    Small,
    /// <summary>Three quarters of the original's width and height.</summary>
    ThreeQuarters,
    /// <summary>Half the original's width and height.</summary>
    Half,
    /// <summary>A quarter of the original's width and height.</summary>
    Quarter
}

/// <summary>How much detail the result keeps, for formats that give some up to be smaller (JPEG, HEIC, movies).</summary>
public enum ConvertQuality
{
    High,
    Medium,
    Low
}

/// <summary>A format a file can be converted to.</summary>
/// <param name="Id">The format's name in its library's enum (Png, Pdf, Mp4).</param>
/// <param name="Name">What's shown ("PNG", "Word", "MP4").</param>
public sealed record ConvertTarget(string Id, string Name, string Extension);

/// <summary>A file dropped on the converter, what it is, and how its conversion is going.</summary>
public sealed partial class ConvertItem
{
    public required string Id { get; init; }

    public required string Path { get; init; }

    public string Name => System.IO.Path.GetFileName(this.Path);

    public ConvertKind Kind { get; internal set; } = ConvertKind.Unknown;

    /// <summary>The format it's in ("JPEG", "Word", "MOV"); null until it's been read.</summary>
    public string? Format { get; internal set; }

    /// <summary>What else is worth knowing: its size in pixels, running time, file size.</summary>
    public string? Details { get; internal set; }

    public IReadOnlyList<ConvertTarget> Targets { get; internal set; } = [];

    public ConvertTarget? Target { get; internal set; }

    public ConvertSize Size { get; internal set; } = ConvertSize.Original;

    /// <summary>How much detail the result keeps, where its format gives some up (see <see cref="CanChooseQuality"/>).</summary>
    public ConvertQuality Quality { get; internal set; } = ConvertQuality.High;

    /// <summary>Its width and height in pixels, for the sizes it can shrink to; null until read, or when it can't be.</summary>
    public int? Width { get; internal set; }

    public int? Height { get; internal set; }

    /// <summary>A movie's running time, for a GIF's frame rate; null until read, and for anything else.</summary>
    public TimeSpan? Duration { get; internal set; }

    /// <summary>The original's size in bytes, and the result's once converted: how much smaller it came out.</summary>
    public long? SourceBytes { get; internal set; }

    public long? OutputBytes { get; internal set; }

    public ConvertState State { get; internal set; } = ConvertState.Reading;

    /// <summary>0..1 while converting, where the conversion reports it (movies).</summary>
    public double? Progress { get; internal set; }

    /// <summary>When the conversion started, for the time left.</summary>
    public DateTimeOffset? Started { get; internal set; }

    /// <summary>How long the rest should take, from how long the part done took: null until there's enough to go on.</summary>
    public TimeSpan? Remaining(DateTimeOffset now)
    {
        if (this.Progress is not { } p || this.Started is not { } started || p < 0.03)
            return null;
        var elapsed = now - started;
        return elapsed < TimeSpan.FromSeconds(2) ? null : elapsed * ((1 - p) / p);
    }

    public string? OutputPath { get; internal set; }

    public string? Error { get; internal set; }

    /// <summary>Whether a size can be chosen for it: images and movies.</summary>
    public bool CanResize => this.Kind is ConvertKind.Image or ConvertKind.Movie;

    /// <summary>The sizes worth offering: the original, and each that makes it smaller.</summary>
    public IReadOnlyList<ConvertSize> Sizes => ConverterService.Sizes(this.Kind, this.Width, this.Height);

    /// <summary>
    /// Whether a quality can be chosen for the format it's going to: movies, and pictures going to a format
    /// that gives up detail (JPEG, WebP, HEIC, AVIF). PNG and the other lossless formats keep every pixel, so
    /// a quality would do nothing for them.
    /// </summary>
    /// <remarks>Not for "(same)", which only rewrites the metadata: there's nothing re-encoded for a quality to apply to.</remarks>
    public bool CanChooseQuality => this.Target?.Id != ConverterService.SameFormat
        && (this.Kind == ConvertKind.Movie || (this.Kind == ConvertKind.Image && this.Target is { } target && ConverterService.IsLossy(target)));

    internal object? Source { get; set; }
}

/// <summary>
/// The Converter tab: files dropped on it are identified with the Shiny conversion libraries (images, documents
/// and movies), offered every format this computer can turn them into, and converted next to the original.
/// </summary>
/// <remarks>
/// One conversion runs at a time, off the main thread; what the tab shows changes on the main thread.
/// Output only appears once a conversion has succeeded: the libraries write to memory or a temporary file first.
/// </remarks>
[Singleton]
public sealed partial class ConverterService
{
    static readonly ConverterServiceLocalized L = new(Strings.For<ConverterService>());

    /// <summary>
    /// The longest edge for each size, for images and movies. A share of the original needs the original's
    /// width and height, and is null without them.
    /// </summary>
    public static int? Edge(ConvertSize size, ConvertKind kind, int? width = null, int? height = null) => (size, kind) switch
    {
        (ConvertSize.Large, ConvertKind.Image) => 2048,
        (ConvertSize.Medium, ConvertKind.Image) => 1280,
        (ConvertSize.Small, ConvertKind.Image) => 640,
        (ConvertSize.Large, ConvertKind.Movie) => 1920,
        (ConvertSize.Medium, ConvertKind.Movie) => 1280,
        (ConvertSize.Small, ConvertKind.Movie) => 854,
        (ConvertSize.ThreeQuarters or ConvertSize.Half or ConvertSize.Quarter, ConvertKind.Image or ConvertKind.Movie) when width > 0 && height > 0
            => Math.Max(1, (int)Math.Round(Math.Max(width.Value, height.Value) * Share(size))),
        _ => null
    };

    static double Share(ConvertSize size) => size switch
    {
        ConvertSize.ThreeQuarters => 0.75,
        ConvertSize.Half => 0.5,
        ConvertSize.Quarter => 0.25,
        _ => 1
    };

    public static string SizeName(ConvertSize size, ConvertKind kind, int? width = null, int? height = null) => size switch
    {
        ConvertSize.Original => L.OriginalSize,
        ConvertSize.ThreeQuarters or ConvertSize.Half or ConvertSize.Quarter => Edge(size, kind, width, height) is { } edge
            ? $"{Percent(size)} · {edge} px"
            : Percent(size),
        _ when kind == ConvertKind.Movie => size switch { ConvertSize.Large => "1080p", ConvertSize.Medium => "720p", _ => "480p" },
        _ => $"{Edge(size, kind)} px"
    };

    static string Percent(ConvertSize size) => $"{Share(size) * 100:0}%";

    /// <summary>
    /// The sizes worth offering, largest first: the original, then each size that comes out smaller than it,
    /// once each (a half that lands on 1080p is offered as 1080p). With the width and height unknown, the
    /// fixed sizes are all offered, as they can't be ruled out.
    /// </summary>
    public static IReadOnlyList<ConvertSize> Sizes(ConvertKind kind, int? width, int? height)
    {
        if (kind is not (ConvertKind.Image or ConvertKind.Movie))
            return [ConvertSize.Original];

        var longest = width > 0 && height > 0 ? Math.Max(width.Value, height.Value) : (int?)null;
        var smaller = Enum.GetValues<ConvertSize>()
            .Select(s => (Size: s, Edge: Edge(s, kind, width, height)))
            .Where(s => s.Edge is { } edge && (longest == null || edge < longest))
            .OrderByDescending(s => s.Edge)
            .DistinctBy(s => s.Edge)
            .Select(s => s.Size);
        return [ConvertSize.Original, .. smaller];
    }

    /// <summary>The size after this one in <paramref name="sizes"/>, round to the first again after the last.</summary>
    public static ConvertSize NextSize(IReadOnlyList<ConvertSize> sizes, ConvertSize size)
    {
        var at = sizes.ToList().IndexOf(size);
        return sizes.Count == 0 ? ConvertSize.Original : sizes[(at + 1) % sizes.Count];
    }

    public static string QualityName(ConvertQuality quality) => quality switch
    {
        ConvertQuality.Medium => L.MediumQuality,
        ConvertQuality.Low => L.LowQuality,
        _ => L.HighQuality
    };

    /// <summary>The library's 0..100 compression quality for a picture: high is the library's own default.</summary>
    public static int ImageQuality(ConvertQuality quality) => quality switch
    {
        ConvertQuality.Medium => 70,
        ConvertQuality.Low => 50,
        _ => 85
    };

    public static VideoQuality MovieQuality(ConvertQuality quality) => quality switch
    {
        ConvertQuality.Medium => VideoQuality.Medium,
        ConvertQuality.Low => VideoQuality.Low,
        _ => VideoQuality.High
    };

    /// <summary>Whether a picture target gives up detail to be smaller, and so honours a quality.</summary>
    public static bool IsLossy(ConvertTarget target) => Enum.TryParse<ImageFormat>(target.Id, out var format) && format.IsLossy();

    /// <summary>"1.2 MB, 73% smaller": the result's size against the original's.</summary>
    public static string Saving(long before, long after)
    {
        var size = Bytes(after);
        if (before <= 0)
            return size;
        var change = Math.Abs(1 - (double)after / before);
        return change < 0.005
            ? L.AboutSameSizeFormat(size)
            : after < before ? L.PercentSmallerFormat(size, $"{change * 100:0}") : L.PercentLargerFormat(size, $"{change * 100:0}");
    }

    readonly IImageConverter images = new ImageConverter();
    readonly IDocumentConverter documents = new DocumentConverter();
    readonly IMovieConverter movies = new MovieConverter();
    readonly List<ConvertItem> items = [];
    readonly SemaphoreSlim one = new(1, 1);
    readonly IDispatcher dispatcher;
    readonly ILogger<ConverterService> logger;
    readonly TimeProvider time;
    DateTimeOffset lastProgress;

    readonly ConvertSettings settings;

    public ConverterService(IDispatcher dispatcher, ILogger<ConverterService> logger, TimeProvider time, ConvertSettings settings)
    {
        this.dispatcher = dispatcher;
        this.logger = logger;
        this.time = time;
        this.settings = settings;
    }

    public IReadOnlyList<ConvertItem> Items => this.items;

    public DateTimeOffset Now => this.time.GetUtcNow();

    /// <summary>Something about a file changed, on the main thread.</summary>
    public event EventHandler? Changed;

    /// <summary>What each kind reads here, for the empty tab.</summary>
    public string ReadsImages => String.Join(", ", Enum.GetValues<ImageFormat>().Where(this.images.CanDecode).Select(ImageName));

    public string ReadsDocuments => String.Join(", ", Enum.GetValues<DocumentType>().Where(this.documents.CanRead).Select(DocumentName));

    public string ReadsMovies => String.Join(", ", Enum.GetValues<VideoContainer>().Select(c => c.ToString().ToUpperInvariant()));

    void OnChanged()
    {
        if (this.dispatcher.IsDispatchRequired)
            this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));
        else
            this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Adds files (folders are passed over) and works out what each one is.</summary>
    public void Add(IEnumerable<string> paths)
    {
        var added = paths
            .Where(File.Exists)
            .Where(p => this.items.All(i => i.Path != p))
            .Select(p => new ConvertItem { Id = Guid.NewGuid().ToString("N"), Path = p, Quality = this.LastQuality })
            .ToList();
        if (added.Count == 0)
            return;
        this.items.InsertRange(0, added);
        this.OnChanged();
        foreach (var item in added)
            _ = Task.Run(() => this.IdentifyAsync(item));
    }

    public void Remove(string id)
    {
        if (this.items.RemoveAll(i => i.Id == id && i.State != ConvertState.Converting) > 0)
            this.OnChanged();
    }

    /// <summary>Takes away everything that isn't converting.</summary>
    public void Clear()
    {
        if (this.items.RemoveAll(i => i.State != ConvertState.Converting) > 0)
            this.OnChanged();
    }

    public void Choose(string id, ConvertTarget target)
    {
        if (this.Find(id) is not { } item || item.State is ConvertState.Converting or ConvertState.Reading)
            return;
        item.Target = target;
        if (item.State is ConvertState.Done or ConvertState.Failed)
            item.State = ConvertState.Ready;
        this.OnChanged();
    }

    public void Choose(string id, ConvertSize size)
    {
        if (this.Find(id) is not { } item || item.State is ConvertState.Converting or ConvertState.Reading)
            return;
        item.Size = size;
        if (item.State is ConvertState.Done or ConvertState.Failed)
            item.State = ConvertState.Ready;
        this.OnChanged();
    }

    /// <summary>Chooses how much detail it keeps, and remembers it for the next files dropped.</summary>
    public void Choose(string id, ConvertQuality quality)
    {
        if (this.Find(id) is not { } item || item.State is ConvertState.Converting or ConvertState.Reading)
            return;
        item.Quality = quality;
        this.settings.ConverterQuality = quality.ToString();
        if (item.State is ConvertState.Done or ConvertState.Failed)
            item.State = ConvertState.Ready;
        this.OnChanged();
    }

    /// <summary>The quality last chosen, which new files start with.</summary>
    ConvertQuality LastQuality => Enum.TryParse<ConvertQuality>(this.settings.ConverterQuality, out var quality) ? quality : ConvertQuality.High;

    ConvertItem? Find(string id) => this.items.FirstOrDefault(i => i.Id == id);

    // ---------------------------------------------------------------------------------------------
    // What a file is
    // ---------------------------------------------------------------------------------------------

    async Task IdentifyAsync(ConvertItem item)
    {
        try
        {
            var size = new FileInfo(item.Path).Length;
            item.SourceBytes = size;
            // Named like a movie (a GIF aside, which may be a still picture): taken as one before the image reader
            // looks at it. The reader only sniffs a file's header, but there's no need to open a movie for it.
            var movieByName = VideoContainerExtensions.TryParseFromPath(item.Path, out var named) && named != VideoContainer.Gif;
            var identified = movieByName
                ? await this.TryMovieAsync(item, size) || await this.TryImageAsync(item, size) || await this.TryDocumentAsync(item, size)
                : await this.TryImageAsync(item, size) || await this.TryMovieAsync(item, size) || await this.TryDocumentAsync(item, size);
            await this.ReadMetadataAsync(item);
            if (!identified)
            {
                item.State = ConvertState.Unsupported;
                item.Details = L.CantConvertKindFormat(Bytes(size));
            }
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't read {File} for the converter", item.Path);
            item.State = ConvertState.Unsupported;
            item.Details = ex.Message;
        }
        this.OnChanged();
    }

    async Task<bool> TryImageAsync(ConvertItem item, long size)
    {
        var byName = ImageFormatExtensions.TryParseFromPath(item.Path, out var named);
        ImageInfo info;
        try
        {
            info = await this.images.GetInfoAsync(item.Path);
        }
        catch (Exception) when (!byName)
        {
            return false;
        }
        catch (Exception ex)
        {
            // Named like an image, but nothing here can read it (HEIC off Apple, say).
            item.Kind = ConvertKind.Image;
            item.Format = ImageName(named);
            item.State = ConvertState.Unsupported;
            item.Details = $"{Bytes(size)} · {ex.Message}";
            return true;
        }

        // An animated GIF is converted as a movie is, frames and all (to a smaller GIF, or an MP4 a fraction of its
        // size), wherever that can be done: as a picture, only its first frame would come out.
        if (info.Format == ImageFormat.Gif && info.FrameCount > 1 && this.movies.CanConvert(VideoContainer.Gif, VideoContainer.Gif))
            return false;

        item.Kind = ConvertKind.Image;
        item.Source = info.Format;
        item.Format = ImageName(info.Format);
        item.Details = $"{info.Width} × {info.Height}{(info.FrameCount > 1 ? L.FramesFormat(info.FrameCount) : "")} · {Bytes(size)}";
        item.Width = info.Width;
        item.Height = info.Height;
        item.Targets = Enum.GetValues<ImageFormat>()
            .Where(f => f != info.Format && this.images.CanEncode(f))
            .Select(f => new ConvertTarget(f.ToString(), ImageName(f), f.GetFileExtension()))
            .Concat(this.SameImageFormat(info.Format))
            .ToList();
        this.Ready(item);
        return true;
    }

    async Task<bool> TryMovieAsync(ConvertItem item, long size)
    {
        if (!VideoContainerExtensions.TryParseFromPath(item.Path, out var container))
            return false;

        item.Kind = ConvertKind.Movie;
        item.Format = container.ToString().ToUpperInvariant();
        item.Source = container;
        try
        {
            var info = await this.movies.GetInfoAsync(item.Path);
            var actual = info.Container ?? container;
            item.Source = actual;
            item.Format = actual.ToString().ToUpperInvariant();
            item.Details = $"{Duration(info.Duration)}{(info.HasVideo ? $" · {info.Width} × {info.Height}" : "")} · {Bytes(size)}";
            item.Duration = info.Duration;
            if (info.HasVideo)
            {
                item.Width = info.Width;
                item.Height = info.Height;
            }
        }
        catch (Exception ex)
        {
            // Reading MKV, AVI and WebM needs ffprobe; the file can still convert where ffmpeg is.
            this.logger.LogInformation(ex, "No movie info for {File}", item.Path);
            item.Details = Bytes(size);
        }

        var from = (VideoContainer)item.Source;
        // The same container too: converting to it makes a smaller copy (a lower size or quality).
        item.Targets = Enum.GetValues<VideoContainer>()
            .Where(c => this.movies.CanConvert(from, c))
            .Select(c => new ConvertTarget(c.ToString(), c == from ? L.SmallerFormat(c.ToString().ToUpperInvariant()) : c.ToString().ToUpperInvariant(), c.GetFileExtension()))
            .ToList();
        if (item.Targets.Count == 0)
        {
            item.State = ConvertState.Unsupported;
            item.Details = L.NeedsFfmpegFormat(item.Details ?? "", item.Format ?? "");
            return true;
        }
        this.Ready(item);
        return true;
    }

    async Task<bool> TryDocumentAsync(ConvertItem item, long size)
    {
        DocumentType? type;
        await using (var stream = File.OpenRead(item.Path))
            type = await this.documents.DetectFormatAsync(stream);
        if (type == null && DocumentTypeExtensions.TryParseFromPath(item.Path, out var named))
            type = named;
        if (type is not { } source || !this.documents.CanRead(source))
            return false;

        item.Kind = ConvertKind.Document;
        item.Source = source;
        item.Format = DocumentName(source);
        item.Details = Bytes(size);
        item.Targets = Enum.GetValues<DocumentType>()
            .Where(t => t != source && this.documents.CanWrite(t))
            .Select(t => new ConvertTarget(t.ToString(), DocumentName(t), t.GetFileExtension()))
            .ToList();
        this.Ready(item);
        return true;
    }

    /// <summary>
    /// The picture's own format, last, as movies offer theirs: converting to it makes a smaller copy, at a lower
    /// quality or a smaller size (a lossless format only shrinks with the size).
    /// </summary>
    IEnumerable<ConvertTarget> SameImageFormat(ImageFormat format)
    {
        if (!this.images.CanEncode(format))
            return [];
        var name = format.IsLossy() ? L.SmallerFormat(ImageName(format)) : L.ResizedFormat(ImageName(format));
        return [new ConvertTarget(format.ToString(), name, format.GetFileExtension())];
    }

    void Ready(ConvertItem item)
    {
        item.Target = item.Targets.FirstOrDefault();
        item.State = item.Target == null ? ConvertState.Unsupported : ConvertState.Ready;
    }

    // ---------------------------------------------------------------------------------------------
    // Converting
    // ---------------------------------------------------------------------------------------------

    /// <summary>Converts every file that's ready, one after another.</summary>
    public async Task ConvertAllAsync()
    {
        foreach (var item in this.items.Where(i => i.State == ConvertState.Ready).ToList())
            await this.ConvertAsync(item.Id);
    }

    public async Task ConvertAsync(string id)
    {
        if (this.Find(id) is not { Target: { } target } item || item.State is ConvertState.Converting or ConvertState.Reading or ConvertState.Unsupported)
            return;

        item.State = ConvertState.Converting;
        item.Progress = null;
        item.Error = null;
        item.OutputBytes = null;
        this.OnChanged();

        await this.one.WaitAsync();
        item.Started = this.time.GetUtcNow();
        this.OnChanged();
        try
        {
            var output = OutputPath(item.Path, target.Extension);
            await Task.Run(() => this.RunWithMetadataAsync(item, target, output));
            item.OutputPath = output;
            item.OutputBytes = new FileInfo(output).Length;
            item.State = ConvertState.Done;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Converting {File} to {Target} failed", item.Path, target.Name);
            item.State = ConvertState.Failed;
            item.Error = ex.Message;
        }
        finally
        {
            this.one.Release();
            item.Progress = null;
            item.Started = null;
            this.OnChanged();
        }
    }

    Task RunAsync(ConvertItem item, ConvertTarget target, string output)
    {
        var edge = Edge(item.Size, item.Kind, item.Width, item.Height);
        switch (item.Kind)
        {
            case ConvertKind.Image:
                var format = Enum.Parse<ImageFormat>(target.Id);
                return this.images.ConvertFileAsync(item.Path, output, this.WithMetadata(item, new ImageConvertOptions { Format = format, Width = edge, Height = edge, Quality = ImageQuality(item.Quality) }));

            case ConvertKind.Document:
                return this.documents.ConvertFileAsync(item.Path, output, this.WithMetadata(item, DocumentConvertOptions.Default));

            default:
                var progress = new Progress<double>(p =>
                {
                    item.Progress = p;
                    // A redraw a few times a second is plenty.
                    var now = this.time.GetUtcNow();
                    if (now - this.lastProgress < TimeSpan.FromMilliseconds(400))
                        return;
                    this.lastProgress = now;
                    this.OnChanged();
                });
                var container = Enum.Parse<VideoContainer>(target.Id);
                var options = new MovieConvertOptions
                {
                    Container = container,
                    Width = edge,
                    Height = edge,
                    Quality = MovieQuality(item.Quality),
                    // A GIF's size is mostly its frames: fewer a second for a lower quality or a longer clip.
                    FrameRate = container == VideoContainer.Gif ? GifPlan.FrameRate(item.Duration ?? TimeSpan.Zero, item.Quality) : null
                };
                return this.movies.ConvertAsync(item.Path, output, this.WithMetadata(item, options), progress);
        }
    }

    /// <summary>
    /// Next to the original with the new extension; "name (2).ext" and on when that's taken. In Downloads when
    /// the original's folder can't be written to.
    /// </summary>
    static string OutputPath(string source, string extension)
    {
        var folder = System.IO.Path.GetDirectoryName(source)!;
        if (!CanWrite(folder))
            folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        var name = System.IO.Path.GetFileNameWithoutExtension(source);
        var path = System.IO.Path.Combine(folder, name + extension);
        var n = 2;
        while (File.Exists(path))
            path = System.IO.Path.Combine(folder, $"{name} ({n++}){extension}");
        return path;
    }

    static bool CanWrite(string folder)
    {
        try
        {
            var probe = System.IO.Path.Combine(folder, $".notcho-{Guid.NewGuid():N}");
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Names
    // ---------------------------------------------------------------------------------------------

    static string ImageName(ImageFormat format) => format switch
    {
        ImageFormat.Jpeg => "JPEG",
        ImageFormat.Png => "PNG",
        ImageFormat.Webp => "WebP",
        ImageFormat.Gif => "GIF",
        ImageFormat.Bmp => "BMP",
        ImageFormat.Ico => "ICO",
        ImageFormat.Heic => "HEIC",
        _ => format.ToString().ToUpperInvariant()
    };

    static string DocumentName(DocumentType type) => type switch
    {
        DocumentType.Docx => "Word",
        DocumentType.Xlsx => "Excel",
        DocumentType.Csv => "CSV",
        DocumentType.Html => "HTML",
        DocumentType.Pdf => "PDF",
        DocumentType.Markdown => "Markdown",
        _ => L.Text
    };

    public static string Bytes(long bytes) => ByteText.FileSize(bytes);

    static string Duration(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
}
