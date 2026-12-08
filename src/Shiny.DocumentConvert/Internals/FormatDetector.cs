using System.IO.Compression;
using System.Text;

namespace Shiny.DocumentConvert.Internals;

static class FormatDetector
{
    /// <summary>How much of the start the text formats are told by.</summary>
    public const int HeaderBytes = 4096;


    public static DocumentType? Detect(byte[] data) => Detect(data, null);


    /// <param name="data">The whole file, or (with <paramref name="file"/>) its first <see cref="HeaderBytes"/>.</param>
    /// <param name="file">The whole file as a seekable stream at its start, for a zip's entries; null when <paramref name="data"/> is all of it.</param>
    public static DocumentType? Detect(byte[] data, Stream? file)
    {
        var span = data.AsSpan();
        if (span.StartsWith("%PDF-"u8))
            return DocumentType.Pdf;

        if (span.StartsWith("PK\x03\x04"u8))
        {
            try
            {
                using var zip = new ZipArchive(file ?? new MemoryStream(data, false), ZipArchiveMode.Read, leaveOpen: file != null);
                if (zip.Entries.Any(x => x.FullName.StartsWith("word/", StringComparison.OrdinalIgnoreCase)))
                    return DocumentType.Docx;
                if (zip.Entries.Any(x => x.FullName.StartsWith("xl/", StringComparison.OrdinalIgnoreCase)))
                    return DocumentType.Xlsx;
            }
            catch (InvalidDataException)
            {
            }
            return null;
        }

        // text formats - look at the start of the content
        var text = TextDecoder.Decode(data.Length > HeaderBytes ? data[..HeaderBytes] : data, null).TrimStart().ToLowerInvariant();
        if (text.StartsWith("<!doctype html") || text.StartsWith("<html") || text.StartsWith("<?xml") && text.Contains("<html"))
            return DocumentType.Html;

        if (text.Length == 0)
            return DocumentType.Text;

        var firstLine = text.Split('\n')[0];
        if (firstLine.StartsWith("# ") || text.Contains("\n## ") || text.Contains("\n- ") && text.Contains("**"))
            return DocumentType.Markdown;

        // CSV: several records with the same (quote-aware) field count above 1
        var delimiter = Readers.CsvDocumentReader.DetectDelimiter(text);
        var records = Readers.CsvDocumentReader.Parse(text, delimiter).Take(5).Select(x => x.Count).ToList();
        if (records.Count > 1 && records[0] > 1 && records.Distinct().Count() == 1)
            return DocumentType.Csv;

        return DocumentType.Text;
    }
}


static class TextDecoder
{
    public static string Decode(byte[] data, Encoding? encoding)
    {
        if (encoding != null)
            return encoding.GetString(data);

        // BOM sniffing via StreamReader, UTF-8 fallback
        using var reader = new StreamReader(new MemoryStream(data, false), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}
