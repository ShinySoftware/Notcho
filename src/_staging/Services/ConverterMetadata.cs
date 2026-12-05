using System.Globalization;
using Shiny.DocumentConvert;
using Shiny.ImageConvert;
using Shiny.MovieConvert;

namespace Notcho.Services;

/// <summary>What happens to a file's metadata when it's converted, or saved again in its own format.</summary>
public enum MetadataChoice
{
    /// <summary>Carried across as it is.</summary>
    Keep,

    /// <summary>All of it kept but where it was taken.</summary>
    RemoveLocation,

    /// <summary>
    /// All of it removed: camera, dates, location, author, comments, XMP. A picture keeps its orientation, so it
    /// still shows the right way up, and its colour profile.
    /// </summary>
    RemoveAll,

    /// <summary>The fields changed in the editor written over what's there.</summary>
    Edit
}

/// <summary>The metadata fields Notcho shows and edits.</summary>
public enum MetadataField
{
    Title,
    Author,
    Description,
    Copyright,
    Date
}

/// <summary>
/// A file's main metadata, the same few fields whichever kind of file it is: what the converter shows and the
/// editor changes.
/// </summary>
public sealed record FileMetadata
{
    public string? Title { get; init; }

    public string? Author { get; init; }

    public string? Description { get; init; }

    public string? Copyright { get; init; }

    /// <summary>When a picture was taken, a movie recorded or a document created, in local time.</summary>
    public DateTime? Date { get; init; }

    /// <summary>Whether it records where it was taken.</summary>
    public bool HasLocation { get; init; }

    /// <summary>The camera or phone that took it ("Apple iPhone 15 Pro"). Shown, not edited.</summary>
    public string? Device { get; init; }
}

/// <summary>
/// Between the converter and the conversion libraries' metadata: the fields each kind of file can have written,
/// what a file's metadata says in a line, and the changes and options that carry out a <see cref="MetadataChoice"/>.
/// </summary>
public static class ConverterMetadata
{
    static readonly ConverterServiceLocalized L = new(Strings.For<ConverterService>());

    /// <summary>
    /// The fields the libraries write for each kind: EXIF has no title for a picture, and a document no copyright.
    /// </summary>
    public static IReadOnlyList<MetadataField> Fields(ConvertKind kind) => kind switch
    {
        ConvertKind.Image => [MetadataField.Author, MetadataField.Description, MetadataField.Copyright, MetadataField.Date],
        ConvertKind.Movie => [MetadataField.Title, MetadataField.Author, MetadataField.Description, MetadataField.Copyright, MetadataField.Date],
        ConvertKind.Document => [MetadataField.Title, MetadataField.Author, MetadataField.Description, MetadataField.Date],
        _ => []
    };

    /// <summary>What a field is called for a kind of file: a picture has an artist and a document an author.</summary>
    public static string Label(MetadataField field, ConvertKind kind) => (field, kind) switch
    {
        (MetadataField.Author, ConvertKind.Document) => L.Author,
        (MetadataField.Author, _) => L.Artist,
        (MetadataField.Date, ConvertKind.Image) => L.Taken,
        (MetadataField.Date, ConvertKind.Movie) => L.Recorded,
        (MetadataField.Date, _) => L.Created,
        (MetadataField.Title, _) => L.Title,
        (MetadataField.Description, _) => L.Description,
        (MetadataField.Copyright, _) => L.Copyright,
        _ => field.ToString()
    };

    public static string Name(MetadataChoice choice) => choice switch
    {
        MetadataChoice.RemoveLocation => L.NoLocation,
        MetadataChoice.RemoveAll => L.RemoveAll,
        MetadataChoice.Edit => L.Edit,
        _ => L.Keep
    };

    /// <summary>
    /// The choices that mean something for a file: taking the location out only when it has one, and removing it
    /// all only where that really removes it.
    /// </summary>
    /// <param name="canRemoveAll">
    /// False for a PDF saved again as a PDF: its properties change by an update added to the end, so the earlier
    /// ones are still in the file.
    /// </param>
    public static IReadOnlyList<MetadataChoice> Choices(ConvertKind kind, FileMetadata metadata, bool canRemoveAll)
    {
        var choices = new List<MetadataChoice> { MetadataChoice.Keep };
        if (metadata.HasLocation)
            choices.Add(MetadataChoice.RemoveLocation);
        if (canRemoveAll)
            choices.Add(MetadataChoice.RemoveAll);
        if (Fields(kind).Count > 0)
            choices.Add(MetadataChoice.Edit);
        return choices;
    }

    /// <summary>
    /// The metadata in a line, location first since that's the one people mind: "Has its location · Apple
    /// iPhone 15 Pro · 3 May 2024".
    /// </summary>
    public static string Summary(FileMetadata metadata, ConvertKind kind)
    {
        var parts = new[]
        {
            kind == ConvertKind.Document ? null : metadata.HasLocation ? L.HasLocation : L.NoLocation,
            metadata.Device,
            metadata.Date?.ToString("d MMM yyyy", CultureInfo.CurrentCulture),
            metadata.Title,
            metadata.Author == null ? null : L.ByAuthorFormat(metadata.Author)
        };
        var summary = String.Join(" · ", parts.Where(p => !String.IsNullOrEmpty(p)));
        return summary.Length == 0 ? L.NoMetadata : summary;
    }

    public static string? Get(FileMetadata metadata, MetadataField field) => field switch
    {
        MetadataField.Title => metadata.Title,
        MetadataField.Author => metadata.Author,
        MetadataField.Description => metadata.Description,
        MetadataField.Copyright => metadata.Copyright,
        _ => null
    };

    /// <summary>The metadata with one text field changed; blank text clears it.</summary>
    public static FileMetadata With(FileMetadata metadata, MetadataField field, string? value) => field switch
    {
        MetadataField.Title => metadata with { Title = Text(value) },
        MetadataField.Author => metadata with { Author = Text(value) },
        MetadataField.Description => metadata with { Description = Text(value) },
        MetadataField.Copyright => metadata with { Copyright = Text(value) },
        _ => metadata
    };

    // ---------------------------------------------------------------------------------------------
    // Reading
    // ---------------------------------------------------------------------------------------------

    public static FileMetadata From(ImageMetadata metadata) => new()
    {
        Author = Text(metadata.Artist),
        Description = Text(metadata.Description),
        Copyright = Text(metadata.Copyright),
        Date = metadata.DateTaken,
        HasLocation = metadata.HasLocation,
        Device = Device(metadata.Make, metadata.Model)
    };

    public static FileMetadata From(MovieMetadata metadata) => new()
    {
        Title = Text(metadata.Title),
        Author = Text(metadata.Artist),
        Description = Text(metadata.Description),
        Copyright = Text(metadata.Copyright),
        Date = metadata.CreationDate?.LocalDateTime,
        HasLocation = metadata.HasLocation,
        Device = Device(metadata.Make, metadata.Model)
    };

    public static FileMetadata From(DocumentMetadata metadata) => new()
    {
        Title = Text(metadata.Title),
        Author = Text(metadata.Author),
        Description = Text(metadata.Description),
        Date = metadata.Created?.LocalDateTime
    };

    /// <summary>"Apple iPhone 15 Pro"; the model alone when it already starts with the make ("Canon EOS R5").</summary>
    public static string? Device(string? make, string? model)
    {
        var m = Text(make);
        var n = Text(model);
        if (n == null)
            return m;
        return m == null || n.StartsWith(m, StringComparison.OrdinalIgnoreCase) ? n : $"{m} {n}";
    }

    // ---------------------------------------------------------------------------------------------
    // Writing: what changed between what the file had and what the editor left, in each library's terms
    // (null leaves a value alone, an empty string removes it)
    // ---------------------------------------------------------------------------------------------

    public static ImageMetadata ToImage(FileMetadata before, FileMetadata after) => new()
    {
        Artist = Change(before.Author, after.Author),
        Description = Change(before.Description, after.Description),
        Copyright = Change(before.Copyright, after.Copyright),
        DateTaken = after.Date == before.Date ? null : after.Date,
        RemoveLocation = before.HasLocation && !after.HasLocation
    };

    public static MovieMetadata ToMovie(FileMetadata before, FileMetadata after) => new()
    {
        Title = Change(before.Title, after.Title),
        Artist = Change(before.Author, after.Author),
        Description = Change(before.Description, after.Description),
        Copyright = Change(before.Copyright, after.Copyright),
        CreationDate = after.Date is { } date && date != before.Date ? new DateTimeOffset(date) : null,
        RemoveLocation = before.HasLocation && !after.HasLocation
    };

    public static DocumentMetadata ToDocument(FileMetadata before, FileMetadata after) => new()
    {
        Title = Change(before.Title, after.Title),
        Author = Change(before.Author, after.Author),
        Description = Change(before.Description, after.Description),
        Created = after.Date is { } date && date != before.Date ? new DateTimeOffset(date) : null
    };

    /// <summary>
    /// Every tag the movie library writes, removed. The recording date stays: it's in the movie's header as well as
    /// its tags, and the library can change it but not take it out.
    /// </summary>
    public static MovieMetadata StripMovie() => new()
    {
        Title = "",
        Artist = "",
        Album = "",
        Comment = "",
        Description = "",
        Copyright = "",
        Genre = "",
        Make = "",
        Model = "",
        Encoder = "",
        RemoveLocation = true
    };

    /// <summary>
    /// Every property the document library writes, removed, its custom properties too. The created and modified
    /// dates stay: the library can change them but not take them out.
    /// </summary>
    public static DocumentMetadata StripDocument(DocumentMetadata existing) => new()
    {
        Title = "",
        Author = "",
        Subject = "",
        Keywords = "",
        Description = "",
        Category = "",
        LastModifiedBy = "",
        Creator = "",
        Custom = existing.Custom.Keys.ToDictionary(k => k, _ => "")
    };

    // ---------------------------------------------------------------------------------------------
    // Converting: a choice as the libraries' conversion options
    // ---------------------------------------------------------------------------------------------

    public static ImageConvertOptions WithMetadata(ImageConvertOptions options, MetadataChoice choice, FileMetadata? before, FileMetadata? after) => choice switch
    {
        MetadataChoice.RemoveAll => options with { Metadata = MetadataMode.Strip },
        MetadataChoice.RemoveLocation => options with { Metadata = MetadataMode.PreserveExceptLocation },
        MetadataChoice.Edit when before != null && after != null => options with
        {
            Metadata = before.HasLocation && !after.HasLocation ? MetadataMode.PreserveExceptLocation : options.Metadata,
            MetadataOverrides = ToImage(before, after)
        },
        _ => options
    };

    public static MovieConvertOptions WithMetadata(MovieConvertOptions options, MetadataChoice choice, FileMetadata? before, FileMetadata? after) => choice switch
    {
        MetadataChoice.RemoveAll => options with { PreserveMetadata = false },
        MetadataChoice.RemoveLocation => options with { MetadataOverrides = new MovieMetadata { RemoveLocation = true } },
        MetadataChoice.Edit when before != null && after != null => options with { MetadataOverrides = ToMovie(before, after) },
        _ => options
    };

    public static DocumentConvertOptions WithMetadata(DocumentConvertOptions options, MetadataChoice choice, FileMetadata? before, FileMetadata? after) => choice switch
    {
        MetadataChoice.RemoveAll => options with { PreserveMetadata = false },
        MetadataChoice.Edit when before != null && after != null => options with { MetadataOverrides = ToDocument(before, after) },
        _ => options
    };

    /// <summary>Null when unchanged, empty when cleared, else the new text.</summary>
    static string? Change(string? before, string? after)
    {
        var was = Text(before);
        var now = Text(after);
        return was == now ? null : now ?? "";
    }

    static string? Text(string? value) => String.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
