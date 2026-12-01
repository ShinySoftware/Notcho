namespace Shiny.DocumentConvert;

public interface IDocumentConverter
{
    bool CanRead(DocumentType format);
    bool CanWrite(DocumentType format);

    /// <summary>
    /// True when <see cref="WriteMetadataAsync"/> can update the format in place.
    /// </summary>
    bool CanWriteMetadata(DocumentType format);

    /// <summary>
    /// Detects the format from the leading bytes. Returns null when it can't tell.
    /// </summary>
    Task<DocumentType?> DetectFormatAsync(Stream input, CancellationToken cancellationToken = default);

    /// <summary>
    /// Parses a document into the format-neutral <see cref="Document"/> model.
    /// </summary>
    Task<Document> ReadAsync(Stream input, DocumentType format, DocumentConvertOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes a <see cref="Document"/> (read from a file or built in code) to the given format.
    /// </summary>
    Task WriteAsync(Document document, Stream output, DocumentType format, DocumentConvertOptions? options = null, CancellationToken cancellationToken = default);

    Task ConvertAsync(
        Stream input,
        DocumentType inputFormat,
        Stream output,
        DocumentType outputFormat,
        DocumentConvertOptions? options = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Reads the properties without parsing the whole document.
    /// </summary>
    Task<DocumentMetadata> GetMetadataAsync(Stream input, DocumentType format, CancellationToken cancellationToken = default);

    /// <summary>
    /// Copies <paramref name="input"/> to <paramref name="output"/> with updated properties; the content is not rewritten.
    /// Supported for Word, Excel, PDF and HTML.
    /// </summary>
    Task WriteMetadataAsync(Stream input, Stream output, DocumentType format, DocumentMetadata metadata, CancellationToken cancellationToken = default);
}
