using System.IO.Compression;
using System.Xml;

namespace Notcho.Services;

/// <summary>Why a deck wasn't opened.</summary>
public enum DeckRefusal
{
    None,

    /// <summary>The file isn't there (moved, renamed, on a drive that's gone).</summary>
    Missing,

    /// <summary>Not a .pptx or .ppsx by its name.</summary>
    NotADeck,

    /// <summary>Macro-enabled: .pptm, .ppsm, .potm by name, or macros or ActiveX controls inside.</summary>
    Macros,

    /// <summary>Bigger than <see cref="DeckChecks.MaxBytes"/>.</summary>
    TooBig,

    /// <summary>Not a ZIP, or a ZIP without a presentation in it.</summary>
    Damaged,

    /// <summary>A ZIP built to blow up when unpacked: too many entries, too big unpacked, or squeezed too hard.</summary>
    ZipBomb
}

/// <summary>
/// What's checked before Shiny's renderer sees a deck, in order, off the main thread: the name, the size, a ZIP, its
/// entries (ZIP bombs), its main part, and no macros or ActiveX. Nothing in a deck ever runs (the renderer has no macro
/// engine), and refusing macro-enabled decks makes that visible; the renderer opens a .pptm without complaint, so the
/// check has to be Notcho's.
/// </summary>
public static class DeckChecks
{
    /// <summary>The kinds offered and opened.</summary>
    public static readonly IReadOnlyList<string> Extensions = ["pptx", "ppsx"];

    /// <summary>Macro-enabled kinds, refused by name before the file is even opened.</summary>
    static readonly string[] MacroExtensions = [".pptm", ".ppsm", ".potm"];

    /// <summary>Big enough for decks with a few clips, small enough that a mistaken drop doesn't eat the memory.</summary>
    public const long MaxBytes = 1024L * 1024 * 1024;

    public const int MaxEntries = 10_000;

    public const long MaxUnpackedBytes = 2L * 1024 * 1024 * 1024;

    /// <summary>The most an entry may be squeezed; XML and pictures in real decks are nowhere near.</summary>
    public const double MaxRatio = 100;

    /// <summary>Below this an entry's ratio isn't held against it: a few kilobytes of repeated XML squeeze very well.</summary>
    const long RatioFloor = 1024 * 1024;

    const string ContentTypes = "[Content_Types].xml";
    const string PresentationMain = "application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml";
    const string SlideshowMain = "application/vnd.openxmlformats-officedocument.presentationml.slideshow.main+xml";

    /// <summary>The name says it's a deck Notcho opens (.pptx or .ppsx).</summary>
    public static bool IsDeckName(string path)
    {
        var extension = Path.GetExtension(path).TrimStart('.');
        return Extensions.Any(e => String.Equals(e, extension, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The name says it's a macro-enabled deck, refused even while being dragged.</summary>
    public static bool IsMacroName(string path)
        => MacroExtensions.Any(e => String.Equals(e, Path.GetExtension(path), StringComparison.OrdinalIgnoreCase));

    /// <summary>Every check, in order; <see cref="DeckRefusal.None"/> when the deck may be opened.</summary>
    public static DeckRefusal Check(string path, long maxBytes = MaxBytes)
    {
        if (IsMacroName(path))
            return DeckRefusal.Macros;
        if (!IsDeckName(path))
            return DeckRefusal.NotADeck;
        var file = new FileInfo(path);
        if (!file.Exists)
            return DeckRefusal.Missing;
        if (file.Length > maxBytes)
            return DeckRefusal.TooBig;
        try
        {
            using var stream = file.OpenRead();
            return Check(stream);
        }
        catch (IOException)
        {
            return DeckRefusal.Damaged;
        }
        catch (UnauthorizedAccessException)
        {
            return DeckRefusal.Missing;
        }
    }

    /// <summary>The checks on the package itself, after the name and size.</summary>
    public static DeckRefusal Check(Stream stream)
    {
        ZipArchive zip;
        try
        {
            zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (InvalidDataException)
        {
            return DeckRefusal.Damaged;
        }

        using (zip)
        {
            var entries = zip.Entries;
            if (entries.Count > MaxEntries)
                return DeckRefusal.ZipBomb;
            long unpacked = 0;
            foreach (var entry in entries)
                unpacked += entry.Length;
            if (unpacked > MaxUnpackedBytes || entries.Any(Squeezed))
                return DeckRefusal.ZipBomb;
            if (entries.Any(IsMacroPart))
                return DeckRefusal.Macros;

            var types = zip.GetEntry(ContentTypes);
            if (types == null)
                return DeckRefusal.Damaged;
            IReadOnlyList<string> declared;
            try
            {
                declared = DeclaredTypes(types);
            }
            catch (Exception ex) when (ex is XmlException or InvalidDataException or IOException)
            {
                return DeckRefusal.Damaged;
            }
            if (declared.Any(IsMacroType))
                return DeckRefusal.Macros;
            return declared.Any(t => t is PresentationMain or SlideshowMain) ? DeckRefusal.None : DeckRefusal.Damaged;
        }
    }

    static bool Squeezed(ZipArchiveEntry entry)
        => entry.Length > RatioFloor && entry.Length > entry.CompressedLength * MaxRatio;

    /// <summary>A VBA project or an ActiveX control, wherever it sits.</summary>
    static bool IsMacroPart(ZipArchiveEntry entry)
    {
        var name = entry.FullName.Replace('\\', '/');
        return name.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase)
            || name.Contains("/activeX/", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("activeX/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The main part of a macro-enabled deck, show or template, a VBA project, or an ActiveX control.</summary>
    static bool IsMacroType(string type)
        => type.Contains("macroEnabled", StringComparison.OrdinalIgnoreCase)
            || type.Contains("vbaProject", StringComparison.OrdinalIgnoreCase)
            || type.Contains("activeX", StringComparison.OrdinalIgnoreCase);

    /// <summary>Every content type [Content_Types].xml names, by extension or by part. Read with no DTDs and a size cap.</summary>
    static IReadOnlyList<string> DeclaredTypes(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 16 * 1024 * 1024
        };
        using var reader = XmlReader.Create(stream, settings);
        var types = new List<string>();
        while (reader.Read())
        {
            var type = reader.NodeType == XmlNodeType.Element ? reader.GetAttribute("ContentType") : null;
            if (type != null)
                types.Add(type);
        }
        return types;
    }
}
