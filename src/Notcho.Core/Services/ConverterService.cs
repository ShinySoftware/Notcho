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

/// <summary>How big the result is: the original size, or no wider or taller than a size.</summary>
public enum ConvertSize
{
    Original,
    Large,
    Medium,
    Small
}

/// <summary>A format a file can be converted to.</summary>
/// <param name="Id">The format's name in its library's enum (Png, Pdf, Mp4).</param>
/// <param name="Name">What's shown ("PNG", "Word", "MP4").</param>
public sealed record ConvertTarget(string Id, string Name, string Extension);

/// <summary>A file dropped on the converter, what it is, and how its conversion is going.</summary>
public sealed class ConvertItem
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
public sealed class ConverterService
{
    /// <summary>The longest edge for each size, for images and movies.</summary>
    static int? Edge(ConvertSize size, ConvertKind kind) => (size, kind) switch
    {
        (ConvertSize.Large, ConvertKind.Image) => 2048,
        (ConvertSize.Medium, ConvertKind.Image) => 1280,
        (ConvertSize.Small, ConvertKind.Image) => 640,
        (ConvertSize.Large, ConvertKind.Movie) => 1920,
        (ConvertSize.Medium, ConvertKind.Movie) => 1280,
        (ConvertSize.Small, ConvertKind.Movie) => 854,
        _ => null
    };

    public static string SizeName(ConvertSize size, ConvertKind kind) => size == ConvertSize.Original
        ? "Original size"
        : kind == ConvertKind.Movie
            ? size switch { ConvertSize.Large => "1080p", ConvertSize.Medium => "720p", _ => "480p" }
            : $"{Edge(size, kind)} px";

    readonly IImageConverter images = new ImageConverter();
    readonly IDocumentConverter documents = new DocumentConverter();
    readonly IMovieConverter movies = new MovieConverter();
    readonly List<ConvertItem> items = [];
    readonly SemaphoreSlim one = new(1, 1);
    readonly IDispatcher dispatcher;
    readonly ILogger<ConverterService> logger;
    readonly TimeProvider time;
    DateTimeOffset lastProgress;

    public ConverterService(IDispatcher dispatcher, ILogger<ConverterService> logger, TimeProvider time)
    {
        this.dispatcher = dispatcher;
        this.logger = logger;
        this.time = time;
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
            .Select(p => new ConvertItem { Id = Guid.NewGuid().ToString("N"), Path = p })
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

    ConvertItem? Find(string id) => this.items.FirstOrDefault(i => i.Id == id);

    // ---------------------------------------------------------------------------------------------
    // What a file is
    // ---------------------------------------------------------------------------------------------

    async Task IdentifyAsync(ConvertItem item)
    {
        try
        {
            var size = new FileInfo(item.Path).Length;
            var identified = await this.TryImageAsync(item, size)
                || await this.TryMovieAsync(item, size)
                || await this.TryDocumentAsync(item, size);
            if (!identified)
            {
                item.State = ConvertState.Unsupported;
                item.Details = $"{Bytes(size)} · nothing here converts this kind of file";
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

        item.Kind = ConvertKind.Image;
        item.Source = info.Format;
        item.Format = ImageName(info.Format);
        item.Details = $"{info.Width} × {info.Height}{(info.FrameCount > 1 ? $" · {info.FrameCount} frames" : "")} · {Bytes(size)}";
        item.Targets = Enum.GetValues<ImageFormat>()
            .Where(f => f != info.Format && this.images.CanEncode(f))
            .Select(f => new ConvertTarget(f.ToString(), ImageName(f), f.GetFileExtension()))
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
            .Select(c => new ConvertTarget(c.ToString(), c == from ? $"{c.ToString().ToUpperInvariant()} (smaller)" : c.ToString().ToUpperInvariant(), c.GetFileExtension()))
            .ToList();
        if (item.Targets.Count == 0)
        {
            item.State = ConvertState.Unsupported;
            item.Details = $"{item.Details} · converting {item.Format} needs ffmpeg installed";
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
        this.OnChanged();

        await this.one.WaitAsync();
        item.Started = this.time.GetUtcNow();
        this.OnChanged();
        try
        {
            var output = OutputPath(item.Path, target.Extension);
            await Task.Run(() => this.RunAsync(item, target, output));
            item.OutputPath = output;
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
        var edge = Edge(item.Size, item.Kind);
        switch (item.Kind)
        {
            case ConvertKind.Image:
                var format = Enum.Parse<ImageFormat>(target.Id);
                return this.images.ConvertFileAsync(item.Path, output, new ImageConvertOptions { Format = format, Width = edge, Height = edge });

            case ConvertKind.Document:
                return this.documents.ConvertFileAsync(item.Path, output);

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
                var options = new MovieConvertOptions
                {
                    Container = Enum.Parse<VideoContainer>(target.Id),
                    Width = edge,
                    Height = edge,
                    Quality = item.Size == ConvertSize.Original ? VideoQuality.High : VideoQuality.Medium
                };
                return this.movies.ConvertAsync(item.Path, output, options, progress);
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
        _ => "Text"
    };

    public static string Bytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024:0.#} MB",
        _ => $"{bytes / 1024.0 / 1024 / 1024:0.##} GB"
    };

    static string Duration(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
}
