using System.Text;
using Shiny.DocumentConvert.Internals;

namespace Shiny.DocumentConvert.Writers;

sealed class TextDocumentWriter : IDocumentWriter
{
    public void Write(Document document, Stream output, DocumentConvertOptions options)
    {
        var bytes = new UTF8Encoding(false).GetBytes(Render(document));
        output.Write(bytes);
    }


    public static string Render(Document document)
    {
        var sb = new StringBuilder();
        foreach (var block in document.Blocks)
        {
            if (sb.Length > 0)
                sb.Append('\n');

            switch (block)
            {
                case Heading h:
                    sb.Append(h.Text).Append('\n');
                    break;

                case Paragraph p:
                    sb.Append(p.Text).Append('\n');
                    break;

                case ListBlock list:
                    var numbers = new int[16];
                    foreach (var item in list.Items)
                    {
                        var level = Math.Min(item.Level, numbers.Length - 1);
                        numbers[level]++;
                        Array.Clear(numbers, level + 1, numbers.Length - level - 1);
                        sb.Append(new string(' ', level * 2))
                          .Append(list.Ordered ? $"{numbers[level]}. " : "- ")
                          .Append(item.Text)
                          .Append('\n');
                    }
                    break;

                case Table table:
                    if (table.Name != null)
                        sb.Append(table.Name).Append('\n');
                    RenderTable(sb, table);
                    break;

                case ImageBlock img:
                    if (!String.IsNullOrEmpty(img.AltText))
                        sb.Append('[').Append(img.AltText).Append("]\n");
                    else
                        sb.Length = Math.Max(0, sb.Length - 1); // nothing to show
                    break;

                case PageBreak:
                    sb.Append('\f').Append('\n');
                    break;

                case HorizontalRule:
                    sb.Append(new string('-', 40)).Append('\n');
                    break;
            }
        }
        return sb.ToString();
    }


    // aligned columns, tab separated when cells are long
    static void RenderTable(StringBuilder sb, Table table)
    {
        var cols = table.ColumnCount;
        var widths = new int[cols];
        foreach (var row in table.Rows)
        {
            for (var i = 0; i < row.Cells.Count && i < cols; i++)
                widths[i] = Math.Max(widths[i], Math.Min(40, CellString(row.Cells[i]).Length));
        }

        foreach (var row in table.Rows)
        {
            for (var i = 0; i < row.Cells.Count; i++)
            {
                var text = CellString(row.Cells[i]);
                sb.Append(i < row.Cells.Count - 1 && i < cols ? text.PadRight(widths[i]) + "  " : text);
            }
            sb.Append('\n');
        }
    }


    static string CellString(TableCell cell)
        => (cell.Value != null && cell.Inlines.Count == 0 ? CellText.Format(cell.Value) : cell.Text).Replace('\n', ' ');
}
