using AGUI.Abstractions;
using Microsoft.Extensions.Logging;
using Shiny.AiConversation.AgUi;
using Shiny.ImageConvert;
using ImageFormat = Shiny.ImageConvert.ImageFormat;
using ResizeMode = Shiny.ImageConvert.ResizeMode;

namespace Notcho.Services;

/// <summary>A file waiting to go with the next message, or gone with one: its name, its type and its bytes.</summary>
public sealed record AssistantAttachment(string Id, string Name, string MediaType, byte[] Data)
{
    public bool IsImage => AttachmentFiles.IsImage(this.MediaType);

    /// <summary>As a part of an AG-UI user message: an image, or a document (a PDF, a text file).</summary>
    public AGUIInputContent ToPart() => this.IsImage
        ? AgUiAttachments.Image(this.Data, this.MediaType, this.Name)
        : AgUiAttachments.Document(this.Data, this.MediaType, this.Name);
}

/// <summary>Why a file can't be attached.</summary>
public enum AttachmentProblem { None, Folder, TooBig, NotSupported, Unreadable }

/// <summary>
/// What kind of file the Assistant can take, and as what: the arithmetic of <see cref="AssistantAttachments"/>, pure so
/// it's tested. Images the services read (PNG, JPEG, GIF, WebP) go as they are when small enough; other images (HEIC,
/// TIFF, BMP) and big ones are made a JPEG or PNG first, where the platform can (<see cref="NeedsShrinking"/>). PDFs go as
/// documents, and text files (code, notes, data) as their text.
/// </summary>
public static class AttachmentFiles
{
    /// <summary>The most a file may be: big enough for a long PDF, small enough to send.</summary>
    public const long MaxBytes = 20 * 1024 * 1024;

    /// <summary>The most a text file may be: the model is given at most <see cref="AgUiAttachments.MaxTextLength"/> characters of it.</summary>
    public const long MaxTextBytes = 2 * 1024 * 1024;

    /// <summary>The longest side an image is sent at; past it, it's made smaller (Claude reads images up to about this).</summary>
    public const int MaxImageSide = 2048;

    /// <summary>The most an image may be as sent (Claude's limit is 5 MB).</summary>
    public const long MaxImageBytes = 4 * 1024 * 1024;

    static readonly Dictionary<string, string> Images = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".gif"] = "image/gif", [".webp"] = "image/webp",
        [".heic"] = "image/heic", [".heif"] = "image/heif", [".tif"] = "image/tiff", [".tiff"] = "image/tiff", [".bmp"] = "image/bmp"
    };

    /// <summary>The images the services take as they are.</summary>
    static readonly HashSet<string> SentAsTheyAre = new(StringComparer.OrdinalIgnoreCase) { "image/png", "image/jpeg", "image/gif", "image/webp" };

    static readonly Dictionary<string, string> Texts = new(StringComparer.OrdinalIgnoreCase)
    {
        [".txt"] = "text/plain", [".md"] = "text/markdown", [".markdown"] = "text/markdown", [".csv"] = "text/csv", [".tsv"] = "text/tab-separated-values",
        [".json"] = "application/json", [".xml"] = "application/xml", [".yaml"] = "application/yaml", [".yml"] = "application/yaml",
        [".toml"] = "application/toml", [".html"] = "text/html", [".htm"] = "text/html", [".css"] = "text/css", [".js"] = "application/javascript",
        [".ts"] = "application/typescript", [".sh"] = "application/x-sh", [".sql"] = "application/sql", [".log"] = "text/plain", [".ini"] = "text/plain",
        [".cs"] = "text/x-csharp", [".fs"] = "text/plain", [".vb"] = "text/plain", [".py"] = "text/x-python", [".rb"] = "text/plain",
        [".go"] = "text/plain", [".rs"] = "text/plain", [".java"] = "text/plain", [".kt"] = "text/plain", [".swift"] = "text/plain",
        [".m"] = "text/plain", [".h"] = "text/plain", [".c"] = "text/plain", [".cpp"] = "text/plain", [".hpp"] = "text/plain",
        [".php"] = "text/plain", [".xaml"] = "application/xml", [".csproj"] = "application/xml", [".props"] = "application/xml",
        [".targets"] = "application/xml", [".sln"] = "text/plain", [".slnx"] = "application/xml", [".plist"] = "application/xml",
        [".svg"] = "image/svg+xml", [".razor"] = "text/plain", [".tsx"] = "text/plain", [".jsx"] = "text/plain", [".vue"] = "text/plain",
        [".env"] = "text/plain", [".gitignore"] = "text/plain", [".editorconfig"] = "text/plain", [".rtf"] = "text/rtf"
    };

    /// <summary>The media type a file is sent as, by its extension; null when it isn't one the Assistant takes.</summary>
    public static string? MediaTypeOf(string path)
    {
        var extension = Path.GetExtension(path);
        if (extension.Length == 0)
            return null;
        if (extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            return "application/pdf";
        if (Images.TryGetValue(extension, out var image))
            return image;
        return Texts.TryGetValue(extension, out var text) ? text : null;
    }

    /// <summary>SVG is text, though its type says image: the model reads its markup.</summary>
    public static bool IsImage(string mediaType)
        => mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) && !mediaType.Equals("image/svg+xml", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a file of this type and size can be attached, and if not, why.</summary>
    public static AttachmentProblem Check(string? mediaType, long length)
    {
        if (mediaType == null)
            return AttachmentProblem.NotSupported;
        if (length > MaxBytes || (!IsImage(mediaType) && AgUiAttachments.IsText(mediaType) && length > MaxTextBytes))
            return AttachmentProblem.TooBig;
        return AttachmentProblem.None;
    }

    /// <summary>An image has to be made a JPEG or PNG first: a type the services don't read, too many bytes, or too big a side.</summary>
    public static bool NeedsShrinking(string mediaType, long length, int width, int height)
        => !SentAsTheyAre.Contains(mediaType) || length > MaxImageBytes || Math.Max(width, height) > MaxImageSide;

    /// <summary>The name an image keeps once it's made a JPEG or PNG: the same, with the new extension.</summary>
    public static string Renamed(string name, string extension) => Path.GetFileNameWithoutExtension(name) + extension;

    /// <summary>
    /// How screenshots are named where they're saved: macOS's, in the languages it names them in (and its older name),
    /// Windows' Snipping Tool's, and CleanShot's.
    /// </summary>
    static readonly string[] ScreenshotNames =
    [
        "Screenshot", "Screen Shot", "Capture d’écran", "Capture d'écran", "Captura de pantalla", "Bildschirmfoto",
        "Schermafbeelding", "Istantanea", "Captura de Tela", "CleanShot"
    ];

    public static bool IsScreenshotName(string path)
    {
        var name = Path.GetFileName(path);
        return ScreenshotNames.Any(n => name.StartsWith(n, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The latest screenshots to offer, newest first: Notcho's own captures that are images, and the images in the
    /// capture folder named as screenshots are (the system's own, taken without Notcho).
    /// </summary>
    /// <param name="files">Each file with when it was written, and whether Notcho took it.</param>
    public static IReadOnlyList<string> Screenshots(IEnumerable<(string Path, DateTime Written, bool Notcho)> files, int take)
        => files
            .Where(f => MediaTypeOf(f.Path) is { } type && IsImage(type) && (f.Notcho || IsScreenshotName(f.Path)))
            .OrderByDescending(f => f.Written)
            .Select(f => f.Path)
            .Distinct(StringComparer.Ordinal)
            .Take(take)
            .ToList();
}

/// <summary>
/// The files waiting to go with the open conversation's next message (dropped on the notch, chosen, from the File Tray or
/// the screenshots, or a selfie from the Mirror), shown above the conversation until it's sent. When a message goes, they
/// become its parts (<see cref="Take"/>), and are remembered by the message's id so its bubble can show them
/// (<see cref="SentWith"/>). Cleared when another conversation opens.
/// </summary>
[Singleton]
public sealed class AssistantAttachments(IDispatcher dispatcher, ILogger<AssistantAttachments> logger)
{
    /// <summary>At most this many files wait at once; more are turned away.</summary>
    public const int Most = 8;

    readonly List<AssistantAttachment> waiting = [];
    readonly Dictionary<string, IReadOnlyList<AssistantAttachment>> sent = [];
    readonly IImageConverter images = new ImageConverter();

    /// <summary>The waiting files changed: the strip above the conversation shows them again, in place.</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<AssistantAttachment> Waiting
    {
        get
        {
            lock (this.waiting)
                return this.waiting.ToList();
        }
    }

    /// <summary>Why the last file couldn't be attached, with its name; null when the last ones were.</summary>
    public (string Name, AttachmentProblem Problem)? LastProblem { get; private set; }

    /// <summary>Reads the files and adds them, each made fit to send. Folders and files of other kinds are turned away.</summary>
    public async Task AddAsync(IEnumerable<string> paths)
    {
        (string, AttachmentProblem)? problem = null;
        foreach (var path in paths)
        {
            var result = await Task.Run(() => this.ReadAsync(path)).ConfigureAwait(false);
            if (result.Attachment is { } attachment)
                problem = this.Add(attachment) ? problem : (attachment.Name, AttachmentProblem.TooBig);
            else
                problem = (Path.GetFileName(path), result.Problem);
        }
        this.LastProblem = problem;
        this.Raise();
    }

    public void Remove(string id)
    {
        lock (this.waiting)
            this.waiting.RemoveAll(a => a.Id == id);
        this.LastProblem = null;
        this.Raise();
    }

    /// <summary>Another conversation opened: nothing waits any more.</summary>
    public void Clear()
    {
        lock (this.waiting)
            this.waiting.Clear();
        this.LastProblem = null;
        this.Raise();
    }

    /// <summary>
    /// A message is going: the waiting files as its parts, remembered under <paramref name="messageId"/> for its bubble;
    /// nothing waits afterwards. Empty when nothing was waiting.
    /// </summary>
    public IReadOnlyList<AGUIInputContent> Take(string messageId)
    {
        List<AssistantAttachment> taken;
        lock (this.waiting)
        {
            taken = this.waiting.ToList();
            this.waiting.Clear();
        }
        if (taken.Count == 0)
            return [];
        this.sent[messageId] = taken;
        this.LastProblem = null;
        this.Raise();
        return taken.Select(a => a.ToPart()).ToList();
    }

    /// <summary>The files a message sent from here went with; null for one that had none, or wasn't sent from here.</summary>
    public IReadOnlyList<AssistantAttachment>? SentWith(string messageId) => this.sent.GetValueOrDefault(messageId);

    bool Add(AssistantAttachment attachment)
    {
        lock (this.waiting)
        {
            if (this.waiting.Count >= Most)
                return false;
            this.waiting.Add(attachment);
            return true;
        }
    }

    async Task<(AssistantAttachment? Attachment, AttachmentProblem Problem)> ReadAsync(string path)
    {
        try
        {
            if (Directory.Exists(path))
                return (null, AttachmentProblem.Folder);
            var info = new FileInfo(path);
            if (!info.Exists)
                return (null, AttachmentProblem.Unreadable);
            var mediaType = AttachmentFiles.MediaTypeOf(path);
            var problem = AttachmentFiles.Check(mediaType, info.Length);
            if (problem != AttachmentProblem.None)
                return (null, problem);
            var data = await File.ReadAllBytesAsync(path).ConfigureAwait(false);
            var name = info.Name;
            if (AttachmentFiles.IsImage(mediaType!))
                return await this.ImageAsync(name, mediaType!, data).ConfigureAwait(false);
            return (new AssistantAttachment(Guid.NewGuid().ToString("N"), name, mediaType!, data), AttachmentProblem.None);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "The Assistant couldn't read {Path}", path);
            return (null, AttachmentProblem.Unreadable);
        }
    }

    /// <summary>
    /// An image as it's sent: as it is when the services read it and it's small enough, else a JPEG (a PNG when it's
    /// see-through) no bigger than <see cref="AttachmentFiles.MaxImageSide"/>. Where the platform can't convert, an image
    /// that needed it is turned away.
    /// </summary>
    async Task<(AssistantAttachment?, AttachmentProblem)> ImageAsync(string name, string mediaType, byte[] data)
    {
        var id = Guid.NewGuid().ToString("N");
        try
        {
            using var probe = new MemoryStream(data, false);
            var info = await this.images.GetInfoAsync(probe).ConfigureAwait(false);
            if (!AttachmentFiles.NeedsShrinking(mediaType, data.Length, info.Width, info.Height))
                return (new AssistantAttachment(id, name, mediaType, data), AttachmentProblem.None);
            var format = info.HasAlpha ? ImageFormat.Png : ImageFormat.Jpeg;
            var smaller = await this.images.ConvertAsync(data, new ImageConvertOptions
            {
                Format = format,
                Width = AttachmentFiles.MaxImageSide,
                Height = AttachmentFiles.MaxImageSide,
                ResizeMode = ResizeMode.Max,
                Quality = 85
            }).ConfigureAwait(false);
            if (smaller.Length > AttachmentFiles.MaxImageBytes)
                return (null, AttachmentProblem.TooBig);
            return (new AssistantAttachment(id, AttachmentFiles.Renamed(name, format.GetFileExtension()), format.GetMimeType(), smaller), AttachmentProblem.None);
        }
        catch (Exception ex)
        {
            // No converter here (Windows, Linux): an image the services read, small enough, still goes as it is.
            logger.LogDebug(ex, "The Assistant couldn't convert an image");
            return AttachmentFiles.NeedsShrinking(mediaType, data.Length, 0, 0)
                ? (null, AttachmentProblem.NotSupported)
                : (new AssistantAttachment(id, name, mediaType, data), AttachmentProblem.None);
        }
    }

    void Raise() => dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));
}
