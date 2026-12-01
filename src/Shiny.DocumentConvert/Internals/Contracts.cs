namespace Shiny.DocumentConvert.Internals;

interface IDocumentReader
{
    Document Read(byte[] data, DocumentConvertOptions options);
    DocumentMetadata ReadMetadata(byte[] data, DocumentConvertOptions options);
}


interface IDocumentWriter
{
    void Write(Document document, Stream output, DocumentConvertOptions options);
}


interface IMetadataWriter
{
    /// <summary>
    /// Rewrites only the properties of an existing file.
    /// </summary>
    void WriteMetadata(byte[] data, Stream output, DocumentMetadata metadata);
}
