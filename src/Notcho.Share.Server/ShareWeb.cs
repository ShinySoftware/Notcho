namespace Notcho.Share.Server;

/// <summary>A file of the share's own page, read once from the assembly.</summary>
sealed record ShareAsset(byte[] Bytes, string ContentType);

/// <summary>
/// The share's page: the folder page, the entry page that asks for the code, and their script, styles and
/// icon. Embedded (Web/ in the project), so nothing is fetched from anywhere else.
/// </summary>
static class ShareWeb
{
    static readonly Dictionary<string, ShareAsset> Assets = new(StringComparer.Ordinal)
    {
        ["/_/app.css"] = Load("app.css", "text/css; charset=utf-8"),
        ["/_/app.js"] = Load("app.js", "text/javascript; charset=utf-8"),
        ["/_/enter.js"] = Load("enter.js", "text/javascript; charset=utf-8"),
        ["/_/icon.svg"] = Load("icon.svg", "image/svg+xml"),
        ["/favicon.ico"] = Load("icon.svg", "image/svg+xml")
    };

    public static ShareAsset Page { get; } = Load("index.html", "text/html; charset=utf-8");

    public static ShareAsset Entry { get; } = Load("enter.html", "text/html; charset=utf-8");

    public static ShareAsset? Find(string path) => Assets.GetValueOrDefault(path);

    /// <summary>One of Web/'s files, read from the assembly; a build without it is a broken build, so it throws.</summary>
    public static ShareAsset Load(string name, string contentType)
    {
        using var stream = typeof(ShareWeb).Assembly.GetManifestResourceStream($"Notcho.Share.Web.{name}")
            ?? throw new InvalidOperationException($"The share's {name} isn't in the build.");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return new ShareAsset(memory.ToArray(), contentType);
    }
}

/// <summary>What a download is sent as. Anything not listed is a plain download.</summary>
static class ContentTypes
{
    static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        [".txt"] = "text/plain; charset=utf-8",
        [".md"] = "text/markdown; charset=utf-8",
        [".csv"] = "text/csv; charset=utf-8",
        [".json"] = "application/json",
        [".pdf"] = "application/pdf",
        [".zip"] = "application/zip",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".avif"] = "image/avif",
        [".bmp"] = "image/bmp",
        // Only ever shown through an image element (no script runs there), and the page's policy forbids inline
        // script anyway; opened on its own it's an attachment, so it downloads rather than showing.
        [".svg"] = "image/svg+xml",
        [".heic"] = "image/heic",
        [".mp3"] = "audio/mpeg",
        [".m4a"] = "audio/mp4",
        [".aac"] = "audio/aac",
        [".wav"] = "audio/wav",
        [".ogg"] = "audio/ogg",
        [".oga"] = "audio/ogg",
        [".opus"] = "audio/ogg",
        [".flac"] = "audio/flac",
        [".mp4"] = "video/mp4",
        [".m4v"] = "video/mp4",
        [".mov"] = "video/quicktime",
        [".webm"] = "video/webm"
    };

    public static string For(string name) => Known.GetValueOrDefault(Path.GetExtension(name), "application/octet-stream");
}
