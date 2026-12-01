namespace Shiny.DocumentConvert;

/// <summary>
/// Document properties. When writing, a null property leaves the existing value untouched and an empty string removes it.
/// </summary>
public record DocumentMetadata
{
    public string? Title { get; init; }
    public string? Author { get; init; }
    public string? Subject { get; init; }

    /// <summary>Comma or semicolon separated</summary>
    public string? Keywords { get; init; }

    /// <summary>Description / comments</summary>
    public string? Description { get; init; }
    public string? Category { get; init; }
    public string? LastModifiedBy { get; init; }

    /// <summary>The application that created the document (PDF Creator, Office Application)</summary>
    public string? Creator { get; init; }

    /// <summary>The library that wrote the file (PDF Producer). Read only for Office documents.</summary>
    public string? Producer { get; init; }

    public DateTimeOffset? Created { get; init; }
    public DateTimeOffset? Modified { get; init; }

    /// <summary>Read only - number of pages (PDF, or as last saved by Word)</summary>
    public int? PageCount { get; init; }

    /// <summary>Read only - word count where the format records it</summary>
    public int? WordCount { get; init; }

    /// <summary>
    /// Custom properties (Office custom properties, extra PDF info entries, HTML meta tags).
    /// When writing, entries are added or replaced; an empty value removes the entry.
    /// </summary>
    public IReadOnlyDictionary<string, string> Custom { get; init; } = new Dictionary<string, string>();


    /// <summary>
    /// Copies the non-null values of <paramref name="update"/> over this instance.
    /// </summary>
    public DocumentMetadata Merge(DocumentMetadata? update)
    {
        if (update == null)
            return this;

        var custom = new Dictionary<string, string>(this.Custom);
        foreach (var (key, value) in update.Custom)
        {
            if (String.IsNullOrEmpty(value))
                custom.Remove(key);
            else
                custom[key] = value;
        }

        return this with
        {
            Title = Pick(update.Title, this.Title),
            Author = Pick(update.Author, this.Author),
            Subject = Pick(update.Subject, this.Subject),
            Keywords = Pick(update.Keywords, this.Keywords),
            Description = Pick(update.Description, this.Description),
            Category = Pick(update.Category, this.Category),
            LastModifiedBy = Pick(update.LastModifiedBy, this.LastModifiedBy),
            Creator = Pick(update.Creator, this.Creator),
            Producer = Pick(update.Producer, this.Producer),
            Created = update.Created ?? this.Created,
            Modified = update.Modified ?? this.Modified,
            Custom = custom
        };
    }


    static string? Pick(string? update, string? existing) => update == null
        ? existing
        : update.Length == 0 ? null : update;
}
