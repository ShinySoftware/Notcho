using Shiny.DocumentConvert.Internals;

namespace Shiny.DocumentConvert.Readers;

/// <summary>
/// Paragraphs are separated by blank lines; single line breaks inside a paragraph are kept.
/// </summary>
sealed class TextDocumentReader : IDocumentReader
{
    public Document Read(byte[] data, DocumentConvertOptions options)
    {
        var text = TextDecoder.Decode(data, options.Encoding).Replace("\r\n", "\n").Replace('\r', '\n');
        var doc = new Document();

        foreach (var chunk in text.Split("\n\n"))
        {
            var trimmed = chunk.Trim('\n');
            if (trimmed.Trim().Length == 0)
                continue;

            if (trimmed == "\f")
            {
                doc.Blocks.Add(new PageBreak());
                continue;
            }

            var p = new Paragraph();
            var lines = trimmed.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                    p.Inlines.Add(new LineBreak());
                p.Inlines.Add(new TextRun(lines[i]));
            }
            doc.Blocks.Add(p);
        }
        return doc;
    }


    public DocumentMetadata ReadMetadata(byte[] data, DocumentConvertOptions options) => new();
}
