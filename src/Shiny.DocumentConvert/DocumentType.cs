namespace Shiny.DocumentConvert;

public enum DocumentType
{
    /// <summary>Microsoft Word (.docx)</summary>
    Docx,

    /// <summary>Microsoft Excel (.xlsx)</summary>
    Xlsx,
    Csv,
    Html,
    Pdf,
    Markdown,

    /// <summary>Plain text</summary>
    Text
}


public static class DocumentTypeExtensions
{
    public static string GetFileExtension(this DocumentType format) => format switch
    {
        DocumentType.Docx => ".docx",
        DocumentType.Xlsx => ".xlsx",
        DocumentType.Csv => ".csv",
        DocumentType.Html => ".html",
        DocumentType.Pdf => ".pdf",
        DocumentType.Markdown => ".md",
        DocumentType.Text => ".txt",
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };


    public static string GetMimeType(this DocumentType format) => format switch
    {
        DocumentType.Docx => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        DocumentType.Xlsx => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        DocumentType.Csv => "text/csv",
        DocumentType.Html => "text/html",
        DocumentType.Pdf => "application/pdf",
        DocumentType.Markdown => "text/markdown",
        DocumentType.Text => "text/plain",
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };


    public static bool TryParseFromPath(string pathOrExtension, out DocumentType format)
    {
        var ext = Path.GetExtension(pathOrExtension);
        if (String.IsNullOrEmpty(ext))
            ext = pathOrExtension;

        DocumentType? result = ext.TrimStart('.').ToLowerInvariant() switch
        {
            "docx" => DocumentType.Docx,
            "xlsx" => DocumentType.Xlsx,
            "csv" or "tsv" => DocumentType.Csv,
            "html" or "htm" or "xhtml" => DocumentType.Html,
            "pdf" => DocumentType.Pdf,
            "md" or "markdown" => DocumentType.Markdown,
            "txt" or "text" => DocumentType.Text,
            _ => null
        };
        format = result ?? default;
        return result != null;
    }


    public static DocumentType ParseFromPath(string pathOrExtension)
        => TryParseFromPath(pathOrExtension, out var format)
            ? format
            : throw new NotSupportedException($"'{pathOrExtension}' is not a recognised document format");
}
