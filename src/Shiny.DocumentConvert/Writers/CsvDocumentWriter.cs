using System.Text;
using Shiny.DocumentConvert.Internals;

namespace Shiny.DocumentConvert.Writers;

/// <summary>
/// CSV holds a single table: writes <see cref="DocumentConvertOptions.CsvTableIndex"/>, or one row per paragraph
/// when the document has no tables.
/// </summary>
sealed class CsvDocumentWriter : IDocumentWriter
{
    public void Write(Document document, Stream output, DocumentConvertOptions options)
    {
        var tables = document.Tables.ToList();
        var sb = new StringBuilder();
        var d = options.CsvOutputDelimiter;

        if (tables.Count == 0)
        {
            foreach (var block in document.Blocks)
            {
                var text = block switch
                {
                    Heading h => h.Text,
                    Paragraph p => p.Text,
                    ListBlock l => String.Join("\n", l.Items.Select(x => x.Text)),
                    _ => null
                };
                if (text == null)
                    continue;

                foreach (var line in text.Split('\n'))
                    sb.Append(Escape(line, d)).Append("\r\n");
            }
        }
        else
        {
            if (options.CsvTableIndex < 0 || options.CsvTableIndex >= tables.Count)
                throw new ArgumentOutOfRangeException(nameof(options.CsvTableIndex), options.CsvTableIndex, $"The document has {tables.Count} table(s)");

            foreach (var row in tables[options.CsvTableIndex].Rows)
            {
                var first = true;
                foreach (var cell in row.Cells)
                {
                    if (!first)
                        sb.Append(d);
                    first = false;

                    var text = cell.Value != null ? CellText.Format(cell.Value) : cell.Text;
                    sb.Append(Escape(text, d));

                    // keep columns aligned for merged cells
                    for (var i = 1; i < cell.ColumnSpan; i++)
                        sb.Append(d);
                }
                sb.Append("\r\n");
            }
        }

        // BOM so Excel opens UTF-8 correctly
        var bytes = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        output.Write(bytes);
    }


    static string Escape(string value, char delimiter)
    {
        if (value.IndexOfAny([delimiter, '"', '\r', '\n']) < 0 && !value.StartsWith(' ') && !value.EndsWith(' '))
            return value;

        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
