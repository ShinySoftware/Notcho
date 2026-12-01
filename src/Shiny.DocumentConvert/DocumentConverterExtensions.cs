namespace Shiny.DocumentConvert;

public static class DocumentConverterExtensions
{
    /// <summary>
    /// Converts a file, picking both formats from the file extensions.
    /// </summary>
    public static async Task ConvertFileAsync(
        this IDocumentConverter converter,
        string inputPath,
        string outputPath,
        DocumentConvertOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        var inputFormat = await DetectFileFormat(converter, inputPath, cancellationToken).ConfigureAwait(false);
        var outputFormat = DocumentTypeExtensions.ParseFromPath(outputPath);

        await using var input = File.OpenRead(inputPath);
        using var buffer = new MemoryStream();
        await converter.ConvertAsync(input, inputFormat, buffer, outputFormat, options, cancellationToken).ConfigureAwait(false);

        buffer.Position = 0;
        await using var output = File.Create(outputPath);
        await buffer.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
    }


    /// <summary>
    /// Converts with the input format detected from the content.
    /// </summary>
    public static async Task ConvertAsync(
        this IDocumentConverter converter,
        Stream input,
        Stream output,
        DocumentType outputFormat,
        DocumentConvertOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        var (seekable, format) = await Detect(converter, input, cancellationToken).ConfigureAwait(false);
        await using (seekable)
            await converter.ConvertAsync(seekable, format, output, outputFormat, options, cancellationToken).ConfigureAwait(false);
    }


    public static async Task<Document> ReadFileAsync(this IDocumentConverter converter, string path, DocumentConvertOptions? options = null, CancellationToken cancellationToken = default)
    {
        var format = await DetectFileFormat(converter, path, cancellationToken).ConfigureAwait(false);
        await using var input = File.OpenRead(path);
        return await converter.ReadAsync(input, format, options, cancellationToken).ConfigureAwait(false);
    }


    public static async Task WriteFileAsync(this IDocumentConverter converter, Document document, string path, DocumentConvertOptions? options = null, CancellationToken cancellationToken = default)
    {
        var format = DocumentTypeExtensions.ParseFromPath(path);
        using var buffer = new MemoryStream();
        await converter.WriteAsync(document, buffer, format, options, cancellationToken).ConfigureAwait(false);

        buffer.Position = 0;
        await using var output = File.Create(path);
        await buffer.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
    }


    public static async Task<DocumentMetadata> GetMetadataAsync(this IDocumentConverter converter, string path, CancellationToken cancellationToken = default)
    {
        var format = await DetectFileFormat(converter, path, cancellationToken).ConfigureAwait(false);
        await using var input = File.OpenRead(path);
        return await converter.GetMetadataAsync(input, format, cancellationToken).ConfigureAwait(false);
    }


    /// <summary>
    /// Updates a file's metadata in place.
    /// </summary>
    public static async Task WriteMetadataAsync(this IDocumentConverter converter, string path, DocumentMetadata metadata, CancellationToken cancellationToken = default)
    {
        var format = await DetectFileFormat(converter, path, cancellationToken).ConfigureAwait(false);
        var data = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);

        using var input = new MemoryStream(data, false);
        using var output = new MemoryStream();
        await converter.WriteMetadataAsync(input, output, format, metadata, cancellationToken).ConfigureAwait(false);
        await File.WriteAllBytesAsync(path, output.ToArray(), cancellationToken).ConfigureAwait(false);
    }


    static async Task<DocumentType> DetectFileFormat(IDocumentConverter converter, string path, CancellationToken cancellationToken)
    {
        // binary formats are reliable by content; text formats by extension
        await using var stream = File.OpenRead(path);
        var detected = await converter.DetectFormatAsync(stream, cancellationToken).ConfigureAwait(false);
        if (detected is DocumentType.Docx or DocumentType.Xlsx or DocumentType.Pdf)
            return detected.Value;

        return DocumentTypeExtensions.TryParseFromPath(path, out var byExtension)
            ? byExtension
            : detected ?? throw new NotSupportedException($"Cannot tell the format of '{path}'");
    }


    static async Task<(Stream Stream, DocumentType Format)> Detect(IDocumentConverter converter, Stream input, CancellationToken cancellationToken)
    {
        var ms = new MemoryStream();
        await input.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
        ms.Position = 0;

        var format = await converter.DetectFormatAsync(ms, cancellationToken).ConfigureAwait(false)
            ?? throw new NotSupportedException("Cannot detect the document format");
        ms.Position = 0;
        return (ms, format);
    }
}
