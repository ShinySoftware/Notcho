using System.Text;
using Shiny.DocumentConvert.Internals;

namespace Shiny.DocumentConvert.Readers;

/// <summary>
/// RFC 4180 CSV: quoted fields, escaped quotes ("") and line breaks inside quotes.
/// </summary>
sealed class CsvDocumentReader : IDocumentReader
{
    public Document Read(byte[] data, DocumentConvertOptions options)
    {
        var text = TextDecoder.Decode(data, options.Encoding);
        var delimiter = options.CsvDelimiter ?? DetectDelimiter(text);
        var table = new Table();

        var first = true;
        foreach (var fields in Parse(text, delimiter))
        {
            var row = new TableRow { IsHeader = first && options.CsvHasHeader };
            foreach (var field in fields)
            {
                var value = !row.IsHeader && options.DetectCellTypes ? CellText.Detect(field) : null;
                row.Cells.Add(new TableCell(value, field));
            }
            table.Rows.Add(row);
            first = false;
        }

        var doc = new Document();
        doc.Blocks.Add(table);
        return doc;
    }


    public DocumentMetadata ReadMetadata(byte[] data, DocumentConvertOptions options) => new();


    public static char DetectDelimiter(string text)
    {
        var end = text.IndexOf('\n');
        var line = end < 0 ? text : text[..end];
        char[] candidates = [',', ';', '\t', '|'];

        // count outside quotes only
        var best = ',';
        var bestCount = 0;
        foreach (var c in candidates)
        {
            var count = 0;
            var quoted = false;
            foreach (var ch in line)
            {
                if (ch == '"')
                    quoted = !quoted;
                else if (ch == c && !quoted)
                    count++;
            }
            if (count > bestCount)
            {
                best = c;
                bestCount = count;
            }
        }
        return best;
    }


    public static IEnumerable<List<string>> Parse(string text, char delimiter)
    {
        var fields = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        var i = 0;

        if (text.Length > 0 && text[0] == '﻿')
            i = 1;

        for (; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        quoted = false;
                    }
                }
                else
                {
                    field.Append(c);
                }
                continue;
            }

            if (c == '"' && field.Length == 0)
            {
                quoted = true;
            }
            else if (c == delimiter)
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    i++;

                fields.Add(field.ToString());
                field.Clear();
                if (!(fields.Count == 1 && fields[0].Length == 0))
                    yield return fields;
                fields = [];
            }
            else
            {
                field.Append(c);
            }
        }

        if (field.Length > 0 || fields.Count > 0)
        {
            fields.Add(field.ToString());
            yield return fields;
        }
    }
}
