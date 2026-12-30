using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Views;
using Shiny.DocumentConvert;

namespace Notcho.Services;

/// <summary>What a file in the tray is, for the Assistant: what decides whether and how its text can be read.</summary>
enum TrayFileKind { Folder, Text, Pdf, Document, Picture, Other }

/// <summary>
/// The Assistant's File Tray tools: listing the tray and reading a file's text always, and saving text into it as a file
/// only with writing allowed in Settings ▸ Assistant. A file is given as its text, never its bytes: a text file as it is,
/// a PDF or an office document through the document converter, a picture through the head's text recogniser where it
/// has one; each cut to <see cref="MostText"/> characters.
/// </summary>
/// <remarks>
/// The text, not the file: a tool's answer can carry a picture or a PDF to Notcho's Claude client, but every other
/// service would be sent it as base64 text, and the Assistant's own attachments can't be reached from here without
/// referring to the Assistant.
/// </remarks>
sealed class TrayAiTools(FileTrayService tray, IDispatcher dispatcher, IEnumerable<IScreenCapture> captures, TrayAiToolsLocalized l) : IAiToolSource
{
    /// <summary>The most of a file's text one call gives.</summary>
    internal const int MostText = 30_000;

    /// <summary>A bigger document or picture isn't opened at all: reading it would take too long for an answer.</summary>
    internal const long MostBytes = 25L * 1024 * 1024;

    /// <summary>The longest name a saved file is given, before its extension.</summary>
    const int MostName = 80;

    static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".csv", ".tsv", ".json", ".xml", ".yaml", ".yml", ".toml", ".ini", ".log", ".cs",
        ".js", ".ts", ".py", ".swift", ".java", ".kt", ".go", ".rs", ".c", ".h", ".cpp", ".hpp", ".rb", ".php", ".sh",
        ".ps1", ".sql", ".css", ".scss", ".html", ".htm", ".svg", ".tex", ".rtf", ".srt", ".vtt", ".plist", ".csproj",
        ".props", ".targets", ".sln", ".slnx", ".razor", ".xaml", ".gitignore", ".env"
    };

    static readonly HashSet<string> DocumentExtensions = new(StringComparer.OrdinalIgnoreCase) { ".docx", ".xlsx" };

    static readonly HashSet<string> PictureExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".heic", ".heif", ".webp", ".tif", ".tiff", ".gif", ".bmp"
    };

    readonly IScreenCapture? reader = captures.FirstOrDefault(c => c.ReadsFileText);

    /// <summary>Where text saved into the tray is kept: Documents/Notcho, as the tray holds files where they are.</summary>
    internal string Folder { get; init; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Notcho");

    public string Id => "tray";
    public string Name => l.Name;
    public string Description => l.Description;
    public string Symbol => "tray.and.arrow.down.fill";
    public Color Tint => Ui.Blue;
    public bool IsAvailable => true;
    public bool HasWriteTools => true;

    public string? Instructions =>
        "The File Tray holds files the user put there to work with. Use tray_list to see them and tray_read for a file's text " +
        "when the user refers to one. Pictures are read as the text in them, where this computer can; a file's text may be cut short.";

    /// <summary>Its tools as Settings ▸ Assistant ▸ Tools lists them, each with a choice of its own.</summary>
    public IReadOnlyList<AiToolInfo> Describe() =>
    [
        new("tray_list", l.TrayListTool, l.TrayListToolAbout, Writes: false),
        new("tray_read", l.TrayReadTool, l.TrayReadToolAbout, Writes: false),
        new("tray_add_text", l.TrayAddTextTool, l.TrayAddTextToolAbout, Writes: true)
    ];

    public IEnumerable<AITool> GetTools(bool write)
    {
        yield return new HandMadeTool("tray_list",
            "Lists the files in the user's File Tray: each one's name, kind, size in bytes and when it was put there (local time).",
            """{"type":"object","properties":{}}""",
            (_, _) => dispatcher.DispatchAsync(() => this.List()));
        yield return new HandMadeTool("tray_read",
            "Gives the text of a file in the File Tray, by its name from tray_list: a text file's contents, or the text in a PDF, an office document or a picture.",
            """{"type":"object","properties":{"name":{"type":"string","description":"The file's name, as tray_list gives it"}},"required":["name"]}""",
            (args, ct) => this.ReadAsync(ToolArgs.Text(args, "name"), ct));
        if (!write)
            yield break;

        yield return new HandMadeTool("tray_add_text",
            "Saves text as a file and puts it in the File Tray, ready for the user to drag or share. Saved as .txt unless the name ends in another text extension (.md, .csv, .json…).",
            """{"type":"object","properties":{"name":{"type":"string","description":"The file's name"},"text":{"type":"string"}},"required":["name","text"]}""",
            (args, ct) => this.AddAsync(ToolArgs.Text(args, "name"), ToolArgs.Text(args, "text"), ct));
    }

    string List()
    {
        tray.Prune();
        var files = tray.Files.Select(path =>
        {
            var file = new JsonObject
            {
                ["name"] = NameOf(path),
                ["kind"] = KindOf(path).ToString().ToLowerInvariant()
            };
            var info = new FileInfo(path);
            if (info.Exists)
                file["size"] = info.Length;
            if (tray.AddedAt(path) is { } at)
                file["added"] = TimeZoneInfo.ConvertTime(at, TimeZoneInfo.Local).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            return (JsonNode)file;
        }).ToArray();
        return new JsonObject { ["files"] = new JsonArray(files) }.ToJsonString();
    }

    async Task<string> ReadAsync(string? name, CancellationToken cancellationToken)
    {
        if (name == null)
            return "Give the file's name, from tray_list.";
        var paths = await dispatcher.DispatchAsync(() => tray.Files.ToList()).ConfigureAwait(false);
        if (Find(paths, name) is not { } path)
            return "There's no file of that name in the tray; tray_list gives the files.";

        var kind = KindOf(path);
        try
        {
            var text = kind switch
            {
                TrayFileKind.Text => await ReadTextAsync(path, cancellationToken).ConfigureAwait(false),
                TrayFileKind.Pdf or TrayFileKind.Document => await ReadDocumentAsync(path, cancellationToken).ConfigureAwait(false),
                TrayFileKind.Picture => await this.ReadPictureAsync(path, cancellationToken).ConfigureAwait(false),
                _ => null
            };
            return text == null ? Unreadable(kind, this.reader != null) : Answer(NameOf(path), text);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return "The file couldn't be read.";
        }
    }

    async Task<string> AddAsync(string? name, string? text, CancellationToken cancellationToken)
    {
        if (name == null || text == null)
            return "A file needs a name and its text.";
        var path = PathFor(this.Folder, name);
        await Task.Run(() =>
        {
            Directory.CreateDirectory(this.Folder);
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }, cancellationToken).ConfigureAwait(false);
        await dispatcher.DispatchAsync(() => tray.Add([path])).ConfigureAwait(false);
        return "Saved in the tray as " + Path.GetFileName(path) + ".";
    }

    /// <summary>The tray's file of a name: the same name, any case; else the one whose name contains it.</summary>
    internal static string? Find(IReadOnlyList<string> paths, string name)
    {
        var wanted = name.Trim();
        return paths.FirstOrDefault(p => String.Equals(NameOf(p), wanted, StringComparison.CurrentCultureIgnoreCase))
            ?? paths.FirstOrDefault(p => NameOf(p).Contains(wanted, StringComparison.CurrentCultureIgnoreCase));
    }

    static string NameOf(string path) => Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

    internal static TrayFileKind KindOf(string path)
    {
        if (Directory.Exists(path))
            return TrayFileKind.Folder;
        var extension = Path.GetExtension(path);
        if (TextExtensions.Contains(extension))
            return TrayFileKind.Text;
        if (extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            return TrayFileKind.Pdf;
        if (DocumentExtensions.Contains(extension))
            return TrayFileKind.Document;
        if (PictureExtensions.Contains(extension))
            return TrayFileKind.Picture;
        return extension.Length == 0 && LooksLikeText(path) ? TrayFileKind.Text : TrayFileKind.Other;
    }

    /// <summary>A file without an extension is text if its start has no nul byte in it (a README, a Makefile).</summary>
    static bool LooksLikeText(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            Span<byte> start = stackalloc byte[4096];
            var read = file.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
            return !start[..read].Contains((byte)0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>A text file's start: no more than is given, so a huge log isn't read whole.</summary>
    static async Task<string> ReadTextAsync(string path, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(path, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[MostText + 1];
        var read = await reader.ReadBlockAsync(buffer, cancellationToken).ConfigureAwait(false);
        return new string(buffer, 0, read);
    }

    /// <summary>A PDF's or an office document's text, as Markdown, so its headings and tables are kept.</summary>
    static async Task<string?> ReadDocumentAsync(string path, CancellationToken cancellationToken)
    {
        var size = new FileInfo(path).Length;
        if (size > MostBytes)
            return null;
        var format = DocumentTypeExtensions.ParseFromPath(path);
        return await Task.Run(async () =>
        {
            await using var input = File.OpenRead(path);
            using var output = new MemoryStream();
            await new DocumentConverter().ConvertAsync(input, format, output, DocumentType.Markdown, cancellationToken: cancellationToken).ConfigureAwait(false);
            return Encoding.UTF8.GetString(output.ToArray());
        }, cancellationToken).ConfigureAwait(false);
    }

    async Task<string?> ReadPictureAsync(string path, CancellationToken cancellationToken)
    {
        var size = new FileInfo(path).Length;
        if (this.reader == null || size > MostBytes)
            return null;
        return await this.reader.RecogniseFileTextAsync(path, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A file's text for the model, cut to <see cref="MostText"/> and said to be.</summary>
    internal static string Answer(string name, string text)
    {
        var cut = text.Length > MostText;
        var answer = new JsonObject
        {
            ["name"] = name,
            ["text"] = cut ? text[..MostText] : text
        };
        if (cut)
            answer["cut"] = true;
        if (text.Trim().Length == 0)
            answer["empty"] = true;
        return answer.ToJsonString();
    }

    static string Unreadable(TrayFileKind kind, bool readsPictures) => kind switch
    {
        TrayFileKind.Folder => "That's a folder: there's no text to read.",
        TrayFileKind.Picture when !readsPictures => "This computer can't read the text in pictures.",
        TrayFileKind.Picture or TrayFileKind.Pdf or TrayFileKind.Document => "That file is too big to read here.",
        _ => "That kind of file has no text to read."
    };

    /// <summary>
    /// Where text named <paramref name="name"/> is saved in <paramref name="folder"/>: the name without any folder in it or
    /// characters a file can't have, .txt unless it ends in a text extension, and a number after it when that's taken.
    /// </summary>
    internal static string PathFor(string folder, string name)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':']).ToHashSet();
        var bare = new string(Path.GetFileName(name.Trim().Replace('\\', '/')).Select(c => invalid.Contains(c) || Char.IsControl(c) ? '-' : c).ToArray()).Trim(' ', '.');
        var extension = Path.GetExtension(bare);
        var keeps = extension.Length > 1 && TextExtensions.Contains(extension);
        var stem = keeps ? Path.GetFileNameWithoutExtension(bare) : bare;
        stem = stem.Length == 0 ? "Notcho" : stem.Length > MostName ? stem[..MostName].TrimEnd() : stem;
        extension = keeps ? extension : ".txt";

        var path = Path.Combine(folder, stem + extension);
        var count = 1;
        while (File.Exists(path) || Directory.Exists(path))
        {
            count++;
            path = Path.Combine(folder, $"{stem} {count}{extension}");
        }
        return path;
    }
}
