using Shiny.DocumentConvert.Internals;
using Shiny.DocumentConvert.Readers;
using Shiny.DocumentConvert.Writers;

namespace Shiny.DocumentConvert;

public class DocumentConverter : IDocumentConverter
{
    readonly Dictionary<DocumentType, IDocumentReader> readers = new()
    {
        [DocumentType.Docx] = new DocxDocumentReader(),
        [DocumentType.Xlsx] = new XlsxDocumentReader(),
        [DocumentType.Csv] = new CsvDocumentReader(),
        [DocumentType.Html] = new HtmlDocumentReader(),
        [DocumentType.Pdf] = new PdfDocumentReader(),
        [DocumentType.Markdown] = new MarkdownDocumentReader(),
        [DocumentType.Text] = new TextDocumentReader()
    };

    readonly Dictionary<DocumentType, IDocumentWriter> writers = new()
    {
        [DocumentType.Docx] = new DocxDocumentWriter(),
        [DocumentType.Xlsx] = new XlsxDocumentWriter(),
        [DocumentType.Csv] = new CsvDocumentWriter(),
        [DocumentType.Html] = new HtmlDocumentWriter(),
        [DocumentType.Pdf] = new PdfDocumentWriter(),
        [DocumentType.Markdown] = new MarkdownDocumentWriter(),
        [DocumentType.Text] = new TextDocumentWriter()
    };


    public bool CanRead(DocumentType format) => this.readers.ContainsKey(format);
    public bool CanWrite(DocumentType format) => this.writers.ContainsKey(format);
    public bool CanWriteMetadata(DocumentType format) => this.writers.GetValueOrDefault(format) is IMetadataWriter;


    public async Task<DocumentType?> DetectFormatAsync(Stream input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!input.CanSeek)
            return FormatDetector.Detect(await ReadAllAsync(input, cancellationToken).ConfigureAwait(false));

        // Only the start: a PDF's magic, or the text formats' first few KB. An Office file's zip is opened over the
        // stream, which reads its central directory (at the end) rather than the whole file.
        var start = input.Position;
        var header = new byte[FormatDetector.HeaderBytes];
        var read = await input.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        input.Position = start;
        return FormatDetector.Detect(header.AsSpan(0, read).ToArray(), input);
    }


    public async Task<Document> ReadAsync(Stream input, DocumentType format, DocumentConvertOptions? options = null, CancellationToken cancellationToken = default)
    {
        var data = await ReadAllAsync(input, cancellationToken).ConfigureAwait(false);
        var reader = this.Reader(format);
        return await Task.Run(() => reader.Read(data, options ?? DocumentConvertOptions.Default), cancellationToken).ConfigureAwait(false);
    }


    public async Task WriteAsync(Document document, Stream output, DocumentType format, DocumentConvertOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        var writer = this.Writer(format);

        // render into memory so a failure never leaves a half-written output
        using var buffer = new MemoryStream();
        await Task.Run(() => writer.Write(document, buffer, options ?? DocumentConvertOptions.Default), cancellationToken).ConfigureAwait(false);
        buffer.Position = 0;
        await buffer.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
    }


    public async Task ConvertAsync(
        Stream input,
        DocumentType inputFormat,
        Stream output,
        DocumentType outputFormat,
        DocumentConvertOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        options ??= DocumentConvertOptions.Default;
        var document = await this.ReadAsync(input, inputFormat, options, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        var metadata = options.PreserveMetadata
            ? document.Metadata with { PageCount = null, WordCount = null, Producer = null }
            : new DocumentMetadata();
        document.Metadata = metadata.Merge(options.MetadataOverrides);

        await this.WriteAsync(document, output, outputFormat, options, cancellationToken).ConfigureAwait(false);
    }


    public async Task<DocumentMetadata> GetMetadataAsync(Stream input, DocumentType format, CancellationToken cancellationToken = default)
    {
        var data = await ReadAllAsync(input, cancellationToken).ConfigureAwait(false);
        var reader = this.Reader(format);
        return await Task.Run(() => reader.ReadMetadata(data, DocumentConvertOptions.Default), cancellationToken).ConfigureAwait(false);
    }


    public async Task WriteMetadataAsync(Stream input, Stream output, DocumentType format, DocumentMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (this.writers.GetValueOrDefault(format) is not IMetadataWriter writer)
            throw new NotSupportedException($"Writing metadata to {format} is not supported - {format} files have no metadata");

        var data = await ReadAllAsync(input, cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        await Task.Run(() => writer.WriteMetadata(data, buffer, metadata), cancellationToken).ConfigureAwait(false);
        buffer.Position = 0;
        await buffer.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
    }


    IDocumentReader Reader(DocumentType format)
        => this.readers.GetValueOrDefault(format) ?? throw new NotSupportedException($"Reading {format} is not supported");

    IDocumentWriter Writer(DocumentType format)
        => this.writers.GetValueOrDefault(format) ?? throw new NotSupportedException($"Writing {format} is not supported");


    static async Task<byte[]> ReadAllAsync(Stream input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.CanSeek)
        {
            // Its length is known: one array of exactly that, not a growing MemoryStream and a ToArray copy.
            var length = input.Length - input.Position;
            if (length > Array.MaxLength)
                throw new NotSupportedException($"The document is too large to read ({length:N0} bytes)");
            var data = new byte[length];
            await input.ReadExactlyAsync(data, cancellationToken).ConfigureAwait(false);
            return data;
        }

        using var ms = new MemoryStream();
        await input.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
        return ms.ToArray();
    }
}
